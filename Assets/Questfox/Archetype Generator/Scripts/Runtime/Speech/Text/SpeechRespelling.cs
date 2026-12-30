using System;

namespace QFS
{
    public readonly struct SpeechRespelling
    {
        public readonly int ShownStart;
        public readonly int ShownLength;
        public readonly int SpokenStart;
        public readonly int SpokenLength;

        public SpeechRespelling(int shownStart, int shownLength, int spokenStart, int spokenLength)
        {
            if (shownStart < 0 || shownLength < 0) throw new ArgumentOutOfRangeException(nameof(shownStart), "A respelling needs a shown range at or after the text start.");
            if (spokenStart < 0 || spokenLength < 0) throw new ArgumentOutOfRangeException(nameof(spokenStart), "A respelling needs a spoken range at or after the text start.");
            ShownStart = shownStart;
            ShownLength = shownLength;
            SpokenStart = spokenStart;
            SpokenLength = spokenLength;
        }

        public override string ToString() => $"shown [{ShownStart}+{ShownLength}] spoken [{SpokenStart}+{SpokenLength}]";
    }
}
