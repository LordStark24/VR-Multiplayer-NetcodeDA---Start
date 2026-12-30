using System;
using System.Collections;
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("Archetype Generator/Recorded Dialogue")]
    [RequireComponent(typeof(CharacterSpeech))]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed class RecordedDialogue : MonoBehaviour
    {
        public AudioClip Clip;
        public TextAsset Transcript;
        [TextArea(3, 10)] public string Text = string.Empty;
        public SpeechPronunciations Pronunciations;
        public SpeechVoiceTiming VoiceTiming;
        [Tooltip("A dedicated voice source. Leave empty to create one when playing.")]
        public AudioSource Voice;
        public bool PlayOnStart = true;

        [SerializeField, HideInInspector] private RecordedWordTimes _wordTimes = new RecordedWordTimes();
        private SpeechTicket _original;
        private SpeechTicket _prepared;
        private SpeechTicket _active;
        private string _script;
        private AudioSource _playing;
        private int _loopFrom, _loopTo;
        private bool _autoStart;
        private bool _preparedLoaded;

        public string Script => (Transcript != null ? Transcript.text : Text ?? string.Empty).Trim();
        public SpeechLine Line { get; private set; }
        internal RecordedWordTimes WordTimes => _wordTimes;
        public bool IsPlaying => Line != null && !Line.IsEnded && Line.State != SpeechLineState.Paused;
        public bool IsLooping => _loopTo > 0;
        internal SpeechTicket ActiveTicket => _active;
        public SpeechTimingSource TimingSource => Prepare().TimingSource;
        public bool HasUnmatchedWordTimes
        {
            get
            {
                if (!_wordTimes.Any) return false;
                if (Clip == null || Script.Length == 0) return true;
                Prepare();
                return _wordTimes.Unmatched;
            }
        }

        private IEnumerator Start()
        {
            if (!PlayOnStart || Clip == null || Script.Length == 0 || Line != null) yield break;
            _autoStart = true;
            var speech = GetComponent<CharacterSpeech>();
            if (Clip.loadState == AudioDataLoadState.Unloaded) Clip.LoadAudioData();
            yield return null;
            while (_autoStart && Clip != null && (Clip.loadState == AudioDataLoadState.Loading || speech.Readiness == SpeechReadiness.Preparing))
                yield return null;
            if (!_autoStart || Clip == null || !speech.isActiveAndEnabled) yield break;
            if (Clip.loadState == AudioDataLoadState.Failed)
            {
                Debug.LogError($"Cannot play recorded dialogue: '{Clip.name}' failed to load.", this);
                yield break;
            }
            Play();
        }

        private SpeechOptions Options()
        {
            var speech = GetComponent<CharacterSpeech>();
            return new SpeechOptions
            {
                Style = speech.Style,
                Pronunciations = Pronunciations != null ? Pronunciations : speech.Pronunciations,
                Recording = Clip,
                VoiceTiming = VoiceTiming,
                Arrival = SpeechArrival.Interrupt,
                HardCut = true,
                Clock = SpeechClock.Manual
            };
        }

        public SpeechTicket Prepare()
        {
            if (Clip == null) throw new InvalidOperationException("Assign an audio clip to Recorded Dialogue.");
            var script = Script;
            if (script.Length == 0) throw new InvalidOperationException("Assign or enter a transcript for the recording.");
            var options = Options();
            bool loaded = Clip.loadState == AudioDataLoadState.Loaded;
            if (_original == null || _script != script || !_original.Matches(options.Style, options, options.Pronunciations)
                || loaded && _original.TimingSource == SpeechTimingSource.Stretched && !_preparedLoaded)
            {
                _original = SpeechTicket.Prepare(script, options);
                _preparedLoaded = Clip.loadState == AudioDataLoadState.Loaded;
                _script = script;
                _prepared = null;
            }
            return _prepared ??= _wordTimes.Apply(_original, script);
        }

        public void SetWordTime(int word, float time)
        {
            _wordTimes.Set(Prepare(), _script, word, time);
            RefreshTiming();
        }

        public bool TryGetWordTime(int word, out float time)
        {
            Prepare();
            return _wordTimes.TryGet(word, out time);
        }

        public void ClearWordTime(int word)
        {
            if (_wordTimes.Any) Prepare();
            if (word < 0 || !_wordTimes.Contains(word)) return;
            _wordTimes.Remove(word);
            RefreshTiming();
        }

        public void ClearUnmatchedWordTimes()
        {
            Prepare();
            _wordTimes.Remove(-1);
            RefreshTiming();
        }

        private void RefreshTiming()
        {
            _prepared = null;
            if (Line != null && !Line.IsEnded) Seek(Line.Time);
            else Prepare();
        }

        public void Play() => Begin(0f, 0f, true);

        public void PlayRange(float start, float end)
        {
            if (Clip == null) throw new InvalidOperationException("Assign an audio clip to Recorded Dialogue.");
            if (!float.IsFinite(start) || !float.IsFinite(end) || start < 0f || end <= start || end > Clip.length)
                throw new ArgumentOutOfRangeException(nameof(end), "Select a nonempty interval inside the recording.");
            Begin(start, end, true);
        }

        private void Begin(float start, float end, bool play)
        {
            var ticket = Prepare();
            Stop();
            var options = Options();
            var speech = GetComponent<CharacterSpeech>();
            if (Application.IsPlaying(gameObject))
            {
                if (Clip.loadState == AudioDataLoadState.Failed) throw new InvalidOperationException($"'{Clip.name}' failed to load.");
                if (!isActiveAndEnabled || !speech.isActiveAndEnabled) throw new InvalidOperationException("Enable Recorded Dialogue and Character Speech before playback.");
                if (Voice == null)
                {
                    Voice = gameObject.AddComponent<AudioSource>();
                    Voice.playOnAwake = false;
                }
                if (!Voice.isActiveAndEnabled) throw new InvalidOperationException("Enable the dialogue AudioSource before playback.");
                Voice.Stop();
                Voice.clip = Clip;
                Voice.loop = false;
                _playing = Voice;
                options.Clock = SpeechClock.Audio;
                options.Audio = _playing;
                _loopFrom = Sample(start);
                _loopTo = Mathf.RoundToInt(end * Clip.frequency);
            }
            _active = ticket;
            Line = speech.Say(ticket, options);
            Line.Ended += Ended;
            if (Line.IsEnded) return;
            if (_playing != null)
            {
                _playing.timeSamples = _loopFrom;
                _playing.Play();
                Line.AudioStarted();
            }
            if (start > 0f || !play) Line.Jump(start, !play);
            if (!play) Line.Pause();
        }

        public void Seek(float seconds)
        {
            if (!float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            var ticket = Prepare();
            seconds = Mathf.Clamp(seconds, 0f, Clip.length);
            if (Line == null || Line.IsEnded || ticket != _active)
            {
                int from = _loopFrom, to = _active != null && _active.Clip == Clip ? _loopTo : 0;
                Begin(seconds, 0f, IsPlaying);
                if (to > 0 && !Line.IsEnded)
                {
                    _loopFrom = from;
                    _loopTo = to;
                }
            }
            else
            {
                Line.Jump(seconds);
                if (_playing != null) _playing.timeSamples = Sample(seconds);
            }
            if (!Application.IsPlaying(gameObject)) Preview();
        }

        public void Pause() => Line?.Pause();
        public void Resume() => Line?.Resume();
        public void StopLooping() => _loopTo = 0;

        public void Stop()
        {
            _autoStart = false;
            if (Line == null || Line.IsEnded) return;
            if (Application.IsPlaying(gameObject)) Line.Stop();
            else
            {
                Line.Cut();
                Preview();
            }
        }

        private void Preview()
        {
            var speech = GetComponent<CharacterSpeech>();
            if (speech != null) speech.PreviewFrame();
        }

        private int Sample(float time) => Mathf.Clamp(Mathf.RoundToInt(time * Clip.frequency), 0, Clip.samples - 1);

        private void Ended(SpeechEnd reason)
        {
            if (_playing != null && _playing.clip == _active.Clip) _playing.Stop();
            _playing = null;
            _active = null;
            _loopTo = 0;
        }

        private void Update()
        {
            if (_playing == null) return;
            if (Clip == null || Clip != _active.Clip || _playing.clip != Clip || !_playing.isActiveAndEnabled || Clip.loadState == AudioDataLoadState.Failed)
            {
                Stop();
                return;
            }
            if (_loopTo == 0 || !IsPlaying) return;
            int sample = _playing.timeSamples;
            if (sample < _loopTo && (_playing.isPlaying || sample != 0)) return;
            _playing.timeSamples = _loopFrom;
            if (!_playing.isPlaying) _playing.Play();
            Line.Jump(_loopFrom / (float)_playing.clip.frequency);
        }

        private void OnValidate() => _prepared = null;
        private void OnDisable() => Stop();
    }
}
