using System;

namespace QFS
{
    [Serializable]
    internal sealed class FaceCaptureEvaluationInputs
    {
        public float Weight = 1f;
        public float GazeGain = 1f;
        public float EyeYaw = 24f;
        public float EyeUp = 14f;
        public float EyeDown = 20f;
        public bool HasLeftEyeLook;
        public bool HasRightEyeLook;
        public int HeadMode = (int)FaceCaptureHeadMode.Additive;
        public float HeadWeight = 1f;
        public float NeckShare = .35f;
        public bool ApplyHeadPosition;
        public int EmotionMode = (int)FaceCaptureEmotionMode.Replace;

        internal FaceCaptureEvaluationInputs Copy() => (FaceCaptureEvaluationInputs)MemberwiseClone();
    }
}
