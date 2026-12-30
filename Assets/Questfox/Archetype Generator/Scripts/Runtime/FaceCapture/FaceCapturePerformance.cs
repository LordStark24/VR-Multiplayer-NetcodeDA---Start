using System;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "Archetype Generator/Face Capture/Performance", fileName = "Face Capture Performance")]
    public sealed class FaceCapturePerformance : ScriptableObject
    {
        internal const int CurrentFormatVersion = 3;

        [SerializeField] private int _formatVersion = CurrentFormatVersion;
        [SerializeField] private int _evaluatorVersion;
        [SerializeField] private string _source = string.Empty;
        [SerializeField] private bool _includesHead = true;
        [SerializeField] private float[] _times = Array.Empty<float>();
        [SerializeField] private float[] _logical = Array.Empty<float>();
        [SerializeField] private bool[] _logicalPresence = Array.Empty<bool>();
        [SerializeField] private float[] _evaluated = Array.Empty<float>();
        [SerializeField] private bool[] _evaluatedPresence = Array.Empty<bool>();
        [SerializeField] private float[] _muscles = Array.Empty<float>();
        [SerializeField] private bool[] _musclePresence = Array.Empty<bool>();
        [SerializeField] private Vector2[] _leftEye = Array.Empty<Vector2>();
        [SerializeField] private Vector2[] _rightEye = Array.Empty<Vector2>();
        [SerializeField] private bool[] _eyePresence = Array.Empty<bool>();
        [SerializeField] private Quaternion[] _headRotation = Array.Empty<Quaternion>();
        [SerializeField] private bool[] _headPresence = Array.Empty<bool>();
        [SerializeField] private Vector3[] _headPosition = Array.Empty<Vector3>();
        [SerializeField] private bool[] _positionPresence = Array.Empty<bool>();
        [SerializeField] private FaceCapturePerformancePolicy _policy = new FaceCapturePerformancePolicy();
        [SerializeField] private FaceCaptureCompanion _companion = new FaceCaptureCompanion();

        public string Source => _source;

        public bool IncludesHead => _includesHead;

        public float Duration => FrameCount == 0 ? 0f : _times[FrameCount - 1];

        public FaceCaptureEmotionMode EmotionMode => (FaceCaptureEmotionMode)_policy.EmotionMode;

        public FaceCaptureHeadMode HeadMode => (FaceCaptureHeadMode)_policy.HeadMode;

        internal int FormatVersion => _formatVersion;

        internal int EvaluatorVersion => _evaluatorVersion;

        public int FrameCount => _times == null ? 0 : _times.Length;

        internal float Time(int frame) => _times[frame];

        internal bool OwnsLogical(int frame, int output) => _logicalPresence[frame * FaceCaptureShapes.OutputCount + output];

        internal float LogicalWeight(int frame, int output) => _logical[frame * FaceCaptureShapes.OutputCount + output];

        public bool HasLogicalData => HasLogicalTracks || HasLogicalEyes || HasLogicalHead || HasLogicalPosition;

        internal bool HasLogicalTracks
        {
            get
            {
                for (int index = 0; index < _logicalPresence.Length; index++)
                    if (_logicalPresence[index]) return true;
                return false;
            }
        }

        internal bool HasLogicalEyes => AnyTrue(_eyePresence);

        internal bool HasLogicalHead => AnyTrue(_headPresence);

        internal bool HasLogicalPosition => AnyTrue(_positionPresence);

        internal bool HasLogicalGaze
        {
            get
            {
                for (int output = (int)FaceCaptureShape.EyeLookDownLeft; output <= (int)FaceCaptureShape.EyeLookUpRight; output++)
                    if (Records(output)) return true;
                return false;
            }
        }

        internal bool HasEvaluatedTracks => AnyTrue(_evaluatedPresence);

        internal bool Records(int output)
        {
            for (int frame = 0; frame < FrameCount; frame++)
                if (_logicalPresence[frame * FaceCaptureShapes.OutputCount + output]) return true;
            return false;
        }

        internal void CopyLogicalFrame(int frame, FaceCaptureFrame into)
        {
            into.Clear();
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
                if (_logicalPresence[frame * FaceCaptureShapes.OutputCount + output])
                    into.Set(output, _logical[frame * FaceCaptureShapes.OutputCount + output]);
            if (_eyePresence[frame]) into.SetEyeAngles(_leftEye[frame], _rightEye[frame]);
            if (_headPresence[frame]) into.SetHeadRotation(_headRotation[frame]);
            if (_positionPresence[frame]) into.SetHeadPosition(_headPosition[frame]);
        }

        internal bool HasEvaluated(int output)
        {
            for (int frame = 0; frame < FrameCount; frame++)
                if (_evaluatedPresence[frame * FaceCaptureShapes.OutputCount + output]) return true;
            return false;
        }

        internal bool OwnsEvaluated(int frame, int output) => _evaluatedPresence[frame * FaceCaptureShapes.OutputCount + output];

        internal float EvaluatedWeight(int frame, int output) => _evaluated[frame * FaceCaptureShapes.OutputCount + output];

        internal bool HasMuscles
        {
            get
            {
                for (int index = 0; index < _musclePresence.Length; index++)
                    if (_musclePresence[index]) return true;
                return false;
            }
        }

        internal bool OwnsMuscle(int frame, int muscle) => _musclePresence[frame * FaceCaptureRecording.MuscleCount + muscle];

        internal float Muscle(int frame, int muscle) => _muscles[frame * FaceCaptureRecording.MuscleCount + muscle];

        internal bool TryGetEyes(int frame, out Vector2 left, out Vector2 right)
        {
            bool present = _eyePresence[frame];
            left = present ? _leftEye[frame] : Vector2.zero;
            right = present ? _rightEye[frame] : Vector2.zero;
            return present;
        }

        internal bool TryGetHeadRotation(int frame, out Quaternion rotation)
        {
            bool present = _headPresence[frame];
            rotation = present ? _headRotation[frame] : Quaternion.identity;
            return present;
        }

        internal bool TryGetHeadPosition(int frame, out Vector3 position)
        {
            bool present = _positionPresence[frame];
            position = present ? _headPosition[frame] : Vector3.zero;
            return present;
        }

        internal FaceCapturePerformancePolicy Policy => _policy;

        internal FaceCaptureCompanion Companion => _companion;

        internal static FaceCapturePerformance FromRecording(FaceCaptureRecording recording, string source, FaceCapturePerformancePolicy policy)
        {
            if (recording == null) throw new ArgumentNullException(nameof(recording));
            var performance = CreateInstance<FaceCapturePerformance>();
            int frames = recording.FrameCount;
            var times = new float[frames];
            var logical = new float[frames * FaceCaptureShapes.OutputCount];
            var logicalPresent = new bool[logical.Length];
            var evaluated = new float[logical.Length];
            var evaluatedPresent = new bool[logical.Length];
            var muscles = new float[frames * FaceCaptureRecording.MuscleCount];
            var musclePresent = new bool[muscles.Length];
            var left = new Vector2[frames];
            var right = new Vector2[frames];
            var eyePresent = new bool[frames];
            var rotation = new Quaternion[frames];
            var rotationPresent = new bool[frames];
            var position = new Vector3[frames];
            var positionPresent = new bool[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                times[frame] = recording.Time(frame);
                for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
                {
                    int index = frame * FaceCaptureShapes.OutputCount + output;
                    logical[index] = recording.LogicalWeight(frame, output);
                    logicalPresent[index] = recording.OwnsLogical(frame, output);
                    evaluated[index] = recording.Weight(frame, output);
                    evaluatedPresent[index] = recording.OwnsEvaluated(frame, output);
                }
                for (int muscle = 0; muscle < FaceCaptureRecording.MuscleCount; muscle++)
                {
                    int index = frame * FaceCaptureRecording.MuscleCount + muscle;
                    muscles[index] = recording.Muscle(frame, muscle);
                    musclePresent[index] = recording.OwnsMuscle(frame, muscle);
                }
                eyePresent[frame] = recording.TryGetEyes(frame, out left[frame], out right[frame]);
                rotationPresent[frame] = recording.TryGetHeadRotation(frame, out rotation[frame]);
                positionPresent[frame] = recording.TryGetHeadPosition(frame, out position[frame]);
            }
            performance.SetEvaluation(FaceCaptureEvaluator.Version, source ?? string.Empty, recording.IncludesHead, times);
            performance.SetLogical(logical, logicalPresent);
            performance.SetEvaluated(evaluated, evaluatedPresent);
            performance.SetMuscles(muscles, musclePresent);
            performance.SetEyes(left, right, eyePresent);
            performance.SetHead(rotation, rotationPresent, position, positionPresent);
            performance.SetPolicy(policy ?? new FaceCapturePerformancePolicy());
            return performance;
        }

        internal void SetEvaluation(int evaluatorVersion, string source, bool includesHead, float[] times)
        {
            _formatVersion = CurrentFormatVersion;
            _evaluatorVersion = evaluatorVersion;
            _source = source ?? string.Empty;
            _includesHead = includesHead;
            _times = times == null ? Array.Empty<float>() : (float[])times.Clone();
        }

        internal void SetLogical(float[] values, bool[] presence)
        {
            _logical = values ?? Array.Empty<float>();
            _logicalPresence = presence ?? Array.Empty<bool>();
        }

        internal void SetEvaluated(float[] values, bool[] presence)
        {
            _evaluated = values ?? Array.Empty<float>();
            _evaluatedPresence = presence ?? Array.Empty<bool>();
        }

        internal void SetMuscles(float[] values, bool[] presence)
        {
            _muscles = values ?? Array.Empty<float>();
            _musclePresence = presence ?? Array.Empty<bool>();
        }

        internal void SetEyes(Vector2[] left, Vector2[] right, bool[] presence)
        {
            _leftEye = left ?? Array.Empty<Vector2>();
            _rightEye = right ?? Array.Empty<Vector2>();
            _eyePresence = presence ?? Array.Empty<bool>();
        }

        internal void SetHead(Quaternion[] rotation, bool[] rotationPresence, Vector3[] position, bool[] positionPresence)
        {
            _headRotation = rotation ?? Array.Empty<Quaternion>();
            _headPresence = rotationPresence ?? Array.Empty<bool>();
            _headPosition = position ?? Array.Empty<Vector3>();
            _positionPresence = positionPresence ?? Array.Empty<bool>();
        }

        internal void SetPolicy(FaceCapturePerformancePolicy policy)
        {
            _policy = policy == null ? new FaceCapturePerformancePolicy() : policy.Copy();
        }

        internal void SetCompanion(FaceCaptureCompanion companion)
        {
            _companion = companion ?? new FaceCaptureCompanion();
        }

        internal bool Validate(out string error)
        {
            if (_formatVersion != CurrentFormatVersion) { error = "Performance format version " + _formatVersion + " is not supported."; return false; }
            if (_evaluatorVersion != FaceCaptureEvaluator.Version) { error = "Performance evaluator version " + _evaluatorVersion + " is not supported."; return false; }
            if (FrameCount == 0) { error = "The performance has no frames."; return false; }
            if (!ValidateTimes(out error) || !ValidateTracks(out error) || !ValidateValues(out error)) return false;
            if (!HasLogicalData && !HasEvaluatedTracks && !HasMuscles)
            {
                error = "The performance carries no tracks.";
                return false;
            }
            return _policy.Validate(out error);
        }

        private bool ValidateTimes(out string error)
        {
            for (int frame = 0; frame < FrameCount; frame++)
                if (!float.IsFinite(_times[frame]) || _times[frame] < 0f || (frame > 0 && _times[frame] <= _times[frame - 1]))
                {
                    error = "Performance times must be finite, not negative and increasing.";
                    return false;
                }
            error = null;
            return true;
        }

        private bool ValidateTracks(out string error)
        {
            int frames = FrameCount;
            int outputs = frames * FaceCaptureShapes.OutputCount;
            if (!FramesMatch(_logical, _logicalPresence, outputs) || !FramesMatch(_evaluated, _evaluatedPresence, outputs) || !FramesMatch(_muscles, _musclePresence, frames * FaceCaptureRecording.MuscleCount))
            {
                error = "Performance track arrays do not match the frame count.";
                return false;
            }
            if (!EyeArraysMatch(frames) || !HeadArraysMatch(frames) || !PositionArraysMatch(frames))
            {
                error = "Performance pose arrays do not match the frame count.";
                return false;
            }
            error = null;
            return true;
        }

        private bool ValidateValues(out string error)
        {
            for (int index = 0; index < _logical.Length; index++)
            {
                if (!_logicalPresence[index]) continue;
                if (!float.IsFinite(_logical[index]) || _logical[index] < 0f)
                {
                    error = "Logical performance coefficients must be finite and not negative.";
                    return false;
                }
            }
            for (int index = 0; index < _evaluated.Length; index++)
            {
                if (!_evaluatedPresence[index]) continue;
                if (!float.IsFinite(_evaluated[index]))
                {
                    error = "Evaluated performance samples must be finite.";
                    return false;
                }
            }
            for (int frame = 0; frame < FrameCount; frame++)
                if (!ValidatePoseValue(frame))
                {
                    error = "Performance pose samples must be finite and well formed.";
                    return false;
                }
            for (int index = 0; index < _muscles.Length; index++)
                if (_musclePresence[index] && !float.IsFinite(_muscles[index]))
                {
                    error = "Performance muscles must be finite.";
                    return false;
                }
            error = null;
            return true;
        }

        private bool ValidatePoseValue(int frame)
        {
            if (_eyePresence[frame] && (!float.IsFinite(_leftEye[frame].x) || !float.IsFinite(_leftEye[frame].y)
                || !float.IsFinite(_rightEye[frame].x) || !float.IsFinite(_rightEye[frame].y))) return false;
            if (_headPresence[frame])
            {
                var rotation = _headRotation[frame];
                float length = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
                if (!float.IsFinite(length) || length < 1e-8f) return false;
            }
            return !_positionPresence[frame] || float.IsFinite(_headPosition[frame].x) && float.IsFinite(_headPosition[frame].y) && float.IsFinite(_headPosition[frame].z);
        }

        private bool EyeArraysMatch(int frames) =>
            _leftEye != null && _rightEye != null && _eyePresence != null
            && _leftEye.Length == frames && _rightEye.Length == frames && _eyePresence.Length == frames;

        private bool HeadArraysMatch(int frames) =>
            _headRotation != null && _headPresence != null && _headRotation.Length == frames && _headPresence.Length == frames;

        private bool PositionArraysMatch(int frames) =>
            _headPosition != null && _positionPresence != null && _headPosition.Length == frames && _positionPresence.Length == frames;

        private static bool FramesMatch(float[] values, bool[] presence, int count) =>
            values != null && presence != null && values.Length == count && presence.Length == count;

        private static bool AnyTrue(bool[] values)
        {
            foreach (bool value in values)
                if (value) return true;
            return false;
        }
    }
}
