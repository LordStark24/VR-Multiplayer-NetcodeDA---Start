using System;
using System.Collections.Generic;
using System.Linq;

namespace QFS
{
    internal sealed class SpeechVoiceMarks
    {
        private readonly string _script;
        private readonly SpeechWord[] _words;
        private readonly SpeechSegment[] _phones;
        private readonly bool[] _voiced;

        internal SpeechVoiceMarks(string script, SpeechWord[] words, SpeechSegment[] phones)
        {
            _script = script;
            _words = words;
            _phones = phones;
            _voiced = new bool[words.Length];
            foreach (var phone in phones) _voiced[phone.Word] = true;
        }

        internal bool Apply(SpeechEvidence evidence)
        {
            if (evidence.Words.Count == 0 || !string.Equals(evidence.Text, _script, StringComparison.Ordinal)) return false;
            var placement = new SpeechWordPlacement(evidence.Words, _words);
            var segments = new List<SpeechSegment>(evidence.Segments.Count + _phones.Length);
            var spoken = new HashSet<int>();
            bool estimated = false;
            foreach (var segment in evidence.Segments)
            {
                var placed = placement.Segment(segment);
                bool phone = placed.Kind == SpeechSegmentKind.Phone;
                if (phone && placed.Word >= 0 && _voiced[placed.Word]) continue;
                estimated |= phone;
                placed.Word = segment.Word;
                segments.Add(placed);
            }
            foreach (var phone in _phones)
            {
                var owned = phone;
                owned.Word = placement.FirstWord(phone.Word);
                spoken.Add(owned.Word);
                segments.Add(owned);
            }
            evidence.Segments.Clear();
            evidence.Segments.AddRange(segments.OrderBy(segment => segment.Start));
            for (int index = 0; index < evidence.Tags.Count; index++) evidence.Tags[index] = evidence.Tags[index].At(Cue(evidence.Tags[index].Time));
            for (int index = 0; index < evidence.Accents.Count; index++) evidence.Accents[index] = new SpeechAccent(evidence.Accents[index].Kind, Cue(evidence.Accents[index].Time));
            for (int index = 0; index < evidence.Words.Count; index++) evidence.Words[index] = placement.Word(index, evidence.Words[index]);
            if (evidence.Tags.Exists(tag => tag.Name == "sing")) SpeechSungTiming.Hold(evidence, spoken);
            evidence.Cursor = Math.Max(placement.Global(evidence.Cursor), evidence.KnownEnd);
            evidence.TimingEstimated = estimated;
            return true;

            float Cue(float time)
            {
                int low = 0, high = evidence.Words.Count;
                while (low < high)
                {
                    int mid = (low + high) / 2;
                    if (evidence.Words[mid].Start < time) low = mid + 1;
                    else high = mid;
                }
                return low < evidence.Words.Count && evidence.Words[low].Start == time
                    ? placement.Word(low, evidence.Words[low]).Start : placement.Global(time);
            }
        }
    }
}
