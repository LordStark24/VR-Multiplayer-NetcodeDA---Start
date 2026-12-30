using System;

namespace QFS
{
    [Serializable]
    internal sealed class FaceCapturePerformancePolicy
    {
        public int EmotionMode = (int)FaceCaptureEmotionMode.Replace;
        public int HeadMode = (int)FaceCaptureHeadMode.Additive;
        public float Weight = 1f;
        public float HeadWeight = 1f;
        public bool ApplyHeadPosition;
        public bool OverrideNeckShare;
        public float NeckShare = .35f;
        public bool OverrideGazeLimits;
        public float EyeYaw = 24f;
        public float EyeUp = 14f;
        public float EyeDown = 20f;
        public float GazeGain = 1f;
        public float Smoothing;
        public float[] Visemes = FaceCaptureVisemeDefaults.Create();

        internal FaceCapturePerformancePolicy Copy()
        {
            var copy = (FaceCapturePerformancePolicy)MemberwiseClone();
            copy.Visemes = Visemes == null ? FaceCaptureVisemeDefaults.Create() : (float[])Visemes.Clone();
            return copy;
        }

        internal bool Validate(out string error)
        {
            if (EmotionMode < (int)FaceCaptureEmotionMode.Replace || EmotionMode > (int)FaceCaptureEmotionMode.Combine) { error = "Unknown emotion mode."; return false; }
            if (HeadMode < (int)FaceCaptureHeadMode.Additive || HeadMode > (int)FaceCaptureHeadMode.Off) { error = "Unknown head mode."; return false; }
            if (!float.IsFinite(Weight) || Weight < 0f || Weight > 1f) { error = "Capture weight must lie in 0..1."; return false; }
            if (!float.IsFinite(HeadWeight) || HeadWeight < 0f || HeadWeight > 1f) { error = "Head weight must lie in 0..1."; return false; }
            if (!float.IsFinite(NeckShare) || NeckShare < 0f || NeckShare > 1f) { error = "Neck share must lie in 0..1."; return false; }
            if (!float.IsFinite(EyeYaw) || EyeYaw < 1f || EyeYaw > 60f
                || !float.IsFinite(EyeUp) || EyeUp < 1f || EyeUp > 60f
                || !float.IsFinite(EyeDown) || EyeDown < 1f || EyeDown > 60f) { error = "Eye limits must lie in 1..60 degrees."; return false; }
            if (!float.IsFinite(GazeGain) || GazeGain < 0f) { error = "Gaze gain must be finite and not negative."; return false; }
            if (!float.IsFinite(Smoothing) || Smoothing < 0f) { error = "Smoothing must be finite and not negative."; return false; }
            int count = FaceCaptureShapes.VisemeCount * FaceCaptureShapes.ArKitCount;
            if (Visemes == null || Visemes.Length != count) { error = "A performance policy needs 15 by 52 viseme coefficients."; return false; }
            foreach (float value in Visemes)
                if (!float.IsFinite(value) || value < 0f) { error = "Viseme coefficients must be finite and not negative."; return false; }
            error = null;
            return true;
        }
    }
}
