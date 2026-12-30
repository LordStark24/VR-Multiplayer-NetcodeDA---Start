using System;
using UnityEngine;

namespace QFS
{
    [Serializable]
    internal sealed class FaceCaptureCompanion
    {
        [Serializable]
        internal struct FloatCurve
        {
            public string Path;
            public string Type;
            public string Property;
            public AnimationCurve Curve;
        }

        [Serializable]
        internal struct ObjectCurve
        {
            public string Path;
            public string Type;
            public string Property;
            public UnityEngine.Object[] Values;
            public float[] Times;
        }

        [Serializable]
        internal sealed class ClipSettings
        {
            public float FrameRate = 60f;
            public float Length;
            public float StartTime;
            public float StopTime;
            public float CycleOffset;
            public float OrientationOffsetY;
            public float Level;
            public bool LoopTime;
            public bool LoopBlend;
            public bool LoopBlendOrientation;
            public bool LoopBlendPositionY;
            public bool LoopBlendPositionXZ;
            public bool KeepOriginalOrientation;
            public bool KeepOriginalPositionY;
            public bool KeepOriginalPositionXZ;
            public bool HeightFromFeet;
            public bool Mirror;
            public bool HasAdditiveReferencePose;
            public AnimationClip AdditiveReferencePoseClip;
            public float AdditiveReferencePoseTime;
        }

        [SerializeField] private FloatCurve[] _floatCurves = Array.Empty<FloatCurve>();
        [SerializeField] private ObjectCurve[] _objectCurves = Array.Empty<ObjectCurve>();
        [SerializeField] private AnimationEvent[] _events = Array.Empty<AnimationEvent>();
        [SerializeField] private ClipSettings _settings = new ClipSettings();

        internal FloatCurve[] FloatCurves => _floatCurves;
        internal ObjectCurve[] ObjectCurves => _objectCurves;
        internal AnimationEvent[] Events => _events;
        internal ClipSettings Settings => _settings;

        internal void SetCurves(FloatCurve[] floatCurves, ObjectCurve[] objectCurves, AnimationEvent[] events)
        {
            _floatCurves = floatCurves ?? Array.Empty<FloatCurve>();
            _objectCurves = objectCurves ?? Array.Empty<ObjectCurve>();
            _events = events ?? Array.Empty<AnimationEvent>();
        }

        internal void SetSettings(ClipSettings settings)
        {
            _settings = settings ?? new ClipSettings();
        }
    }
}
