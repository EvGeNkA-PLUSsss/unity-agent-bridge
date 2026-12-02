using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AgentBridge
{
    /// <summary>
    /// Пункты меню в редакторе: включить/выключить/перезапустить мост и посмотреть статус.
    /// </summary>
    internal static class BridgeMenu
    {
        [MenuItem("Tools/Agent Bridge/Статус", false, 1)]
        private static void ShowStatus()
        {
            Dictionary<string, object> status = BridgeServer.StatusInfo();
            string message = "Мост: " + (BridgeServer.IsRunning ? "работает" : "остановлен") +
                             "\nПорт: " + BridgeServer.Port +
                             "\nСцена: " + status["activeScene"] +
                             "\nPlay Mode: " + status["isPlaying"] +
                             "\nЗапросов обработано: " + status["requests"];
            EditorUtility.DisplayDialog("Agent Bridge", message, "Ок");
        }

        [MenuItem("Tools/Agent Bridge/Скопировать адрес", false, 2)]
        private static void CopyAddress()
        {
            EditorGUIUtility.systemCopyBuffer = "http://127.0.0.1:" + BridgeServer.Port + "/ping";
            Debug.Log("[Agent Bridge] адрес скопирован: " + EditorGUIUtility.systemCopyBuffer);
        }

        [MenuItem("Tools/Agent Bridge/Перезапустить", false, 20)]
        private static void Restart()
        {
            BridgeServer.Restart();
            Debug.Log("[Agent Bridge] перезапущен на порту " + BridgeServer.Port);
        }

        [MenuItem("Tools/Agent Bridge/Остановить", false, 21)]
        private static void Stop()
        {
            BridgeServer.Stop();
            Debug.Log("[Agent Bridge] остановлен");
        }

        [MenuItem("Tools/Agent Bridge/Запустить", false, 22)]
        private static void Start()
        {
            if (BridgeServer.TryStart()) Debug.Log("[Agent Bridge] запущен на порту " + BridgeServer.Port);
            else Debug.LogError("[Agent Bridge] не удалось запустить: " + BridgeLog.StartupError);
        }

        [MenuItem("Tools/Agent Bridge/Открыть папку снимков", false, 40)]
        private static void OpenShots()
        {
            string path = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Library", "AgentBridge", "shots");
            if (System.IO.Directory.Exists(path)) EditorUtility.RevealInFinder(path);
            else Debug.LogWarning("[Agent Bridge] снимков пока нет: " + path);
        }
    }
}
