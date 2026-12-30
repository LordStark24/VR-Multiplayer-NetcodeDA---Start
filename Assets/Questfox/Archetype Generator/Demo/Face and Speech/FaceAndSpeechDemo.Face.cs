using UnityEngine;

namespace QFS.Demo
{
    public sealed partial class FaceAndSpeechDemo
    {
        private static readonly string[] EmotionModes = { "Replace emotions", "Combine with emotions" };
        private static readonly string[] HeadModes = { "Additive", "Replace", "Off" };
        private static readonly string[] Sources = { "iFacialMocap", "Rokoko Studio" };

        [SerializeField] private FaceCapturePlayback _take;
        [SerializeField] private CharacterSpeech[] _crowd;

        private readonly FaceCaptureFrame _frame = new FaceCaptureFrame();
        private FaceCaptureConnection _connection;
        private bool _publishing;
        private float _jaw;
        private float _smile;
        private float _brows;
        private float _blink;
        private Vector2 _eyes;
        private Vector3 _head;
        private string _address = "192.168.0.10";
        private int _source;
        private SpeechTicket _bark;

        private CharacterFaceCapture Capture => _speech.Capture;

        private void StartFace()
        {
            _connection = ScriptableObject.CreateInstance<FaceCaptureConnection>();
        }

        private void DestroyFace() => Destroy(_connection);

        private void FaceTab()
        {
            var capture = Capture;
            if (capture == null) return;
            Heading("Drive the face from script", "Publish ARKit weights, eye angles and head rotation. While your script drives the mouth, speech yields it and reports YieldedToOtherSource.");
            _publishing = GUILayout.Toggle(_publishing, "Publish every frame");
            _jaw = Slider("jawOpen", _jaw, 0f, 1f);
            _smile = Slider("mouthSmile", _smile, 0f, 1f);
            _brows = Slider("browInnerUp", _brows, 0f, 1f);
            _blink = Slider("eyeBlink", _blink, 0f, 1f);
            _eyes.x = Slider("Eye yaw", _eyes.x, -30f, 30f, "0");
            _eyes.y = Slider("Eye pitch", _eyes.y, -20f, 20f, "0");
            _head.y = Slider("Head yaw", _head.y, -40f, 40f, "0");
            _head.x = Slider("Head pitch", _head.x, -25f, 25f, "0");
            if (GUILayout.Button("Release the face (ClearSource)"))
            {
                _publishing = false;
                capture.ClearSource();
            }

            Heading("How capture mixes in", null);
            capture.EmotionMode = (FaceCaptureEmotionMode)GUILayout.SelectionGrid((int)capture.EmotionMode, EmotionModes, 2);
            GUILayout.Label("Head");
            capture.HeadMode = (FaceCaptureHeadMode)GUILayout.SelectionGrid((int)capture.HeadMode, HeadModes, 3);
            capture.Weight = Slider("Capture weight", capture.Weight, 0f, 1f);

            Heading("Play a recorded take", "A face performance asset recorded in the Face Capture window, or baked from a speech line.");
            if (_take != null)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Play")) _take.Play();
                if (GUILayout.Button("Pause")) _take.Pause();
                if (GUILayout.Button("Stop")) _take.Stop();
                GUILayout.EndHorizontal();
                float duration = _take.Performance != null ? _take.Performance.Duration : 0f;
                float time = Slider("Take time", _take.Time, 0f, duration);
                if (!Mathf.Approximately(time, _take.Time)) _take.Seek(time);
            }

            Heading("Live capture from a phone", "Stream ARKit tracking from iFacialMocap or Rokoko Studio over the local network.");
            _source = GUILayout.SelectionGrid(_source, Sources, 2);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Address", GUILayout.Width(60f));
            _address = GUILayout.TextField(_address);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Connect"))
            {
                _connection.Kind = (FaceCaptureSourceKind)_source;
                _connection.Address = _address;
                capture.Connection = null;
                capture.Connection = _connection;
            }
            if (GUILayout.Button("Disconnect")) capture.Connection = null;
            GUILayout.EndHorizontal();
            GUILayout.Label(ConnectionStatus(capture), _wrapped);
        }

        private static string ConnectionStatus(CharacterFaceCapture capture)
        {
            var status = capture.SourceStatus;
            return status.State == FaceCaptureSourceState.Receiving
                ? $"Receiving ({status.FramesReceived} frames). {status.Message}"
                : $"{status.State}: {status.Message}";
        }

        private void UpdateFace()
        {
            var capture = Capture;
            if (!_publishing || capture == null) return;
            _frame.Clear();
            _frame.Set(FaceCaptureShape.JawOpen, _jaw);
            _frame.Set(FaceCaptureShape.MouthSmileLeft, _smile);
            _frame.Set(FaceCaptureShape.MouthSmileRight, _smile);
            _frame.Set(FaceCaptureShape.BrowInnerUp, _brows);
            _frame.Set(FaceCaptureShape.EyeBlinkLeft, _blink);
            _frame.Set(FaceCaptureShape.EyeBlinkRight, _blink);
            _frame.SetEyeAngles(_eyes, _eyes);
            _frame.SetHeadRotation(Quaternion.Euler(-_head.x, _head.y, 0f));
            capture.Publish(_frame);
        }

        private void CrowdTab()
        {
            Heading("Crowds", "Many characters talking at once, without text. Lines are cheap: a few microseconds per talker each frame.");
            foreach (var member in _crowd)
                if (!member.gameObject.activeSelf) member.gameObject.SetActive(true);
            if (GUILayout.Button("Everyone babbles"))
                for (int index = 0; index < _crowd.Length; index++)
                    _crowd[index].Babble(Random.Range(1.5f, 4f), Interrupting());
            if (GUILayout.Button("Everyone says the same bark (prepared once)"))
            {
                _bark ??= SpeechTicket.Prepare("Hey! Over here!");
                foreach (var member in _crowd) member.Say(_bark, Interrupting());
            }
            if (GUILayout.Button("Everyone stops"))
                foreach (var member in _crowd) member.StopTalking();
            int talking = 0;
            foreach (var member in _crowd)
                if (member.IsTalking) talking++;
            GUILayout.Label($"Talking: {talking} / {_crowd.Length}");
        }
    }
}
