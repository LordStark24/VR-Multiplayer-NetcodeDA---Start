using System;

namespace QFS.Demo
{
    [Serializable]
    internal struct VoiceMark
    {
        public int CharStart;
        public int CharLength;
        public float Start;
        public float End;
    }
}
