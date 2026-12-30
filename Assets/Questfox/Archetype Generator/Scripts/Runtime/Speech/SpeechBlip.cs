namespace QFS
{
    public readonly struct SpeechBlip
    {
        public readonly int Index;
        public readonly float Time;
        public readonly float Duration;
        public readonly float Strength;

        public SpeechBlip(int index, float time, float duration, float strength)
        {
            Index = index;
            Time = time;
            Duration = duration;
            Strength = strength;
        }

        public override string ToString() => $"blip {Index} at {Time:0.###} s for {Duration:0.###} s, strength {Strength:0.##}";
    }
}
