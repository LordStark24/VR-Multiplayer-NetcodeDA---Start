using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    internal sealed class RecordedWordTimes
    {
        [Serializable]
        private struct Mark
        {
            public AudioClip Clip;
            public string Script;
            public int Word;
            public float Start;
        }

        [SerializeField] private List<Mark> _marks = new List<Mark>();
        [NonSerialized] private int[] _words = Array.Empty<int>();
        [NonSerialized] private int[] _targets = Array.Empty<int>();

        internal bool Any => _marks.Count > 0;

        internal bool Unmatched => Contains(-1);

        internal bool Contains(int word) => Array.IndexOf(_words, word) >= 0;

        internal bool TryGet(int word, out float time)
        {
            int index = word < 0 ? -1 : Array.IndexOf(_words, word);
            time = index >= 0 ? _marks[index].Start : 0f;
            return index >= 0;
        }

        internal void Remove(int word)
        {
            for (int i = _words.Length - 1; i >= 0; i--)
                if (_words[i] == word) _marks.RemoveAt(i);
        }

        internal void Set(SpeechTicket ticket, string script, int word, float time)
        {
            if (word < 0 || word >= ticket.WordCount) throw new ArgumentOutOfRangeException(nameof(word));
            if (!float.IsFinite(time) || time < 0f || time >= ticket.Clip.length
                || word > 0 && time <= ticket.GetWord(word - 1).Start
                || word + 1 < ticket.WordCount && time >= ticket.GetWord(word + 1).Start)
                throw new ArgumentOutOfRangeException(nameof(time), "Place the start inside the recording, between the neighbouring word starts.");
            for (int i = _targets.Length - 1; i >= 0; i--)
                if (_targets[i] == word) _marks.RemoveAt(i);
            _marks.Add(new Mark { Clip = ticket.Clip, Script = script, Word = word, Start = time });
        }

        internal SpeechTicket Apply(SpeechTicket ticket, string script)
        {
            _words = new int[_marks.Count];
            _targets = new int[_marks.Count];
            if (_marks.Count == 0) return ticket;
            var starts = new float[ticket.WordCount];
            var owners = new int[starts.Length];
            for (int i = 0; i < starts.Length; i++) starts[i] = ticket.GetWord(i).Start;
            var alignments = new Dictionary<string, SpeechWordAlignment>();
            var words = SpeechWordAlignment.Words(script);
            for (int i = 0; i < _marks.Count; i++)
            {
                var mark = _marks[i];
                _words[i] = -1;
                _targets[i] = -1;
                if (ticket.Clip != mark.Clip) continue;
                int word = mark.Word;
                if (script != mark.Script)
                {
                    if (!alignments.TryGetValue(mark.Script, out var map))
                    {
                        map = new SpeechWordAlignment(SpeechWordAlignment.Words(mark.Script), words);
                        alignments.Add(mark.Script, map);
                    }
                    word = map.Map(word, out var reason);
                    if (word < 0) continue;
                }
                _targets[i] = word;
                if (mark.Start >= ticket.Clip.length) continue;
                if (owners[word] != 0)
                {
                    owners[word] = -1;
                    starts[word] = ticket.GetWord(word).Start;
                    continue;
                }
                owners[word] = i + 1;
                starts[word] = mark.Start;
            }
            for (int i = 0; i < starts.Length; i++)
            {
                if (owners[i] > 0 && i > 0 && starts[i] <= starts[i - 1]) Reject(i);
            }
            for (int i = starts.Length - 1; i >= 0; i--)
            {
                if (owners[i] > 0 && i + 1 < starts.Length && starts[i] >= starts[i + 1]) Reject(i);
            }
            var knots = new List<Vector2>();
            for (int i = 0; i < starts.Length; i++)
            {
                if (owners[i] > 0)
                {
                    _words[owners[i] - 1] = i;
                    knots.Add(new Vector2(ticket.GetWord(i).Start, starts[i]));
                }
                else if (i > 0 && owners[i - 1] > 0 || i + 1 < starts.Length && owners[i + 1] > 0)
                    knots.Add(new Vector2(starts[i], starts[i]));
            }
            if (knots.Count == 0) return ticket;
            knots.Add(new Vector2(ticket.Clip.length, ticket.Clip.length));
            return ticket.Retime(Map);

            void Reject(int index)
            {
                owners[index] = -1;
                starts[index] = ticket.GetWord(index).Start;
            }

            float Map(float at)
            {
                int low = 0, high = knots.Count;
                while (low < high)
                {
                    int mid = (low + high) / 2;
                    if (knots[mid].x < at) low = mid + 1;
                    else high = mid;
                }
                if (low >= knots.Count) return at;
                var next = knots[low];
                if (at == next.x) return next.y;
                var previous = low == 0 ? Vector2.zero : knots[low - 1];
                return Mathf.Lerp(previous.y, next.y, (at - previous.x) / (next.x - previous.x));
            }
        }
    }
}
