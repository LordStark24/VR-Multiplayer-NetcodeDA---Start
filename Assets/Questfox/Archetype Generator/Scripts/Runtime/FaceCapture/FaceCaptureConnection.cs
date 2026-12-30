using System;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "Archetype Generator/Face Capture/Connection", fileName = "Face Capture Connection")]
    public sealed class FaceCaptureConnection : ScriptableObject
    {
        public const int IFacialMocapPort = 49983;
        public const int RokokoStudioPort = 14043;

        public FaceCaptureSourceKind Kind;
        public string Address = string.Empty;
        public int Port;
        public string Actor = string.Empty;
        [Range(1, 60)] public int RequestedFps = 60;
        public Vector3 EyeAxisSigns = Vector3.one;
        public Vector3 HeadAxisSigns = Vector3.one;

        [NonSerialized] private int _playbackRevision;

        internal int PlaybackRevision => System.Threading.Volatile.Read(ref _playbackRevision);

        internal void MarkPlaybackSettingsChanged() => System.Threading.Interlocked.Increment(ref _playbackRevision);

        internal int EffectivePort => Port > 0 ? Port : Kind == FaceCaptureSourceKind.RokokoStudio ? RokokoStudioPort : IFacialMocapPort;

        internal string Key => Kind + "|" + EffectivePort + "|" + (Address ?? string.Empty).Trim().ToLowerInvariant();

        internal FaceCaptureConventions Conventions => new FaceCaptureConventions(EyeAxisSigns, HeadAxisSigns);

        internal void Validate()
        {
            if (RequestedFps < 1 || RequestedFps > 60) throw new ArgumentException("Requested frames per second must lie in 1..60.");
            if (Port < 0 || Port > 65535) throw new ArgumentException("Receive port must lie in 0..65535.");
            ValidateSigns(EyeAxisSigns, false, "eye");
            ValidateSigns(HeadAxisSigns, true, "head");
        }

        private static void ValidateSigns(Vector3 signs, bool basis, string label)
        {
            if (!IsSign(signs.x) || !IsSign(signs.y) || !IsSign(signs.z))
                throw new ArgumentException("The " + label + " axis signs must be +1 or -1.");
            if (basis && signs.x * signs.y * signs.z < 0f)
                throw new ArgumentException("Head axis signs must describe a rotation basis (component product +1).");
        }

        private static bool IsSign(float value) => value == 1f || value == -1f;

        internal bool IsValid()
        {
            try { Validate(); return true; }
            catch (ArgumentException) { return false; }
        }

        private void OnValidate()
        {
            if (IsValid()) MarkPlaybackSettingsChanged();
        }
    }
}
