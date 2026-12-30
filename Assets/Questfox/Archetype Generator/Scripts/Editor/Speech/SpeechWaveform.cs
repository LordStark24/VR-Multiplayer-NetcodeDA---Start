using System;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechWaveform
    {
        private const int SampleBucketsPerSecond = 200;

        private readonly float[] _peaks;
        private readonly float _rate;
        private Vector3[] _lines = Array.Empty<Vector3>();

        private SpeechWaveform(float[] peaks, float rate)
        {
            float loudest = 0f;
            foreach (float peak in peaks) loudest = Math.Max(loudest, peak);
            if (loudest > 0f)
                for (int index = 0; index < peaks.Length; index++) peaks[index] /= loudest;
            _peaks = peaks;
            _rate = rate;
        }

        internal static SpeechWaveform Of(AudioClip clip, SpeechVoiceTiming timing)
        {
            bool readable = clip.loadType == AudioClipLoadType.DecompressOnLoad || AssetDatabase.GetAssetPath(clip).EndsWith(".wav", StringComparison.OrdinalIgnoreCase);
            if (!readable && timing != null && timing.Clip == clip && timing.IsAnalysed) return FromLoudness(timing.Energy);
            return FromSamples(SpeechWave.Of(clip));
        }

        internal void Draw(Rect rect, float from, float to, Color color)
        {
            if (Event.current.type != EventType.Repaint || rect.width < 1f) return;
            int columns = (int)rect.width;
            if (_lines.Length != columns * 2) _lines = new Vector3[columns * 2];
            float middle = rect.center.y, half = rect.height * .5f - 1f, step = (to - from) / columns;
            for (int column = 0; column < columns; column++)
            {
                float reach = Math.Max(.5f, PeakBetween(from + column * step, from + (column + 1) * step) * half);
                float x = rect.x + column + .5f;
                _lines[column * 2] = new Vector3(x, middle - reach, 0f);
                _lines[column * 2 + 1] = new Vector3(x, middle + reach, 0f);
            }
            var previous = Handles.color;
            Handles.color = color;
            Handles.DrawLines(_lines);
            Handles.color = previous;
        }

        private float PeakBetween(float from, float to)
        {
            int first = Math.Max(0, (int)(from * _rate));
            int last = Math.Min(_peaks.Length, Math.Max(first + 1, (int)Math.Ceiling(to * _rate)));
            float peak = 0f;
            for (int index = first; index < last; index++) peak = Math.Max(peak, _peaks[index]);
            return peak;
        }

        private static SpeechWaveform FromSamples(SpeechWave wave)
        {
            var samples = wave.Samples;
            int channels = wave.Channels, frequency = wave.Frequency, frames = samples.Length / channels;
            var peaks = new float[(int)((long)frames * SampleBucketsPerSecond / frequency) + 1];
            for (int frame = 0; frame < frames; frame++)
            {
                int bucket = (int)((long)frame * SampleBucketsPerSecond / frequency);
                for (int channel = 0; channel < channels; channel++)
                    peaks[bucket] = Math.Max(peaks[bucket], Math.Abs(samples[frame * channels + channel]));
            }
            return new SpeechWaveform(peaks, SampleBucketsPerSecond);
        }

        private static SpeechWaveform FromLoudness(float[] decibels)
        {
            var peaks = new float[decibels.Length];
            for (int index = 0; index < peaks.Length; index++) peaks[index] = (float)Math.Pow(10.0, decibels[index] / 20.0);
            return new SpeechWaveform(peaks, 1f / SpeechClipEnergy.Frame);
        }
    }
}
