using System;
using UnityEditor;

namespace QFS
{
    internal readonly struct SpeechDiagnostic : IEquatable<SpeechDiagnostic>
    {
        internal readonly string Message;
        internal readonly MessageType Kind;

        internal SpeechDiagnostic(string message, MessageType kind)
        {
            Message = message;
            Kind = kind;
        }

        internal static SpeechDiagnostic Warning(string message) => new SpeechDiagnostic(message, MessageType.Warning);

        internal static SpeechDiagnostic Info(string message) => new SpeechDiagnostic(message, MessageType.Info);

        internal void Draw() => EditorGUILayout.HelpBox(Message, Kind);

        public bool Equals(SpeechDiagnostic other) => Message == other.Message && Kind == other.Kind;

        public override bool Equals(object other) => other is SpeechDiagnostic diagnostic && Equals(diagnostic);

        public override int GetHashCode() => Message.GetHashCode() * 31 + (int)Kind;

        public override string ToString() => Kind + ": " + Message;
    }
}
