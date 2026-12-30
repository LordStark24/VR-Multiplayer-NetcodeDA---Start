using UnityEngine;
using Shape = QFS.FaceCaptureShape;

namespace QFS
{
    internal static class TongueCapturePose
    {
        // The sculpted tongueOut opens the mouth itself, so the tongue has room when the jaw is shut: a
        // piece of jawOpen that grows until tongueOut 0.5 and then stays, plus a little give of the lower
        // lip. This is the jawOpen value that parts the lips as far.
        internal const float OwnOpening = .32f;

        // Phones report jawOpen and tongueOut together. Take the tongue's own opening off the jaw, so the
        // mouth is as open as the larger of the two and not as their sum.
        internal static void Balance(float[] weights)
        {
            float own = OwnOpening * Mathf.Min(1f, 2f * weights[(int)Shape.TongueOut]);
            float jaw = weights[(int)Shape.JawOpen];
            if (own <= 0f || jaw <= 0f) return;
            float rest = Mathf.Max(0f, jaw - own);
            // mouthClose shuts the lips over an open jaw. Without that part of the jaw it would shut them on the tongue.
            float close = weights[(int)Shape.MouthClose];
            weights[(int)Shape.JawOpen] = rest;
            weights[(int)Shape.MouthClose] = close - Mathf.Max(0f, Mathf.Min(close, jaw) - rest);
        }
    }
}
