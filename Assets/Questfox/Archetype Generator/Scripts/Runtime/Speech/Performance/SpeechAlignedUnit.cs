namespace QFS
{
    internal struct SpeechAlignedUnit
    {
        internal SpeechSoundClass Sound;
        internal int First;
        internal int Last;
        internal int Word;
        internal float Nominal;
        internal float Entry;
        internal float Skip;
        internal bool Edge;

        internal bool IsGap => Sound == SpeechSoundClass.Silence;
    }
}
