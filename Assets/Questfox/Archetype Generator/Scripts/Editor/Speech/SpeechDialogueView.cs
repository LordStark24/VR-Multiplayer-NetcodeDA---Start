using System;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechDialogueView
    {
        internal const float Height = 120f;
        internal const float WordGap = .001f;
        private const float WordBand = 18f;
        private const float TagBand = 16f;
        private const float MinimumSpan = .25f;
        private const float MinimumRange = .02f;
        private const float DragThreshold = 3f;
        private const float WheelZoom = 1.25f;
        private const float FollowLead = .1f;
        private static readonly Color Background = new Color(0f, 0f, 0f, .28f);
        private static readonly Color WaveColor = new Color(.45f, .75f, 1f, .9f);
        private static readonly Color WordLine = new Color(1f, 1f, 1f, .3f);
        private static readonly Color MovedLine = new Color(1f, .6f, .2f, .95f);
        private static readonly Color SelectedFill = new Color(.3f, .6f, 1f, .22f);
        private static readonly Color RangeFill = new Color(1f, 1f, 1f, .12f);
        private static readonly Color TagColor = new Color(1f, .8f, .2f, .85f);
        private static readonly Color PlayheadColor = new Color(1f, .3f, .3f, 1f);

        private SpeechTicket _ticket;
        private float _length = MinimumSpan;
        private float _limit = MinimumSpan;
        private string[] _words = Array.Empty<string>();
        private float[] _wordWidths = Array.Empty<float>();
        private float[] _starts = Array.Empty<float>();
        private float[] _ends = Array.Empty<float>();
        private string[] _tags = Array.Empty<string>();
        private float[] _tagWidths = Array.Empty<float>();
        private float[] _tagTimes = Array.Empty<float>();
        private bool[] _retimed = Array.Empty<bool>();
        private float _zoom = 1f;
        private float _viewStart;
        private Gesture _gesture;
        private float _pressX;
        private float _pressTime;
        private float _dragTime;
        private bool _dragged;

        private enum Gesture
        {
            None,
            Scrub,
            Word,
            Range
        }

        internal int SelectedWord { get; private set; } = -1;

        internal float RangeStart { get; private set; }

        internal float RangeEnd { get; private set; }

        internal bool HasRange => RangeEnd - RangeStart >= MinimumRange;

        private float Span => _length / _zoom;

        internal string WordText(int word) => _words[word];

        internal void Show(SpeechTicket ticket, float limit, bool[] retimed)
        {
            _limit = limit;
            _retimed = retimed;
            _length = Math.Max(MinimumSpan, Math.Max(limit, ticket.Duration));
            _zoom = Mathf.Clamp(_zoom, 1f, MaxZoom);
            ClampView();
            if (ReferenceEquals(ticket, _ticket)) return;
            if (_ticket == null || _ticket.Clip != ticket.Clip || _ticket.Text != ticket.Text)
            {
                SelectedWord = -1;
                RangeStart = RangeEnd = 0f;
                _gesture = Gesture.None;
            }
            _ticket = ticket;
            int count = ticket.WordCount;
            _words = new string[count];
            _wordWidths = new float[count];
            _starts = new float[count];
            _ends = new float[count];
            for (int index = 0; index < count; index++)
            {
                var word = ticket.GetWord(index);
                _words[index] = ticket.Text.Substring(word.CharStart, word.CharLength);
                _wordWidths[index] = EditorStyles.miniLabel.CalcSize(new GUIContent(_words[index])).x;
                _starts[index] = word.Start;
                _ends[index] = word.End;
            }
            var tags = ticket.Evidence.Tags;
            _tags = new string[tags.Count];
            _tagWidths = new float[tags.Count];
            _tagTimes = new float[tags.Count];
            for (int index = 0; index < tags.Count; index++)
            {
                _tags[index] = "[" + tags[index] + "]";
                _tagWidths[index] = EditorStyles.miniLabel.CalcSize(new GUIContent(_tags[index])).x;
                _tagTimes[index] = tags[index].Time;
            }
            if (SelectedWord >= count) SelectedWord = -1;
        }

        internal float ClampWordStart(int word, float time)
        {
            float low = word > 0 ? _starts[word - 1] + WordGap : 0f;
            float high = (word + 1 < _starts.Length ? Math.Min(_starts[word + 1], _limit) : _limit) - WordGap;
            return Mathf.Clamp(time, low, Math.Max(low, high));
        }

        internal SpeechViewEdit Draw(Rect rect, SpeechWaveform waveform, float playhead, bool follow)
        {
            if (follow && _gesture == Gesture.None) Follow(playhead);
            var edit = Handle(rect);
            if (Event.current.type == EventType.Repaint) Paint(rect, waveform, playhead);
            return edit;
        }

        internal void DrawScrollbar()
        {
            using (new EditorGUI.DisabledScope(_zoom <= 1f))
                _viewStart = GUILayout.HorizontalScrollbar(_viewStart, Span, 0f, _length);
        }

        private float MaxZoom => Math.Max(1f, _length / MinimumSpan);

        private SpeechViewEdit Handle(Rect rect)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var current = Event.current;
            switch (current.GetTypeForControl(id))
            {
                case EventType.MouseDown when current.button == 0 && rect.Contains(current.mousePosition):
                    GUIUtility.hotControl = id;
                    current.Use();
                    return Press(rect, current);
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    current.Use();
                    return Drag(rect, current.mousePosition.x);
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    current.Use();
                    return Release();
                case EventType.ScrollWheel when rect.Contains(current.mousePosition):
                    Zoom(rect, current);
                    current.Use();
                    break;
            }
            return SpeechViewEdit.None;
        }

        private SpeechViewEdit Press(Rect rect, Event current)
        {
            _pressX = current.mousePosition.x;
            _pressTime = Mathf.Clamp(TimeAt(rect, _pressX), 0f, _length);
            _dragged = false;
            if (current.shift)
            {
                _gesture = Gesture.Range;
                RangeStart = RangeEnd = _pressTime;
                return SpeechViewEdit.SelectRange;
            }
            if (_words.Length == 0)
            {
                _gesture = Gesture.Scrub;
                return SpeechViewEdit.Seek(_pressTime);
            }
            SelectedWord = WordAt(_pressTime);
            if (current.mousePosition.y >= rect.y + WordBand)
            {
                _gesture = Gesture.Scrub;
                return SpeechViewEdit.Seek(_pressTime);
            }
            _gesture = Gesture.Word;
            _dragTime = _starts[SelectedWord];
            return SpeechViewEdit.Seek(_dragTime);
        }

        private SpeechViewEdit Drag(Rect rect, float x)
        {
            _dragged |= Math.Abs(x - _pressX) >= DragThreshold;
            float time = Mathf.Clamp(TimeAt(rect, x), 0f, _length);
            switch (_gesture)
            {
                case Gesture.Scrub:
                    return SpeechViewEdit.Seek(time);
                case Gesture.Word:
                    if (_dragged) _dragTime = ClampWordStart(SelectedWord, _starts[SelectedWord] + (x - _pressX) / rect.width * Span);
                    break;
                case Gesture.Range:
                    RangeStart = Math.Min(_pressTime, time);
                    RangeEnd = Math.Max(_pressTime, time);
                    break;
            }
            return SpeechViewEdit.None;
        }

        private SpeechViewEdit Release()
        {
            var gesture = _gesture;
            _gesture = Gesture.None;
            return gesture == Gesture.Word && _dragged ? SpeechViewEdit.MoveWord(SelectedWord, _dragTime) : SpeechViewEdit.None;
        }

        private void Zoom(Rect rect, Event current)
        {
            float pivot = TimeAt(rect, current.mousePosition.x);
            float share = (current.mousePosition.x - rect.x) / rect.width;
            _zoom = Mathf.Clamp(current.delta.y < 0f ? _zoom * WheelZoom : _zoom / WheelZoom, 1f, MaxZoom);
            _viewStart = pivot - share * Span;
            ClampView();
        }

        private void Follow(float playhead)
        {
            if (playhead >= _viewStart && playhead <= _viewStart + Span) return;
            _viewStart = playhead - Span * FollowLead;
            ClampView();
        }

        private void ClampView() => _viewStart = Mathf.Clamp(_viewStart, 0f, Math.Max(0f, _length - Span));

        private int WordAt(float time)
        {
            int word = 0;
            while (word + 1 < _starts.Length && _starts[word + 1] <= time) word++;
            return word;
        }

        private float StartOf(int word) => _gesture == Gesture.Word && _dragged && word == SelectedWord ? _dragTime : _starts[word];

        private float TimeAt(Rect rect, float x) => _viewStart + (x - rect.x) / rect.width * Span;

        private float XAt(Rect rect, float time) => rect.x + (time - _viewStart) / Span * rect.width;

        private void Paint(Rect rect, SpeechWaveform waveform, float playhead)
        {
            EditorGUI.DrawRect(rect, Background);
            var wave = new Rect(rect.x, rect.y + WordBand, rect.width, rect.height - WordBand - TagBand);
            waveform?.Draw(wave, _viewStart, _viewStart + Span, WaveColor);
            if (HasRange) Fill(rect, RangeStart, RangeEnd, RangeFill);
            if (SelectedWord >= 0) Fill(rect, StartOf(SelectedWord), Math.Max(StartOf(SelectedWord), _ends[SelectedWord]), SelectedFill);
            PaintWords(rect);
            PaintTags(rect);
            float x = XAt(rect, playhead);
            if (x >= rect.x && x <= rect.xMax) EditorGUI.DrawRect(new Rect(x - .5f, rect.y, 2f, rect.height), PlayheadColor);
        }

        private void Fill(Rect rect, float from, float to, Color color)
        {
            float left = Math.Max(rect.x, XAt(rect, from)), right = Math.Min(rect.xMax, XAt(rect, to));
            if (right > left) EditorGUI.DrawRect(new Rect(left, rect.y, right - left, rect.height), color);
        }

        private void PaintWords(Rect rect)
        {
            float limit = rect.xMax;
            for (int word = _words.Length - 1; word >= 0; word--)
            {
                float x = XAt(rect, StartOf(word));
                if (x > rect.xMax || x < rect.x)
                {
                    limit = Math.Min(limit, Math.Max(x, rect.x));
                    continue;
                }
                bool moved = _retimed[word];
                EditorGUI.DrawRect(new Rect(x, rect.y, moved ? 2f : 1f, rect.height - TagBand), moved ? MovedLine : WordLine);
                float room = limit - x - 2f;
                if (word == SelectedWord || room >= _wordWidths[word])
                    GUI.Label(new Rect(x + 2f, rect.y + 1f, Math.Min(_wordWidths[word] + 2f, rect.xMax - x - 2f), WordBand),
                        _words[word], word == SelectedWord ? EditorStyles.miniBoldLabel : EditorStyles.miniLabel);
                limit = x;
            }
        }

        private void PaintTags(Rect rect)
        {
            float limit = rect.xMax, top = rect.yMax - TagBand;
            for (int tag = _tags.Length - 1; tag >= 0; tag--)
            {
                float x = XAt(rect, _tagTimes[tag]);
                if (x > rect.xMax || x < rect.x) continue;
                EditorGUI.DrawRect(new Rect(x, top, 2f, TagBand), TagColor);
                if (limit - x - 3f >= _tagWidths[tag]) GUI.Label(new Rect(x + 3f, top, _tagWidths[tag], TagBand), _tags[tag], EditorStyles.miniLabel);
                limit = x;
            }
        }
    }
}
