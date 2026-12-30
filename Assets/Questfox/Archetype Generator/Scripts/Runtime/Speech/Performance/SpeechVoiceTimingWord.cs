using System;

namespace QFS
{
    [Serializable]
    internal struct SpeechVoiceTimingWord
    {
        public int CharStart;
        public int CharLength;
        public float Start;
        public float End;
    }
}
