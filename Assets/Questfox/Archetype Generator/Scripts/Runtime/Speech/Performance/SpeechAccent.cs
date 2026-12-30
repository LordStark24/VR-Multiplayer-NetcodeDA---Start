namespace QFS
{
    public readonly struct SpeechAccent
    {
        public readonly SpeechAccentKind Kind;
        public readonly float Time;

        internal SpeechAccent(SpeechAccentKind kind, float time)
        {
            Kind = kind;
            Time = time;
        }

        public override string ToString() => $"{Kind} at {Time:0.###} s";
    }
}
