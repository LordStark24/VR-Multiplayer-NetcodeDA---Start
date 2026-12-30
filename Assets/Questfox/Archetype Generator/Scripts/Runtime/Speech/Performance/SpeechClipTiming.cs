using System.Globalization;
using System.Threading.Tasks;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechClipTiming
    {
        private readonly float _length;
        private readonly float[] _energy;
        private readonly SpeechVoiceMarks _marks;

        private SpeechClipTiming(float length, float[] energy, SpeechVoiceMarks marks, string key)
        {
            _length = length;
            _energy = energy;
            _marks = marks;
            Key = key;
        }

        internal string Key { get; }
        internal float Duration => _length;

        internal static string KeyOf(AudioClip clip, SpeechVoiceTiming voice)
        {
            if (voice != null && voice.Fits(clip)) return voice.ContentKey;
            var energy = SpeechClipEnergy.Cached(clip);
            return energy != null ? energy.Key : Unanalysed(clip.length);
        }

        internal static SpeechClipTiming Prepared(AudioClip clip, SpeechVoiceTiming voice)
            => voice != null && voice.Fits(clip) ? Voiced(clip, voice) : Measured(clip.length, SpeechClipEnergy.Cached(clip));

        internal static SpeechClipTiming Read(AudioClip clip, SpeechVoiceTiming voice)
            => voice != null && voice.Fits(clip) ? Voiced(clip, voice) : Measured(clip.length, SpeechClipEnergy.Cached(clip) ?? SpeechClipEnergy.Read(clip));

        internal static async Task<SpeechClipTiming> ReadAsync(AudioClip clip, SpeechVoiceTiming voice)
        {
            if (voice != null && voice.Fits(clip)) return Voiced(clip, voice);
            float length = clip.length;
            return Measured(length, SpeechClipEnergy.Cached(clip) ?? await SpeechClipEnergy.ReadAsync(clip));
        }

        internal SpeechTimingSource Apply(SpeechEvidence evidence)
        {
            if (_marks != null && _marks.Apply(evidence))
                return evidence.TimingEstimated ? SpeechTimingSource.AlignedWords : SpeechTimingSource.AlignedPhones;
            return SpeechRecordedTiming.Fit(evidence, _length, _energy) ? SpeechTimingSource.Estimated : SpeechTimingSource.Stretched;
        }

        private static SpeechClipTiming Voiced(AudioClip clip, SpeechVoiceTiming voice)
            => new SpeechClipTiming(clip.length, voice.Energy, voice.Marks, voice.ContentKey);

        private static SpeechClipTiming Measured(float length, SpeechClipEnergy energy)
            => new SpeechClipTiming(length, energy?.Frames, null, energy != null ? energy.Key : Unanalysed(length));

        private static string Unanalysed(float length) => "length:" + length.ToString("R", CultureInfo.InvariantCulture);
    }
}
