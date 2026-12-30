using System;

namespace QFS
{
    [Serializable]
    public sealed class CharacterExportOptions
    {
        public bool AnimateFaceAtEveryLevel = true;
        public bool EyeRotationShapes;
        public bool MergeFaceRenderers;
        public bool LiveCaptureMapper = true;

        internal static CharacterExportOptions Legacy() => new CharacterExportOptions { AnimateFaceAtEveryLevel = false };
    }
}
