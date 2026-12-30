namespace QFS
{
    public readonly struct SpeechFixOrphan
    {
        public SpeechFixOrphan(int fix, string word, SpeechFixOrphanReason reason)
        {
            Fix = fix;
            Word = word;
            Reason = reason;
        }

        public int Fix { get; }

        public string Word { get; }

        public SpeechFixOrphanReason Reason { get; }
    }
}
