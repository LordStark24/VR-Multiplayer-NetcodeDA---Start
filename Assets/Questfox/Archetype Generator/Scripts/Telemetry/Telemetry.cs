using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace QFS
{
    internal static class Telemetry
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void QFS_Telemetry(string name, string propsJson);
#endif

        private const int MaxErrors = 25;
        private static readonly HashSet<string> _seenErrors = new();
        private static int _errorsSent;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init()
        {
            Application.logMessageReceived -= OnLogMessage;
            Application.logMessageReceived += OnLogMessage;

            _seenErrors.Clear();
            _errorsSent = 0;
        }

        public static void Track(string name)
        {
            Send(name, null);
        }

        public static void Track(string name, string key, object value)
        {
            Send(name, Json.Serialize(new Dictionary<string, object> { [key] = value }, prettyPrint: false));
        }

        public static void Track(string name, IReadOnlyDictionary<string, object> props)
        {
            Send(name, props == null ? null : Json.Serialize(props, prettyPrint: false));
        }

        private static void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error) return;
            if (_errorsSent >= MaxErrors) return;

            var msg = condition.Length > 200 ? condition.Substring(0, 200) : condition;
            if (!_seenErrors.Add(msg)) return;

            _errorsSent++;
            Track("error", "msg", msg);
        }

        private static void Send(string name, string propsJson)
        {
            if (string.IsNullOrEmpty(name)) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            try { QFS_Telemetry(name, propsJson ?? string.Empty); }
            catch { }
#endif
        }
    }
}
