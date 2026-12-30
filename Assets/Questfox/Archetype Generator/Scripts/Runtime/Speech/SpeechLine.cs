using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public sealed partial class SpeechLine
    {
        internal const float FadeIn = .08f;
        private const float FadeOut = .15f;
        private const float MaxFollowStep = .25f;
        private const float RetainedHistory = 2f;
        private const float FollowRate = 4f;
        public const float MaxStreamLead = 120f;
        public const int MaxStreamCharacters = 65536;
        public const int MaxStreamMarks = 65536;

        private readonly CharacterSpeech _owner;
        private readonly SpeechOptions _options;
        private readonly SpeechCompileSettings _settings;
        private SpeechEvidence _evidence;
        private SpeechPerformance _performance;
        private readonly SpeechAudioLevels _levels;
        private readonly string _shown;
        private List<SpeechTag> _rawTags;
        private readonly List<SpeechTag> _parsedTags;
        private int _streamCharacters;
        private string _pending = string.Empty;
        private int _nextTag;
        private int _nextWord;
        private int _nextAccent;
        private int _revealed = int.MaxValue;
        private float _hurry = 1f;
        private float _releaseElapsed;
        private float _stall;
        private float _listenJaw;
        private float _listenCrossings;
        private bool _played;
        private float _heard = -1f;
        private float _audioStep;
        private bool _hard;
        private bool _paused;
        private bool _pausedSource;
        private SpeechLineState _beforePause;
        private Action<SpeechEnd> _ended;
        private float _presentedThrough = -1f;
        private SpeechDirections _directions;
        private SpeechGestures _gestures;
        private SpeechBodyCues _body;
        internal float Singing => SingingAt(Time);

        internal SpeechLine(CharacterSpeech owner, SpeechTicket ticket, SpeechOptions options)
        {
            _owner = owner;
            _options = options?.Clone();
            _settings = ticket.Settings;
            _evidence = ticket.Evidence;
            _performance = ticket.Performance;
            _shown = ticket.Text;
            _map = ticket.TextMap;
            IsRecorded = ticket.Clip != null;
            TimingSource = ticket.TimingSource;
            SyncEvents();
            Generation = owner.NextGeneration();
        }

        internal SpeechLine(CharacterSpeech owner, SpeechOptions options, SpeechCompileSettings settings)
        {
            _owner = owner;
            _options = options?.Clone();
            _settings = settings;
            _evidence = new SpeechEvidence();
            _performance = new SpeechPerformance();
            _rawTags = new List<SpeechTag>();
            _parsedTags = new List<SpeechTag>();
            SpeechTags.Merge(_rawTags, _options?.Tags);
            _map = new SpeechTextMap();
            IsStreaming = true;
            Generation = owner.NextGeneration();
        }

        internal SpeechLine(CharacterSpeech owner, AudioSource source, SpeechOptions options)
        {
            _owner = owner;
            _options = options?.Clone();
            _evidence = new SpeechEvidence();
            _performance = new SpeechPerformance();
            _map = new SpeechTextMap();
            Listening = source;
            IsListening = true;
            Generation = owner.NextGeneration();
            if (source == null) _levels = new SpeechAudioLevels();
            else if (SpeechAudioTap.Supported) _levels = SpeechAudioTap.Lease(source)?.Levels;
        }

        public event Action<SpeechTag> TagReached;

        public event Action<SpeechWordSpan> WordStarted;

        public event Action<SpeechPhraseSpan> PhraseStarted;

        public event Action<SpeechSyllable> SyllableStarted;

        public event Action<SpeechBlip> BlipReached;

        public event Action<SpeechAccent> AccentReached;

        public event Action<SpeechCharacterRange> CharactersReached;

        public event Action<SpeechEnd> Ended
        {
            add
            {
                if (IsEnded) _owner.TellEnd(this, value, true);
                else _ended += value;
            }
            remove
            {
                _ended -= value;
                _owner.ForgetEnd(this, value);
            }
        }

        public int Generation { get; }

        public SpeechLineState State { get; private set; } = SpeechLineState.Queued;

        public SpeechEnd EndReason { get; private set; }

        public float Time { get; private set; }

        public float Duration => _evidence.IsClosed ? _evidence.End : float.PositiveInfinity;

        public string Text => _shown ?? _evidence.Text;

        public int CharactersSpoken => ShownCharactersAt(Time);

        public bool IsStreaming { get; }

        public float EarliestSeekTime => _performance.Origin / SpeechPerformance.Fps;

        public float BufferedUntil => _evidence.IsClosed ? _evidence.End : _evidence.Cursor;

        public AudioSource Listening { get; }

        internal bool IsListening { get; }
        internal bool IsRecorded { get; }

        public SpeechPublication Publication => _owner.PublicationOf(this);

        public SpeechReadiness Readiness => _owner.Readiness;

        public int ContactConflicts => _performance.Conflicts;

        public bool TimingEstimated => _evidence.TimingEstimated;

        public SpeechTimingSource TimingSource { get; }

        internal SpeechClock Clock => _options?.Clock ?? SpeechClock.GameTime;

        internal bool IsEnded => State == SpeechLineState.Ended;

        internal SpeechPerformance Performance => _performance;

        internal SpeechPresentation Presentation;

        internal SpeechStyle Style => _options?.Style;

        internal SpeechEvidence Evidence => _evidence;

        internal bool OwnsTransport => !IsListening && (Clock == SpeechClock.GameTime || Clock == SpeechClock.UnscaledTime || Clock == SpeechClock.Manual);

        internal bool Released => IsEnded && (_hard || _releaseElapsed >= FadeOut);

        private bool IsMoving => State == SpeechLineState.Speaking || State == SpeechLineState.Waiting;

        private int ShownLength => Text.Length;

        private bool FollowsReveal => OwnsTransport && _options?.FollowReveal == true && _revealed < ShownLength;

        public bool Pause()
        {
            if (IsEnded || State == SpeechLineState.Queued || _paused) return false;
            PausePlayingSource();
            _paused = true;
            _beforePause = State;
            State = SpeechLineState.Paused;
            return true;
        }

        public bool Resume()
        {
            if (IsEnded || !_paused) return false;
            ReleaseAudioPause();
            _paused = false;
            State = _beforePause;
            return true;
        }

        private AudioSource TransportSource => IsListening ? Listening : Clock == SpeechClock.Audio ? _options.Audio : null;

        private void PausePlayingSource()
        {
            var source = TransportSource;
            if (source == null || !source.isPlaying) return;
            source.Pause();
            _pausedSource = true;
            _played = true;
        }

        private void ReleaseAudioPause()
        {
            if (!_pausedSource) return;
            var source = TransportSource;
            if (source != null) source.UnPause();
            _pausedSource = false;
        }

        public bool Hurry(float factor)
        {
            if (!OwnsTransport || IsEnded || !float.IsFinite(factor) || factor <= 0f) return false;
            _hurry = factor;
            return true;
        }

        public bool Seek(float time)
        {
            if (!OwnsTransport || IsEnded || State == SpeechLineState.Queued || !float.IsFinite(time)
                || time < EarliestSeekTime || time > BufferedUntil) return false;
            Jump(time);
            return true;
        }

        public bool Advance(float seconds)
        {
            if (Clock != SpeechClock.Manual || IsListening || !IsMoving || !float.IsFinite(seconds) || seconds < 0f) return false;
            Move(seconds);
            return true;
        }

        public void Reveal(int characters) => _revealed = Math.Max(0, characters);

        public void ShowFull() => _revealed = int.MaxValue;

        public void Stop() => End(SpeechEnd.Stopped, false);

        public void Cut() => End(SpeechEnd.Cut, true);

        public void Discontinuity()
        {
            RequireOpen();
            _evidence = new SpeechEvidence();
            _performance = new SpeechPerformance();
            _pending = string.Empty;
            _streamCharacters = 0;
            _rawTags.Clear();
            _parsedTags.Clear();
            SpeechTags.Merge(_rawTags, _options?.Tags);
            ResetEvents();
            _directions = null;
            _body = null;
            _gestures = null;
            Presentation = new SpeechPresentation();
            _presentedThrough = -1f;
            Time = 0f;
            _stall = 0f;
            _played = false;
            _heard = -1f;
            if (_revealed != int.MaxValue) _revealed = 0;
            if (IsMoving) State = SpeechLineState.Waiting;
        }

        public void AppendText(string chunk)
        {
            if (!TryAppendText(chunk)) throw StreamFull();
        }

        public bool TryAppendText(string chunk)
        {
            RequireOpen();
            if (string.IsNullOrEmpty(chunk)) return true;
            if (chunk.Length > MaxStreamCharacters - _streamCharacters || !Feed(chunk, false)) return false;
            _streamCharacters += chunk.Length;
            Recompile();
            return true;
        }

        public void Append(SpeechEvidence piece)
        {
            if (!TryAppend(piece)) throw StreamFull();
        }

        public bool TryAppend(SpeechEvidence piece)
        {
            if (piece == null) throw new ArgumentNullException(nameof(piece));
            RequireOpen();
            if (_pending.Length > 0 || _evidence.CharCursor < _evidence.Text.Length)
                throw new InvalidOperationException("Finish the appended text's last word before appending timed evidence.");
            if (piece.Text.Length > MaxStreamCharacters - _streamCharacters || piece.MarkCount > MaxStreamMarks - _evidence.MarkCount
                || piece.Cursor > Time + MaxStreamLead) return false;
            var timed = piece.Copy();
            SpeechWordMarks.Voice(timed, _settings, ProjectTable());
            if (_eventsThrough >= 0f)
            {
                timed.Tags.RemoveAll(tag => tag.Time < _eventsThrough);
                timed.Accents.RemoveAll(accent => accent.Time < _eventsThrough);
            }
            if (timed.MarkCount > MaxStreamMarks - _evidence.MarkCount || timed.KnownEnd > Time + MaxStreamLead) return false;
            _evidence.Extend(timed);
            _streamCharacters += timed.Text.Length;
            Recompile();
            return true;
        }

        private static InvalidOperationException StreamFull() => new InvalidOperationException(
            "Speech buffer full. Wait for playback or split the line at a sentence boundary. Use TryAppend or TryAppendText for backpressure.");

        public void PushAudio(ReadOnlySpan<float> samples, int channels)
        {
            if (!IsListening || !ReferenceEquals(Listening, null)) throw new InvalidOperationException("Only lines started with Listen() without an AudioSource accept pushed audio.");
            if (channels <= 0 || samples.Length % channels != 0) throw new ArgumentException("Supply complete interleaved audio frames.", nameof(channels));
            _levels.Push(samples, channels);
        }

        public void Close()
        {
            if (!IsStreaming || _evidence.IsClosed || IsEnded) return;
            if (!Feed(string.Empty, true)) throw StreamFull();
            _evidence.Close();
            Recompile();
        }

        internal void Start()
        {
            if (State != SpeechLineState.Queued) return;
            State = SpeechLineState.Speaking;
            if (IsListening && _levels == null) End(SpeechEnd.Unsupported, true);
        }

        internal void Update(float scaledDelta, float unscaledDelta)
        {
            if (IsEnded || State == SpeechLineState.Queued) return;
            if (_paused)
            {
                PausePlayingSource();
                return;
            }
            if (IsListening)
            {
                if (!ReferenceEquals(Listening, null)) FollowAudio(Listening, unscaledDelta);
                else Time += Clock == SpeechClock.GameTime ? scaledDelta : unscaledDelta;
                return;
            }
            switch (Clock)
            {
                case SpeechClock.GameTime: Move(scaledDelta); break;
                case SpeechClock.UnscaledTime: Move(unscaledDelta); break;
                case SpeechClock.Audio: FollowAudio(_options.Audio, unscaledDelta); break;
            }
        }

        internal void AdvanceStall(float seconds)
        {
            if (State == SpeechLineState.Paused) return;
            bool stalled = State == SpeechLineState.Waiting;
            _stall = stalled ? Mathf.Min(1f, _stall + seconds / FadeOut) : Mathf.Max(0f, _stall - seconds / FadeIn);
        }

        internal void End(SpeechEnd reason, bool hard)
        {
            if (IsEnded) return;
            State = SpeechLineState.Ended;
            EndReason = reason;
            _hard = hard;
            ReleaseAudioPause();
            var notify = _ended;
            _ended = null;
            _owner.OnLineEnded(this);
            _owner.TellEnd(this, notify, false);
        }

        internal static float Onset(float time, SpeechContactKind contact) => contact == SpeechContactKind.None ? Mathf.Clamp01(time / FadeIn) : 1f;

        internal float Engagement(SpeechContactKind contact = SpeechContactKind.None)
        {
            if (State == SpeechLineState.Queued) return 0f;
            float fadeIn = (IsListening ? 1f : Onset(Time, contact)) * (1f - _stall);
            if (!IsEnded) return fadeIn;
            if (_hard) return 0f;
            return fadeIn * Mathf.Clamp01(1f - _releaseElapsed / FadeOut);
        }

        internal void AdvanceRelease(float seconds) => _releaseElapsed += seconds;

        internal void FinishRelease() => _releaseElapsed = FadeOut;

        internal SpeechContactKind Sample(float time, float[] channels, float deltaTime)
        {
            if (!IsListening) return _performance.Sample(time, channels);
            Array.Clear(channels, 0, SpeechPerformance.Channels);
            if (_levels == null) return SpeechContactKind.None;
            if (State != SpeechLineState.Paused && !IsEnded)
            {
                float level = _levels.Level(out _listenCrossings);
                float decibels = 20f * Mathf.Log10(level + 1e-6f);
                float target = Mathf.Clamp01((decibels + 50f) / 35f) * .7f;
                float rate = target > _listenJaw ? 30f : 12f;
                _listenJaw = Mathf.MoveTowards(_listenJaw, target, rate * Mathf.Max(deltaTime, 1e-3f));
            }
            float brightness = Mathf.Clamp01(_listenCrossings * 8f);
            channels[SpeechPerformance.Jaw] = _listenJaw;
            channels[(int)FaceCaptureViseme.Aa] = _listenJaw * (1f - brightness) * .6f;
            channels[(int)FaceCaptureViseme.E] = _listenJaw * brightness * .6f;
            return SpeechContactKind.None;
        }

        private void Move(float delta)
        {
            float limit = Mathf.Max(Time, Limit());
            float next = Time + delta * _hurry;
            State = next > limit && !Finished(limit) ? SpeechLineState.Waiting : SpeechLineState.Speaking;
            Reach(Mathf.Min(next, limit));
        }

        private float Limit()
        {
            float limit = _evidence.IsClosed ? _evidence.End : _evidence.Cursor;
            if (!FollowsReveal) return limit;
            return Mathf.Min(limit, _evidence.TimeOfCharacters(_map.ToSpoken(_revealed)));
        }

        private bool Finished(float limit) => _evidence.IsClosed && limit >= _evidence.End;

        internal void AudioStarted() => _played = true;

        private void FollowAudio(AudioSource source, float unscaledDelta)
        {
            if (source == null || source.clip != null && source.clip.loadState == AudioDataLoadState.Failed)
            {
                End(SpeechEnd.Cancelled, false);
                return;
            }
            if (source.isPlaying)
            {
                _played = true;
                State = SpeechLineState.Speaking;
                Follow(Smooth(source, unscaledDelta));
            }
            else if (!_played || source.clip != null && source.clip.loadState == AudioDataLoadState.Loading)
            {
                if (!IsListening || source.clip != null) State = SpeechLineState.Waiting;
            }
            else if (source.timeSamples == 0 || source.clip != null && (source.timeSamples >= source.clip.samples - 1 || PlayedOut(source))) End(SpeechEnd.Completed, false);
            else State = SpeechLineState.Paused;
        }

        // Unity reports a playing sound's position in steps of one audio buffer (about 21 ms), so a line that copies it
        // stands still in some frames and doubles its step in others. Run on the frame's own time instead, eased
        // towards the reported position and never more than one buffer away from it.
        private float Smooth(AudioSource source, float unscaledDelta)
        {
            float last = _heard, heard = source.clip != null ? source.timeSamples / (float)source.clip.frequency : source.time;
            _heard = heard;
            if (last < 0f || heard < last || heard > Time + MaxFollowStep || source.pitch <= 0f)
            {
                AudioSettings.GetDSPBufferSize(out int buffer, out _);
                _audioStep = buffer / (float)Mathf.Max(1, AudioSettings.outputSampleRate);
                return heard;
            }
            if (heard <= 0f) return Time;
            // A frame-by-frame recording advances the sound by the capture step, however long the frame took to render.
            float delta = UnityEngine.Time.captureDeltaTime > 0f ? UnityEngine.Time.captureDeltaTime : unscaledDelta;
            float time = Time + delta * source.pitch, step = Mathf.Max(_audioStep * source.pitch, heard - last);
            time = Mathf.Lerp(heard, time, Mathf.Exp(-FollowRate * delta));
            time = Mathf.Clamp(time, heard - step, heard + _audioStep * source.pitch);
            if (source.clip != null) time = Mathf.Min(time, source.clip.length);
            if (IsStreaming && !_evidence.IsClosed && heard <= BufferedUntil) time = Mathf.Min(time, BufferedUntil);
            return Mathf.Max(Time, time);
        }

        // A source that was moved while playing can report that position again after its clip ended,
        // which would pass for a pause. A paused source stands where it was last heard.
        private bool PlayedOut(AudioSource source) =>
            LastHeard >= source.clip.length - MaxFollowStep && source.timeSamples / (float)source.clip.frequency < LastHeard;

        private float LastHeard => _heard >= 0f ? _heard : Time;

        private void Follow(float time)
        {
            if (IsStreaming && (time < EarliestSeekTime || !_evidence.IsClosed && time > BufferedUntil))
            {
                State = SpeechLineState.Waiting;
                return;
            }
            bool discontinuous = time < Time - 1e-4f || time > Time + MaxFollowStep;
            // A frame that took long carries the sound along; the body and the events then move on with it. Anything else is a seek.
            if (discontinuous) Jump(time, time < Time || time > Time + MaxFollowStep + UnityEngine.Time.unscaledDeltaTime);
            else Reach(time);
        }

        // Changes when the line was moved to another moment, so the synchronized idle moves with it instead of blending.
        internal int Jumps { get; private set; }

        internal void Jump(float time, bool cut = true)
        {
            if (cut) Jumps++;
            _heard = -1f;
            Presentation = new SpeechPresentation();
            _stall = 0f;
            Time = Mathf.Max(0f, time);
            _presentedThrough = Mathf.Max(_presentedThrough, Time);
            if (cut) SkipEventsThrough(Time);
            else FireEventsTo(Time);
        }

        internal SpeechPose SamplePose(float strength)
        {
            if (Released || IsListening) return new SpeechPose();
            if (IsStreaming) SyncEvents();
            if (_gestures == null && _directions == null && _body == null && !IsRecorded && _evidence.Accents.Count == 0 && _syllables.Count == 0) return new SpeechPose();
            float weight = (1f - _stall) * (IsEnded ? 1f - _releaseElapsed / FadeOut : 1f);
            bool directed = IsRecorded || _directions != null && Time >= _directions.Start;
            var pose = new SpeechPose { Active = true, Time = Time, Directed = directed, TakesOver = IsRecorded && Jumps == 0 };
            var style = Style != null ? Style : _owner.StyleOrNatural;
            pose.Articulation = strength * style.Articulation * Mathf.Clamp01(style.LipAmount);
            SpeechDirections.Accents(_evidence.Accents, strength, weight, IsRecorded ? _settings.Seed : (int?)null, ref pose);
            StressPose(strength * weight, ref pose);
            if (IsRecorded) RecordedExpression(strength, weight, ref pose);
            if (pose.Directed) SpeechDirections.Direct(_directions, _owner, strength, weight, IsRecorded, ref pose);
            _gestures?.Sample(strength, weight, ref pose);
            if (_body != null) DirectBody(weight, ref pose);
            return pose;
        }

        // The body tags have sizes of their own, so Face Life Strength leaves them as written.
        private void DirectBody(float weight, ref SpeechPose pose)
        {
            pose.Body = _body;
            pose.Mood = _body.Mood(Time).Scaled(weight);
            if (pose.Mood.Parted > 0f) pose.Mood.Parted = BetweenWords(Time, pose.Mood.Parted);
            pose.Smile = Mathf.Max(pose.Smile, pose.Mood.Grin);
            Vector2 eyes = _body.Eyes(Time) * weight;
            pose.Blink = Mathf.Max(pose.Blink, eyes.x);
            // Keep the iris visible through a change of focus. Deliberate lid cues still win.
            pose.Lids = Mathf.Max(pose.Lids * (1f - 1.75f * pose.Mood.Wide), .52f * eyes.y);
            pose.HeadOffset += _body.Stance(Time).Head * weight;
            pose.Brow = Mathf.Max(pose.Brow, _body.QuestionBrow(Time) * weight);
        }

        internal float SingingAt(float time) => _body != null && _owner.FaceLife ? _body.Singing(time) : 0f;

        // Let the lips part between words. Ease out before the next word so even its
        // leading consonant has the mouth to itself. Use the same clock when scrubbing.
        internal float BeamAt(float time)
        {
            if (_body == null || !_body.HasBeam || !_owner.FaceLife || _owner.FaceLifeStrength <= 0f) return 0f;
            return BetweenWords(time, _body.Mood(time).Beam);
        }

        private float BetweenWords(float time, float amount)
        {
            if (amount <= 0f) return 0f;
            var words = _evidence.Words;
            int low = 0, high = words.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (words[mid].Start <= time) low = mid + 1;
                else high = mid;
            }
            if (low > 0) amount *= Mathf.SmoothStep(0f, 1f, (time - words[low-1].End - .04f) / .20f);
            if (low < words.Count) amount *= Mathf.SmoothStep(0f, 1f, (words[low].Start - time - .08f) / .16f);
            return amount;
        }

        // Use the line clock so seeking back to a vowel gives the same face.
        private void StressPose(float scale, ref SpeechPose pose)
        {
            int low = 0, high = _syllables.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (_syllables[mid].Start <= Time + .12f) low = mid + 1;
                else high = mid;
            }
            for (int i = low - 1; i >= 0; i--)
            {
                var cue = _syllables[i];
                float t = Time - cue.Start;
                if (t > .6f) break;
                if (cue.Stress != 1 || cue.Amount <= 0f || cue.End - cue.Start < .075f) continue;
                // Leave room between beats. Prefer a long vowel over nearby shorter ones.
                if (!StrongestNearby(i)) continue;
                float amount = scale * Mathf.Clamp01(cue.Amount) * Mathf.InverseLerp(.05f, .14f, cue.End - cue.Start);
                pose.Brow = Mathf.Max(pose.Brow, (IsRecorded ? .82f : .52f) * amount * SpeechDirections.Pulse(t + .12f, .15f, .21f, .56f));
                pose.Nod = Mathf.Max(pose.Nod, (IsRecorded ? .62f : .32f) * amount * SpeechDirections.Pulse(t + .01f, .15f, .16f, .47f));
                float side = SpeechCompileSettings.Hash01(_settings.Seed, i) < .5f ? -1f : 1f;
                if (IsRecorded)
                {
                    pose.EyeOffset = new Vector2(side * 5.2f, -.6f) * (amount * SpeechDirections.Pulse(t + .12f, .065f, .36f, .48f));
                    pose.HeadOffset.x += side * 3.8f * amount * SpeechDirections.Pulse(t, .21f, .26f, .6f);
                }
                else if (pose.Directed)
                    pose.EyeOffset = new Vector2(side * 3f, -.7f) * (amount * SpeechDirections.Pulse(t + .12f, .06f, .43f, .52f));
                break;
            }
        }

        private bool StrongestNearby(int index)
        {
            var cue = _syllables[index];
            // Break ties in evenly paced text without introducing a regular beat.
            float score = cue.End - cue.Start + .01f * SpeechCompileSettings.Hash01(_settings.Seed, index);
            for (int step = -1; step <= 1; step += 2)
                for (int j = index + step; j >= 0 && j < _syllables.Count; j += step)
                {
                    var other = _syllables[j];
                    if (Mathf.Abs(other.Start - cue.Start) > .65f) break;
                    if (other.Stress != 1 || other.Amount <= 0f || other.End - other.Start < .075f) continue;
                    if (other.End - other.Start + .01f * SpeechCompileSettings.Hash01(_settings.Seed, j) > score) return false;
                }
            return true;
        }

        private void Reach(float time)
        {
            Time = time;
            _presentedThrough = Mathf.Max(_presentedThrough, time);
            FireEventsTo(time);
            if (IsEnded || !OwnsTransport) return;
            if (_evidence.IsClosed && Time >= _evidence.End) End(SpeechEnd.Completed, false);
        }

        private bool Feed(string chunk, bool final)
        {
            string input = _pending + chunk;
            string clean = input;
            var tags = _rawTags;
            int consumed = input.Length;
            if (_options?.ParseTags ?? true)
            {
                _parsedTags.Clear();
                clean = SpeechTags.Parse(input, _options?.TagOpen ?? '[', _options?.TagClose ?? ']', _parsedTags, final, _evidence.Text.Length, out consumed);
                if (_parsedTags.Count > 0)
                {
                    tags = new List<SpeechTag>(_rawTags);
                    SpeechTags.Merge(tags, _parsedTags);
                }
            }
            if (!_evidence.TryExtendText(clean, tags, final, _settings, ProjectTable(), Time + MaxStreamLead)) return false;
            _pending = input.Substring(consumed);
            _rawTags = tags;
            return true;
        }

        private void RequireOpen()
        {
            if (!IsStreaming) throw new InvalidOperationException("Only lines started with SayStreaming accept appends.");
            if (_evidence.IsClosed || IsEnded) throw new InvalidOperationException("This line is closed.");
        }

        private SpeechPronunciationTable ProjectTable()
        {
            var project = _options?.Pronunciations != null ? _options.Pronunciations : _owner.Pronunciations;
            return project != null ? project.Table : null;
        }

        private void Recompile()
        {
            float frontier = _presentedThrough < 0f ? 0f : _presentedThrough + 2f / SpeechPerformance.Fps;
            SpeechCompiler.Compile(_evidence, _settings, _performance, frontier);
            _performance.Forget(Math.Min(Time, _presentedThrough - RetainedHistory));
        }
    }
}
