using System;
using System.Collections.Generic;

namespace QFS
{
    public sealed partial class SpeechLine
    {
        private const float PhraseGap = .2f;
        private const string PhrasePunctuation = ",;:.!?\n\u2014\u2026\u3001\u3002\uFF01\uFF0C\uFF1F\u060C\u061F";

        private readonly SpeechTextMap _map;
        private readonly List<WordCue> _wordCues = new List<WordCue>();
        private readonly List<SoundCue> _syllables = new List<SoundCue>();
        private readonly List<SoundCue> _blips = new List<SoundCue>();
        private int _syncedSegments;
        private int _syncedTags;
        private int _syncedAccents;
        private int _displayedWords;
        private int _phrases;
        private bool _phraseBreak = true;
        private int _nextSyllable;
        private int _nextBlip;
        private int _charactersReached;
        private float _eventsThrough = -1f;

        internal void ResetEvents()
        {
            _nextTag = 0;
            _nextWord = 0;
            _nextAccent = 0;
            _nextSyllable = 0;
            _nextBlip = 0;
            _wordCues.Clear();
            _syllables.Clear();
            _blips.Clear();
            _syncedSegments = 0;
            _syncedTags = 0;
            _syncedAccents = 0;
            _displayedWords = 0;
            _phrases = 0;
            _phraseBreak = true;
            _charactersReached = 0;
            _eventsThrough = -1f;
            _map.Reset();
        }

        private int ShownCharactersAt(float time)
        {
            SyncEvents();
            int shown = _map.ToShown(SpokenCharactersAt(time));
            return FollowsReveal && shown > _revealed ? _map.RevealBoundary(_revealed) : shown;
        }

        private void FireEventsTo(float time)
        {
            SyncEvents();
            _eventsThrough = Math.Max(_eventsThrough, time);
            while (IsAt(time))
            {
                var evidence = _evidence;
                float tagTime = _nextTag < evidence.Tags.Count ? evidence.Tags[_nextTag].Time : float.PositiveInfinity;
                bool available = _nextWord < _wordCues.Count && (!FollowsReveal || _wordCues[_nextWord].CharEnd <= _revealed);
                float wordTime = available ? evidence.Words[_nextWord].Start : float.PositiveInfinity;
                float accentTime = _nextAccent < evidence.Accents.Count ? evidence.Accents[_nextAccent].Time : float.PositiveInfinity;
                float syllableTime = TimeOf(_syllables, _nextSyllable);
                float blipTime = TimeOf(_blips, _nextBlip);
                float next = Math.Min(Math.Min(tagTime, wordTime), Math.Min(Math.Min(syllableTime, blipTime), accentTime));
                if (next > time) break;
                if (tagTime == next) FireTag(evidence.Tags[_nextTag++]);
                else if (wordTime == next) FireWord(_nextWord++, time);
                else if (syllableTime == next) FireSyllable(_nextSyllable++);
                else if (blipTime == next) FireBlip(_nextBlip++);
                else FireAccent(evidence.Accents[_nextAccent++]);
            }
            if (IsAt(time)) FireCharacters(time);
        }

        private void SkipEventsThrough(float time)
        {
            SyncEvents();
            SkipCursorsThrough(time, true);
            _eventsThrough = Math.Max(_eventsThrough, time);
            _charactersReached = Math.Max(_charactersReached, ShownCharactersAt(time));
        }

        private void SkipCursorsThrough(float time, bool inclusive)
        {
            var evidence = _evidence;
            bool Passed(float at) => at < time || inclusive && at == time;
            while (_nextTag < evidence.Tags.Count && Passed(evidence.Tags[_nextTag].Time)) _nextTag++;
            while (_nextWord < _wordCues.Count && Passed(evidence.Words[_nextWord].Start)) _nextWord++;
            while (_nextAccent < evidence.Accents.Count && Passed(evidence.Accents[_nextAccent].Time)) _nextAccent++;
            while (_nextSyllable < _syllables.Count && Passed(_syllables[_nextSyllable].Time)) _nextSyllable++;
            while (_nextBlip < _blips.Count && Passed(_blips[_nextBlip].Time)) _nextBlip++;
        }

        private bool IsAt(float time) => !IsEnded && Time == time;

        private void SyncEvents()
        {
            var evidence = _evidence;
            var segments = evidence.Segments;
            bool known = _wordCues.Count == evidence.Words.Count && _syncedSegments == segments.Count
                && _syncedTags == evidence.Tags.Count && _syncedAccents == evidence.Accents.Count;
            _map.Follow(evidence.Text);
            if (known) return;
            for (int index = _wordCues.Count; index < evidence.Words.Count; index++) _wordCues.Add(CueFor(evidence, index));
            for (; _syncedSegments < segments.Count; _syncedSegments++) AddSound(segments[_syncedSegments]);
            for (; _syncedTags < evidence.Tags.Count; _syncedTags++)
            {
                var tag = evidence.Tags[_syncedTags];
                if (tag.Name == "look" || tag.Name == "glance" || tag.Name == "eyesonly" || tag.Name == "lean" || tag.Name == "look_away")
                    (_directions ??= new SpeechDirections()).Add(tag);
                else if (SpeechBodyTags.Accepts(tag)) (_body ??= new SpeechBodyCues(IsStreaming)).Add(tag);
                else SpeechGestures.Collect(tag, ref _gestures);
            }
            _syncedAccents = evidence.Accents.Count;
            SkipCursorsThrough(_eventsThrough, false);
        }

        private WordCue CueFor(SpeechEvidence evidence, int index)
        {
            var word = evidence.Words[index];
            if (index > 0 && Breaks(evidence, evidence.Words[index - 1], word)) _phraseBreak = true;
            _map.ShownRange(word.CharStart, word.CharEnd, out int start, out int end);
            if (end <= start) return new WordCue(-1, -1, start, end, false, false);
            int last = _wordCues.Count - 1;
            while (last >= 0 && _wordCues[last].Ordinal < 0) last--;
            if (last >= 0 && _wordCues[last].CharStart == start && _wordCues[last].CharEnd == end)
            {
                _phraseBreak = false;
                return new WordCue(_wordCues[last].Ordinal, _wordCues[last].Phrase, start, end, false, true);
            }
            bool phrase = _phraseBreak || _phrases == 0;
            if (phrase) _phrases++;
            _phraseBreak = false;
            return new WordCue(_displayedWords++, _phrases - 1, start, end, phrase, false);
        }

        private static bool Breaks(SpeechEvidence evidence, SpeechWord previous, SpeechWord word)
        {
            if (word.Start - previous.End >= PhraseGap) return true;
            string text = evidence.Text;
            for (int index = previous.CharEnd; index < word.CharStart; index++)
                if (PhrasePunctuation.IndexOf(text[index]) >= 0) return true;
            return false;
        }

        private void AddSound(SpeechSegment segment)
        {
            if (segment.Held) return;
            if (segment.Kind == SpeechSegmentKind.Blip)
                Insert(_blips, new SoundCue(segment.Centre, segment, -1), _nextBlip);
            else if (segment.Kind == SpeechSegmentKind.Phone && SpeechPhones.Vowel[segment.Phone])
                Insert(_syllables, new SoundCue(segment.Start, segment, segment.Word >= 0 && segment.Word < _wordCues.Count ? _wordCues[segment.Word].Ordinal : -1), _nextSyllable);
        }

        private int SpokenCharactersAt(float time)
        {
            var evidence = _evidence;
            if (evidence.IsClosed && time >= evidence.End) return evidence.Text.Length;
            var words = evidence.Words;
            int low = 0, high = words.Count - 1, current = -1;
            while (low <= high)
            {
                int middle = (low + high) >> 1;
                if (words[middle].Start <= time)
                {
                    current = middle;
                    low = middle + 1;
                }
                else high = middle - 1;
            }
            if (current < 0) return 0;
            var word = words[current];
            if (time < word.End) return word.CharStart + (int)((word.CharEnd - word.CharStart) * ((time - word.Start) / (word.End - word.Start)));
            int limit = current + 1 < words.Count ? words[current + 1].CharStart : evidence.IsClosed ? evidence.Text.Length : _map.StableLength;
            return PunctuationEnd(evidence.Text, word.CharEnd, limit);
        }

        private static int PunctuationEnd(string text, int index, int limit)
        {
            while (index < limit && !char.IsWhiteSpace(text[index]) && !SpeechTextFrontEnd.IsWordCharacter(text, index)) index = SpeechGraphemes.Next(text, index);
            return Math.Min(index, limit);
        }

        private void FireTag(SpeechTag tag)
        {
            var shown = tag.Position >= 0 ? new SpeechTag(tag.Name, tag.Argument, _map.TagPosition(tag), tag.Time) : tag;
            TagReached?.Invoke(shown);
        }

        private void FireWord(int index, float time)
        {
            var cue = _wordCues[index];
            if (cue.Ordinal < 0 || cue.Continues) return;
            if (cue.StartsPhrase) PhraseStarted?.Invoke(PhraseFrom(index));
            if (!IsAt(time)) return;
            var words = _evidence.Words;
            float end = words[index].End;
            for (int next = index + 1; next < _wordCues.Count && _wordCues[next].Continues; next++) end = Math.Max(end, words[next].End);
            WordStarted?.Invoke(new SpeechWordSpan(cue.Ordinal, cue.CharStart, cue.CharEnd - cue.CharStart, words[index].Start, end));
        }

        private SpeechPhraseSpan PhraseFrom(int index)
        {
            var words = _evidence.Words;
            var cue = _wordCues[index];
            int last = index;
            float end = words[index].End;
            for (int next = index + 1; next < _wordCues.Count && !_wordCues[next].StartsPhrase; next++)
            {
                if (_wordCues[next].Ordinal >= 0) last = next;
                end = Math.Max(end, words[next].End);
            }
            return new SpeechPhraseSpan(cue.Phrase, cue.CharStart, _wordCues[last].CharEnd - cue.CharStart, words[index].Start, end);
        }

        private void FireSyllable(int index)
        {
            var cue = _syllables[index];
            SyllableStarted?.Invoke(new SpeechSyllable(index, cue.Word, cue.Stress, cue.Start, cue.End));
        }

        private void FireBlip(int index)
        {
            var cue = _blips[index];
            BlipReached?.Invoke(new SpeechBlip(index, cue.Time, cue.End - cue.Start, cue.Amount));
        }

        private void FireAccent(SpeechAccent accent)
        {
            AccentReached?.Invoke(accent);
        }

        private void FireCharacters(float time)
        {
            int shown = ShownCharactersAt(time);
            if (shown <= _charactersReached) return;
            var range = new SpeechCharacterRange(_charactersReached, shown - _charactersReached);
            _charactersReached = shown;
            CharactersReached?.Invoke(range);
        }

        private static void Insert(List<SoundCue> cues, SoundCue cue, int cursor)
        {
            int index = cues.Count;
            while (index > cursor && cues[index - 1].Time > cue.Time) index--;
            cues.Insert(index, cue);
        }

        private static float TimeOf(List<SoundCue> cues, int cursor) => cursor < cues.Count ? cues[cursor].Time : float.PositiveInfinity;

        private readonly struct WordCue
        {
            internal readonly int Ordinal;
            internal readonly int Phrase;
            internal readonly int CharStart;
            internal readonly int CharEnd;
            internal readonly bool StartsPhrase;
            internal readonly bool Continues;

            internal WordCue(int ordinal, int phrase, int charStart, int charEnd, bool startsPhrase, bool continues)
            {
                Ordinal = ordinal;
                Phrase = phrase;
                CharStart = charStart;
                CharEnd = charEnd;
                StartsPhrase = startsPhrase;
                Continues = continues;
            }
        }

        private readonly struct SoundCue
        {
            internal readonly float Time;
            internal readonly float Start;
            internal readonly float End;
            internal readonly float Amount;
            internal readonly int Stress;
            internal readonly int Word;

            internal SoundCue(float time, SpeechSegment segment, int word)
            {
                Time = time;
                Start = segment.Start;
                End = segment.End;
                Amount = segment.Amount;
                Stress = segment.Stress;
                Word = word;
            }
        }
    }
}
