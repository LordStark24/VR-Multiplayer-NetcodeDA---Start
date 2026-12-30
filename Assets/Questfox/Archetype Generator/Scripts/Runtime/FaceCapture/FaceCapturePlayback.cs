using System;
using UnityEngine;

namespace QFS
{
    [AddComponentMenu("Archetype Generator/Face Capture Playback")]
    public sealed class FaceCapturePlayback : MonoBehaviour
    {
        private const float EndSeconds = .2f;

        [SerializeField] private CharacterFaceCapture _capture;
        [SerializeField] private FaceCapturePerformance _performance;
        [SerializeField] private bool _playOnEnable = true;
        [SerializeField] private bool _loop;
        [SerializeField] private float _speed = 1f;

        private readonly FaceCaptureFrame _frame = new FaceCaptureFrame();
        private readonly FaceCaptureFrame _logicalFrame = new FaceCaptureFrame();
        private FaceCapturePlaybackTimeline _timeline;
        private bool _prepared;
        private bool _active;
        private bool _playing;
        private float _ending;
        private FaceCapturePerformancePolicy _endPolicy;
        private CharacterFaceCapture _boundCapture;
        private float _time;

        public FaceCapturePerformance Performance
        {
            get => _performance;
            set
            {
                Release();
                _performance = value;
                _prepared = false;
                _timeline = null;
                _time = 0f;
            }
        }

        public float Time
        {
            get => _time;
            set => Seek(value);
        }

        public bool IsPlaying => _active && _playing;

        public bool IsPaused => _active && !_playing && _endPolicy == null;

        private float Duration => _performance == null ? 0f : _performance.Duration;

        public void Play()
        {
            if (!Prepare()) return;
            if (!_performance.HasLogicalData)
                throw new InvalidOperationException("A reference-only face performance cannot be played; it has no logical tracks.");
            _endPolicy = null;
            if (!_loop && _time >= Duration) _time = 0f;
            Publish();
            _active = true;
            _playing = true;
        }

        public void Pause()
        {
            _playing = false;
            if (_active) Publish();
        }

        public void Stop()
        {
            Release();
            _time = 0f;
        }

        public void Seek(float time)
        {
            if (!float.IsFinite(time)) throw new ArgumentOutOfRangeException(nameof(time), "Playback time must be finite.");
            float duration = Duration;
            _time = duration <= 0f ? 0f : Mathf.Clamp(time, 0f, duration);
            if (_active) Publish();
        }

        private void OnEnable()
        {
            Bind();
            if (_playOnEnable && _performance != null && _performance.HasLogicalData) Play();
        }

        private void OnDisable() => Release();

        private void OnDestroy() => Release();

        private void OnValidate() => _speed = Mathf.Max(0f, _speed);

        private void Update()
        {
            if (!_active || !Bind()) return;
            if (_playing) Advance(UnityEngine.Time.deltaTime * Mathf.Abs(_speed));
            else if (_endPolicy != null && !Fade(UnityEngine.Time.deltaTime)) return;
            Publish();
        }

        private void Advance(float deltaTime)
        {
            float duration = Duration;
            if (duration <= 0f)
            {
                _time = 0f;
                _playing = false;
                return;
            }
            _time += deltaTime;
            if (_loop)
            {
                _time = Mathf.Repeat(_time, duration);
                return;
            }
            if (_time >= duration)
            {
                _time = duration;
                _playing = false;
                _ending = EndSeconds;
                _endPolicy = _performance.Policy.Copy();
            }
        }

        // A take that is over eases out of its last pose and lets go of the face, so speech and expressions have it again.
        private bool Fade(float deltaTime)
        {
            _ending -= deltaTime;
            if (_ending <= 0f)
            {
                Release();
                return false;
            }
            _endPolicy.Weight = _performance.Policy.Weight * Mathf.SmoothStep(0f, 1f, _ending / EndSeconds);
            return true;
        }

        private void Publish()
        {
            if (!Bind() || !_prepared) return;
            _timeline.Sample(_time, _frame);
            _timeline.CopyLogicalFrame(_logicalFrame);
            _capture.SetPlaybackFrame(this, _frame, _endPolicy ?? _performance.Policy, _logicalFrame);
            if (_boundCapture != null && _boundCapture != _capture) _boundCapture.ClearPlayback(this);
            _boundCapture = _capture;
        }

        private void Release()
        {
            if (_boundCapture != null) _boundCapture.ClearPlayback(this);
            _boundCapture = null;
            _active = false;
            _playing = false;
            _endPolicy = null;
            _timeline?.Reset();
        }

        private bool Prepare()
        {
            if (_performance == null) return false;
            if (!_performance.Validate(out string error)) throw new InvalidOperationException(error);
            _timeline ??= new FaceCapturePlaybackTimeline(_performance);
            _prepared = true;
            return true;
        }

        private bool Bind()
        {
            if (_capture != null) return true;
            _capture = GetComponent<CharacterFaceCapture>();
            if (_capture == null) _capture = GetComponentInParent<CharacterFaceCapture>();
            if (_capture == null) _capture = GetComponentInChildren<CharacterFaceCapture>(true);
            return _capture != null;
        }
    }
}
