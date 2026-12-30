using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class SpeechFixResolution
    {
        private readonly string _text;
        private readonly SpeechAnchoredFix[] _anchors;
        private readonly int[] _targets;
        private readonly bool[] _applied;

        internal SpeechFixResolution(string text, IReadOnlyList<SpeechAnchoredFix> anchors)
        {
            _text = text;
            _anchors = new SpeechAnchoredFix[anchors.Count];
            for (int index = 0; index < _anchors.Length; index++) _anchors[index] = anchors[index];
            var words = SpeechWordAlignment.Words(text);
            WordCount = words.Length;
            _targets = new int[_anchors.Length];
            _applied = new bool[_anchors.Length];
            var reasons = new SpeechFixOrphanReason[_anchors.Length];
            var alignments = new Dictionary<string, SpeechWordAlignment>(StringComparer.Ordinal);
            for (int index = 0; index < _anchors.Length; index++)
            {
                var anchor = _anchors[index];
                if (string.Equals(anchor.Source, text, StringComparison.Ordinal))
                {
                    _targets[index] = anchor.Word >= 0 && anchor.Word < WordCount ? anchor.Word : -1;
                    continue;
                }
                if (!alignments.TryGetValue(anchor.Source ?? string.Empty, out var alignment))
                {
                    alignment = new SpeechWordAlignment(SpeechWordAlignment.Words(anchor.Source ?? string.Empty), words);
                    alignments.Add(anchor.Source ?? string.Empty, alignment);
                }
                _targets[index] = alignment.Map(anchor.Word, out reasons[index]);
            }
            WordFixes = Applied(reasons);
            Orphans = Orphaned(reasons);
        }

        internal string Text => _text;

        internal int WordCount { get; }

        internal IReadOnlyList<SpeechWordFix> WordFixes { get; }

        internal IReadOnlyList<SpeechFixOrphan> Orphans { get; }

        internal int TargetOf(int anchor) => _targets[anchor];

        internal bool Applies(int anchor) => _applied[anchor];

        internal bool SameValues(List<SpeechWordFix> edits)
        {
            if (edits.Count != WordFixes.Count) return false;
            for (int i = 0; i < edits.Count; i++)
            {
                var edit = edits[i];
                var fix = WordFixes[i];
                if (edit.Word != fix.Word || !edit.Shift.Equals(fix.Shift) || !edit.Amount.Equals(fix.Amount)) return false;
            }
            return true;
        }

        internal bool Matches(string text, IReadOnlyList<SpeechAnchoredFix> anchors)
        {
            if (!string.Equals(_text, text, StringComparison.Ordinal) || anchors.Count != _anchors.Length) return false;
            for (int index = 0; index < _anchors.Length; index++)
                if (!_anchors[index].Equals(anchors[index])) return false;
            return true;
        }

        private SpeechWordFix[] Applied(SpeechFixOrphanReason[] reasons)
        {
            var claims = new int[WordCount];
            foreach (int target in _targets)
                if (target >= 0) claims[target]++;
            var fixes = new List<SpeechWordFix>(_anchors.Length);
            for (int index = 0; index < _anchors.Length; index++)
            {
                int target = _targets[index];
                if (target < 0) continue;
                if (claims[target] > 1)
                {
                    reasons[index] = SpeechFixOrphanReason.WordShared;
                    continue;
                }
                _applied[index] = true;
                fixes.Add(new SpeechWordFix(target, _anchors[index].Shift, _anchors[index].Amount));
            }
            fixes.Sort((left, right) => left.Word.CompareTo(right.Word));
            return fixes.ToArray();
        }

        private SpeechFixOrphan[] Orphaned(SpeechFixOrphanReason[] reasons)
        {
            var orphans = new List<SpeechFixOrphan>();
            for (int index = 0; index < _anchors.Length; index++)
            {
                if (_applied[index]) continue;
                var anchor = _anchors[index];
                var source = SpeechWordAlignment.Words(anchor.Source ?? string.Empty);
                string word = anchor.Word >= 0 && anchor.Word < source.Length ? source[anchor.Word] : string.Empty;
                orphans.Add(new SpeechFixOrphan(index, word, reasons[index]));
            }
            return orphans.ToArray();
        }
    }
}
