using System;

namespace QFS
{
    [Flags]
    public enum FaceCapturePoses
    {
        None = 0,
        EyeAngles = 1,
        HeadRotation = 2,
        HeadPosition = 4,
        All = EyeAngles | HeadRotation | HeadPosition
    }
}
