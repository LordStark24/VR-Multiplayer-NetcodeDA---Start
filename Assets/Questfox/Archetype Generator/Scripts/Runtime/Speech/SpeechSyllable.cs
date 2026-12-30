namespace QFS
{
    public readonly struct SpeechSyllable
    {
        public readonly int Index;
        public readonly int Word;
        public readonly int Stress;
        public readonly float Start;
        public readonly float End;

        public SpeechSyllable(int index, int word, int stress, float start, float end)
        {
            Index = index;
            Word = word;
            Stress = stress;
            Start = start;
            End = end;
        }

        public override string ToString() => $"syllable {Index} of word {Word}, stress {Stress}, {Start:0.###}-{End:0.###} s";
    }
}
