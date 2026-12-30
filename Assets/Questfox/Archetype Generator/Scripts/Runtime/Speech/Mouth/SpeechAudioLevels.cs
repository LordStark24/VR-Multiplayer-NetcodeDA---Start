using System;
using System.Diagnostics;
using System.Threading;

namespace QFS
{
    internal sealed class SpeechAudioLevels
    {
        private const int Capacity = 32;
        private const double StaleSeconds = .1;

        private readonly float[] _levels = new float[Capacity];
        private readonly float[] _crossings = new float[Capacity];
        private int _written;
        private long _stamp;

        internal float Level(out float crossings, int blocks = 2)
        {
            crossings = 0f;
            long age = Stopwatch.GetTimestamp() - Volatile.Read(ref _stamp);
            if (age > StaleSeconds * Stopwatch.Frequency) return 0f;
            int written = Volatile.Read(ref _written);
            int count = Math.Min(blocks, Math.Min(written, Capacity));
            if (count == 0) return 0f;
            float level = 0f;
            for (int index = 1; index <= count; index++)
            {
                int slot = (written - index) % Capacity;
                level += _levels[slot];
                crossings += _crossings[slot];
            }
            crossings /= count;
            return level / count;
        }

        internal void Push(ReadOnlySpan<float> data, int channels)
        {
            double sum = 0;
            int crossings = 0;
            float previous = 0f;
            for (int index = 0; index < data.Length; index++)
            {
                float sample = data[index];
                sum += sample * sample;
                if (index % channels != 0) continue;
                if (sample >= 0f != previous >= 0f) crossings++;
                previous = sample;
            }
            int frames = Math.Max(1, data.Length / Math.Max(1, channels));
            int slot = _written % Capacity;
            _levels[slot] = (float)Math.Sqrt(sum / Math.Max(1, data.Length));
            _crossings[slot] = crossings / (float)frames;
            Volatile.Write(ref _stamp, Stopwatch.GetTimestamp());
            Interlocked.Increment(ref _written);
        }
    }
}
