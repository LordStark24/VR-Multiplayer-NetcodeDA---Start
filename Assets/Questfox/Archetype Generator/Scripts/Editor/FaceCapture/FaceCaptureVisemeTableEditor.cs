using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(FaceCaptureVisemeTable))]
    internal sealed class FaceCaptureVisemeTableEditor : UnityEditor.Editor
    {
        private const string OpenKey = "QFS.FaceCapture.Viseme.";

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var table = (FaceCaptureVisemeTable)target;
            try { table.Validate(); }
            catch (System.ArgumentException exception) { EditorGUILayout.HelpBox(exception.Message, MessageType.Error); }
            var weights = serializedObject.FindProperty(nameof(FaceCaptureVisemeTable.Weights));
            if (weights == null || weights.arraySize != FaceCaptureShapes.VisemeCount * FaceCaptureShapes.ArKitCount)
            {
                EditorGUILayout.HelpBox("The table needs 15 by 52 coefficients.", MessageType.Error);
                serializedObject.ApplyModifiedProperties();
                return;
            }
            if (Enumerable.Range(0, FaceCaptureShapes.VisemeCount).Any(viseme => weights.GetArrayElementAtIndex(viseme * FaceCaptureShapes.ArKitCount + (int)FaceCaptureShape.TongueOut).floatValue != 0f))
                EditorGUILayout.HelpBox("The tongueOut weights in this table have no effect: visemes never move the tongue, only captured tongueOut values do.", MessageType.Info);
            for (int viseme = 0; viseme < FaceCaptureShapes.VisemeCount; viseme++)
            {
                string name = FaceCaptureShapes.NameOf(FaceCaptureShapes.ArKitCount + viseme);
                bool open = SessionState.GetBool(OpenKey + viseme, false);
                bool nowOpen = EditorGUILayout.Foldout(open, name, true);
                if (nowOpen != open) SessionState.SetBool(OpenKey + viseme, nowOpen);
                if (!nowOpen) continue;
                EditorGUI.indentLevel++;
                for (int shape = 0; shape < FaceCaptureShapes.ArKitCount; shape++)
                {
                    var element = weights.GetArrayElementAtIndex(viseme * FaceCaptureShapes.ArKitCount + shape);
                    if (element.floatValue == 0f) continue;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.Slider(element, 0f, 1.5f, FaceCaptureShapes.NameOf(shape));
                        if (GUILayout.Button("−", GUILayout.Width(22))) element.floatValue = 0f;
                    }
                }
                var missing = Enumerable.Range(0, FaceCaptureShapes.ArKitCount)
                    .Where(shape => shape != (int)FaceCaptureShape.TongueOut && weights.GetArrayElementAtIndex(viseme * FaceCaptureShapes.ArKitCount + shape).floatValue == 0f)
                    .ToArray();
                if (missing.Length > 0)
                {
                    int unused = EditorGUILayout.Popup("Add shape", -1, missing.Select(FaceCaptureShapes.NameOf).ToArray());
                    if (unused >= 0) weights.GetArrayElementAtIndex(viseme * FaceCaptureShapes.ArKitCount + missing[unused]).floatValue = .5f;
                }
                EditorGUI.indentLevel--;
            }
            serializedObject.ApplyModifiedProperties();
            if (GUILayout.Button("Reset to Defaults"))
            {
                Undo.RecordObject(table, "Reset Viseme Table");
                table.Weights = FaceCaptureVisemeDefaults.Create();
                EditorUtility.SetDirty(table);
            }
        }
    }
}
