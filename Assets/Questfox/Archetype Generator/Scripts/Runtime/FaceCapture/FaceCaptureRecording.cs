using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureRecording
    {
        internal const int MuscleCount = 10;
        internal const int FormatVersion = 3;

        private static readonly string[] s_muscleNames =
        {
            "Neck Nod Down-Up", "Neck Tilt Left-Right", "Neck Turn Left-Right",
            "Head Nod Down-Up", "Head Tilt Left-Right", "Head Turn Left-Right",
            "Left Eye Down-Up", "Left Eye In-Out", "Right Eye Down-Up", "Right Eye In-Out"
        };

        internal static IReadOnlyList<string> MuscleNames { get; } = Array.AsReadOnly(s_muscleNames);

        internal static readonly int[] MuscleIndices = Array.ConvertAll(s_muscleNames, name => Array.IndexOf(HumanTrait.MuscleName, name));

        private readonly List<float> _times = new List<float>();
        private readonly List<float> _logical = new List<float>();
        private readonly List<bool> _logicalOwned = new List<bool>();
        private readonly List<float> _evaluated = new List<float>();
        private readonly List<bool> _evaluatedPresent = new List<bool>();
        private readonly List<float> _muscles = new List<float>();
        private readonly List<bool> _musclePresent = new List<bool>();
        private readonly List<Vector2> _leftEye = new List<Vector2>();
        private readonly List<Vector2> _rightEye = new List<Vector2>();
        private readonly List<bool> _eyePresent = new List<bool>();
        private readonly List<Quaternion> _headRotation = new List<Quaternion>();
        private readonly List<bool> _headPresent = new List<bool>();
        private readonly List<Vector3> _headPosition = new List<Vector3>();
        private readonly List<bool> _positionPresent = new List<bool>();
        private readonly bool[] _logicalRecords = new bool[FaceCaptureShapes.OutputCount];
        private readonly bool[] _evaluatedRecords = new bool[FaceCaptureShapes.OutputCount];

        internal FaceCaptureRecording(bool includeHead)
        {
            IncludesHead = includeHead;
        }

        public bool IncludesHead { get; }

        public int FrameCount => _times.Count;

        public float Duration => _times.Count == 0 ? 0f : _times[_times.Count - 1];

        internal bool HasHead { get; private set; }

        internal bool HasEyes { get; private set; }

        internal bool HasHeadRotation { get; private set; }

        internal bool HasHeadPosition { get; private set; }

        internal bool HasLogicalData => HasEyes || HasHeadRotation || HasHeadPosition || Array.IndexOf(_logicalRecords, true) >= 0;

        internal float Time(int frame) => _times[frame];

        internal bool Records(int output) => _evaluatedRecords[output];

        internal bool RecordsLogical(int output) => _logicalRecords[output];

        internal bool OwnsLogical(int frame, int output) => _logicalOwned[frame * FaceCaptureShapes.OutputCount + output];
        internal bool OwnsEvaluated(int frame, int output) => _evaluatedPresent[frame * FaceCaptureShapes.OutputCount + output];

        internal float Weight(int frame, int output) => _evaluated[frame * FaceCaptureShapes.OutputCount + output];

        internal float LogicalWeight(int frame, int output) => _logical[frame * FaceCaptureShapes.OutputCount + output];

        internal float Muscle(int frame, int muscle) => _muscles[frame * MuscleCount + muscle];

        internal bool OwnsMuscle(int frame, int muscle) => _musclePresent[frame * MuscleCount + muscle];

        internal bool TryGetEyes(int frame, out Vector2 left, out Vector2 right)
        {
            bool present = _eyePresent[frame];
            left = present ? _leftEye[frame] : Vector2.zero;
            right = present ? _rightEye[frame] : Vector2.zero;
            return present;
        }

        internal bool TryGetHeadRotation(int frame, out Quaternion rotation)
        {
            bool present = _headPresent[frame];
            rotation = present ? _headRotation[frame] : Quaternion.identity;
            return present;
        }

        internal bool TryGetHeadPosition(int frame, out Vector3 position)
        {
            bool present = _positionPresent[frame];
            position = present ? _headPosition[frame] : Vector3.zero;
            return present;
        }

        internal bool HasMuscle(int muscle)
        {
            if (!IncludesHead) return false;
            for (int frame = 0; frame < FrameCount; frame++)
                if (_musclePresent[frame * MuscleCount + muscle]) return true;
            return false;
        }

        internal void Add(float time, IReadOnlyList<float> weights, IReadOnlyList<float> muscles)
        {
            ValidateFrame(time, weights, muscles);
            AppendEvaluated(time, weights, muscles);
        }

        internal void AppendSample(float time, FaceCaptureLogicalSnapshot logical, FaceCaptureEvaluatedSnapshot evaluated, float[] muscles)
        {
            if (logical.Weights == null || evaluated.Weights == null)
                throw new ArgumentException("A recording sample needs logical and evaluated weights.");
            ValidateFrame(time, evaluated.Weights, muscles);
            if (logical.Weights.Length != FaceCaptureShapes.OutputCount)
                throw new ArgumentException("Logical weights hold " + FaceCaptureShapes.OutputCount + " outputs.", nameof(logical));
            if (logical.Provided != null && logical.Provided.Length != FaceCaptureShapes.OutputCount)
                throw new ArgumentException("Logical presence holds " + FaceCaptureShapes.OutputCount + " outputs.", nameof(logical));
            if (evaluated.Provided != null && evaluated.Provided.Length != FaceCaptureShapes.OutputCount)
                throw new ArgumentException("Evaluated presence holds " + FaceCaptureShapes.OutputCount + " outputs.", nameof(evaluated));
            ValidatePose(logical);
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                bool owns = logical.Provided == null ? !float.IsNaN(logical.Weights[output]) : logical.Provided[output];
                if (owns && (!float.IsFinite(logical.Weights[output]) || logical.Weights[output] < 0f))
                    throw new ArgumentException("Logical coefficients must be finite and not negative.", nameof(logical));
            }

            _times.Add(time);
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                bool owns = logical.Provided == null ? !float.IsNaN(logical.Weights[output]) : logical.Provided[output];
                if (owns) _logicalRecords[output] = true;
                _logicalOwned.Add(owns);
                _logical.Add(owns ? logical.Weights[output] : float.NaN);
                bool shows = evaluated.Provided == null ? !float.IsNaN(evaluated.Weights[output]) : evaluated.Provided[output];
                if (shows) _evaluatedRecords[output] = true;
                _evaluatedPresent.Add(shows);
                _evaluated.Add(shows ? evaluated.Weights[output] : float.NaN);
            }
            for (int muscle = 0; muscle < MuscleCount; muscle++)
            {
                bool present = IncludesHead && muscles != null && muscles.Length == MuscleCount && !float.IsNaN(muscles[muscle]);
                if (present) HasHead = true;
                _musclePresent.Add(present);
                _muscles.Add(present ? muscles[muscle] : float.NaN);
            }
            _eyePresent.Add(logical.HasEyes);
            _leftEye.Add(logical.HasEyes ? logical.LeftEye : Vector2.zero);
            _rightEye.Add(logical.HasEyes ? logical.RightEye : Vector2.zero);
            if (logical.HasEyes) HasEyes = true;
            bool hasHead = IncludesHead && logical.HasHead;
            _headPresent.Add(hasHead);
            _headRotation.Add(hasHead ? logical.HeadRotation : Quaternion.identity);
            if (hasHead) HasHeadRotation = true;
            bool hasPosition = IncludesHead && logical.HasPosition;
            _positionPresent.Add(hasPosition);
            _headPosition.Add(hasPosition ? logical.HeadPosition : Vector3.zero);
            if (hasPosition) HasHeadPosition = true;
        }

        private void AppendEvaluated(float time, IReadOnlyList<float> weights, IReadOnlyList<float> muscles)
        {
            _times.Add(time);
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                float weight = weights[output];
                bool present = !float.IsNaN(weight);
                if (present) _evaluatedRecords[output] = true;
                _logicalOwned.Add(false);
                _logical.Add(float.NaN);
                _evaluatedPresent.Add(present);
                _evaluated.Add(weight);
            }
            for (int muscle = 0; muscle < MuscleCount; muscle++)
            {
                bool present = IncludesHead && muscles != null && !float.IsNaN(muscles[muscle]);
                if (present) HasHead = true;
                _musclePresent.Add(present);
                _muscles.Add(present ? muscles[muscle] : float.NaN);
            }
            _eyePresent.Add(false);
            _leftEye.Add(Vector2.zero);
            _rightEye.Add(Vector2.zero);
            _headPresent.Add(false);
            _headRotation.Add(Quaternion.identity);
            _positionPresent.Add(false);
            _headPosition.Add(Vector3.zero);
        }

        private void ValidateFrame(float time, IReadOnlyList<float> weights, IReadOnlyList<float> muscles)
        {
            if (!float.IsFinite(time) || time < 0f) throw new ArgumentOutOfRangeException(nameof(time), time, "Recording times must be finite and not negative.");
            if (_times.Count > 0 && time <= _times[_times.Count - 1]) throw new ArgumentOutOfRangeException(nameof(time), time, "Recording times must increase.");
            if (weights == null || weights.Count != FaceCaptureShapes.OutputCount)
                throw new ArgumentException("A recording frame needs " + FaceCaptureShapes.OutputCount + " weights (NaN = not shown).", nameof(weights));
            if (muscles != null && muscles.Count != MuscleCount) throw new ArgumentException("A recording frame needs " + MuscleCount + " muscles.", nameof(muscles));
            foreach (float value in weights)
                if (float.IsInfinity(value)) throw new ArgumentException("Recording weights must be finite or absent.", nameof(weights));
            if (muscles != null)
                foreach (float value in muscles)
                    if (float.IsInfinity(value)) throw new ArgumentException("Muscles must be finite or absent.", nameof(muscles));
        }

        private static void ValidatePose(FaceCaptureLogicalSnapshot logical)
        {
            if (logical.HasEyes && (!float.IsFinite(logical.LeftEye.x) || !float.IsFinite(logical.LeftEye.y)
                || !float.IsFinite(logical.RightEye.x) || !float.IsFinite(logical.RightEye.y)))
                throw new ArgumentException("Recorded eye angles must be finite.", nameof(logical));
            if (logical.HasHead)
            {
                var rotation = logical.HeadRotation;
                float length = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
                if (!float.IsFinite(length) || length < 1e-8f) throw new ArgumentException("Recorded head rotation must be a finite, nonzero quaternion.", nameof(logical));
            }
            if (logical.HasPosition && (!float.IsFinite(logical.HeadPosition.x) || !float.IsFinite(logical.HeadPosition.y) || !float.IsFinite(logical.HeadPosition.z)))
                throw new ArgumentException("Recorded head position must be finite.", nameof(logical));
        }
    }
}
