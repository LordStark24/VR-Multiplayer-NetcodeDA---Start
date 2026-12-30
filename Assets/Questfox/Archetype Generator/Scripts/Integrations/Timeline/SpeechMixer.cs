using UnityEngine;
using UnityEngine.Playables;

namespace QFS
{
    public sealed class SpeechMixer : PlayableBehaviour
    {
        private const float MaxContinuousStep = .25f;

        private SpeechLine _line;
        private SpeechClip _clip;
        private CharacterSpeech _speech;
        private SpeechTicket _ticket;
        private SpeechClipInputs _inputs;
        private float _last = -1f;

        internal SpeechTrack Track { get; set; }

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var director = playable.GetGraph().GetResolver() as PlayableDirector;
            var speech = director != null ? director.GetGenericBinding(Track) as CharacterSpeech : playerData as CharacterSpeech;
            float time = 0f;
            var active = speech != null ? ActiveClip(playable, out time) : null;
            if (active == null)
            {
                Release();
                return;
            }
            if (_speech != speech) Release();
            var ticket = TicketOf(active, speech);
            time = Mathf.Min(time, ticket.Duration);
            if (NeedsRestart(active, speech, ticket, time)) Restart(active, speech, ticket);
            Move(time, info);
            if (!Application.isPlaying) speech.PreviewFrame();
        }

        public override void OnPlayableDestroy(Playable playable) => Release();

        private static SpeechClip ActiveClip(Playable playable, out float time)
        {
            SpeechClip active = null;
            time = 0f;
            for (int input = 0; input < playable.GetInputCount(); input++)
            {
                if (playable.GetInputWeight(input) <= 0f) continue;
                var clip = (ScriptPlayable<SpeechClipBehaviour>)playable.GetInput(input);
                active = clip.GetBehaviour().Clip;
                time = (float)clip.GetTime();
            }
            return active;
        }

        private SpeechTicket TicketOf(SpeechClip active, CharacterSpeech speech)
        {
            bool current = _inputs != null && active == _clip && speech == _speech && _inputs.Matches(active, speech);
            return current ? _ticket : active.TicketFor(speech, !Application.isPlaying, out _inputs);
        }

        private bool NeedsRestart(SpeechClip active, CharacterSpeech speech, SpeechTicket ticket, float time)
            => _line == null || active != _clip || speech != _speech || ticket != _ticket || (_line.IsEnded && time < _line.Duration);

        private void Restart(SpeechClip active, CharacterSpeech speech, SpeechTicket ticket)
        {
            if (_line != null && !_line.IsEnded) _line.Cut();
            _clip = active;
            _speech = speech;
            _ticket = ticket;
            _last = -1f;
            _line = speech.Say(ticket, _inputs.Options);
        }

        private void Move(float time, FrameData info)
        {
            if (_line.IsEnded) return;
            bool continuous = Application.isPlaying && info.evaluationType == FrameData.EvaluationType.Playback && !info.seekOccurred
                && _last >= 0f && time >= _last && time - _last <= MaxContinuousStep + Time.unscaledDeltaTime;
            if (continuous) _line.Advance(time - _last);
            else _line.Seek(time);
            _last = time;
        }

        private void Release()
        {
            if (_line != null && !_line.IsEnded)
            {
                _line.Cut();
                if (!Application.isPlaying && _speech != null && _speech.Capture != null) _speech.PreviewFrame();
            }
            _line = null;
            _clip = null;
            _speech = null;
            _ticket = null;
            _inputs = null;
            _last = -1f;
        }
    }
}
