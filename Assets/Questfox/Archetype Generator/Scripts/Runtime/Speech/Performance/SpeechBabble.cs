using System;

namespace QFS
{
    internal static class SpeechBabble
    {
        private const float MinSyllable = .04f;
        private static readonly string[] Consonants = { "B", "D", "M", "N", "L", "K", "T", "W", "S", "F" };
        private static readonly string[] Vowels = { "AA1", "EH1", "IY1", "OW1", "AH0", "UW1", "AE1" };

        internal static SpeechEvidence Create(float seconds, int seed)
        {
            if (!float.IsFinite(seconds) || seconds <= 0f) throw new ArgumentOutOfRangeException(nameof(seconds), "Babble needs a finite positive duration.");
            var evidence = new SpeechEvidence();
            float start = Math.Min(SpeechEvidence.LeadIn, seconds * .25f);
            float time = start, end = Math.Max(start + MinSyllable, seconds - SpeechEvidence.Tail);
            int syllable = 0, phrase = 3 + (int)(SpeechCompileSettings.Hash01(seed, -1) * 4f);
            while (true)
            {
                float consonant = .055f + .02f * SpeechCompileSettings.Hash01(seed, syllable * 3);
                float vowel = .09f + .07f * SpeechCompileSettings.Hash01(seed, syllable * 3 + 1);
                float room = end - time;
                if (consonant + vowel > room)
                {
                    bool lastFits = room >= MinSyllable && syllable == 0;
                    if (lastFits)
                    {
                        consonant = room * .4f;
                        vowel = room - consonant;
                    }
                    else break;
                }
                evidence.AddPhone(Pick(Consonants, seed, syllable * 5), time, time + consonant, -1, false);
                evidence.AddPhone(Pick(Vowels, seed, syllable * 7), time + consonant, time + consonant + vowel, -1, false);
                time += consonant + vowel;
                if (++syllable % phrase != 0) continue;
                float pause = .18f + .2f * SpeechCompileSettings.Hash01(seed, syllable * 11);
                if (time + pause >= end) break;
                evidence.AddPause(time, time + pause);
                time += pause;
                phrase = 3 + (int)(SpeechCompileSettings.Hash01(seed, syllable * 13) * 4f);
            }
            if (time < end - 1e-4f) evidence.AddPause(time, end);
            return evidence;
        }

        private static string Pick(string[] options, int seed, int index) => options[(int)(SpeechCompileSettings.Hash01(seed, index) * options.Length) % options.Length];
    }
}
