using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("Archetype Generator/Character Speech")]
    [DisallowMultipleComponent]
    public sealed partial class CharacterSpeech : MonoBehaviour
    {
        private const float GestureHandover = .35f;

        public SpeechStyle Style;
        public SpeechPronunciations Pronunciations;
        public bool FaceLife = true;
        [Range(0f, 1f)] public float FaceLifeStrength = .6f;
        public int Seed;
        public SpeechLookTarget[] LookTargets = Array.Empty<SpeechLookTarget>();

        private readonly List<SpeechLine> _queue = new List<SpeechLine>();
        private CharacterFaceCapture _capture;
        private SpeechLine _current;
        private SpeechLine _releasing;
        private int _generation;
        private float _unscaledDelta;
        private bool _promoting;
        private bool _detaching;
        private readonly RecordedIdle _recordedIdle = new RecordedIdle();
        private SpeechLine _posedLine;
        private SpeechPose _shownPose;
        private SpeechPose _handover;
        private float _handoverTime = GestureHandover;
        private readonly List<(SpeechLine Line, Action<SpeechEnd> Listener)> _lateEnds = new List<(SpeechLine, Action<SpeechEnd>)>();
        private bool _tellingEnd;

        public SpeechLine Current => _current;

        public bool IsTalking => _current != null;

        public int Queued => _queue.Count;

        public CharacterFaceCapture Capture => _capture;

        internal SpeechStyle StyleOrNatural => Style != null ? Style : SpeechTicket.Natural;

        public SpeechLine Say(string text, SpeechOptions options = null)
        {
            var ticket = SpeechBarks.Prepare(text, StyleOf(options), options, PronunciationsOf(options));
            return Enqueue(new SpeechLine(this, ticket, options), options);
        }

        public SpeechLine Say(SpeechTicket ticket, SpeechOptions options = null)
        {
            if (ticket == null) throw new ArgumentNullException(nameof(ticket));
            var style = StyleOf(options);
            var pronunciations = PronunciationsOf(options);
            if (!ticket.Matches(style, options, pronunciations)) ticket = ticket.Reprepare(style, options, pronunciations);
            return Enqueue(new SpeechLine(this, ticket, options), options);
        }

        public SpeechLine Say(SpeechEvidence evidence, SpeechOptions options = null)
            => Enqueue(new SpeechLine(this, SpeechTicket.Prepare(evidence, StyleOf(options), options, PronunciationsOf(options)), options), options);

        public SpeechLine SayStreaming(SpeechOptions options = null)
        {
            var style = StyleOf(options);
            var settings = new SpeechCompileSettings(style != null ? style : SpeechTicket.Natural, options);
            return Enqueue(new SpeechLine(this, options, settings), options);
        }

        public SpeechLine Babble(float seconds, SpeechOptions options = null)
        {
            int seed = unchecked(Seed * 7919 + _generation + (options?.Seed ?? 0));
            return Say(SpeechBabble.Create(seconds, seed), options);
        }

        public SpeechLine Listen(AudioSource source, SpeechOptions options = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return Enqueue(new SpeechLine(this, source, options), options);
        }

        public SpeechLine Listen(SpeechOptions options = null)
        {
            var line = new SpeechLine(this, (AudioSource)null, options);
            return Enqueue(line, options);
        }

        public void StopTalking(bool hard = false)
        {
            ReplaceQueue(null, hard ? SpeechEnd.Cut : SpeechEnd.Stopped, hard);
        }

        internal int NextGeneration() => ++_generation;

        internal void OnLineEnded(SpeechLine line)
        {
            if (line != _current)
            {
                _queue.Remove(line);
                line.FinishRelease();
                return;
            }
            FinishRelease();
            if (!line.Released) _releasing = line;
            _current = null;
            Promote();
        }

        private void FinishRelease()
        {
            _releasing?.FinishRelease();
            _releasing = null;
        }

        internal SpeechPose SamplePose()
        {
            if (!FaceLife || FaceLifeStrength <= 0f) return new SpeechPose();
            var line = _current ?? _releasing;
            var pose = line != null ? line.SamplePose(Mathf.Clamp01(FaceLifeStrength)) : new SpeechPose();
            if (Application.isPlaying) HandOverGestures(line, ref pose);
            return pose;
        }

        // Raised arms and the sway belong to one line. When the next line starts or the line is cut, ease them over
        // from where they were instead of dropping them in one frame.
        private void HandOverGestures(SpeechLine line, ref SpeechPose pose)
        {
            if (line != _posedLine)
            {
                _posedLine = line;
                _handover = _shownPose;
                _handover.AddGestures(pose, -1f);
                _handoverTime = 0f;
            }
            if (_handoverTime < GestureHandover)
                pose.AddGestures(_handover, 1f - Mathf.SmoothStep(0f, 1f, _handoverTime / GestureHandover));
            _shownPose = pose;
        }

        // A character that is switched off ends every new line at once. "When this line ends, say the next one" would
        // then call itself without end, so a listener added to an ended line from inside another line's Ended is told
        // in the next Update, when the character is on.
        internal void TellEnd(SpeechLine line, Action<SpeechEnd> listeners, bool late)
        {
            if (listeners == null) return;
            if (late && _tellingEnd)
            {
                _lateEnds.Add((line, listeners));
                return;
            }
            bool nested = _tellingEnd;
            _tellingEnd = true;
            foreach (Action<SpeechEnd> listener in listeners.GetInvocationList())
            {
                try { listener(line.EndReason); }
                catch (Exception exception) { Debug.LogException(exception, this); }
            }
            _tellingEnd = nested;
        }

        internal void ForgetEnd(SpeechLine line, Action<SpeechEnd> listener) => _lateEnds.RemoveAll(late => late.Line == line && late.Listener == listener);

        private void TellLateEnds()
        {
            if (_lateEnds.Count == 0) return;
            var ends = _lateEnds.ToArray();
            _lateEnds.Clear();
            foreach (var end in ends) TellEnd(end.Line, end.Listener, false);
        }

        internal void Step(float scaledDelta, float unscaledDelta)
        {
            _unscaledDelta = unscaledDelta;
            _handoverTime += unscaledDelta;
            _current?.Update(scaledDelta, unscaledDelta);
            _current?.AdvanceStall(unscaledDelta);
            if (_releasing == null) return;
            _releasing.AdvanceRelease(unscaledDelta);
            if (_releasing.Released) _releasing = null;
        }

        internal void Bind()
        {
            var capture = GetComponentInParent<CharacterFaceCapture>(true);
            if (capture == null)
            {
                capture = gameObject.AddComponent<CharacterFaceCapture>();
                capture.EmotionMode = FaceCaptureEmotionMode.Combine;
            }
            if (capture.Speech != null && capture.Speech != this)
                throw new InvalidOperationException("A captured character can have only one active Character Speech.");
            if (_capture != null && _capture.Speech == this) _capture.Speech = null;
            _capture = capture;
            _capture.Speech = this;
        }

        internal void PreviewFrame()
        {
            if (_capture == null)
            {
                if (GetComponentInParent<CharacterFaceCapture>(true) == null) return;
                Bind();
            }
            _capture.Assembly?.RunFacialFrame(Time.realtimeSinceStartup, 1f / 60f);
        }

        private void OnEnable()
        {
            _detaching = false;
            Bind();
        }

        private void OnDisable() => Detach();

        internal void Detach()
        {
            _detaching = true;
            if (_capture != null && _capture.Speech == this) _capture.Speech = null;
            _capture = null;
            StopTalking(true);
            _published = null;
            _grant = 1f;
            _posedLine = null;
            _shownPose = default;
            _handoverTime = GestureHandover;
        }

        internal bool DirectsRecordedIdle => _current != null && _current.IsRecorded && FaceLife && FaceLifeStrength > 0f;

        private void Update()
        {
            TellLateEnds();
            Step(Time.deltaTime, Time.unscaledDeltaTime);
            if (DirectsRecordedIdle && _capture != null && _capture.Assembly != null)
                _recordedIdle.Follow(_capture.Assembly.Rig, _current);
            else _recordedIdle.Release();
        }

        private SpeechLine Enqueue(SpeechLine line, SpeechOptions options)
        {
            if (_detaching)
            {
                line.End(SpeechEnd.Cancelled, true);
                return line;
            }
            if (options != null && options.Arrival == SpeechArrival.Interrupt)
                ReplaceQueue(line, SpeechEnd.Interrupted, options.HardCut);
            else _queue.Add(line);
            if (_current == null) Promote();
            return line;
        }

        private void Promote()
        {
            if (_promoting) return;
            _promoting = true;
            try
            {
                while (_current == null && _queue.Count > 0)
                {
                    _current = _queue[0];
                    _queue.RemoveAt(0);
                    _current.Start();
                }
            }
            finally { _promoting = false; }
        }

        private void ReplaceQueue(SpeechLine replacement, SpeechEnd reason, bool hard)
        {
            var cancelled = _queue.ToArray();
            _queue.Clear();
            if (replacement != null) _queue.Add(replacement);
            if (hard) FinishRelease();
            _current?.End(reason, hard);
            foreach (var queued in cancelled) queued.End(SpeechEnd.Cancelled, true);
        }

        private SpeechStyle StyleOf(SpeechOptions options) => options?.Style != null ? options.Style : Style;

        private SpeechPronunciations PronunciationsOf(SpeechOptions options) => options?.Pronunciations != null ? options.Pronunciations : Pronunciations;
    }
}
