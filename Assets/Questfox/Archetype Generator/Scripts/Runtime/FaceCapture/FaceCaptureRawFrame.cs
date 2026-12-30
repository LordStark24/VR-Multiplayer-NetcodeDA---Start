namespace QFS
{
    internal readonly struct FaceCaptureRawFrame
    {
        private readonly FaceCaptureFrame _frame;

        internal FaceCaptureRawFrame(FaceCaptureFrame frame) => _frame = frame;

        internal bool IsProvided(int output) => _frame.Provided[output];
        internal bool IsRaw(int output) => _frame.Raw[output];
        internal float Weight(int output) => _frame.Weights[output];
        internal bool HasEyeAngles => _frame.HasEyeAngles;
        internal bool RawEyes => _frame.RawEyes;
        internal UnityEngine.Vector2 LeftEye => _frame.LeftEye;
        internal UnityEngine.Vector2 RightEye => _frame.RightEye;
        internal bool HasHeadRotation => _frame.HasHeadRotation;
        internal bool RawHeadRotation => _frame.RawHeadRotation;
        internal UnityEngine.Quaternion HeadRotation => _frame.HeadRotation;
        internal bool HasHeadPosition => _frame.HasHeadPosition;
        internal bool RawHeadPosition => _frame.RawHeadPosition;
        internal UnityEngine.Vector3 HeadPosition => _frame.HeadPosition;
    }
}
