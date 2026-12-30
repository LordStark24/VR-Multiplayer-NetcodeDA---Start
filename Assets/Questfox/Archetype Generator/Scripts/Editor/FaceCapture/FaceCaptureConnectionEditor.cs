using System.Linq;
using UnityEditor;

namespace QFS
{
    [CustomEditor(typeof(FaceCaptureConnection))]
    internal sealed class FaceCaptureConnectionEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUI.BeginChangeCheck();
            DrawPropertiesExcluding(serializedObject, "m_Script");
            bool changed = EditorGUI.EndChangeCheck();
            serializedObject.ApplyModifiedProperties();
            var connection = (FaceCaptureConnection)target;
            bool valid = Validate(connection);
            if (changed && valid) FaceCaptureCalibration.Refresh(connection);
            EditorGUILayout.Space();
            if (!valid) return;
            EditorGUILayout.LabelField("Port", connection.EffectivePort.ToString());
            var receiver = FaceCaptureConnections.Active.FirstOrDefault(item => item.Key == connection.Key);
            if (receiver == null)
            {
                EditorGUILayout.HelpBox("Not running. A connection starts when an enabled Character Face Capture that uses it enters Play mode.", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField("State", receiver.State.ToString());
            EditorGUILayout.LabelField("Status", receiver.Status);
            EditorGUILayout.LabelField("Frames", receiver.FramesReceived + " received, " + receiver.FramesRejected + " rejected");
            EditorGUILayout.LabelField("Last frame", double.IsInfinity(receiver.SecondsSinceFrame) ? "never" : receiver.SecondsSinceFrame.ToString("0.0") + " s ago");
        }

        private static bool Validate(FaceCaptureConnection connection)
        {
            try { connection.Validate(); return true; }
            catch (System.ArgumentException exception) { EditorGUILayout.HelpBox(exception.Message, MessageType.Error); return false; }
        }

        public override bool RequiresConstantRepaint() => EditorApplication.isPlaying;
    }
}
