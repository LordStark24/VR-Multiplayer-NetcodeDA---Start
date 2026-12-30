using System;
using UnityEngine;

namespace QFS
{
    public sealed class FaceCaptureFrame
    {
        internal readonly float[] Weights = new float[FaceCaptureShapes.OutputCount];
        internal readonly bool[] Provided = new bool[FaceCaptureShapes.OutputCount];
        internal readonly bool[] Raw = new bool[FaceCaptureShapes.OutputCount];
        internal readonly long[] ReceiptTicks = new long[FaceCaptureShapes.OutputCount];
        internal long EyeReceiptTicks, HeadRotationReceiptTicks, HeadPositionReceiptTicks;
        internal bool HasEyeAngles;
        internal bool RawEyes;
        internal Vector2 LeftEye;
        internal Vector2 RightEye;
        internal bool HasHeadRotation;
        internal bool RawHeadRotation;
        internal bool RawHeadPosition;
        internal Quaternion HeadRotation = Quaternion.identity;
        internal bool HasHeadPosition;
        internal Vector3 HeadPosition;

        internal static void Validate(int output, float weight)
        {
            if (output < 0 || output >= FaceCaptureShapes.OutputCount) throw new ArgumentOutOfRangeException(nameof(output), output, "Not a face capture output");
            if (!float.IsFinite(weight) || !float.IsFinite(weight * 100f))
                throw new ArgumentException("Face capture weight must be finite in API and renderer units: " + FaceCaptureShapes.NameOf(output), nameof(weight));
            if (weight < 0f) throw new ArgumentOutOfRangeException(nameof(weight), weight, "Face capture weights cannot be negative: " + FaceCaptureShapes.NameOf(output));
        }

        internal static bool IsValidWeight(float weight) => float.IsFinite(weight) && float.IsFinite(weight * 100f) && weight >= 0f;

        internal void Set(int output, float weight, bool raw = false)
        {
            Validate(output, weight);
            Weights[output] = weight;
            Provided[output] = true;
            Raw[output] = raw;
        }

        public void Set(FaceCaptureShape shape, float weight, bool raw = false) => Set((int)shape, weight, raw);

        public void Set(FaceCaptureViseme viseme, float weight) => Set(FaceCaptureShapes.VisemeOutput(viseme), weight);

        public void Set(string shapeName, float weight, bool raw = false)
        {
            if (!FaceCaptureShapes.TryParse(shapeName, out int output)) throw new ArgumentException("Not an ARKit or viseme name: " + shapeName, nameof(shapeName));
            Set(output, weight, raw);
        }

        public bool TrySet(string shapeName, float weight, bool raw = false)
        {
            if (!FaceCaptureShapes.TryParse(shapeName, out int output) || !IsValidWeight(weight)) return false;
            Set(output, weight, raw);
            return true;
        }

        public void SetArKit(ReadOnlySpan<float> weights, bool raw = false)
        {
            if (weights.Length != FaceCaptureShapes.ArKitCount)
                throw new ArgumentException($"Expected {FaceCaptureShapes.ArKitCount} ARKit weights in FaceCaptureShape order, got {weights.Length}.", nameof(weights));
            for (int output = 0; output < weights.Length; output++) Validate(output, weights[output]);
            for (int output = 0; output < weights.Length; output++)
            {
                Weights[output] = weights[output];
                Provided[output] = true;
                Raw[output] = raw;
            }
        }

        public void SetEyeAngles(Vector2 left, Vector2 right, bool raw = false)
        {
            if (!float.IsFinite(left.x) || !float.IsFinite(left.y) || !float.IsFinite(right.x) || !float.IsFinite(right.y))
                throw new ArgumentException("Eye angles must be finite");
            LeftEye = left;
            RightEye = right;
            RawEyes = raw;
            HasEyeAngles = true;
        }

        public void SetHeadRotation(Quaternion rotation, bool raw = false)
        {
            float length = Mathf.Sqrt(rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w);
            if (!float.IsFinite(length) || length < 1e-4f) throw new ArgumentException("Head rotation must be a finite, nonzero quaternion");
            HeadRotation = new Quaternion(rotation.x / length, rotation.y / length, rotation.z / length, rotation.w / length);
            RawHeadRotation = raw;
            HasHeadRotation = true;
        }

        public void SetHeadPosition(Vector3 position, bool raw = false)
        {
            if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)) throw new ArgumentException("Head position must be finite");
            HeadPosition = position;
            RawHeadPosition = raw;
            HasHeadPosition = true;
        }

        public void Clear()
        {
            Array.Clear(Weights, 0, Weights.Length);
            Array.Clear(Provided, 0, Provided.Length);
            HasEyeAngles = HasHeadRotation = HasHeadPosition = false;
        }

        public bool IsEmpty
        {
            get
            {
                if (HasEyeAngles || HasHeadRotation || HasHeadPosition) return false;
                foreach (bool provided in Provided) if (provided) return false;
                return true;
            }
        }

        internal void MergeFrom(FaceCaptureFrame other)
        {
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                if (!other.Provided[output]) continue;
                Weights[output] = other.Weights[output];
                Raw[output] = other.Raw[output];
                ReceiptTicks[output] = other.ReceiptTicks[output];
                Provided[output] = true;
            }
            if (other.HasEyeAngles) { LeftEye = other.LeftEye; RightEye = other.RightEye; RawEyes = other.RawEyes; EyeReceiptTicks = other.EyeReceiptTicks; HasEyeAngles = true; }
            if (other.HasHeadRotation) { HeadRotation = other.HeadRotation; RawHeadRotation = other.RawHeadRotation; HeadRotationReceiptTicks = other.HeadRotationReceiptTicks; HasHeadRotation = true; }
            if (other.HasHeadPosition) { HeadPosition = other.HeadPosition; RawHeadPosition = other.RawHeadPosition; HeadPositionReceiptTicks = other.HeadPositionReceiptTicks; HasHeadPosition = true; }
        }

        internal void ReleaseChannels(FaceCaptureFrame channels)
        {
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                if (!channels.Provided[output]) continue;
                Provided[output] = false;
                Weights[output] = 0f;
            }
            if (channels.HasEyeAngles) HasEyeAngles = false;
            if (channels.HasHeadRotation) HasHeadRotation = false;
            if (channels.HasHeadPosition) HasHeadPosition = false;
        }

        internal void ReleasePoses(FaceCapturePoses poses)
        {
            if ((poses & FaceCapturePoses.EyeAngles) != 0) HasEyeAngles = false;
            if ((poses & FaceCapturePoses.HeadRotation) != 0) HasHeadRotation = false;
            if ((poses & FaceCapturePoses.HeadPosition) != 0) HasHeadPosition = false;
        }

        internal void MarkPoses(FaceCapturePoses poses)
        {
            if ((poses & FaceCapturePoses.EyeAngles) != 0) HasEyeAngles = true;
            if ((poses & FaceCapturePoses.HeadRotation) != 0) HasHeadRotation = true;
            if ((poses & FaceCapturePoses.HeadPosition) != 0) HasHeadPosition = true;
        }

        internal void StampProvided(FaceCaptureFrame provided, long ticks)
        {
            for (int output = 0; output < Provided.Length; output++)
                if (provided.Provided[output]) ReceiptTicks[output] = ticks;
            if (provided.HasEyeAngles) EyeReceiptTicks = ticks;
            if (provided.HasHeadRotation) HeadRotationReceiptTicks = ticks;
            if (provided.HasHeadPosition) HeadPositionReceiptTicks = ticks;
        }

        internal void ValidateProvided()
        {
            for (int output = 0; output < Provided.Length; output++)
                if (Provided[output]) Validate(output, Weights[output]);
            if (HasEyeAngles && (!float.IsFinite(LeftEye.x) || !float.IsFinite(LeftEye.y)
                || !float.IsFinite(RightEye.x) || !float.IsFinite(RightEye.y)))
                throw new ArgumentException("Eye angles must be finite");
            if (HasHeadRotation)
            {
                var r = HeadRotation;
                float lengthSquared = r.x * r.x + r.y * r.y + r.z * r.z + r.w * r.w;
                if (!float.IsFinite(lengthSquared) || lengthSquared < 1e-8f)
                    throw new ArgumentException("Head rotation must be a finite, nonzero quaternion");
            }
            if (HasHeadPosition && (!float.IsFinite(HeadPosition.x) || !float.IsFinite(HeadPosition.y) || !float.IsFinite(HeadPosition.z)))
                throw new ArgumentException("Head position must be finite");
        }
    }
}
