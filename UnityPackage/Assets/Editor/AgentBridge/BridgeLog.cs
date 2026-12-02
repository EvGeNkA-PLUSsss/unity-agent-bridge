using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AgentBridge
{
    /// <summary>
    /// Кольцевой буфер консоли Unity. Мост читает его, чтобы видеть ошибки компиляции
    /// и рантайма, даже когда редактор их только что напечатал.
    /// </summary>
    [InitializeOnLoad]
    internal static class BridgeLog
    {
        private const int Capacity = 4000;

        private sealed class Entry
        {
            public long Seq;
            public string Type;
            public string Message;
            public string Stack;
            public string Time;
        }

        private static readonly object Gate = new object();
        private static readonly Queue<Entry> Items = new Queue<Entry>(Capacity);
        private static long _seq;
        private static string _startupError;

        static BridgeLog()
        {
            Application.logMessageReceivedThreaded += Handle;
        }

        internal static string StartupError
        {
            get { return _startupError; }
        }

        internal static void SetStartupError(string message)
        {
            _startupError = message;
        }

        internal static void Add(string message, LogType type)
        {
            // Пишем в консоль Unity: пользователь видит, что мост жив.
            if (type == LogType.Error || type == LogType.Exception) Debug.LogError("[Agent Bridge] " + message);
            else if (type == LogType.Warning) Debug.LogWarning("[Agent Bridge] " + message);
            else Debug.Log("[Agent Bridge] " + message);
        }

        private static void Handle(string condition, string stackTrace, LogType type)
        {
            try
            {
                lock (Gate)
                {
                    _seq++;
                    Items.Enqueue(new Entry
                    {
                        Seq = _seq,
                        Type = type.ToString(),
                        Message = condition,
                        Stack = type == LogType.Log ? null : stackTrace,
                        Time = DateTime.Now.ToString("HH:mm:ss.fff")
                    });
                    while (Items.Count > Capacity) Items.Dequeue();
                }
            }
            catch
            {
                // Консоль не должна ломать редактор.
            }
        }

        internal static List<object> Snapshot(long sinceSeq, string level, int count)
        {
            if (count <= 0) count = 50;
            if (count > 1000) count = 1000;
            var collected = new List<Entry>();
            lock (Gate)
            {
                Entry[] all = Items.ToArray();
                for (int i = all.Length - 1; i >= 0 && collected.Count < count; i--)
                {
                    if (all[i].Seq <= sinceSeq) break;
                    if (!Matches(all[i].Type, level)) continue;
                    collected.Add(all[i]);
                }
            }
            collected.Reverse();

            var result = new List<object>(collected.Count);
            foreach (Entry entry in collected)
            {
                var item = new Dictionary<string, object>();
                item["seq"] = entry.Seq;
                item["time"] = entry.Time;
                item["type"] = entry.Type;
                item["message"] = entry.Message;
                if (!string.IsNullOrEmpty(entry.Stack)) item["stack"] = entry.Stack;
                result.Add(item);
            }
            return result;
        }

        private static bool Matches(string type, string level)
        {
            if (string.IsNullOrEmpty(level) || level.Equals("all", StringComparison.OrdinalIgnoreCase)) return true;
            switch (level.ToLowerInvariant())
            {
                case "error":
                case "errors":
                    return type == "Error" || type == "Exception" || type == "Assert";
                case "warning":
                case "warnings":
                    return type == "Warning";
                case "log":
                case "logs":
                    return type == "Log";
                default:
                    return true;
            }
        }

        internal static long CurrentSeq
        {
            get { lock (Gate) return _seq; }
        }

        internal static int CountErrors()
        {
            int count = 0;
            lock (Gate)
            {
                foreach (Entry entry in Items)
                {
                    if (entry.Type == "Error" || entry.Type == "Exception" || entry.Type == "Assert") count++;
                }
            }
            return count;
        }

        internal static string LastError()
        {
            lock (Gate)
            {
                Entry[] all = Items.ToArray();
                for (int i = all.Length - 1; i >= 0; i--)
                {
                    if (all[i].Type == "Error" || all[i].Type == "Exception" || all[i].Type == "Assert")
                    {
                        string message = all[i].Message;
                        if (message != null && message.Length > 400) message = message.Substring(0, 400) + "...";
                        return message;
                    }
                }
            }
            return null;
        }

        internal static void Clear()
        {
            lock (Gate) Items.Clear();
            try
            {
                Debug.ClearDeveloperConsole();
            }
            catch
            {
                // не критично
            }
        }
    }
}
