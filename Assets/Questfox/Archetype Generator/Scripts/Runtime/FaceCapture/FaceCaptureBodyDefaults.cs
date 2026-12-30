using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "Archetype Generator/Face Capture/Body Defaults", fileName = "Face Capture Body Defaults")]
    public sealed class FaceCaptureBodyDefaults : ScriptableObject
    {
        internal const string ResourcesFolder = "QFSFaceCapture";

        public string BodyDefinitionId = string.Empty;
        [Range(1f, 60f)] public float EyeYaw = 24f;
        [Range(1f, 60f)] public float EyeUp = 14f;
        [Range(1f, 60f)] public float EyeDown = 20f;
        [Range(0f, 1f)] public float NeckShare = .35f;
        public FaceCaptureVisemeTable Visemes;

        private static Dictionary<string, FaceCaptureBodyDefaults> _byBody;
        private static FaceCaptureBodyDefaults _fallback;

        internal static FaceCaptureBodyDefaults For(string bodyDefinitionId)
        {
            if (_byBody == null)
            {
                _byBody = new Dictionary<string, FaceCaptureBodyDefaults>(StringComparer.Ordinal);
                foreach (var defaults in Resources.LoadAll<FaceCaptureBodyDefaults>(ResourcesFolder))
                    if (!string.IsNullOrEmpty(defaults.BodyDefinitionId)) _byBody[defaults.BodyDefinitionId] = defaults;
            }
            if (bodyDefinitionId != null && _byBody.TryGetValue(bodyDefinitionId, out var found)) return found;
            if (_fallback == null)
            {
                _fallback = CreateInstance<FaceCaptureBodyDefaults>();
                _fallback.hideFlags = HideFlags.HideAndDontSave;
            }
            return _fallback;
        }

        internal float[] VisemeWeights() => Visemes != null ? Visemes.Copy() : FaceCaptureVisemeDefaults.Create();

        internal void Validate()
        {
            if (string.IsNullOrEmpty(BodyDefinitionId)) throw new ArgumentException("Body defaults need a body definition id.");
            ValidateLimits(EyeYaw, EyeUp, EyeDown, NeckShare);
            if (Visemes != null) Visemes.Validate();
        }

        internal static void ValidateLimits(float eyeYaw, float eyeUp, float eyeDown, float neckShare)
        {
            if (!float.IsFinite(eyeYaw) || eyeYaw < 1f || eyeYaw > 60f) throw new ArgumentException("Eye yaw limit must lie in 1..60 degrees.");
            if (!float.IsFinite(eyeUp) || eyeUp < 1f || eyeUp > 60f) throw new ArgumentException("Eye up limit must lie in 1..60 degrees.");
            if (!float.IsFinite(eyeDown) || eyeDown < 1f || eyeDown > 60f) throw new ArgumentException("Eye down limit must lie in 1..60 degrees.");
            if (!float.IsFinite(neckShare) || neckShare < 0f || neckShare > 1f) throw new ArgumentException("Neck share must lie in 0..1.");
        }

        internal static void ResetCache()
        {
            _byBody = null;
            if (_fallback != null)
            {
                if (Application.isPlaying) Destroy(_fallback);
                else DestroyImmediate(_fallback);
                _fallback = null;
            }
        }
    }
}
