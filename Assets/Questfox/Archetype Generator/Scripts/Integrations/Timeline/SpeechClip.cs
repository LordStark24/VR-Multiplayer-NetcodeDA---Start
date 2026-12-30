using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Serialization;
using UnityEngine.Timeline;

namespace QFS
{
    [Serializable]
    public sealed class SpeechClip : PlayableAsset, ITimelineClipAsset, ISerializationCallbackReceiver
    {
        [TextArea(2, 6)] public string Text = "Hello there!";
        public SpeechStyle Style;
        public SpeechPronunciations Pronunciations;
        public SpeechVoiceTiming VoiceTiming;
        [SerializeField] private List<SpeechAnchoredFix> _wordFixes = new List<SpeechAnchoredFix>();
        [SerializeField, HideInInspector, FormerlySerializedAs("WordFixes")] private List<SpeechWordFix> _numericWordFixes = new List<SpeechWordFix>();

        [NonSerialized] private readonly SpeechClipPreparation _preparation = new SpeechClipPreparation();
        [NonSerialized] private SpeechFixResolution _resolution;
        [NonSerialized] private SpeechTicket _ticket;
        [NonSerialized] private SpeechClipInputs _ticketInputs;
        [NonSerialized] private List<SpeechWordFix> _editable;
        [NonSerialized] private SpeechFixResolution _listed;

        internal static event Action<SpeechClip> Prepared;

        public ClipCaps clipCaps => ClipCaps.None;

        public override double duration => CurrentTicket.Duration;

        internal SpeechTicket CurrentTicket => _preparation.PublishedInputs != null && _preparation.PublishedInputs.Matches(this, _preparation.PublishedInputs.Speech)
            ? _preparation.Published : Ticket;

        public SpeechTicket Ticket
        {
            get
            {
                if (_ticketInputs == null || !_ticketInputs.Matches(this, null))
                {
                    var inputs = new SpeechClipInputs(this, null);
                    _ticket = SpeechTicket.Prepare(inputs.Text, inputs.Options);
                    _ticketInputs = inputs;
                }
                return _ticket;
            }
        }

        public List<SpeechWordFix> WordFixes
        {
            get
            {
                var resolution = Resolution;
                if (_listed == resolution) return _editable;
                _listed = resolution;
                _editable ??= new List<SpeechWordFix>();
                _editable.Clear();
                _editable.AddRange(resolution.WordFixes);
                return _editable;
            }
            set
            {
                _listed = Resolution;
                _editable = value ?? new List<SpeechWordFix>();
                ApplyListEdits();
            }
        }

        public IReadOnlyList<SpeechAnchoredFix> AnchoredFixes
        {
            get
            {
                ApplyListEdits();
                return _wordFixes;
            }
        }

        public IReadOnlyList<SpeechFixOrphan> Orphans => Resolution.Orphans;

        public int WordCount => Resolution.WordCount;

        internal SpeechFixResolution Resolution
        {
            get
            {
                ApplyListEdits();
                return _resolution != null && _resolution.Matches(Text, _wordFixes) ? _resolution : _resolution = new SpeechFixResolution(Text, _wordFixes);
            }
        }

        private void ApplyListEdits()
        {
            if (_listed == null || _listed.SameValues(_editable)) return;
            var fixes = new List<SpeechAnchoredFix>(_editable.Count + _listed.Orphans.Count);
            foreach (var orphan in _listed.Orphans) fixes.Add(_wordFixes[orphan.Fix]);
            foreach (var fix in _editable) fixes.Add(new SpeechAnchoredFix(_listed.Text, fix.Word, fix.Shift, fix.Amount));
            _wordFixes = fixes;
            _listed = null;
        }

        internal SpeechClipPreparation Preparation => _preparation;

        public void SetWordFix(int word, float shift, float amount)
        {
            var resolution = Resolution;
            if (word < 0 || word >= resolution.WordCount)
                throw new ArgumentOutOfRangeException(nameof(word), word, $"\"{Text}\" has {resolution.WordCount} words.");
            if (!float.IsFinite(shift)) throw new ArgumentOutOfRangeException(nameof(shift), shift, "A word fix shift must be finite.");
            if (!float.IsFinite(amount) || amount < 0f)
                throw new ArgumentOutOfRangeException(nameof(amount), amount, "A word fix amount must be finite and not negative.");
            var fixes = new List<SpeechAnchoredFix>(_wordFixes.Count + 1);
            for (int index = 0; index < _wordFixes.Count; index++)
            {
                int target = resolution.TargetOf(index);
                if (target == word) continue;
                fixes.Add(resolution.Applies(index) ? _wordFixes[index].At(Text, target) : _wordFixes[index]);
            }
            fixes.Add(new SpeechAnchoredFix(Text, word, shift, amount));
            _wordFixes = fixes;
            _listed = null;
        }

        public bool ClearWordFix(int word)
        {
            var resolution = Resolution;
            if (word < 0 || word >= resolution.WordCount) return false;
            int count = _wordFixes.Count;
            for (int index = count - 1; index >= 0; index--)
                if (resolution.TargetOf(index) == word) _wordFixes.RemoveAt(index);
            if (_wordFixes.Count == count) return false;
            _listed = null;
            return true;
        }

        public void RemoveAnchoredFix(int index)
        {
            ApplyListEdits();
            _wordFixes.RemoveAt(index);
            _listed = null;
        }

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner)
        {
            var playable = ScriptPlayable<SpeechClipBehaviour>.Create(graph);
            playable.GetBehaviour().Clip = this;
            return playable;
        }

        void ISerializationCallbackReceiver.OnBeforeSerialize() => ApplyListEdits();

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            _listed = null;
            foreach (var fix in _numericWordFixes) _wordFixes.Add(new SpeechAnchoredFix(Text, fix.Word, fix.Shift, fix.Amount));
            _numericWordFixes.Clear();
        }

        internal SpeechTicket TicketFor(CharacterSpeech speech, bool preview, out SpeechClipInputs inputs) => _preparation.For(this, speech, preview, out inputs);

        internal static void RaisePrepared(SpeechClip clip) => Prepared?.Invoke(clip);
    }
}
