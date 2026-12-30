using System.Collections.Generic;
using System.Text;

namespace QFS
{
    public static class SpeechTags
    {
        private static readonly char[] ArgumentSeparators = { ' ', ':', '=' };

        public static string Parse(string text, List<SpeechTag> tags = null, char open = '[', char close = ']') => Parse(text, open, close, tags, true, 0, out _);

        internal static string Parse(string text, char open, char close, List<SpeechTag> tags, bool final, int offset, out int consumed)
        {
            var clean = new StringBuilder(text.Length);
            consumed = text.Length;
            int index = 0;
            while (index < text.Length)
            {
                char letter = text[index];
                if (letter != open)
                {
                    clean.Append(letter);
                    index++;
                    continue;
                }
                int end = text.IndexOf(close, index + 1);
                if (end < 0)
                {
                    if (final) clean.Append(text, index, text.Length - index);
                    else consumed = index;
                    break;
                }
                tags?.Add(Tag(text.Substring(index + 1, end - index - 1), offset + clean.Length));
                index = end + 1;
            }
            return clean.ToString();
        }

        internal static void Merge(List<SpeechTag> into, IReadOnlyList<SpeechTag> extra)
        {
            if (extra == null) return;
            foreach (var tag in extra)
            {
                if (tag.Name == null) throw new System.ArgumentException("A tag passed with the text needs a name and a character position.");
                int index = into.Count;
                while (index > 0 && into[index - 1].Position > tag.Position) index--;
                into.Insert(index, tag);
            }
        }

        private static SpeechTag Tag(string body, int position)
        {
            body = body.Trim();
            int split = body.IndexOfAny(ArgumentSeparators);
            string name = split < 0 ? body : body.Substring(0, split);
            string argument = split < 0 ? string.Empty : body.Substring(split + 1).Trim();
            return new SpeechTag(name.ToLowerInvariant(), argument, position, 0f);
        }
    }
}
