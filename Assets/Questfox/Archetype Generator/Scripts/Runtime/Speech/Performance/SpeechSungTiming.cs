using System.Collections.Generic;

namespace QFS
{
    // A singer holds a long word on its vowels. After [sing], a word placed by its recorded time keeps its consonants short.
    internal static class SpeechSungTiming
    {
        private const float Consonant = .1f;
        private const float LastVowel = 1.5f;
        private const float Step = .13f;

        internal static void Hold(SpeechEvidence evidence, HashSet<int> spoken)
        {
            var segments = evidence.Segments;
            for (int from = 0; from < segments.Count;)
            {
                int word = segments[from].Word, to = from + 1;
                while (to < segments.Count && segments[to].Word == word && segments[to].Kind == SpeechSegmentKind.Phone) to++;
                if (word >= 0 && segments[from].Kind == SpeechSegmentKind.Phone && !spoken.Contains(word) && Sung(evidence, evidence.Words[word].Start))
                {
                    Hold(segments, from, to);
                    to = Sustain(segments, from, to);
                }
                from = to;
            }
        }

        private static bool Sung(SpeechEvidence evidence, float time)
        {
            bool sung = false;
            foreach (var tag in evidence.Tags)
                if (tag.Time <= time + 1e-3f && (tag.Name == "sing" || tag.Name == "speak" || tag.Name == "relax") && SpeechBodyTags.Accepts(tag)) sung = tag.Name == "sing" && !SpeechBodyTags.Has(tag.Argument, "off");
            return sung;
        }

        // The mouth peaks once in the middle of a sound; a long vowel gets more of them, so it opens at once and stays.
        private static int Sustain(List<SpeechSegment> segments, int from, int to)
        {
            for (int index = from; index < to; index++)
            {
                var vowel = segments[index];
                int count = (int)((vowel.End - vowel.Start) / Step);
                if (!SpeechPhones.Vowel[vowel.Phone] || count < 2) continue;
                float step = (vowel.End - vowel.Start) / count;
                for (int part = 0; part < count; part++)
                {
                    var held = vowel;
                    held.Held = true;
                    held.Amount *= .9f;
                    held.Start = vowel.Start + part * step;
                    held.End = held.Start + step;
                    segments.Insert(++index, held);
                    to++;
                }
            }
            return to;
        }

        private static void Hold(List<SpeechSegment> segments, int from, int to)
        {
            int last = -1;
            float spare = 0f, vowels = 0f;
            for (int index = from; index < to; index++)
            {
                if (SpeechPhones.Vowel[segments[index].Phone]) last = index;
                else spare += System.Math.Max(0f, segments[index].End - segments[index].Start - Consonant);
            }
            if (last < 0 || spare <= 0f) return;
            for (int index = from; index < to; index++) vowels += Share(index);
            float cursor = segments[from].Start;
            for (int index = from; index < to; index++)
            {
                var segment = segments[index];
                float length = segment.End - segment.Start;
                length = SpeechPhones.Vowel[segment.Phone] ? length + spare * Share(index) / vowels : System.Math.Min(length, Consonant);
                segment.Start = cursor;
                segment.End = cursor += length;
                segments[index] = segment;
            }

            float Share(int index) => !SpeechPhones.Vowel[segments[index].Phone] ? 0f
                : (segments[index].End - segments[index].Start) * (index == last ? LastVowel : 1f);
        }
    }
}
