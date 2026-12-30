using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(CharacterFaceCapture))]
    [CanEditMultipleObjects]
    internal sealed class CharacterFaceCaptureEditor : UnityEditor.Editor
    {
        private static readonly Dictionary<string, string> Headers = new Dictionary<string, string>
        {
            { nameof(CharacterFaceCapture.HeadMode), "Head" },
            { nameof(CharacterFaceCapture.OverrideGazeLimits), "Gaze" },
            { "_visemes", "Advanced" }
        };

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));
            if (PlayerSettings.legacyClampBlendShapeWeights)
                EditorGUILayout.HelpBox(FaceCaptureClampWarning.Message, MessageType.Warning);
            EditorGUI.BeginChangeCheck();
            var iterator = serializedObject.GetIterator();
            for (bool enter = true; iterator.NextVisible(enter); enter = false)
            {
                if (iterator.propertyPath == "m_Script") continue;
                if (Headers.TryGetValue(iterator.propertyPath, out string header))
                {
                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField(header, EditorStyles.boldLabel);
                }
                EditorGUILayout.PropertyField(iterator, true);
            }
            bool changed = EditorGUI.EndChangeCheck();
            serializedObject.ApplyModifiedProperties();
            if (changed)
                foreach (var item in targets) ((CharacterFaceCapture)item).ApplySettings();

            var capture = (CharacterFaceCapture)target;
            if (capture.Profile == null && GUILayout.Button("Create Performer Profile"))
            {
                var profile = FaceCaptureEditorAssets.Create<FaceCapturePerformerProfile>("Profiles", capture.name + " Profile");
                Undo.RecordObject(capture, "Assign Performer Profile");
                capture.Profile = profile;
                EditorUtility.SetDirty(capture);
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Status", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Capturing", capture.IsCapturing ? "Yes" : "No");
            EditorGUILayout.LabelField("Driven regions", capture.DrivenRegions.ToString());
            var receiver = capture.Receiver;
            if (receiver != null) EditorGUILayout.LabelField("Source", receiver.State + " — " + receiver.Status);
            if (GUILayout.Button("Open Face Capture Window")) FaceCaptureWindow.Open();
        }

        public override bool RequiresConstantRepaint() => EditorApplication.isPlaying;
    }
}
