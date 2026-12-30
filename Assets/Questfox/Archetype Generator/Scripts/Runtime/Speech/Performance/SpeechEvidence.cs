using System;
using System.Collections.Generic;

namespace QFS
{
    public sealed class SpeechEvidence
    {
        internal const float LeadIn = .1f;
        internal const float Tail = .15f;

        internal readonly List<SpeechSegment> Segments = new List<SpeechSegment>();
        internal readonly List<SpeechWord> Words = new List<SpeechWord>();
        internal readonly List<SpeechTag> Tags = new List<SpeechTag>();
        internal readonly List<SpeechAccent> Accents = new List<SpeechAccent>();

        public SpeechEvidence(string text = null)
        {
            Text = text ?? string.Empty;
            Cursor = LeadIn;
        }

        public string Text { get; internal set; }

        public bool IsClosed { get; private set; }

        public float Duration => IsClosed ? End : KnownEnd;

        public int WordCount => Words.Count;

        internal float Cursor { get; set; }

        internal int CharCursor { get; set; }

        internal int TagCursor { get; set; }

        internal bool TimingEstimated { get; set; }

        internal int MarkCount => Segments.Count + Words.Count + Tags.Count + Accents.Count;

        internal float KnownEnd
        {
            get
            {
                float end = 0f;
                foreach (var segment in Segments) if (segment.End > end) end = segment.End;
                if (Words.Count > 0) end = Math.Max(end, Words[Words.Count - 1].End);
                foreach (var tag in Tags) end = Math.Max(end, tag.Time);
                foreach (var accent in Accents) end = Math.Max(end, accent.Time);
                return end;
            }
        }

        internal float End { get; private set; }

        public void AddPhone(string arpabet, float start, float end, int word = -1)
            => AddPhone(arpabet, start, end, word, true);

        internal void AddPhone(string arpabet, float start, float end, int word, bool timed)
        {
            if (!SpeechPhones.TryParse(arpabet, out byte phone, out byte stress)) throw new ArgumentException("Not an ARPAbet phone: " + arpabet, nameof(arpabet));
            Add(new SpeechSegment { Kind = SpeechSegmentKind.Phone, Phone = phone, Stress = stress, Start = start, End = end, Amount = 1f, Word = word, Timed = timed }, start, end);
        }

        public void AddBlip(float time, float duration = .08f, float strength = 1f)
        {
            if (!float.IsFinite(time) || time < 0f) throw new ArgumentOutOfRangeException(nameof(time));
            if (!float.IsFinite(strength) || strength < 0f) throw new ArgumentOutOfRangeException(nameof(strength));
            float start = Math.Max(0f, time - .5f * duration), end = start + duration;
            Add(new SpeechSegment { Kind = SpeechSegmentKind.Blip, Phone = SpeechPhones.None, Start = start, End = end, Amount = strength, Word = -1 }, start, end);
        }

        public void AddPause(float start, float end)
            => Add(new SpeechSegment { Kind = SpeechSegmentKind.Pause, Phone = SpeechPhones.None, Start = start, End = end, Word = -1 }, start, end);

        public int AddWord(int charStart, int charLength, float start, float end)
        {
            if (IsClosed) throw new InvalidOperationException("This speech evidence is closed.");
            if (charStart < 0 || charLength < 0 || charLength > Text.Length - charStart) throw new ArgumentOutOfRangeException(nameof(charStart));
            if (start < 0f || !(end > start) || !float.IsFinite(end)) throw new ArgumentException("A word needs a finite, nonnegative start before its end.");
            if (Words.Count > 0 && (start < Words[Words.Count - 1].Start || end < Words[Words.Count - 1].End
                || charStart < Words[Words.Count - 1].CharStart || charStart + charLength < Words[Words.Count - 1].CharEnd))
                throw new ArgumentException("Supply word marks in spoken order.");
            Words.Add(new SpeechWord { CharStart = charStart, CharEnd = charStart + charLength, Start = start, End = end });
            Cursor = Math.Max(Cursor, end);
            return Words.Count - 1;
        }

        public void AddTag(string name, float time, string argument = null)
        {
            if (IsClosed) throw new InvalidOperationException("This speech evidence is closed.");
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A tag needs a name.", nameof(name));
            if (!float.IsFinite(time) || time < 0f) throw new ArgumentOutOfRangeException(nameof(time), "A tag needs a finite time at or after the line start.");
            var tag = new SpeechTag(name.ToLowerInvariant(), argument, -1, time);
            Tags.Add(tag);
            AddAccent(tag.Name, time);
            Cursor = Math.Max(Cursor, time);
        }

        internal void AddAccent(string name, float time)
        {
            SpeechAccentKind kind;
            switch (name)
            {
                case "nod": kind = SpeechAccentKind.Nod; break;
                case "blink": kind = SpeechAccentKind.Blink; break;
                case "smile": kind = SpeechAccentKind.Smile; break;
                case "curious": kind = SpeechAccentKind.Curious; break;
                case "like": kind = SpeechAccentKind.Like; break;
                case "unsure": kind = SpeechAccentKind.Unsure; break;
                case "brow": kind = SpeechAccentKind.Brow; break;
                default: return;
            }
            Accents.Add(new SpeechAccent(kind, time));
        }

        public void Close() => Close(KnownEnd + Tail);

        internal void Close(float duration)
        {
            if (IsClosed) return;
            IsClosed = true;
            End = duration;
            Tags.Sort((left, right) => left.Time.CompareTo(right.Time));
            Accents.Sort((left, right) => left.Time.CompareTo(right.Time));
        }

        internal SpeechEvidence Copy()
        {
            var copy = new SpeechEvidence(Text) { Cursor = Cursor, CharCursor = CharCursor, TagCursor = TagCursor, TimingEstimated = TimingEstimated };
            copy.Segments.AddRange(Segments);
            copy.Words.AddRange(Words);
            copy.Tags.AddRange(Tags);
            copy.Accents.AddRange(Accents);
            return copy;
        }

        internal void Extend(SpeechEvidence piece)
        {
            piece.Tags.Sort((left, right) => left.Time.CompareTo(right.Time));
            piece.Accents.Sort((left, right) => left.Time.CompareTo(right.Time));
            if ((Words.Count > 0 && piece.Words.Count > 0 && (piece.Words[0].Start < Words[Words.Count - 1].Start || piece.Words[0].End < Words[Words.Count - 1].End))
                || (Tags.Count > 0 && piece.Tags.Count > 0 && piece.Tags[0].Time < Tags[Tags.Count - 1].Time)
                || (Accents.Count > 0 && piece.Accents.Count > 0 && piece.Accents[0].Time < Accents[Accents.Count - 1].Time))
                throw new ArgumentException("Append events in time order, or start a new timeline with Discontinuity().", nameof(piece));
            int characters = Text.Length, words = Words.Count;
            TimingEstimated |= piece.TimingEstimated;
            Text += piece.Text;
            foreach (var segment in piece.Segments)
            {
                var shifted = segment;
                if (shifted.Word >= 0) shifted.Word += words;
                Add(shifted, shifted.Start, shifted.End);
            }
            foreach (var word in piece.Words)
            {
                var moved = new SpeechWord { CharStart = word.CharStart + characters, CharEnd = word.CharEnd + characters, Start = word.Start, End = word.End };
                Words.Add(moved);
                if (word.End > Cursor) Cursor = word.End;
            }
            Tags.AddRange(piece.Tags);
            Accents.AddRange(piece.Accents);
            Cursor = Math.Max(Cursor, piece.KnownEnd);
            CharCursor = Text.Length;
        }

        internal void Add(SpeechSegment segment, float start, float end)
        {
            if (IsClosed) throw new InvalidOperationException("This speech evidence is closed.");
            if (start < 0f || !(end > start) || !float.IsFinite(end)) throw new ArgumentException("A segment needs a finite, nonnegative start before its end.");
            Segments.Add(segment);
            if (end > Cursor) Cursor = end;
        }

        internal bool TryExtendText(string clean, List<SpeechTag> tags, bool final, in SpeechCompileSettings settings, SpeechPronunciationTable project, float until)
        {
            var original = (Text, CharCursor, TagCursor, Cursor);
            int segments = Segments.Count, words = Words.Count, timedTags = Tags.Count, accents = Accents.Count;
            bool accepted = false;
            try
            {
                Text += clean;
                SpeechTextFrontEnd.Append(this, tags, Text.Length, final, settings, project);
                accepted = Cursor <= until && MarkCount <= SpeechLine.MaxStreamMarks;
                return accepted;
            }
            finally
            {
                if (!accepted)
                {
                    (Text, CharCursor, TagCursor, Cursor) = original;
                    Segments.RemoveRange(segments, Segments.Count - segments);
                    Words.RemoveRange(words, Words.Count - words);
                    Tags.RemoveRange(timedTags, Tags.Count - timedTags);
                    Accents.RemoveRange(accents, Accents.Count - accents);
                }
            }
        }

        internal float TimeOfCharacters(int characters)
        {
            int start = 0, end = Words.Count;
            while (start < end)
            {
                int mid = (start + end) / 2;
                if (Words[mid].CharEnd <= characters) start = mid + 1;
                else end = mid;
            }
            return start == 0 ? 0f : Words[start - 1].End;
        }

        internal void Remap(Func<float, float> map)
        {
            for (int index = 0; index < Segments.Count; index++)
            {
                var segment = Segments[index];
                segment.Start = map(segment.Start);
                segment.End = map(segment.End);
                Segments[index] = segment;
            }
            for (int index = 0; index < Words.Count; index++)
            {
                var word = Words[index];
                word.Start = map(word.Start);
                word.End = map(word.End);
                Words[index] = word;
            }
            for (int index = 0; index < Tags.Count; index++) Tags[index] = Tags[index].At(map(Tags[index].Time));
            for (int index = 0; index < Accents.Count; index++) Accents[index] = new SpeechAccent(Accents[index].Kind, map(Accents[index].Time));
            Cursor = map(Cursor);
        }
    }
}
