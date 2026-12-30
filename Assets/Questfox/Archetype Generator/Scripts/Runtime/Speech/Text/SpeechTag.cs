using System;

namespace QFS
{
    public readonly struct SpeechTag
    {
        public readonly string Name;
        public readonly string Argument;
        public readonly int Position;
        public readonly float Time;
        internal readonly int? WrittenPosition;

        public SpeechTag(string name, int position, string argument = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A tag needs a name.", nameof(name));
            if (position < 0) throw new ArgumentOutOfRangeException(nameof(position), "A tag's character position cannot be negative.");
            Name = name.ToLowerInvariant();
            Argument = argument ?? string.Empty;
            Position = position;
            Time = 0f;
            WrittenPosition = null;
        }

        internal SpeechTag(string name, string argument, int position, float time, int? writtenPosition = null)
        {
            Name = name;
            Argument = argument ?? string.Empty;
            Position = position;
            Time = time;
            WrittenPosition = writtenPosition;
        }

        internal SpeechTag At(float time) => new SpeechTag(Name, Argument, Position, time, WrittenPosition);

        internal SpeechTag ForSpeech(int position) => new SpeechTag(Name, Argument, position, Time, Position);

        public override string ToString() => string.IsNullOrEmpty(Argument) ? Name : Name + " " + Argument;
    }
}
