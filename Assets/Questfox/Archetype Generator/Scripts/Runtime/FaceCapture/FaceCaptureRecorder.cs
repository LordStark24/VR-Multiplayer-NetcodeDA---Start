using System;
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("")]
    internal sealed class FaceCaptureRecorder : MonoBehaviour
    {
        private readonly FaceCaptureFrame _logicalFrame = new FaceCaptureFrame();
        private readonly float[] _evaluated = new float[FaceCaptureShapes.OutputCount];
        private readonly bool[] _evaluatedPresent = new bool[FaceCaptureShapes.OutputCount];
        private readonly float[] _muscles = new float[FaceCaptureRecording.MuscleCount];
        private CharacterFaceCapture _capture;
        private HumanPoseHandler _poses;
        private Animator _animator;
        private HumanPose _pose;
        private double _start;

        internal FaceCaptureRecording Recording { get; private set; }

        internal void Begin(CharacterFaceCapture capture, bool includeHead)
        {
            _capture = capture;
            _start = Time.timeAsDouble;
            Recording = new FaceCaptureRecording(includeHead);
        }

        internal void SampleFinalPublication()
        {
            if (Recording == null || _capture == null) return;
            var assembly = _capture.Assembly;
            if (assembly == null || assembly.FaceChannels == null || assembly.FaceChannels.IsEmpty) return;
            float time = (float)(Time.timeAsDouble - _start);
            if (Recording.FrameCount > 0 && time <= Recording.Duration) return;
            _capture.CopyLogicalFrame(_logicalFrame);
            var channels = assembly.FaceChannels;
            channels.ReadAll();
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                _evaluatedPresent[output] = channels.HasOutput(output);
                _evaluated[output] = _evaluatedPresent[output] ? channels.Weight(output) : float.NaN;
            }
            bool head = Recording.IncludesHead && SampleMuscles(assembly.Rig.Animator);
            var logical = new FaceCaptureLogicalSnapshot(_logicalFrame.Weights, _logicalFrame.Provided, _logicalFrame.HasEyeAngles,
                _logicalFrame.LeftEye, _logicalFrame.RightEye, _logicalFrame.HasHeadRotation, _logicalFrame.HeadRotation,
                _logicalFrame.HasHeadPosition, _logicalFrame.HeadPosition);
            Recording.AppendSample(time, logical, new FaceCaptureEvaluatedSnapshot(_evaluated, _evaluatedPresent), head ? _muscles : null);
        }

        internal void SampleFinalPublication(FaceCaptureLogicalSnapshot logical, FaceCaptureEvaluatedSnapshot evaluated)
        {
            if (Recording == null || _capture == null || logical.Weights == null || evaluated.Weights == null) return;
            float time = (float)(Time.timeAsDouble - _start);
            if (Recording.FrameCount > 0 && time <= Recording.Duration) return;
            bool head = Recording.IncludesHead && SampleMuscles(_capture.Assembly != null ? _capture.Assembly.Rig.Animator : null);
            Recording.AppendSample(time, logical, evaluated, head ? _muscles : null);
        }

        private bool SampleMuscles(Animator animator)
        {
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman) return false;
            if (animator != _animator)
            {
                _poses?.Dispose();
                _poses = new HumanPoseHandler(animator.avatar, animator.transform);
                _animator = animator;
            }
            _poses.GetHumanPose(ref _pose);
            for (int muscle = 0; muscle < _muscles.Length; muscle++)
                _muscles[muscle] = _pose.muscles[FaceCaptureRecording.MuscleIndices[muscle]];
            return true;
        }

        private void OnDestroy() => _poses?.Dispose();
    }
}
