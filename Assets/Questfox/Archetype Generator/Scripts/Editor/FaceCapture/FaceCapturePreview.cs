using UnityEditor;

namespace QFS
{
    internal static class FaceCapturePreview
    {
        internal static bool CanPreview(CharacterFaceCapture capture) => capture != null && capture.CanPreview;

        internal static void Write(CharacterFaceCapture capture, int output, float weight)
        {
            if (!CanPreview(capture)) return;
            capture.PreviewSet(output, weight);
            capture.EvaluatePreview();
            SceneView.RepaintAll();
        }

        internal static void Reset(CharacterFaceCapture capture)
        {
            if (!CanPreview(capture)) return;
            capture.PreviewRelease();
            capture.EvaluatePreview();
            SceneView.RepaintAll();
        }
    }
}
