using System;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureLogicalSmoother
    {
        private readonly float[] _weights = new float[FaceCaptureShapes.OutputCount];
        private readonly bool[] _hasWeight = new bool[FaceCaptureShapes.OutputCount];
        private Vector2 _leftEye;
        private Vector2 _rightEye;
        private bool _hasEyes;
        private Quaternion _headRotation = Quaternion.identity;
        private bool _hasHeadRotation;
        private Vector3 _headPosition;
        private bool _hasHeadPosition;

        internal void Reset()
        {
            Array.Clear(_hasWeight, 0, _hasWeight.Length);
            _hasEyes = _hasHeadRotation = _hasHeadPosition = false;
        }

        internal void CopyFrom(FaceCaptureLogicalSmoother source)
        {
            Array.Copy(source._weights, _weights, _weights.Length);
            Array.Copy(source._hasWeight, _hasWeight, _hasWeight.Length);
            _leftEye = source._leftEye;
            _rightEye = source._rightEye;
            _hasEyes = source._hasEyes;
            _headRotation = source._headRotation;
            _hasHeadRotation = source._hasHeadRotation;
            _headPosition = source._headPosition;
            _hasHeadPosition = source._hasHeadPosition;
        }

        internal void Apply(FaceCaptureFrame frame, float deltaTime, float smoothing)
        {
            if (smoothing <= 0f)
            {
                Array.Copy(frame.Weights, _weights, _weights.Length);
                Array.Copy(frame.Provided, _hasWeight, _hasWeight.Length);
                _leftEye = frame.LeftEye;
                _rightEye = frame.RightEye;
                _hasEyes = frame.HasEyeAngles;
                _headRotation = frame.HeadRotation;
                _hasHeadRotation = frame.HasHeadRotation;
                _headPosition = frame.HeadPosition;
                _hasHeadPosition = frame.HasHeadPosition;
                return;
            }
            float follow = 1f - Mathf.Exp(-Mathf.Max(0f, deltaTime) / smoothing);
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                if (!frame.Provided[output])
                {
                    _hasWeight[output] = false;
                    continue;
                }
                _weights[output] = _hasWeight[output] ? Mathf.LerpUnclamped(_weights[output], frame.Weights[output], follow) : frame.Weights[output];
                _hasWeight[output] = true;
                frame.Weights[output] = _weights[output];
            }
            if (!frame.HasEyeAngles) _hasEyes = false;
            else
            {
                _leftEye = _hasEyes ? Vector2.LerpUnclamped(_leftEye, frame.LeftEye, follow) : frame.LeftEye;
                _rightEye = _hasEyes ? Vector2.LerpUnclamped(_rightEye, frame.RightEye, follow) : frame.RightEye;
                _hasEyes = true;
                frame.SetEyeAngles(_leftEye, _rightEye);
            }
            if (!frame.HasHeadRotation) _hasHeadRotation = false;
            else
            {
                _headRotation = _hasHeadRotation ? Quaternion.SlerpUnclamped(_headRotation, frame.HeadRotation, follow) : frame.HeadRotation;
                _hasHeadRotation = true;
                frame.SetHeadRotation(_headRotation);
            }
            if (!frame.HasHeadPosition) _hasHeadPosition = false;
            else
            {
                _headPosition = _hasHeadPosition ? Vector3.LerpUnclamped(_headPosition, frame.HeadPosition, follow) : frame.HeadPosition;
                _hasHeadPosition = true;
                frame.SetHeadPosition(_headPosition);
            }
        }
    }
}
