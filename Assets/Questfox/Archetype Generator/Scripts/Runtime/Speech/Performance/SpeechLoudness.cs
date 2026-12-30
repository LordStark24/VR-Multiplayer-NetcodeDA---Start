using System;

namespace QFS
{
    internal sealed class SpeechLoudness
    {
        private const int Classes = 6;
        private const int Reach = 12;
        private const int PauseFrames = 15;
        private const float Quiet = .2f;
        private const float MinContrast = 6f;
        private const float SilenceWeight = 2f;
        private const float SilenceLevel = .5f;
        private const float SilenceRamp = .3f;
        private const float VoiceWeight = 2f;
        private const float VoiceLevel = .8f;
        private const float VoiceRamp = .25f;
        private const float DecayWeight = 1f;
        private const float BurstWeight = .3f;

        private static readonly SpeechSoundClass[] s_sounds = Sounds();

        private readonly double[] _sums;
        private readonly int[] _loud;

        internal SpeechLoudness(float[] energy)
        {
            Frames = energy.Length;
            var sorted = (float[])energy.Clone();
            Array.Sort(sorted);
            float low = sorted[sorted.Length / 10], high = sorted[sorted.Length * 9 / 10];
            if (high - low < MinContrast) high = sorted[Math.Max(0, sorted.Length - 3)];
            var levels = new float[energy.Length];
            float range = Math.Max(MinContrast, high - low);
            _loud = new int[energy.Length + 1];
            for (int frame = 0; frame < energy.Length; frame++)
            {
                levels[frame] = (energy[frame] - low) / range;
                _loud[frame + 1] = _loud[frame] + (levels[frame] > Quiet ? 1 : 0);
            }
            _sums = Sums(energy, levels);
            FirstSound = Array.FindIndex(levels, level => level > Quiet);
            SpokenFrames = high - low >= MinContrast ? Spoken(levels) : 0;
        }

        internal int Frames { get; }
        internal int FirstSound { get; }

        internal ref double Costs(SpeechSoundClass sound) => ref _sums[(int)sound * (Frames + 1)];

        internal int SpokenFrames { get; }

        internal bool HasSpeech => SpokenFrames > 0;

        internal static SpeechSoundClass SoundOf(byte phone) => s_sounds[phone];

        internal int LoudBefore(int frame) => _loud[frame];

        internal double Cost(SpeechSoundClass sound, int from, int to)
        {
            int row = (int)sound * (Frames + 1);
            return _sums[row + to] - _sums[row + from];
        }

        private static double[] Sums(float[] energy, float[] levels)
        {
            int frames = energy.Length;
            var sums = new double[Classes * (frames + 1)];
            for (int frame = 0; frame < frames; frame++)
            {
                float peak = float.MinValue;
                for (int near = Math.Max(0, frame - Reach); near <= Math.Min(frames - 1, frame + Reach); near++) peak = Math.Max(peak, energy[near]);
                float drop = peak - energy[frame];
                for (int sound = 0; sound < Classes; sound++)
                {
                    int row = sound * (frames + 1);
                    sums[row + frame + 1] = sums[row + frame] + FrameCost((SpeechSoundClass)sound, levels[frame], drop);
                }
            }
            return sums;
        }

        private static float FrameCost(SpeechSoundClass sound, float level, float drop)
        {
            switch (sound)
            {
                case SpeechSoundClass.Silence: return SilenceWeight * Clamp01((level - SilenceLevel) / SilenceRamp);
                case SpeechSoundClass.Vowel: return Faint(level, 1f, 0f) + DecayWeight * Clamp01((drop - 6f) / 9f);
                case SpeechSoundClass.Sonorant: return Faint(level, .75f, .1f);
                case SpeechSoundClass.VoicedFrication: return Faint(level, .5f, .2f);
                case SpeechSoundClass.Frication: return Faint(level, .3f, .3f) + Steady(drop);
                default: return Steady(drop);
            }
        }

        private static float Faint(float level, float weight, float allowance) => weight * VoiceWeight * Clamp01((VoiceLevel - allowance - level) / VoiceRamp);

        private static float Steady(float drop) => BurstWeight * Clamp01((3f - drop) / 6f);

        private static float Clamp01(float value) => Math.Min(1f, Math.Max(0f, value));

        private int Spoken(float[] levels)
        {
            int first = FirstSound;
            int last = Array.FindLastIndex(levels, level => level > Quiet);
            if (first < 0) return 0;
            int spoken = last + 1 - first, run = 0;
            for (int frame = first; frame <= last + 1; frame++)
            {
                if (frame <= last && levels[frame] <= Quiet)
                {
                    run++;
                    continue;
                }
                if (run >= PauseFrames) spoken -= run;
                run = 0;
            }
            return spoken;
        }

        private static SpeechSoundClass[] Sounds()
        {
            var sounds = new SpeechSoundClass[SpeechPhones.Count];
            for (int phone = 0; phone < sounds.Length; phone++) sounds[phone] = SpeechPhones.Vowel[phone] ? SpeechSoundClass.Vowel : SpeechSoundClass.Stop;
            Mark("M N NG L R W Y", SpeechSoundClass.Sonorant);
            Mark("V DH Z ZH JH", SpeechSoundClass.VoicedFrication);
            Mark("F TH S SH CH HH", SpeechSoundClass.Frication);
            return sounds;

            void Mark(string names, SpeechSoundClass sound)
            {
                foreach (string name in names.Split(' ')) sounds[SpeechPhones.Find(name)] = sound;
            }
        }
    }
}
