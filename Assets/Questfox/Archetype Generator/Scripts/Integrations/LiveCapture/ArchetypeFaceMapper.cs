using System;
using Unity.LiveCapture.ARKitFaceCapture;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "Archetype Generator/Face Capture/Live Capture Mapper", fileName = "Archetype Face Mapper")]
    public sealed class ArchetypeFaceMapper : FaceMapper
    {
        public Vector3 EyeAxisSigns = Vector3.one;
        public Vector3 HeadAxisSigns = Vector3.one;

        private static readonly int[] s_blendShapeIndices = BuildBlendShapeIndices();

        private sealed class Cache : FaceMapperCache
        {
            public LiveCaptureFaceTarget Target;
            public CharacterFaceCapture Capture;
            public FaceCapturePublisher Publisher;
            public readonly FaceCaptureFrame Frame = new FaceCaptureFrame();

            protected override void OnDispose(bool disposing)
            {
                Publisher?.Dispose();
                Publisher = null;
                Capture = null;
            }
        }

        public override FaceMapperCache CreateCache(FaceActor actor) => new Cache { Target = actor.GetComponent<LiveCaptureFaceTarget>() };

        public override void ApplyBlendShapesToRig(FaceActor actor, FaceMapperCache cache, ref FaceBlendShapePose pose, bool continuous)
        {
            var frame = Begin(actor, cache, out var publisher);
            if (frame == null) return;
            for (int shape = 0; shape < FaceCaptureShapes.ArKitCount; shape++)
            {
                float value = pose[s_blendShapeIndices[shape]];
                if (float.IsFinite(value)) frame.Set(shape, Mathf.Max(0f, value), raw: true);
            }
            publisher.Publish(frame);
        }

        public override void ApplyEyeRotationToRig(FaceActor actor, FaceMapperCache cache, ref FaceBlendShapePose pose, ref Quaternion leftEyeRotation, ref Quaternion rightEyeRotation, bool continuous)
        {
            var frame = Begin(actor, cache, out var publisher);
            if (frame == null) return;
            frame.SetEyeAngles(EyeAngles(leftEyeRotation), EyeAngles(rightEyeRotation), raw: true);
            publisher.Publish(frame);
        }

        public override void ApplyHeadPositionToRig(FaceActor actor, FaceMapperCache cache, ref Vector3 headPosition, bool continuous)
        {
            var frame = Begin(actor, cache, out var publisher);
            if (frame == null) return;
            frame.SetHeadPosition(headPosition, raw: true);
            publisher.Publish(frame);
        }

        public override void ApplyHeadRotationToRig(FaceActor actor, FaceMapperCache cache, ref Quaternion headOrientation, bool continuous)
        {
            var frame = Begin(actor, cache, out var publisher);
            if (frame == null) return;
            frame.SetHeadRotation(FaceCaptureMath.ConvertHeadAxes(headOrientation, HeadAxisSigns), raw: true);
            publisher.Publish(frame);
        }

        internal Vector2 EyeAngles(Quaternion rotation)
        {
            Vector3 forward = rotation * Vector3.forward;
            float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            return new Vector2(yaw * EyeAxisSigns.y, pitch * EyeAxisSigns.x);
        }

        private static FaceCaptureFrame Begin(FaceActor actor, FaceMapperCache cache, out FaceCapturePublisher publisher)
        {
            var state = (Cache)cache;
            if (state.Target == null) state.Target = actor.GetComponent<LiveCaptureFaceTarget>();
            var capture = state.Target != null ? state.Target.Capture : null;
            bool bound = capture != null && capture == state.Capture && state.Publisher != null;
            if (!bound)
            {
                state.Publisher?.Dispose();
                state.Publisher = null;
                state.Capture = capture;
                if (capture != null && capture.Buffer.TryOpenSource(out var opened)) state.Publisher = opened;
            }
            publisher = state.Publisher;
            if (publisher == null) return null;
            state.Frame.Clear();
            return state.Frame;
        }

        private static int[] BuildBlendShapeIndices()
        {
            var indices = new int[FaceCaptureShapes.ArKitCount];
            for (int shape = 0; shape < indices.Length; shape++)
            {
                string name = FaceCaptureShapes.NameOf(shape);
                if (!Enum.TryParse(name, true, out FaceBlendShape blendShape) || (int)blendShape < 0)
                    throw new InvalidOperationException("Live Capture has no face blend shape named " + name + ".");
                indices[shape] = (int)blendShape;
            }
            return indices;
        }
    }
}
