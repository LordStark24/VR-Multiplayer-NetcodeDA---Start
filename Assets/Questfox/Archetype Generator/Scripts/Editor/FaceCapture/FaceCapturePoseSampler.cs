using System;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCapturePoseSampler : IDisposable
    {
        private readonly GameObject _root;
        private readonly Animator _animator;
        private readonly HumanPoseHandler _handler;
        private readonly FaceCaptureHeadPose _headPose;
        private readonly Transform _head;
        private readonly Transform _neck;
        private readonly Transform _leftEye;
        private readonly Transform _rightEye;
        private readonly Quaternion _leftRest;
        private readonly Quaternion _rightRest;
        private readonly Quaternion _eyeBasis;
        private readonly Quaternion _facing;
        private readonly AnimationClip _companion;
        private HumanPose _pose;

        internal FaceCapturePoseSampler(Animator source, FaceCaptureCompanion companion)
        {
            if (source == null || source.avatar == null || !source.avatar.isHuman)
                throw new ArgumentException("Logical head and eye controls need the target character's humanoid Animator.", nameof(source));
            _root = Clone(source.transform, null).gameObject;
            try
            {
                _animator = _root.AddComponent<Animator>();
                _animator.avatar = source.avatar;
                _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                _animator.Rebind();
                _animator.enabled = false;
                _handler = new HumanPoseHandler(source.avatar, _root.transform);
                _pose = new HumanPose { muscles = new float[HumanTrait.MuscleCount] };
                _handler.GetHumanPose(ref _pose);
                Array.Clear(_pose.muscles, 0, _pose.muscles.Length);
                _handler.SetHumanPose(ref _pose);
                _head = _animator.GetBoneTransform(HumanBodyBones.Head);
                _neck = _animator.GetBoneTransform(HumanBodyBones.Neck);
                _leftEye = _animator.GetBoneTransform(HumanBodyBones.LeftEye);
                _rightEye = _animator.GetBoneTransform(HumanBodyBones.RightEye);
                if (_leftEye == null && _head != null) _leftEye = _head.Find("LeftEye");
                if (_rightEye == null && _head != null) _rightEye = _head.Find("RightEye");
                _leftRest = Rest(_leftEye);
                _rightRest = Rest(_rightEye);
                _headPose = new FaceCaptureHeadPose(_head, _neck, Rest(_head), Rest(_neck));
                Vector3 body = CharacterLook.BodyForward(_animator);
                if (body.sqrMagnitude < 1e-4f) body = Vector3.forward;
                _facing = Quaternion.LookRotation(body.normalized, Vector3.up);
                if (!CharacterLook.TPoseHead(_animator, out var forward, out var up))
                {
                    forward = Quaternion.Inverse(_head.rotation) * (_facing * Vector3.forward);
                    up = Quaternion.Inverse(_head.rotation) * Vector3.up;
                }
                _eyeBasis = Quaternion.LookRotation(forward, up);
                if (companion != null)
                {
                    _companion = new AnimationClip();
                    FaceCaptureCompanionBuilder.Apply(companion, _companion);
                }
            }
            catch
            {
                _handler?.Dispose();
                if (_companion != null) UnityEngine.Object.DestroyImmediate(_companion);
                UnityEngine.Object.DestroyImmediate(_root);
                throw;
            }
        }

        internal void Sample(float time, FaceCaptureFrame frame, FaceCaptureEvaluator evaluation, FaceCaptureEvaluationInputs policy, bool eyes)
        {
            _headPose.Restore();
            if (_leftEye != null) _leftEye.localRotation = _leftRest;
            if (_rightEye != null) _rightEye.localRotation = _rightRest;
            if (_companion != null) _companion.SampleAnimation(_root, time);
            _headPose.Apply(frame, policy, _facing);
            if (eyes)
            {
                if (_leftEye != null) _leftEye.localRotation = FaceCaptureMath.EyeTurn(_eyeBasis, evaluation.LeftEye) * _leftRest;
                if (_rightEye != null) _rightEye.localRotation = FaceCaptureMath.EyeTurn(_eyeBasis, evaluation.RightEye) * _rightRest;
            }
            _handler.GetHumanPose(ref _pose);
        }

        internal float Muscle(int index) => _pose.muscles[FaceCaptureRecording.MuscleIndices[index]];
        internal Vector3 Position => (_neck != null ? _neck : _head).localPosition;

        private static Quaternion Rest(Transform bone) => bone != null ? bone.localRotation : Quaternion.identity;

        private static Transform Clone(Transform source, Transform parent)
        {
            var clone = new GameObject(source.name) { hideFlags = HideFlags.HideAndDontSave }.transform;
            clone.SetParent(parent, false);
            clone.localPosition = source.localPosition;
            clone.localRotation = source.localRotation;
            clone.localScale = source.localScale;
            foreach (Transform child in source) Clone(child, clone);
            return clone;
        }

        public void Dispose()
        {
            _handler.Dispose();
            if (_companion != null) UnityEngine.Object.DestroyImmediate(_companion);
            UnityEngine.Object.DestroyImmediate(_root);
        }
    }
}
