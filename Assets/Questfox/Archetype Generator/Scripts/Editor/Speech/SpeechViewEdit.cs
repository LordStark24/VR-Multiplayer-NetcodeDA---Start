namespace QFS
{
    internal readonly struct SpeechViewEdit
    {
        internal static readonly SpeechViewEdit None = new SpeechViewEdit(SpeechViewEditKind.None, -1, 0f);
        internal static readonly SpeechViewEdit SelectRange = new SpeechViewEdit(SpeechViewEditKind.SelectRange, -1, 0f);

        internal readonly SpeechViewEditKind Kind;
        internal readonly int Word;
        internal readonly float Time;

        private SpeechViewEdit(SpeechViewEditKind kind, int word, float time)
        {
            Kind = kind;
            Word = word;
            Time = time;
        }

        internal static SpeechViewEdit Seek(float time) => new SpeechViewEdit(SpeechViewEditKind.Seek, -1, time);

        internal static SpeechViewEdit MoveWord(int word, float time) => new SpeechViewEdit(SpeechViewEditKind.MoveWord, word, time);
    }
}
