using UnityEngine;
using Shape = QFS.FaceCaptureShape;

namespace QFS
{
    internal static class FemaleCapturePose
    {
        internal const string CorrectionPrefix = "QFS.Capture.";

        // The first key in these four imported curves is a sample of the original
        // linear shape. Leave other heads and unrelated multi-frame shapes alone.
        internal static bool HasCaptureKeys(int output, float[] keys)
        {
            // The catalogue adds a final sample for extrapolation above 100%.
            int count = keys.Length;
            if (count > 0 && keys[count - 1] == 200f) count--;
            switch ((Shape)output)
            {
                case Shape.JawOpen:
                    return count == 3 && keys[0] == 25f && keys[1] == 46f && keys[2] == 100f;
                case Shape.MouthClose:
                    return count == 2 && keys[0] == 25f && keys[1] == 100f;
                case Shape.MouthSmileLeft:
                case Shape.MouthSmileRight:
                    return count == 2 && keys[0] == 56f && keys[1] == 100f;
                default:
                    return false;
            }
        }

        internal static void Balance(float[] weights, bool capturedMouth)
        {
            Eye(weights, Shape.EyeBlinkLeft, Shape.EyeSquintLeft, Shape.CheekSquintLeft,
                Shape.EyeWideLeft, Shape.EyeLookUpLeft, Shape.EyeLookDownLeft);
            Eye(weights, Shape.EyeBlinkRight, Shape.EyeSquintRight, Shape.CheekSquintRight,
                Shape.EyeWideRight, Shape.EyeLookUpRight, Shape.EyeLookDownRight);

            if (!capturedMouth) return;
            float open = Ease(.22f, .82f, weights[(int)Shape.JawOpen] - weights[(int)Shape.MouthClose]);
            // Let the centre follow the lip lift as the jaw opens.
            int shrug = (int)Shape.MouthShrugUpper;
            weights[shrug] += .32f * open * Mathf.Min(1f, 4f * weights[shrug]) * Mathf.Max(0f, 1f - weights[shrug]);
            Mouth(weights, open, Shape.MouthLowerDownLeft, Shape.MouthStretchLeft, Shape.MouthSmileLeft);
            Mouth(weights, open, Shape.MouthLowerDownRight, Shape.MouthStretchRight, Shape.MouthSmileRight);
        }

        private static void Eye(float[] w, Shape blink, Shape squint, Shape cheek, Shape wide, Shape up, Shape down)
        {
            // Both squints lift the lower lid. A closed eye has no space left for
            // that lift, and looking up wide needs a clear curve under the iris.
            float lift = w[(int)squint] + .75f * w[(int)cheek];
            float squeeze = Ease(.33f, .68f, lift) * Ease(.30f, .91f, w[(int)blink]);
            float raised = Ease(.23f, .74f, w[(int)up] + .55f * w[(int)wide]);
            float oppose = raised * Ease(.12f, .50f, lift);
            float room = (1f - .93f * squeeze) * (1f - .84f * oppose);
            w[(int)squint] *= room;
            w[(int)cheek] *= room;
            w[(int)down] *= 1f - .80f * squeeze;

            // Finish a near-complete squeeze on the blink shape itself. A few
            // percent short can still show a strip of iris on taller eyes.
            float finish = squeeze * Ease(.70f, .92f, w[(int)blink]);
            w[(int)blink] += finish * Mathf.Max(0f, 1f - w[(int)blink]);
        }

        private static void Mouth(float[] w, float open, Shape lower, Shape stretch, Shape smile)
        {
            // The jaw already pulls the lip down. Stretch pulls the corners down
            // and out, on top of the width from a smile.
            float wide = Ease(.29f, .56f, w[(int)stretch]) * Ease(.33f, .60f, w[(int)lower]);
            float grin = Ease(.56f, .89f, w[(int)smile]) * Ease(.16f, .50f, w[(int)lower]);
            // Carry some of the relief through a fast change from smile to open jaw.
            grin = Mathf.Max(grin, wide * (1f - open));
            float spread = 1f - (1f - open) * (1f - grin);
            w[(int)lower] *= (1f - .64f * open) * (1f - .51f * grin);
            w[(int)stretch] *= 1f - .62f * spread;
        }

        private static float Ease(float from, float to, float value)
            => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, value));
    }
}
