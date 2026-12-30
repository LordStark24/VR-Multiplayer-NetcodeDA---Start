using System;

namespace QFS
{
    [Serializable]
    internal sealed class RokokoFace
    {
        public float browDownLeft;
        public float browDownRight;
        public float browInnerUp;
        public float browOuterUpLeft;
        public float browOuterUpRight;
        public float cheekPuff;
        public float cheekSquintLeft;
        public float cheekSquintRight;
        public float eyeBlinkLeft;
        public float eyeBlinkRight;
        public float eyeLookDownLeft;
        public float eyeLookDownRight;
        public float eyeLookInLeft;
        public float eyeLookInRight;
        public float eyeLookOutLeft;
        public float eyeLookOutRight;
        public float eyeLookUpLeft;
        public float eyeLookUpRight;
        public float eyeSquintLeft;
        public float eyeSquintRight;
        public float eyeWideLeft;
        public float eyeWideRight;
        public float jawForward;
        public float jawLeft;
        public float jawOpen;
        public float jawRight;
        public float mouthClose;
        public float mouthDimpleLeft;
        public float mouthDimpleRight;
        public float mouthFrownLeft;
        public float mouthFrownRight;
        public float mouthFunnel;
        public float mouthLeft;
        public float mouthLowerDownLeft;
        public float mouthLowerDownRight;
        public float mouthPressLeft;
        public float mouthPressRight;
        public float mouthPucker;
        public float mouthRight;
        public float mouthRollLower;
        public float mouthRollUpper;
        public float mouthShrugLower;
        public float mouthShrugUpper;
        public float mouthSmileLeft;
        public float mouthSmileRight;
        public float mouthStretchLeft;
        public float mouthStretchRight;
        public float mouthUpperUpLeft;
        public float mouthUpperUpRight;
        public float noseSneerLeft;
        public float noseSneerRight;
        public float tongueOut;

        internal void Read(float[] values)
        {
            values[(int)FaceCaptureShape.BrowDownLeft] = browDownLeft;
            values[(int)FaceCaptureShape.BrowDownRight] = browDownRight;
            values[(int)FaceCaptureShape.BrowInnerUp] = browInnerUp;
            values[(int)FaceCaptureShape.BrowOuterUpLeft] = browOuterUpLeft;
            values[(int)FaceCaptureShape.BrowOuterUpRight] = browOuterUpRight;
            values[(int)FaceCaptureShape.CheekPuff] = cheekPuff;
            values[(int)FaceCaptureShape.CheekSquintLeft] = cheekSquintLeft;
            values[(int)FaceCaptureShape.CheekSquintRight] = cheekSquintRight;
            values[(int)FaceCaptureShape.EyeBlinkLeft] = eyeBlinkLeft;
            values[(int)FaceCaptureShape.EyeBlinkRight] = eyeBlinkRight;
            values[(int)FaceCaptureShape.EyeLookDownLeft] = eyeLookDownLeft;
            values[(int)FaceCaptureShape.EyeLookDownRight] = eyeLookDownRight;
            values[(int)FaceCaptureShape.EyeLookInLeft] = eyeLookInLeft;
            values[(int)FaceCaptureShape.EyeLookInRight] = eyeLookInRight;
            values[(int)FaceCaptureShape.EyeLookOutLeft] = eyeLookOutLeft;
            values[(int)FaceCaptureShape.EyeLookOutRight] = eyeLookOutRight;
            values[(int)FaceCaptureShape.EyeLookUpLeft] = eyeLookUpLeft;
            values[(int)FaceCaptureShape.EyeLookUpRight] = eyeLookUpRight;
            values[(int)FaceCaptureShape.EyeSquintLeft] = eyeSquintLeft;
            values[(int)FaceCaptureShape.EyeSquintRight] = eyeSquintRight;
            values[(int)FaceCaptureShape.EyeWideLeft] = eyeWideLeft;
            values[(int)FaceCaptureShape.EyeWideRight] = eyeWideRight;
            values[(int)FaceCaptureShape.JawForward] = jawForward;
            values[(int)FaceCaptureShape.JawLeft] = jawLeft;
            values[(int)FaceCaptureShape.JawOpen] = jawOpen;
            values[(int)FaceCaptureShape.JawRight] = jawRight;
            values[(int)FaceCaptureShape.MouthClose] = mouthClose;
            values[(int)FaceCaptureShape.MouthDimpleLeft] = mouthDimpleLeft;
            values[(int)FaceCaptureShape.MouthDimpleRight] = mouthDimpleRight;
            values[(int)FaceCaptureShape.MouthFrownLeft] = mouthFrownLeft;
            values[(int)FaceCaptureShape.MouthFrownRight] = mouthFrownRight;
            values[(int)FaceCaptureShape.MouthFunnel] = mouthFunnel;
            values[(int)FaceCaptureShape.MouthLeft] = mouthLeft;
            values[(int)FaceCaptureShape.MouthLowerDownLeft] = mouthLowerDownLeft;
            values[(int)FaceCaptureShape.MouthLowerDownRight] = mouthLowerDownRight;
            values[(int)FaceCaptureShape.MouthPressLeft] = mouthPressLeft;
            values[(int)FaceCaptureShape.MouthPressRight] = mouthPressRight;
            values[(int)FaceCaptureShape.MouthPucker] = mouthPucker;
            values[(int)FaceCaptureShape.MouthRight] = mouthRight;
            values[(int)FaceCaptureShape.MouthRollLower] = mouthRollLower;
            values[(int)FaceCaptureShape.MouthRollUpper] = mouthRollUpper;
            values[(int)FaceCaptureShape.MouthShrugLower] = mouthShrugLower;
            values[(int)FaceCaptureShape.MouthShrugUpper] = mouthShrugUpper;
            values[(int)FaceCaptureShape.MouthSmileLeft] = mouthSmileLeft;
            values[(int)FaceCaptureShape.MouthSmileRight] = mouthSmileRight;
            values[(int)FaceCaptureShape.MouthStretchLeft] = mouthStretchLeft;
            values[(int)FaceCaptureShape.MouthStretchRight] = mouthStretchRight;
            values[(int)FaceCaptureShape.MouthUpperUpLeft] = mouthUpperUpLeft;
            values[(int)FaceCaptureShape.MouthUpperUpRight] = mouthUpperUpRight;
            values[(int)FaceCaptureShape.NoseSneerLeft] = noseSneerLeft;
            values[(int)FaceCaptureShape.NoseSneerRight] = noseSneerRight;
            values[(int)FaceCaptureShape.TongueOut] = tongueOut;
        }
    }
}
