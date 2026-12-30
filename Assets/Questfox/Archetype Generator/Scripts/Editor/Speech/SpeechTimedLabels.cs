using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace QFS
{
    internal sealed class SpeechTimedLabels
    {
        private const int Lookahead = 3;
        private const string Unknown = "<unk>";
        private static readonly HashSet<string> s_silence = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "", "sil", "sp", "spn", "<eps>", "silence" };

        private readonly List<Label> _words;
        private readonly List<Label> _phones;

        private SpeechTimedLabels(List<Label> words, List<Label> phones)
        {
            _words = words;
            _phones = phones;
        }

        internal static SpeechTimedLabels Read(string path)
        {
            string text = File.ReadAllText(path);
            return path.EndsWith(".TextGrid", StringComparison.OrdinalIgnoreCase) ? TextGrid(text) : Track(text);
        }

        internal static SpeechTimedLabels TextGrid(string text)
        {
            var tokens = new Queue<Token>(Tokens(text));
            if (tokens.Count < 5 || tokens.Dequeue().Value != "ooTextFile" || tokens.Dequeue().Value != "TextGrid")
                throw new InvalidDataException("Not a Praat TextGrid.");
            Number(tokens);
            Number(tokens);
            int tiers = (int)Number(tokens);
            List<Label> words = null, phones = null, first = null;
            for (int tier = 0; tier < tiers; tier++)
            {
                string kind = Text(tokens), name = Text(tokens);
                Number(tokens);
                Number(tokens);
                var labels = new List<Label>();
                int count = (int)Number(tokens);
                for (int index = 0; index < count; index++)
                {
                    float start = (float)Number(tokens);
                    float end = kind == "IntervalTier" ? (float)Number(tokens) : start;
                    labels.Add(new Label(start, end, Text(tokens)));
                }
                if (kind != "IntervalTier") continue;
                first ??= labels;
                if (name.EndsWith("words", StringComparison.OrdinalIgnoreCase)) words ??= labels;
                else if (name.EndsWith("phones", StringComparison.OrdinalIgnoreCase)) phones ??= labels;
            }
            if (first == null) throw new InvalidDataException("The TextGrid has no interval tier.");
            return new SpeechTimedLabels(words ?? first, phones ?? new List<Label>());
        }

        internal static SpeechTimedLabels Track(string text)
        {
            var words = new List<Label>();
            foreach (string line in text.Split('\n'))
            {
                var fields = line.TrimEnd('\r').Split(line.IndexOf('\t') >= 0 ? '\t' : ',');
                if (fields.Length < 3 || !Seconds(fields[0], out float start) || !Seconds(fields[1], out float end)) continue;
                words.Add(new Label(start, end, string.Join(",", fields, 2, fields.Length - 2).Trim().Trim('"')));
            }
            if (words.Count == 0) throw new InvalidDataException("No 'start, end, label' lines found.");
            return new SpeechTimedLabels(words, new List<Label>());
        }

        internal SpeechEvidence Mark(SpeechEvidence script)
        {
            var marks = new SpeechEvidence(script.Text);
            var owners = new List<Label>();
            int next = 0;
            foreach (var label in _words)
            {
                if (s_silence.Contains(label.Text) || label.End <= label.Start) continue;
                int word = Find(script, label.Text, next);
                if (word < 0) continue;
                var span = script.Words[word];
                marks.AddWord(span.CharStart, span.CharEnd - span.CharStart, label.Start, label.End);
                owners.Add(label);
                next = word + 1;
            }
            if (!IsArpabet()) return marks;
            int owner = 0;
            foreach (var phone in _phones)
            {
                if (s_silence.Contains(phone.Text) || phone.End <= phone.Start) continue;
                float centre = .5f * (phone.Start + phone.End);
                while (owner < owners.Count && owners[owner].End < centre) owner++;
                if (owner < owners.Count && owners[owner].Start <= centre) marks.AddPhone(phone.Text, phone.Start, phone.End, owner);
            }
            return marks;
        }

        private bool IsArpabet()
        {
            bool any = false;
            foreach (var phone in _phones)
            {
                if (s_silence.Contains(phone.Text)) continue;
                if (!SpeechPhones.TryParse(phone.Text, out _, out _)) return false;
                any = true;
            }
            return any;
        }

        private static int Find(SpeechEvidence script, string label, int next)
        {
            int last = Math.Min(script.Words.Count, next + Lookahead + 1);
            if (string.Equals(label, Unknown, StringComparison.OrdinalIgnoreCase)) return next < script.Words.Count ? next : -1;
            string wanted = Normal(label, 0, label.Length);
            for (int word = next; word < last; word++)
            {
                var span = script.Words[word];
                if (Normal(script.Text, span.CharStart, span.CharEnd) == wanted) return word;
            }
            return -1;
        }

        private static string Normal(string text, int from, int to)
        {
            var normal = new StringBuilder(to - from);
            for (int index = from; index < to; index++)
                if (char.IsLetterOrDigit(text[index])) normal.Append(char.ToLowerInvariant(text[index]));
            return normal.ToString();
        }

        private static bool Seconds(string field, out float seconds)
            => float.TryParse(field.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && float.IsFinite(seconds);

        private static double Number(Queue<Token> tokens)
        {
            if (tokens.Count == 0 || tokens.Peek().Quoted) throw new InvalidDataException("The TextGrid ends early or is malformed.");
            return double.Parse(tokens.Dequeue().Value, CultureInfo.InvariantCulture);
        }

        private static string Text(Queue<Token> tokens)
        {
            if (tokens.Count == 0 || !tokens.Peek().Quoted) throw new InvalidDataException("The TextGrid ends early or is malformed.");
            return tokens.Dequeue().Value;
        }

        private static IEnumerable<Token> Tokens(string text)
        {
            for (int index = 0; index < text.Length; index++)
            {
                char next = text[index];
                if (next == '"')
                {
                    var quoted = new StringBuilder();
                    for (index++; index < text.Length && !(text[index] == '"' && (index + 1 >= text.Length || text[index + 1] != '"')); index++)
                        quoted.Append(text[index] == '"' ? text[++index] : text[index]);
                    yield return new Token(quoted.ToString(), true);
                }
                else if (next == '[' || next == '<') index = Math.Max(index, text.IndexOf(next == '[' ? ']' : '>', index));
                else if (!char.IsWhiteSpace(next) && next != '=' && next != ':')
                {
                    int end = index;
                    while (end < text.Length && !char.IsWhiteSpace(text[end]) && "=:\"[<".IndexOf(text[end]) < 0) end++;
                    string word = text.Substring(index, end - index);
                    if (double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) yield return new Token(word, false);
                    index = end - 1;
                }
            }
        }

        private readonly struct Label
        {
            internal readonly float Start;
            internal readonly float End;
            internal readonly string Text;

            internal Label(float start, float end, string text)
            {
                Start = start;
                End = end;
                Text = text;
            }
        }

        private readonly struct Token
        {
            internal readonly string Value;
            internal readonly bool Quoted;

            internal Token(string value, bool quoted)
            {
                Value = value;
                Quoted = quoted;
            }
        }
    }
}
