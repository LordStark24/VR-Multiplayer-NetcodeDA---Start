using System;

namespace QFS
{
    [Serializable]
    internal struct SpeechVoiceTimingPhone
    {
        public string Arpabet;
        public float Start;
        public float End;
        public int Word;
    }
}
