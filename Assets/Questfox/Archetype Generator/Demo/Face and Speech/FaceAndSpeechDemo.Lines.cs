using System;
using System.Collections;
using UnityEngine;

namespace QFS.Demo
{
    public sealed partial class FaceAndSpeechDemo
    {
        private static readonly SpeechStylePreset[] Presets = (SpeechStylePreset[])Enum.GetValues(typeof(SpeechStylePreset));
        private static readonly string[] PresetNames = Enum.GetNames(typeof(SpeechStylePreset));

        private static readonly string[] Reply =
        {
            "Sure", "! The", " old ligh", "thouse", " was built", " in 18", "82,", " and the", " keeper", "'s family", " lived there", " for three", " generations", ". [smile]", "People say", " you can", " still hear", " the fog", "horn on", " quiet nights", "."
        };

        [SerializeField, TextArea(2, 5)] private string _text = "Hello! [nod]I'm made with the Archetype Generator. [pause 0.4]Can you hear me? [smile]Wonderful.";
        [SerializeField] private string _scrubText = "Drag the slider: seeking moves the mouth, but never fires events. [nod]Advancing does.";

        private readonly SpeechStyle[] _presetStyles = new SpeechStyle[Presets.Length];
        private SpeechStyle _characterStyle;
        private SpeechPronunciations _pronunciations;
        private int _from;
        private int _to = 2;
        private float _blend;
        private float _rate = 1f;
        private bool _interrupt;
        private bool _hardCut;
        private bool _unscaled;
        private float _timeScale = 1f;
        private string _spokenText = string.Empty;
        private string _customWord = "Questfox";
        private string _phones = "K W EH1 S T F AA2 K S";
        private SpeechLine _typewriter;
        private bool _typewriterUnscaled;
        private float _typed;
        private float _typingSpeed = 18f;
        private float _fitSeconds = 3f;
        private int _streamedChunks;
        private SpeechTicket _scrubTicket;
        private SpeechLine _scrubLine;
        private bool _scrubPlaying;

        private void StartText()
        {
            for (int index = 0; index < Presets.Length; index++) _presetStyles[index] = SpeechStyle.Create(Presets[index]);
            _characterStyle = SpeechStyle.Create(SpeechStylePreset.Natural);
            _pronunciations = ScriptableObject.CreateInstance<SpeechPronunciations>();
            _pronunciations.Set(_customWord, _phones);
            _speech.Style = _characterStyle;
            _speech.Pronunciations = _pronunciations;
        }

        private void DestroyText()
        {
            Time.timeScale = 1f;
            foreach (var style in _presetStyles) Destroy(style);
            Destroy(_characterStyle);
            Destroy(_pronunciations);
        }

        private SpeechOptions LineOptions() => new SpeechOptions
        {
            Style = _characterStyle,
            Arrival = _interrupt ? SpeechArrival.Interrupt : SpeechArrival.Queue,
            HardCut = _hardCut,
            Rate = _rate,
            Clock = _unscaled ? SpeechClock.UnscaledTime : SpeechClock.GameTime,
            SpokenText = string.IsNullOrWhiteSpace(_spokenText) ? null : _spokenText
        };

        private void TextTab()
        {
            Heading("Say a line", "Tags in brackets: [pause 0.4], [nod], [blink], [smile], [curious], [like], [unsure]. Any other tag is reported through TagReached.");
            _text = GUILayout.TextArea(_text, GUILayout.MinHeight(60f));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Say")) Track(_speech.Say(_text, LineOptions()));
            if (GUILayout.Button("Prepare off-thread, then say")) PrepareThenSay();
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Say with tags passed by position (no brackets in the text)"))
            {
                var options = LineOptions();
                options.Tags = new[] { new SpeechTag("nod", 0), new SpeechTag("pause", 6, "0.5"), new SpeechTag("wave", 6, "left"), new SpeechTag("smile", 22) };
                Track(_speech.Say("Hello there, nice to meet you.", options));
            }

            Heading("How lines arrive", null);
            _interrupt = GUILayout.Toggle(_interrupt, "Interrupt the current line (otherwise queue after it)");
            _hardCut = GUILayout.Toggle(_hardCut, "Hard cut when interrupting (otherwise ease out)");
            _unscaled = GUILayout.Toggle(_unscaled, "Unscaled time (keeps talking while the game is paused)");
            float timeScale = Slider("Time.timeScale", _timeScale, 0f, 2f);
            if (!Mathf.Approximately(timeScale, _timeScale)) Time.timeScale = _timeScale = timeScale;

            Heading("Talking style", "The character's own style is a blend of two presets. Change it while a line plays.");
            GUILayout.Label("From");
            _from = GUILayout.SelectionGrid(_from, PresetNames, 5);
            GUILayout.Label("To");
            _to = GUILayout.SelectionGrid(_to, PresetNames, 5);
            _blend = Slider("Blend", _blend, 0f, 1f);
            _characterStyle.Blend(_presetStyles[_from], _presetStyles[_to], _blend);
            _rate = Slider("Line rate", _rate, .5f, 2f);
            if (GUILayout.Button("Say once in Cartoon style (per-line style)"))
            {
                var options = LineOptions();
                options.Style = _presetStyles[(int)SpeechStylePreset.Cartoon];
                Track(_speech.Say(_text, options));
            }

            Heading("Face life", "Nods, blinks and smiles from punctuation and tags, through Character Look.");
            _speech.FaceLife = GUILayout.Toggle(_speech.FaceLife, "Face life");
            _speech.FaceLifeStrength = Slider("Strength", _speech.FaceLifeStrength, 0f, 1f);

            Heading("Pronunciation", "Spoken text replaces what the mouth says while the subtitle keeps the written text. Project pronunciations use ARPAbet.");
            GUILayout.Label("Spoken text (empty = the written text)");
            _spokenText = GUILayout.TextField(_spokenText);
            GUILayout.BeginHorizontal();
            _customWord = GUILayout.TextField(_customWord, GUILayout.Width(110f));
            _phones = GUILayout.TextField(_phones);
            if (GUILayout.Button("Set", GUILayout.Width(50f))) SetPronunciation();
            GUILayout.EndHorizontal();
            if (GUILayout.Button($"Say \"{_customWord}\"")) Track(_speech.Say($"Welcome to {_customWord}!", LineOptions()));
        }

        private async void PrepareThenSay()
        {
            var options = LineOptions();
            options.Pronunciations = _pronunciations;
            var ticket = await SpeechTicket.PrepareAsync(_text, options);
            if (this == null) return;
            Log($"prepared {ticket.WordCount} words, {ticket.Duration:0.00} s");
            Track(_speech.Say(ticket, options));
        }

        private void SetPronunciation()
        {
            try
            {
                _pronunciations.Set(_customWord, _phones);
                Log($"\"{_customWord}\" is now said {_phones}");
            }
            catch (FormatException error)
            {
                Log(error.Message);
            }
        }

        private void TypewriterTab()
        {
            Heading("Typewriter", "Your text box reveals characters; the mouth follows the reveal and never runs ahead of it.");
            _typingSpeed = Slider("Characters per second", _typingSpeed, 4f, 60f, "0");
            if (GUILayout.Button("Type the line"))
            {
                var options = LineOptions();
                options.FollowReveal = true;
                _typewriter = Track(_speech.Say(_text, options));
                _typewriterUnscaled = options.Clock == SpeechClock.UnscaledTime;
                _typewriter.Reveal(0);
                _typed = 0f;
            }
            GUILayout.Label("Skip with \"Show full\": the text completes and the mouth catches up.", _wrapped);

            Heading("Silent subtitle in a fixed window", "Fit the line into a duration you choose, for subtitles without audio.");
            _fitSeconds = Slider("Seconds", _fitSeconds, 1f, 10f, "0.0");
            if (GUILayout.Button($"Say it in {_fitSeconds:0.0} s"))
            {
                var options = LineOptions();
                options.Duration = _fitSeconds;
                Track(_speech.Say(_text, options));
            }
        }

        private void UpdateTypewriter()
        {
            if (_typewriter == null || _typewriter.State == SpeechLineState.Ended) return;
            if (_typewriter.State == SpeechLineState.Queued || _typewriter.State == SpeechLineState.Paused) return;
            _typed += _typingSpeed * (_typewriterUnscaled ? Time.unscaledDeltaTime : Time.deltaTime);
            _typewriter.Reveal((int)_typed);
        }

        private int Revealed(SpeechLine line) => line == _typewriter ? Mathf.Min((int)_typed, line.Text.Length) : line.Text.Length;

        private void StreamingTab()
        {
            Heading("Streamed text (chatbot reply)", "Text arrives in small pieces. The mouth starts at once and waits at word boundaries when the text runs dry.");
            if (GUILayout.Button("Stream a reply")) StartReply();
            GUILayout.Label($"Pieces received: {_streamedChunks} / {Reply.Length}");

            Heading("Streamed voice with word marks (text-to-speech)", "The voice plays while word marks arrive just ahead of it, the way streaming TTS services send them.");
            if (GUILayout.Button("Stream the voice")) StartVoiceStream();
        }

        private void StartReply()
        {
            var line = Track(_speech.SayStreaming(LineOptions()));
            StartCoroutine(StreamReply(line));
        }

        private IEnumerator StreamReply(SpeechLine line)
        {
            _streamedChunks = 0;
            var random = new System.Random(Time.frameCount);
            foreach (string chunk in Reply)
            {
                yield return new WaitForSecondsRealtime(.05f + (float)random.NextDouble() * .35f);
                if (line.State == SpeechLineState.Ended) yield break;
                line.AppendText(chunk);
                _streamedChunks++;
            }
            line.Close();
        }

        private void ScrubTab()
        {
            Heading("Scrubbing on your own clock", "A Manual clock line moves only when you tell it to. Seek jumps without events; Advance plays through and fires them.");
            if (GUILayout.Button("Start a manual-clock line"))
            {
                var options = new SpeechOptions { Clock = SpeechClock.Manual, Arrival = SpeechArrival.Interrupt, Style = _characterStyle };
                _scrubTicket ??= SpeechTicket.Prepare(_scrubText, options);
                _scrubLine = Track(_speech.Say(_scrubTicket, options));
                _scrubPlaying = false;
            }
            if (_scrubLine != null && _scrubLine.State != SpeechLineState.Ended)
            {
                float time = Slider("Time", _scrubLine.Time, 0f, _scrubLine.Duration);
                if (!Mathf.Approximately(time, _scrubLine.Time)) _scrubLine.Seek(time);
                _scrubPlaying = GUILayout.Toggle(_scrubPlaying, "Advance every frame");
            }

            Heading("Timeline", "The scene's director holds a Speech Track bound to this character. Timeline scrubbing previews the mouth in edit mode too.");
            if (_director == null) return;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Play")) _director.Play();
            if (GUILayout.Button("Pause")) _director.Pause();
            if (GUILayout.Button("Stop")) _director.Stop();
            GUILayout.EndHorizontal();
            float directorTime = Slider("Director time", (float)_director.time, 0f, (float)_director.duration);
            if (!Mathf.Approximately(directorTime, (float)_director.time))
            {
                _director.time = directorTime;
                _director.Evaluate();
            }
        }

        private void UpdateScrub()
        {
            if (!_scrubPlaying || _scrubLine == null || _scrubLine.State == SpeechLineState.Ended) return;
            _scrubLine.Advance(Time.deltaTime);
        }
    }
}
