using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureHeadPose
    {
        private readonly Transform _head;
        private readonly Transform _neck;
        private readonly Quaternion _headRest;
        private readonly Quaternion _neckRest;
        private CharacterPoseRotation _headRotation;
        private CharacterPoseRotation _neckRotation;
        private Vector3 _positionBase;
        private Vector3 _positionWritten;
        private bool _positionOwned;

        internal FaceCaptureHeadPose(Transform head, Transform neck, Quaternion headRest, Quaternion neckRest)
        {
            _head = head;
            _neck = neck;
            _headRest = headRest;
            _neckRest = neckRest;
        }

        internal void Apply(FaceCaptureFrame frame, FaceCaptureEvaluationInputs policy, Quaternion facing,
            bool idleProvided = false, Quaternion idle = default, float idleNeckShare = 0f)
        {
            if (_head == null) return;
            Restore();
            _headRotation.Begin(_head);
            if (_neck != null) _neckRotation.Begin(_neck);
            var receiver = _neck != null ? _neck : _head;
            _positionBase = receiver.localPosition;
            bool replaced = policy.Weight > 0f && policy.HeadMode == (int)FaceCaptureHeadMode.Replace && frame.HasHeadRotation;
            if (idleProvided && !replaced) Rotate(idle, idleNeckShare, 1f);
            if (policy.Weight <= 0f || policy.HeadMode == (int)FaceCaptureHeadMode.Off) return;
            float weight = policy.HeadWeight * policy.Weight;
            if (frame.HasHeadRotation)
            {
                if (policy.HeadMode == (int)FaceCaptureHeadMode.Replace)
                {
                    if (_neck != null) _neck.localRotation = Quaternion.Slerp(_neck.localRotation, _neckRest, weight);
                    _head.localRotation = Quaternion.Slerp(_head.localRotation, _headRest, weight);
                }
                Rotate(facing * frame.HeadRotation * Quaternion.Inverse(facing), policy.NeckShare, weight);
            }
            if (policy.ApplyHeadPosition && frame.HasHeadPosition)
            {
                receiver.position += facing * (frame.HeadPosition * weight);
                _positionWritten = receiver.localPosition;
                _positionOwned = true;
            }
        }

        private void Rotate(Quaternion world, float share, float weight)
        {
            if (_neck != null)
            {
                _neck.rotation = Quaternion.Slerp(Quaternion.identity, world, share * weight) * _neck.rotation;
                _neckRotation.Commit();
            }
            else share = 0f;
            _head.rotation = Quaternion.Slerp(Quaternion.identity, world, (1f - share) * weight) * _head.rotation;
            _headRotation.Commit();
        }

        internal void Restore()
        {
            _headRotation.Restore();
            _neckRotation.Restore();
            var receiver = _neck != null ? _neck : _head;
            if (_positionOwned && receiver != null && receiver.localPosition == _positionWritten) receiver.localPosition = _positionBase;
            _positionOwned = false;
        }
    }
}
