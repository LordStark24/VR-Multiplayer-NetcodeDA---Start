using UnityEditor;
using UnityEngine;

namespace QFS
{
    [InitializeOnLoad]
    internal static class FaceCaptureClampWarning
    {
        internal const string Message = "Player Settings > Legacy Blend Shape Weights clamping is on: every face capture weight is limited to 0..100, so overdriven shapes are cut off.";

        static FaceCaptureClampWarning()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredPlayMode || !PlayerSettings.legacyClampBlendShapeWeights) return;
                if (Object.FindObjectsByType<CharacterFaceCapture>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length > 0)
                    Debug.LogWarning(Message);
            };
        }
    }
}
