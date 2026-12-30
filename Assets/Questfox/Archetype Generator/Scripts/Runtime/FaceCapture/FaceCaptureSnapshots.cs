using System;
using UnityEngine;

namespace QFS
{
    internal readonly struct FaceCaptureLogicalSnapshot
    {
        public readonly float[] Weights;
        public readonly bool[] Provided;
        public readonly bool HasEyes;
        public readonly Vector2 LeftEye;
        public readonly Vector2 RightEye;
        public readonly bool HasHead;
        public readonly Quaternion HeadRotation;
        public readonly bool HasPosition;
        public readonly Vector3 HeadPosition;

        public FaceCaptureLogicalSnapshot(float[] weights, bool[] provided, bool hasEyes, Vector2 leftEye, Vector2 rightEye,
            bool hasHead, Quaternion headRotation, bool hasPosition, Vector3 headPosition)
        {
            Weights = weights;
            Provided = provided;
            HasEyes = hasEyes;
            LeftEye = leftEye;
            RightEye = rightEye;
            HasHead = hasHead;
            HeadRotation = headRotation;
            HasPosition = hasPosition;
            HeadPosition = headPosition;
        }
    }

    internal readonly struct FaceCaptureEvaluatedSnapshot
    {
        public readonly float[] Weights;
        public readonly bool[] Provided;

        public FaceCaptureEvaluatedSnapshot(float[] weights, bool[] provided)
        {
            Weights = weights;
            Provided = provided;
        }
    }
}
