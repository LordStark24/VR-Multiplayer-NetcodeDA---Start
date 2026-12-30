namespace QFS
{
    internal struct SpeechHandCue
    {
        internal SpeechHandPose Pose;
        internal float Since;
        internal float Duration;
        internal float Emphasis; // 1 on the leading side of a question, -1 on the other
    }
}
