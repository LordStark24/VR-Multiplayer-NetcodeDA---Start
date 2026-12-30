using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechWordPlacement
    {
        private readonly IReadOnlyList<SpeechWord> _marks;
        private readonly int[] _owners;
        private readonly Vector2[] _spans;
        private readonly List<Vector2> _anchors;

        internal SpeechWordPlacement(List<SpeechWord> estimated, IReadOnlyList<SpeechWord> marks)
        {
            _marks = marks;
            _owners = Owners(estimated, marks);
            _spans = Spans(estimated, marks.Count, _owners);
            _anchors = Anchors(_spans, marks);
        }

        internal SpeechSegment Segment(SpeechSegment segment)
        {
            int owner = segment.Word >= 0 ? _owners[segment.Word] : -1;
            var timed = segment;
            timed.Word = owner;
            timed.Start = owner >= 0 ? Local(segment.Start, owner) : Global(segment.Start);
            float end = owner >= 0 ? Local(segment.End, owner) : Global(segment.End);
            timed.End = Math.Max(end, timed.Start + 1e-3f);
            return timed;
        }

        internal SpeechWord Word(int index, SpeechWord word)
        {
            int owner = _owners[index];
            if (owner < 0)
            {
                word.Start = Global(word.Start);
                word.End = Math.Max(Global(word.End), word.Start);
                return word;
            }
            var span = _spans[owner];
            word.Start = word.Start == span.x ? _marks[owner].Start : Local(word.Start, owner);
            word.End = word.End == span.y ? _marks[owner].End : Local(word.End, owner);
            return word;
        }

        internal int FirstWord(int mark) => Array.IndexOf(_owners, mark);

        internal float Global(float time)
        {
            var first = _anchors[0];
            if (time <= first.x) return Math.Max(0f, time + first.y - first.x);
            var last = _anchors[_anchors.Count - 1];
            if (time >= last.x) return time + last.y - last.x;
            int low = 0, high = _anchors.Count - 1;
            while (low + 1 < high)
            {
                int mid = (low + high) / 2;
                if (_anchors[mid].x < time) low = mid;
                else high = mid;
            }
            var from = _anchors[low];
            var to = _anchors[high];
            return from.y + (time - from.x) / (to.x - from.x) * (to.y - from.y);
        }

        private float Local(float time, int owner)
        {
            var span = _spans[owner];
            var mark = _marks[owner];
            float length = span.y - span.x;
            if (length <= 1e-4f) return mark.Start;
            return mark.Start + (time - span.x) / length * (mark.End - mark.Start);
        }

        private static int[] Owners(List<SpeechWord> estimated, IReadOnlyList<SpeechWord> marks)
        {
            var owners = new int[estimated.Count];
            int mark = 0;
            for (int index = 0; index < estimated.Count; index++)
            {
                int start = estimated[index].CharStart;
                while (mark + 1 < marks.Count && marks[mark + 1].CharStart <= start) mark++;
                owners[index] = start >= marks[mark].CharStart && start < marks[mark].CharEnd ? mark : -1;
            }
            return owners;
        }

        private static Vector2[] Spans(List<SpeechWord> estimated, int marks, int[] owners)
        {
            var spans = new Vector2[marks];
            for (int mark = 0; mark < marks; mark++) spans[mark] = new Vector2(float.NaN, float.NaN);
            for (int index = 0; index < estimated.Count; index++)
            {
                int mark = owners[index];
                if (mark < 0) continue;
                if (float.IsNaN(spans[mark].x)) spans[mark].x = estimated[index].Start;
                spans[mark].y = estimated[index].End;
            }
            return spans;
        }

        private static List<Vector2> Anchors(Vector2[] spans, IReadOnlyList<SpeechWord> marks)
        {
            var anchors = new List<Vector2>();
            for (int mark = 0; mark < spans.Length; mark++)
            {
                if (float.IsNaN(spans[mark].x)) continue;
                Add(anchors, new Vector2(spans[mark].x, marks[mark].Start));
                Add(anchors, new Vector2(spans[mark].y, marks[mark].End));
            }
            if (anchors.Count == 0) anchors.Add(new Vector2(0f, marks[0].Start));
            return anchors;
        }

        private static void Add(List<Vector2> anchors, Vector2 anchor)
        {
            if (anchors.Count > 0)
            {
                var previous = anchors[anchors.Count - 1];
                if (anchor.x <= previous.x + 1e-4f || anchor.y < previous.y) return;
            }
            anchors.Add(anchor);
        }
    }
}
