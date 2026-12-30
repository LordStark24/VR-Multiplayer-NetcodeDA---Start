using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(FaceCapturePerformerProfile))]
    internal sealed class FaceCapturePerformerProfileEditor : UnityEditor.Editor
    {
        private const string OpenKey = "QFS.FaceCapture.ProfileRegion.";

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var profile = (FaceCapturePerformerProfile)target;
            try { profile.Validate(); }
            catch (System.ArgumentException exception) { EditorGUILayout.HelpBox(exception.Message, MessageType.Error); }
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(FaceCapturePerformerProfile.Smoothing)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(FaceCapturePerformerProfile.GazeNeutral)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(FaceCapturePerformerProfile.HeadNeutral)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(FaceCapturePerformerProfile.HeadPositionNeutral)));
            EditorGUILayout.LabelField("Calibrated", string.IsNullOrEmpty(profile.CalibratedAt) ? "Never" : profile.CalibratedAt);
            var neutral = serializedObject.FindProperty(nameof(FaceCapturePerformerProfile.Neutral));
            var gain = serializedObject.FindProperty(nameof(FaceCapturePerformerProfile.Gain));
            var curves = serializedObject.FindProperty(nameof(FaceCapturePerformerProfile.Curves));
            if (neutral != null && gain != null && curves != null)
                foreach (FaceRegion region in new[] { FaceRegion.Gaze, FaceRegion.Blink, FaceRegion.EyeArea, FaceRegion.Brows, FaceRegion.JawMouth, FaceRegion.Nose })
                {
                    bool open = SessionState.GetBool(OpenKey + region, false);
                    bool nowOpen = EditorGUILayout.Foldout(open, region.ToString(), true);
                    if (nowOpen != open) SessionState.SetBool(OpenKey + region, nowOpen);
                    if (!nowOpen) continue;
                    EditorGUI.indentLevel++;
                    for (int shape = 0; shape < FaceCaptureShapes.ArKitCount; shape++)
                    {
                        if (FaceCaptureShapes.RegionOf(shape) != region) continue;
                        EditorGUILayout.LabelField(FaceCaptureShapes.NameOf(shape), EditorStyles.miniBoldLabel);
                        EditorGUI.indentLevel++;
                        EditorGUILayout.Slider(neutral.GetArrayElementAtIndex(shape), 0f, .9f, "Neutral");
                        EditorGUILayout.Slider(gain.GetArrayElementAtIndex(shape), 0f, 3f, "Gain");
                        EditorGUILayout.PropertyField(curves.GetArrayElementAtIndex(shape), new GUIContent("Curve"));
                        EditorGUI.indentLevel--;
                    }
                    EditorGUI.indentLevel--;
                }
            serializedObject.ApplyModifiedProperties();
            if (GUILayout.Button("Reset Calibration"))
            {
                Undo.RecordObject(profile, "Reset Calibration");
                System.Array.Clear(profile.Neutral, 0, profile.Neutral.Length);
                profile.GazeNeutral = Vector2.zero;
                profile.HeadNeutral = Quaternion.identity;
                profile.HeadPositionNeutral = Vector3.zero;
                profile.CalibratedAt = string.Empty;
                EditorUtility.SetDirty(profile);
            }
        }
    }
}
