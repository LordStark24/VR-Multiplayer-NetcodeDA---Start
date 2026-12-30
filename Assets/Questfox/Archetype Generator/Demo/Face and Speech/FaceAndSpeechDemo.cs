using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Playables;

namespace QFS.Demo
{
    [AddComponentMenu("Archetype Generator/Demo/Face and Speech Demo")]
    public sealed partial class FaceAndSpeechDemo : MonoBehaviour
    {
        private const float PanelWidth = 440f;
        private const int LogLength = 8;

        [SerializeField] private CharacterSpawner _spawner;
        [SerializeField] private CharacterSpeech _speech;
        [SerializeField] private Camera _camera;
        [SerializeField] private Transform _closeShot;
        [SerializeField] private Transform _wideShot;
        [SerializeField] private PlayableDirector _director;

        private static readonly string[] Tabs = { "Text", "Typewriter", "Streaming", "Voice", "Babble", "Scrub", "Face", "Crowd" };

        private readonly List<string> _log = new List<string>();
        private readonly StringBuilder _subtitleText = new StringBuilder();
        private SpeechLine _wordLine;
        private SpeechWordSpan _word;
        private int _tab;
        private Vector2 _scroll;
        private GUIStyle _subtitle;
        private GUIStyle _wrapped;

        private void Start()
        {
            StartText();
            StartVoice();
            StartFace();
        }

        private void Update()
        {
            var look = _spawner.Look;
            if (look != null && look.Player == null) look.Player = _camera.transform;
            UpdateTypewriter();
            UpdateVoice();
            UpdateScrub();
            UpdateFace();
            var shot = _tab == 7 ? _wideShot : _closeShot;
            _camera.transform.SetPositionAndRotation(
                Vector3.Lerp(_camera.transform.position, shot.position, 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime)),
                Quaternion.Slerp(_camera.transform.rotation, shot.rotation, 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime)));
        }

        private void OnDestroy()
        {
            StopMicrophone();
            foreach (var clip in _blipClips) Destroy(clip);
            DestroyFace();
            DestroyText();
        }

        private SpeechLine Track(SpeechLine line)
        {
            line.WordStarted += word =>
            {
                _wordLine = line;
                _word = word;
            };
            line.TagReached += tag => Log(string.IsNullOrEmpty(tag.Argument) ? $"[{tag.Name}] at {tag.Time:0.00} s" : $"[{tag.Name} {tag.Argument}] at {tag.Time:0.00} s");
            line.Ended += reason => Log($"line {line.Generation} ended: {reason}");
            return line;
        }

        private void Log(string message)
        {
            _log.Insert(0, message);
            if (_log.Count > LogLength) _log.RemoveAt(_log.Count - 1);
        }

        private void OnGUI()
        {
            _wrapped ??= new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };
            _subtitle ??= new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true, fontSize = 22, alignment = TextAnchor.MiddleCenter };
            GUILayout.BeginArea(new Rect(10f, 10f, PanelWidth, Screen.height - 20f), GUI.skin.box);
            _tab = GUILayout.SelectionGrid(_tab, Tabs, 4);
            SpeakerPicker();
            GUILayout.Space(6f);
            _scroll = GUILayout.BeginScrollView(_scroll);
            switch (_tab)
            {
                case 0: TextTab(); break;
                case 1: TypewriterTab(); break;
                case 2: StreamingTab(); break;
                case 3: VoiceTab(); break;
                case 4: BabbleTab(); break;
                case 5: ScrubTab(); break;
                case 6: FaceTab(); break;
                case 7: CrowdTab(); break;
            }
            GUILayout.EndScrollView();
            LineControls();
            GUILayout.EndArea();
            Subtitle();
        }

        private void LineControls()
        {
            var line = _speech.Current;
            GUILayout.Space(6f);
            GUILayout.Label(Status(line), _wrapped);
            GUILayout.BeginHorizontal();
            GUI.enabled = line != null;
            if (GUILayout.Button("Pause") && !line.Pause()) Log("The line is already paused.");
            if (GUILayout.Button("Resume") && !line.Resume()) Log("Resume is available after pausing the line here.");
            if (GUILayout.Button("Hurry ×3") && !line.Hurry(3f)) Log("Change the playing sound's speed instead.");
            if (GUILayout.Button("Show full"))
            {
                if (line == _typewriter) _typed = line.Text.Length;
                line.ShowFull();
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Stop (ease out)")) line.Stop();
            if (GUILayout.Button("Cut (snap)")) line.Cut();
            GUI.enabled = true;
            if (GUILayout.Button("Stop talking")) _speech.StopTalking(true);
            GUILayout.EndHorizontal();
            foreach (var entry in _log) GUILayout.Label(entry, _wrapped);
        }

        private string Status(SpeechLine line)
        {
            if (line == null) return $"Not talking. Queued lines: {_speech.Queued}";
            string duration = float.IsInfinity(line.Duration) ? "open" : line.Duration.ToString("0.00");
            return $"Line {line.Generation}: {line.State}, {line.Time:0.00} / {duration} s, {line.Publication}. Queued: {_speech.Queued}";
        }

        private static SpeechOptions Interrupting() => new SpeechOptions { Arrival = SpeechArrival.Interrupt };

        private void Subtitle()
        {
            var line = _speech.Current;
            if (line == null || string.IsNullOrEmpty(line.Text)) return;
            string text = line.Text.Substring(0, Revealed(line));
            int spoken = Mathf.Clamp(line.CharactersSpoken, 0, text.Length);
            int wordStart = -1, wordEnd = -1;
            if (_wordLine == line)
            {
                wordStart = Mathf.Clamp(_word.CharStart, 0, text.Length);
                wordEnd = Mathf.Clamp(_word.CharStart + _word.CharLength, wordStart, text.Length);
            }
            _subtitleText.Clear();
            if (wordStart >= 0 && line.Time >= _word.Start && line.Time < _word.End)
            {
                _subtitleText.Append(text, 0, wordStart).Append("<color=#ffd24a>").Append(text, wordStart, wordEnd - wordStart).Append("</color>");
                if (spoken > wordEnd) _subtitleText.Append(text, wordEnd, spoken - wordEnd);
                spoken = Mathf.Max(spoken, wordEnd);
            }
            else _subtitleText.Append(text, 0, spoken);
            if (spoken < text.Length) _subtitleText.Append("<color=#ffffff55>").Append(text, spoken, text.Length - spoken).Append("</color>");
            var area = new Rect(PanelWidth + 30f, Screen.height - 130f, Screen.width - PanelWidth - 60f, 110f);
            GUI.Box(area, GUIContent.none);
            GUI.Label(area, _subtitleText.ToString(), _subtitle);
        }

        private static float Slider(string label, float value, float min, float max, string format = "0.00")
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{label}: {value.ToString(format)}", GUILayout.Width(170f));
            value = GUILayout.HorizontalSlider(value, min, max);
            GUILayout.EndHorizontal();
            return value;
        }

        private void Heading(string title, string description)
        {
            GUILayout.Space(8f);
            GUILayout.Label($"<b>{title}</b>", _wrapped);
            if (!string.IsNullOrEmpty(description)) GUILayout.Label(description, _wrapped);
        }
    }
}
