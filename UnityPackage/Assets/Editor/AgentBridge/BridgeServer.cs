using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AgentBridge
{
    /// <summary>
    /// HTTP-мост между агентом и запущенным редактором Unity.
    /// Слушает 127.0.0.1:8787, принимает запросы в фоновом потоке,
    /// а работу с API Unity выполняет в главном потоке редактора через EditorApplication.update.
    /// </summary>
    [InitializeOnLoad]
    internal static class BridgeServer
    {
        internal const int DefaultPort = 8787;
        private const string PrefPort = "AgentBridge.Port";

        private static TcpListener _listener;
        private static Thread _thread;
        private static volatile bool _running;
        private static readonly ConcurrentQueue<WorkItem> Queue = new ConcurrentQueue<WorkItem>();
        private static double _lastStartAttempt = -100;
        private static double _lastSnapshotAt;
        private static int _requests;
        private static int _mainThreadId;
        private static DateTime _startedAt;
        private static StatusSnapshot _snapshot = new StatusSnapshot { TakenAtUtc = DateTime.UtcNow };

        internal static int Port = DefaultPort;

        private sealed class WorkItem
        {
            public Func<object> Work;
            public object Result;
            public Exception Error;
            public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
        }

        private sealed class StatusSnapshot
        {
            public bool Running;
            public int Port;
            public bool IsCompiling;
            public bool IsUpdating;
            public bool IsPlaying;
            public bool IsPaused;
            public string ActiveScene;
            public string ScenePath;
            public bool SceneDirty;
            public string UnityVersion;
            public string ProjectPath;
            public string StartedAt;
            public int Requests;
            public DateTime TakenAtUtc;
        }

        static BridgeServer()
        {
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            _startedAt = DateTime.Now;
            try
            {
                Port = EditorPrefs.GetInt(PrefPort, DefaultPort);
                if (Port <= 0) Port = DefaultPort;
            }
            catch
            {
                Port = DefaultPort;
            }

            EditorApplication.update += Pump;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
            TryStart();
        }

        // ---------- жизненный цикл ----------

        internal static bool IsRunning
        {
            get { return _running; }
        }

        internal static bool TryStart()
        {
            if (_running) return true;
            _lastStartAttempt = EditorApplication.timeSinceStartup;
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, Port);
                listener.Start();
                _listener = listener;
                _running = true;
                _thread = new Thread(AcceptLoop)
                {
                    IsBackground = true,
                    Name = "AgentBridge-" + Port
                };
                _thread.Start();
                BridgeLog.SetStartupError(null);
                WriteStatusFile();
                BridgeLog.Add("мост слушает http://127.0.0.1:" + Port, LogType.Log);
                return true;
            }
            catch (Exception e)
            {
                BridgeLog.SetStartupError(e.Message);
                return false;
            }
        }

        internal static void Stop()
        {
            _running = false;
            try
            {
                if (_listener != null) _listener.Stop();
            }
            catch
            {
                // уже остановлен
            }
            _listener = null;
            try
            {
                if (_thread != null && _thread.IsAlive && Thread.CurrentThread.ManagedThreadId != _thread.ManagedThreadId)
                {
                    _thread.Join(300);
                }
            }
            catch
            {
                // не критично
            }
            _thread = null;
        }

        internal static void Restart()
        {
            Stop();
            TryStart();
        }

        private static void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    Thread.Sleep(25);
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (InvalidOperationException)
                {
                    break;
                }
                catch (Exception)
                {
                    Thread.Sleep(25);
                    continue;
                }

                TcpClient captured = client;
                try
                {
                    ThreadPool.QueueUserWorkItem(delegate { HandleClient(captured); });
                }
                catch
                {
                    try { captured.Close(); } catch { }
                }
            }
        }

        private static void HandleClient(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.ReceiveTimeout = 120000;
                    client.SendTimeout = 120000;
                    using (NetworkStream stream = client.GetStream())
                    {
                        BridgeRequest request = HttpIo.ReadRequest(stream);
                        if (request == null) return;
                        BridgeResponse response = Dispatch(request);
                        HttpIo.WriteResponse(stream, response);
                    }
                }
            }
            catch (Exception e)
            {
                // Клиент уже мог отключиться — просто фиксируем в логе редактора.
                BridgeLog.Add("ошибка запроса: " + e.Message, LogType.Warning);
            }
        }

        // ---------- маршрутизация ----------

        private static BridgeResponse Dispatch(BridgeRequest request)
        {
            Interlocked.Increment(ref _requests);
            string path = request.Path ?? "/";
            path = path.TrimEnd('/');
            if (path.Length == 0) path = "/";

            if (request.Method == "OPTIONS") return BridgeResponse.Ok(null);

            if (path == "/ping" || path == "/status") return BridgeResponse.Ok(PingPayload());
            if (path == "/help" || path == "/")
            {
                return BridgeResponse.Ok(RunOnMainThread(delegate { return HelpPayload(); }, 30000));
            }
            if (path == "/log")
            {
                long since = ParseLong(request.Query, "since");
                string level = request.Query.ContainsKey("level") ? request.Query["level"] : "all";
                int count = (int)ParseLong(request.Query, "count", 50);
                return BridgeResponse.Ok(BridgeLog.Snapshot(since, level, count));
            }
            if (path == "/shutdown")
            {
                Stop();
                return BridgeResponse.Ok(new Dictionary<string, object> { { "stopped", true } });
            }

            if (path == "/cmd")
            {
                string cmd;
                Dictionary<string, object> args;
                if (request.Method == "GET")
                {
                    cmd = request.Query.ContainsKey("cmd") ? request.Query["cmd"] : null;
                    args = new Dictionary<string, object>();
                    foreach (KeyValuePair<string, string> pair in request.Query)
                    {
                        if (string.Equals(pair.Key, "cmd", StringComparison.OrdinalIgnoreCase)) continue;
                        args[pair.Key] = pair.Value;
                    }
                }
                else
                {
                    if (string.IsNullOrEmpty(request.Body)) return BridgeResponse.Fail("Пустое тело запроса");
                    object parsed;
                    try
                    {
                        parsed = Json.Parse(request.Body);
                    }
                    catch (Exception e)
                    {
                        return BridgeResponse.Fail("Невалидный JSON: " + e.Message);
                    }
                    Dictionary<string, object> body = Json.AsDict(parsed);
                    if (body == null) return BridgeResponse.Fail("Ожидался JSON-объект {\"cmd\":\"...\",\"args\":{...}}");
                    cmd = Json.Str(body, "cmd");
                    args = Json.AsDict(Json.Get(body, "args")) ?? new Dictionary<string, object>();
                }

                if (string.IsNullOrEmpty(cmd)) return BridgeResponse.Fail("Не указан параметр cmd");
                return RunCommand(cmd, args);
            }

            return BridgeResponse.Fail("Неизвестный путь: " + path + ". Есть: /ping, /cmd, /log, /help");
        }

        private static BridgeResponse RunCommand(string cmd, Dictionary<string, object> args)
        {
            try
            {
                object result = RunOnMainThread(delegate { return BridgeCommands.Execute(cmd, args); }, 120000);
                return BridgeResponse.Ok(result);
            }
            catch (Exception e)
            {
                string message = e.Message;
                if (e is TimeoutException) message = e.Message;
                else if (!string.IsNullOrEmpty(e.StackTrace)) message = message + "\n" + Trim(e.StackTrace, 1200);
                return BridgeResponse.Fail(message);
            }
        }

        private static string Trim(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max) return text;
            return text.Substring(0, max) + "...";
        }

        // ---------- главный поток ----------

        internal static object RunOnMainThread(Func<object> work, int timeoutMs)
        {
            if (Thread.CurrentThread.ManagedThreadId == _mainThreadId) return work();
            var item = new WorkItem { Work = work };
            Queue.Enqueue(item);
            if (!item.Done.Wait(timeoutMs))
            {
                throw new TimeoutException("Редактор не обработал команду за " + timeoutMs + " мс — вероятно, открыт модальный диалог или идёт импорт");
            }
            if (item.Error != null) throw item.Error;
            return item.Result;
        }

        private static void Pump()
        {
            if (!_running && EditorApplication.timeSinceStartup - _lastStartAttempt > 2.0)
            {
                TryStart();
            }

            WorkItem item;
            while (Queue.TryDequeue(out item))
            {
                try
                {
                    item.Result = item.Work();
                }
                catch (Exception e)
                {
                    item.Error = e;
                }
                finally
                {
                    item.Done.Set();
                }
            }

            if (EditorApplication.timeSinceStartup - _lastSnapshotAt > 0.2)
            {
                _lastSnapshotAt = EditorApplication.timeSinceStartup;
                UpdateSnapshot();
            }
        }

        private static void UpdateSnapshot()
        {
            Scene scene = SceneManager.GetActiveScene();
            var snap = new StatusSnapshot
            {
                Running = _running,
                Port = Port,
                IsCompiling = EditorApplication.isCompiling,
                IsUpdating = EditorApplication.isUpdating,
                IsPlaying = EditorApplication.isPlaying,
                IsPaused = EditorApplication.isPaused,
                ActiveScene = scene.name,
                ScenePath = scene.path,
                SceneDirty = scene.isDirty,
                UnityVersion = Application.unityVersion,
                ProjectPath = Directory.GetCurrentDirectory(),
                StartedAt = _startedAt.ToString("HH:mm:ss"),
                Requests = _requests,
                TakenAtUtc = DateTime.UtcNow
            };
            _snapshot = snap;
        }

        /// <summary>Статус из кеша — отвечает даже во время компиляции, когда главный поток занят.</summary>
        internal static Dictionary<string, object> PingPayload()
        {
            StatusSnapshot snap = _snapshot;
            var d = new Dictionary<string, object>();
            d["ok"] = true;
            d["listener"] = _running;
            d["port"] = Port;
            d["isCompiling"] = snap.IsCompiling;
            d["isUpdating"] = snap.IsUpdating;
            d["isPlaying"] = snap.IsPlaying;
            d["isPaused"] = snap.IsPaused;
            d["activeScene"] = snap.ActiveScene;
            d["scenePath"] = snap.ScenePath;
            d["sceneDirty"] = snap.SceneDirty;
            d["unity"] = snap.UnityVersion;
            d["projectPath"] = snap.ProjectPath;
            d["startedAt"] = snap.StartedAt;
            d["requests"] = snap.Requests;
            d["snapshotAgeSec"] = Math.Round((DateTime.UtcNow - snap.TakenAtUtc).TotalSeconds, 2);
            d["listenerError"] = BridgeLog.StartupError;
            d["consoleErrors"] = BridgeLog.CountErrors();
            d["lastError"] = BridgeLog.LastError();
            return d;
        }

        /// <summary>Свежая (не кешированная) версия статуса — вызывать только из главного потока.</summary>
        internal static Dictionary<string, object> StatusInfo()
        {
            UpdateSnapshot();
            StatusSnapshot snap = _snapshot;
            Dictionary<string, object> d = PingPayload();
            d["sceneDirty"] = SceneManager.GetActiveScene().isDirty;
            d["selection"] = Selection.activeGameObject != null
                ? BridgeCommands.PathOf(Selection.activeGameObject.transform)
                : null;
            d["consoleSeq"] = BridgeLog.CurrentSeq;
            d["openScenes"] = OpenScenes();
            d["editorIsFocused"] = UnityEditorInternal.InternalEditorUtility.isApplicationActive;
            return d;
        }

        private static List<object> OpenScenes()
        {
            var scenes = new List<object>();
            try
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene scene = SceneManager.GetSceneAt(i);
                    scenes.Add(new Dictionary<string, object>
                    {
                        { "name", scene.name },
                        { "path", scene.path },
                        { "dirty", scene.isDirty },
                        { "loaded", scene.isLoaded }
                    });
                }
            }
            catch
            {
                // не критично
            }
            return scenes;
        }

        private static Dictionary<string, object> HelpPayload()
        {
            var d = new Dictionary<string, object>();
            d["about"] = "Agent Bridge: HTTP-мост агента к редактору Unity. POST /cmd {\"cmd\":...,\"args\":{...}}";
            d["version"] = "1.0";
            d["commands"] = BridgeCommands.DescribeAll();
            return d;
        }

        private static long ParseLong(Dictionary<string, string> query, string key, long fallback = 0)
        {
            string text;
            if (query == null || !query.TryGetValue(key, out text)) return fallback;
            long value;
            return long.TryParse(text, out value) ? value : fallback;
        }

        // ---------- файл состояния ----------

        private static void WriteStatusFile()
        {
            try
            {
                string dir = Path.Combine(Directory.GetCurrentDirectory(), "Library", "AgentBridge");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var info = new Dictionary<string, object>
                {
                    { "port", Port },
                    { "pid", System.Diagnostics.Process.GetCurrentProcess().Id },
                    { "startedAt", DateTime.Now.ToString("o") },
                    { "unity", Application.unityVersion },
                    { "project", Directory.GetCurrentDirectory() }
                };
                File.WriteAllText(Path.Combine(dir, "status.json"), Json.Serialize(info), new UTF8Encoding(false));
            }
            catch
            {
                // файл — вспомогательный
            }
        }
    }
}
