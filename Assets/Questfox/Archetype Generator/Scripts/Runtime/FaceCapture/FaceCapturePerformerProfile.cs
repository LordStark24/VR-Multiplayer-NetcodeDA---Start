using System;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "Archetype Generator/Face Capture/Performer Profile", fileName = "Performer Profile")]
    public sealed class FaceCapturePerformerProfile : ScriptableObject
    {
        [SerializeField] internal float[] Neutral = new float[FaceCaptureShapes.ArKitCount];
        [SerializeField] internal float[] Gain = Ones();
        [SerializeField] internal AnimationCurve[] Curves = new AnimationCurve[FaceCaptureShapes.ArKitCount];
        [Min(0f)] public float Smoothing;
        public Vector2 GazeNeutral;
        public Quaternion HeadNeutral = Quaternion.identity;
        public Vector3 HeadPositionNeutral;
        public string CalibratedAt = string.Empty;

        private static float[] Ones()
        {
            var ones = new float[FaceCaptureShapes.ArKitCount];
            for (int index = 0; index < ones.Length; index++) ones[index] = 1f;
            return ones;
        }

        internal float Map(int shape, float value)
        {
            ValidateCoefficient(shape, value);
            float neutral = Neutral[shape];
            float mapped = (value - neutral) / (1f - neutral);
            if (mapped < 0f) mapped = 0f;
            var curve = Curves[shape];
            if (curve != null && curve.length > 0) mapped = curve.Evaluate(mapped);
            float result = mapped * Gain[shape];
            if (!float.IsFinite(result) || result < 0f) throw new ArgumentOutOfRangeException(nameof(value), "Mapped coefficient must be finite and not negative");
            return result;
        }

        internal void Validate()
        {
            if (Neutral == null || Gain == null || Curves == null || Neutral.Length != FaceCaptureShapes.ArKitCount
                || Gain.Length != FaceCaptureShapes.ArKitCount || Curves.Length != FaceCaptureShapes.ArKitCount)
                throw new ArgumentException("Profile arrays must contain all 52 coefficients.");
            for (int index = 0; index < FaceCaptureShapes.ArKitCount; index++)
            {
                if (!float.IsFinite(Neutral[index]) || Neutral[index] < 0f || Neutral[index] >= 1f)
                    throw new ArgumentException("Invalid neutral coefficient " + index);
                if (!float.IsFinite(Gain[index]) || Gain[index] < 0f)
                    throw new ArgumentException("Invalid gain coefficient " + index);
            }
            if (!float.IsFinite(Smoothing) || Smoothing < 0f) throw new ArgumentException("Invalid smoothing time.");
            if (!float.IsFinite(GazeNeutral.x) || !float.IsFinite(GazeNeutral.y)) throw new ArgumentException("Invalid gaze neutral.");
            ValidateHeadNeutral(HeadNeutral);
            if (!float.IsFinite(HeadPositionNeutral.x) || !float.IsFinite(HeadPositionNeutral.y) || !float.IsFinite(HeadPositionNeutral.z))
                throw new ArgumentException("Invalid head position neutral.");
        }

        private static void ValidateCoefficient(int shape, float value)
        {
            if (shape < 0 || shape >= FaceCaptureShapes.ArKitCount) throw new ArgumentOutOfRangeException(nameof(shape));
            if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), "Face coefficients must be finite");
            if (value < 0f) throw new ArgumentOutOfRangeException(nameof(value), "Face coefficients cannot be negative");
        }

        internal static void ValidateHeadNeutral(Quaternion neutral)
        {
            float length = neutral.x * neutral.x + neutral.y * neutral.y + neutral.z * neutral.z + neutral.w * neutral.w;
            if (!float.IsFinite(length) || Mathf.Abs(length - 1f) > 1e-3f) throw new ArgumentException("Head neutral must be a unit quaternion.");
        }
    }
}
