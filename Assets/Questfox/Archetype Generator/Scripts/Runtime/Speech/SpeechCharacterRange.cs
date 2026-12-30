namespace QFS
{
    public readonly struct SpeechCharacterRange
    {
        public readonly int Start;
        public readonly int Length;

        public SpeechCharacterRange(int start, int length)
        {
            Start = start;
            Length = length;
        }

        public override string ToString() => $"characters [{Start}+{Length}]";
    }
}
