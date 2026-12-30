using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace QFS.Demo
{
    public sealed partial class FaceAndSpeechDemo
    {
        private const float MarkLead = .3f;

        [SerializeField] private AudioSource _voice;
        [SerializeField] private AudioSource _blips;
        [SerializeField] private DemoSpeaker[] _speakers;
        [SerializeField, TextArea(2, 4)] private string _babbleText = "Hey! Did you see the stars last night? They were so bright!";

        private static readonly Regex Tag = new Regex(@"\[(\w+) ?([^\]]*)\]");

        private readonly List<SpeechTag> _voiceTags = new List<SpeechTag>();
        private string[] _speakerNames;
        private int _speaker;
        private string _voiceText;
        private readonly AudioClip[] _blipClips = new AudioClip[26];
        private System.Threading.Tasks.Task<bool> _analysis;
        private SpeechLine _voiceStream;
        private int _streamedMarks;
        private float _babbleSeconds = 3f;
        private float _blipPitch = 1f;

        private void StartVoice()
        {
            _speakerNames = new string[_speakers.Length];
            for (int index = 0; index < _speakers.Length; index++) _speakerNames[index] = "Speaker " + (index + 1);
            UseVoice(_speakers[_speaker]);
            for (int letter = 0; letter < _blipClips.Length; letter++) _blipClips[letter] = Blip(letter);
        }

        private void SpeakerPicker()
        {
            int speaker = GUILayout.SelectionGrid(_speaker, _speakerNames, _speakerNames.Length);
            if (speaker != _speaker) ShowSpeaker(speaker);
        }

        private void ShowSpeaker(int speaker)
        {
            _speaker = speaker;
            _speech.StopTalking(true);
            UseVoice(_speakers[speaker]);
            _spawner.SpawnCharacter(_speakers[speaker].Character);
        }

        private void UseVoice(DemoSpeaker speaker)
        {
            _voice.Stop();
            _voice.clip = speaker.Voice;
            _analysis = SpeechTicket.AnalyzeClipAsync(speaker.Voice);

            _voiceTags.Clear();
            var plain = new StringBuilder();
            int read = 0;
            foreach (Match tag in Tag.Matches(speaker.Script))
            {
                plain.Append(speaker.Script, read, tag.Index - read);
                read = tag.Index + tag.Length;
                _voiceTags.Add(new SpeechTag(tag.Groups[1].Value, plain.Length, tag.Groups[2].Value));
            }
            _voiceText = plain.Append(speaker.Script, read, speaker.Script.Length - read).ToString();
        }

        private void VoiceTab()
        {
            bool measured = _analysis.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && _analysis.Result;
            Heading("Recorded voice + script, rough timing", measured ? "Speech fits the script to the pauses of the recording."
                : _analysis.IsCompleted ? "Audio analysis unavailable. The script will fit the clip length." : "Preparing the recording...");
            GUI.enabled = _analysis.IsCompleted;
            if (GUILayout.Button("Play the voice with its script")) PlayVoice(_speech.Say(_speakers[_speaker].Script, VoiceOptions()));
            GUI.enabled = true;

            Heading("Recorded voice + script + word marks", "Word timings from a TTS service or an aligner give exact word starts; speech fills in the sounds of each word.");
            if (GUILayout.Button("Play the voice with word marks")) PlayVoice(_speech.Say(MarkedVoice(), VoiceOptions()));

            Heading("Just listen to the sound", "No text: the jaw follows the loudness of the playing AudioSource.");
            if (GUILayout.Button("Listen to the voice")) PlayVoice(_speech.Listen(_voice, Interrupting()));

#if UNITY_EDITOR || UNITY_STANDALONE
            Heading("Microphone or voice chat", "Push samples you already have (microphone, network voice) into a listening line.");
            if (_microphoneLine == null)
            {
                GUI.enabled = Microphone.devices.Length > 0;
                if (GUILayout.Button(Microphone.devices.Length > 0 ? "Start the microphone" : "No microphone found")) StartMicrophone();
                GUI.enabled = true;
            }
            else if (GUILayout.Button("Stop the microphone")) StopMicrophone();
#endif
        }

        private SpeechOptions VoiceOptions() => new SpeechOptions { Clock = SpeechClock.Audio, Audio = _voice, Arrival = SpeechArrival.Interrupt, Style = _characterStyle };

        private SpeechEvidence MarkedVoice()
        {
            var evidence = new SpeechEvidence(_voiceText);
            for (int index = 0; index < _speakers[_speaker].Marks.Length; index++) AddMark(evidence, index, 0);
            return evidence;
        }

        // Adds one word, and the tags written in front of it at the moment the word starts.
        private void AddMark(SpeechEvidence evidence, int index, int textStart)
        {
            var mark = _speakers[_speaker].Marks[index];
            int from = WordEnd(index - 1);
            foreach (var tag in _voiceTags)
                if (tag.Position >= from && tag.Position <= mark.CharStart) evidence.AddTag(tag.Name, mark.Start, tag.Argument);
            evidence.AddWord(mark.CharStart - textStart, mark.CharLength, mark.Start, mark.End);
        }

        private int WordEnd(int index)
        {
            if (index < 0) return 0;
            var mark = _speakers[_speaker].Marks[index];
            return mark.CharStart + mark.CharLength;
        }

        private void PlayVoice(SpeechLine line)
        {
            Track(line);
            if (line.State == SpeechLineState.Ended) return;
            line.Ended += StopVoice;
            _voice.Stop();
            _voice.Play();
        }

        private void StopVoice(SpeechEnd reason)
        {
            if (reason != SpeechEnd.Completed && _voice != null) _voice.Stop();
        }

        private void StartVoiceStream()
        {
            _voiceStream = _speech.SayStreaming(VoiceOptions());
            _streamedMarks = 0;
            PlayVoice(_voiceStream);
        }

        private void UpdateVoice()
        {
            UpdateMicrophone();
            if (_voiceStream == null || _voiceStream.State == SpeechLineState.Ended) return;
            float heard = _voice.isPlaying ? _voice.time : 0f;
            var marks = _speakers[_speaker].Marks;
            while (_streamedMarks < marks.Length && marks[_streamedMarks].Start <= heard + MarkLead)
            {
                int from = WordEnd(_streamedMarks - 1);
                int to = _streamedMarks == marks.Length - 1 ? _voiceText.Length : WordEnd(_streamedMarks);
                var piece = new SpeechEvidence(_voiceText.Substring(from, to - from));
                AddMark(piece, _streamedMarks, from);
                _voiceStream.Append(piece);
                _streamedMarks++;
            }
            if (_streamedMarks == marks.Length)
            {
                _voiceStream.Close();
                _voiceStream = null;
            }
        }

        // Unity has no Microphone class on WebGL, and phones need a permission first.
#if UNITY_EDITOR || UNITY_STANDALONE
        private const int MicrophoneRate = 16000;
        private const int MicrophoneBlock = 256;

        private SpeechLine _microphoneLine;
        private AudioClip _microphoneClip;
        private int _microphoneRead;
        private readonly float[] _microphoneSamples = new float[MicrophoneBlock];

        private void StartMicrophone()
        {
            _microphoneClip = Microphone.Start(null, true, 1, MicrophoneRate);
            if (_microphoneClip == null)
            {
                Log("Microphone could not start. Check the input device and microphone permission.");
                return;
            }
            _microphoneRead = 0;
            _microphoneLine = Track(_speech.Listen(Interrupting()));
        }

        private void StopMicrophone()
        {
            if (_microphoneClip == null) return;
            Microphone.End(null);
            Destroy(_microphoneClip);
            _microphoneClip = null;
            _microphoneLine?.Stop();
            _microphoneLine = null;
        }

        private void UpdateMicrophone()
        {
            if (_microphoneLine == null) return;
            if (_microphoneLine.State == SpeechLineState.Ended)
            {
                StopMicrophone();
                return;
            }
            int length = _microphoneClip.samples;
            int available = (Microphone.GetPosition(null) - _microphoneRead + length) % length;
            for (; available >= MicrophoneBlock; available -= MicrophoneBlock)
            {
                _microphoneClip.GetData(_microphoneSamples, _microphoneRead);
                _microphoneLine.PushAudio(_microphoneSamples, _microphoneClip.channels);
                _microphoneRead = (_microphoneRead + MicrophoneBlock) % length;
            }
        }
#else
        private void StopMicrophone() { }

        private void UpdateMicrophone() { }
#endif

        private void BabbleTab()
        {
            Heading("Babble without text", "Background characters and crowds talk for a duration. Each character babbles differently by its Seed.");
            _babbleSeconds = Slider("Seconds", _babbleSeconds, 1f, 8f, "0.0");
            if (GUILayout.Button("Babble")) Track(_speech.Babble(_babbleSeconds, LineOptions()));

            Heading("Your own blip schedule (Animalese)", "One blip per letter with a game sound on each. The blips open the mouth; the word marks keep the subtitle in step.");
            _babbleText = GUILayout.TextArea(_babbleText, GUILayout.MinHeight(40f));
            _blipPitch = Slider("Voice pitch", _blipPitch, .6f, 1.8f);
            if (GUILayout.Button("Blip it")) SayBlips();
        }

        private void SayBlips()
        {
            var evidence = new SpeechEvidence(_babbleText);
            float time = .1f;
            int wordStart = -1;
            float wordTime = 0f;
            for (int index = 0; index <= _babbleText.Length; index++)
            {
                char character = index < _babbleText.Length ? _babbleText[index] : ' ';
                bool letter = char.IsLetter(character);
                if (letter && wordStart < 0)
                {
                    wordStart = index;
                    wordTime = time;
                }
                if (!letter && wordStart >= 0)
                {
                    evidence.AddWord(wordStart, index - wordStart, wordTime, time);
                    wordStart = -1;
                }
                if (letter)
                {
                    bool vowel = "aeiouAEIOU".IndexOf(character) >= 0;
                    evidence.AddBlip(time + .03f, .06f, vowel ? 1f : .6f);
                    evidence.AddTag("blip", time, char.ToLowerInvariant(character).ToString());
                    time += .075f;
                }
                else time += Gap(character);
            }
            var line = Track(_speech.Say(evidence, LineOptions()));
            line.TagReached += PlayBlip;
        }

        private void PlayBlip(SpeechTag tag)
        {
            if (tag.Name != "blip") return;
            int letter = Mathf.Clamp(tag.Argument[0] - 'a', 0, _blipClips.Length - 1);
            _blips.pitch = _blipPitch;
            _blips.PlayOneShot(_blipClips[letter], .5f);
        }

        private static float Gap(char character)
        {
            if (character == ' ') return .05f;
            return char.IsPunctuation(character) ? .3f : 0f;
        }

        private static AudioClip Blip(int letter)
        {
            const int rate = 22050;
            var samples = new float[rate / 14];
            float frequency = 300f + letter * 23f;
            for (int index = 0; index < samples.Length; index++)
            {
                float t = index / (float)rate;
                float envelope = Mathf.Min(1f, index / 80f) * (1f - index / (float)samples.Length);
                samples[index] = envelope * (Mathf.Sin(2f * Mathf.PI * frequency * t) + .35f * Mathf.Sin(4f * Mathf.PI * frequency * t)) * .6f;
            }
            var clip = AudioClip.Create("blip " + (char)('a' + letter), samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
