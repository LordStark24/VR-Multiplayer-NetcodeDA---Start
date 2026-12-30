using System;
using System.Collections.Generic;
using System.Globalization;

namespace QFS
{
    internal static class SpeechTextFrontEnd
    {
        private const float StressedVowel = .13f;
        private const float SecondaryVowel = .10f;
        private const float WeakVowel = .065f;
        private const float Consonant = .062f;
        private const float RhythmSyllable = .16f;
        private const float BlinkPause = .2f;

        [ThreadStatic] private static List<ushort> t_phones;

        internal static void Append(SpeechEvidence evidence, IReadOnlyList<SpeechTag> tags, int end, bool final, in SpeechCompileSettings settings,
            SpeechPronunciationTable project)
        {
            var phones = t_phones ??= new List<ushort>(32);
            string text = evidence.Text;
            int index = evidence.CharCursor;
            int tag = evidence.TagCursor;
            float rate = Math.Max(.05f, settings.Rate);
            while (index < end)
            {
                while (tag < tags.Count && tags[tag].Position <= index) ApplyTag(evidence, tags[tag++], rate);
                if (IsHeld(text, index, final)) break;
                if (IsWordCharacter(text, index))
                {
                    int start = index;
                    while (index < end && IsWordCharacter(text, index)) index = SpeechGraphemes.Next(text, index);
                    if (IsHeld(text, index, final))
                    {
                        index = start;
                        break;
                    }
                    Word(evidence, text, start, index - start, phones, settings, project, rate);
                    continue;
                }
                Punctuation(evidence, text[index], rate, settings.Seed);
                index = SpeechGraphemes.Next(text, index);
            }
            if (final)
                while (tag < tags.Count) ApplyTag(evidence, tags[tag++], rate);
            evidence.CharCursor = index;
            evidence.TagCursor = tag;
        }

        private static bool IsHeld(string text, int index, bool final)
            => !final && (index >= text.Length || (index + 1 == text.Length && (char.IsHighSurrogate(text[index]) || text[index] == '\r')));

        private static void Punctuation(SpeechEvidence evidence, char letter, float rate, int seed)
        {
            float pause = Pause(letter) / rate;
            if (pause <= 0f) return;
            evidence.AddPause(evidence.Cursor, evidence.Cursor + pause);
            Accent(evidence, letter, pause, seed);
        }

        internal static bool IsWordCharacter(string text, int index)
        {
            char letter = text[index];
            if (char.IsLetterOrDigit(letter) || letter == '\'' || letter == '\u2019') return true;
            if (char.IsHighSurrogate(letter) && index + 1 < text.Length) return char.IsLetter(text, index);
            var category = CharUnicodeInfo.GetUnicodeCategory(letter);
            return category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.SpacingCombiningMark;
        }

        private static void Word(SpeechEvidence evidence, string text, int start, int length, List<ushort> phones,
            in SpeechCompileSettings settings, SpeechPronunciationTable project, float rate)
        {
            phones.Clear();
            bool known = project != null && project.TryLookup(text, start, length, phones);
            if (!known && IsLatin(text, start, length)) known = EnglishPronunciation.Shared.TryLookup(text, start, length, phones);
            float wordStart = evidence.Cursor;
            int word = evidence.Words.Count;
            float amount = settings.WordAmount(word);
            float shift = settings.WordShift(word);
            float startTime = Math.Max(0f, wordStart + shift);
            float time = startTime;
            int firstSegment = evidence.Segments.Count;
            if (known)
                foreach (ushort code in phones) time = Phone(evidence, (byte)(code & 255), (byte)(code >> 8), time, rate, word, amount);
            else if (IsLatin(text, start, length)) time = Spelled(evidence, text, start, length, time, rate, word, amount);
            else time = Rhythm(evidence, text, start, length, time, rate, word, amount);
            if (shift < 0f && word > 0)
            {
                var previous = evidence.Words[word - 1];
                float adjust = Math.Max(previous.Start - startTime, previous.End - time);
                if (adjust > 0f)
                {
                    startTime += adjust;
                    time = Math.Max(previous.End, time + adjust);
                    for (int index = firstSegment; index < evidence.Segments.Count; index++)
                    {
                        var segment = evidence.Segments[index];
                        segment.Start += adjust;
                        segment.End += adjust;
                        evidence.Segments[index] = segment;
                    }
                }
            }
            evidence.Words.Add(new SpeechWord { CharStart = start, CharEnd = start + length, Start = startTime, End = time });
            evidence.Cursor = Math.Max(evidence.Cursor, time);
        }

        private static float Phone(SpeechEvidence evidence, byte phone, byte stress, float time, float rate, int word, float amount)
        {
            float duration = Duration(phone, stress) / rate;
            evidence.Segments.Add(new SpeechSegment { Kind = SpeechSegmentKind.Phone, Phone = phone, Stress = stress, Start = time, End = time + duration, Amount = amount, Word = word });
            return time + duration;
        }

        private static float Duration(byte phone, byte stress)
        {
            if (!SpeechPhones.Vowel[phone]) return Consonant;
            switch (stress)
            {
                case 1: return StressedVowel;
                case 2: return SecondaryVowel;
                default: return WeakVowel;
            }
        }

        private static float Spelled(SpeechEvidence evidence, string text, int start, int length, float time, float rate, int word, float amount)
        {
            for (int index = start; index < start + length; index++)
            {
                byte phone = SpeechPhones.FromLetter(text[index]);
                if (phone == SpeechPhones.None) continue;
                time = Phone(evidence, phone, 1, time, rate, word, amount);
            }
            return time;
        }

        private static float Rhythm(SpeechEvidence evidence, string text, int start, int length, float time, float rate, int word, float amount)
        {
            byte open = SpeechPhones.Find("AH");
            for (int index = start; index < start + length; index = SpeechGraphemes.Next(text, index))
            {
                if (!char.IsLetter(text, index)) continue;
                float duration = RhythmSyllable / rate;
                evidence.Segments.Add(new SpeechSegment { Kind = SpeechSegmentKind.Phone, Phone = open, Stress = 1, Start = time, End = time + duration, Amount = amount, Word = word });
                time += duration;
            }
            return time;
        }

        private static bool IsLatin(string text, int start, int length)
        {
            for (int index = start; index < start + length; index++)
            {
                char letter = text[index];
                if (letter > 127 && letter != '\u2019') return false;
            }
            return true;
        }

        private static float Pause(char letter)
        {
            switch (letter)
            {
                case ',': return .22f;
                case ';':
                case ':':
                case '\u2014':
                case '\u2026': return .3f;
                case '.':
                case '!':
                case '?': return .38f;
                case '\r':
                case '\n': return .3f;
                default: return 0f;
            }
        }

        private static void Accent(SpeechEvidence evidence, char letter, float pause, int seed)
        {
            float time = evidence.Cursor - pause;
            if (letter == '.' || letter == '!') evidence.Accents.Add(new SpeechAccent(SpeechAccentKind.Nod, time));
            else if (letter == '?') evidence.Accents.Add(new SpeechAccent(SpeechAccentKind.Curious, time));
            if (pause < BlinkPause || SpeechCompileSettings.Hash01(seed, evidence.Words.Count * 31 + 7) >= .5f) return;
            // A full stop and the following line break belong to one pause. Keep explicit blink tags.
            float since = evidence.Words.Count == 0 ? 0f : evidence.Words[evidence.Words.Count - 1].End;
            for (int i = evidence.Accents.Count - 1; i >= 0 && evidence.Accents[i].Time >= since; i--)
                if (evidence.Accents[i].Kind == SpeechAccentKind.Blink) return;
            evidence.Accents.Add(new SpeechAccent(SpeechAccentKind.Blink, time + .05f));
        }

        private static void ApplyTag(SpeechEvidence evidence, SpeechTag tag, float rate)
        {
            float time = evidence.Cursor;
            evidence.Tags.Add(tag.At(time));
            if (tag.Name == "pause")
            {
                float seconds = float.TryParse(tag.Argument, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : .3f;
                if (float.IsFinite(seconds) && seconds > 0f) evidence.AddPause(time, time + seconds / rate);
            }
            else evidence.AddAccent(tag.Name, time);
        }
    }
}
