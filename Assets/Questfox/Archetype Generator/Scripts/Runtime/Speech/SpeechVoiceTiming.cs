using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace QFS
{
    public sealed class SpeechVoiceTiming : ScriptableObject
    {
        internal const float LengthTolerance = .02f;
        private const float StepsPerDecibel = 2f;

        [SerializeField] private AudioClip _clip;
        [SerializeField] private float _length;
        [SerializeField] private byte[] _loudness = Array.Empty<byte>();
        [SerializeField] private string _audioHash = string.Empty;
        [SerializeField] private string _script = string.Empty;
        [SerializeField] private string _marksAudioHash = string.Empty;
        [SerializeField] private string _marksSource = string.Empty;
        [SerializeField] private List<SpeechVoiceTimingWord> _words = new List<SpeechVoiceTimingWord>();
        [SerializeField] private List<SpeechVoiceTimingPhone> _phones = new List<SpeechVoiceTimingPhone>();
        [SerializeField] private string _contentHash = string.Empty;

        [NonSerialized] private readonly object _gate = new object();
        [NonSerialized] private float[] _energy;
        [NonSerialized] private SpeechVoiceMarks _marks;

        public AudioClip Clip => _clip;

        public float Length => _length;

        public string Script => _script;

        public bool HasMarks => _words.Count > 0 && _marksAudioHash == _audioHash;

        public string MarksSource => _marksSource;

        internal bool IsAnalysed => _loudness.Length > 0;

        internal string AudioHash => _audioHash;

        internal IReadOnlyList<SpeechVoiceTimingWord> Words => _words;

        internal IReadOnlyList<SpeechVoiceTimingPhone> Phones => _phones;

        internal string ContentKey => _contentHash;

        internal float[] Energy
        {
            get
            {
                lock (_gate)
                {
                    if (_energy != null) return _energy;
                    _energy = new float[_loudness.Length];
                    for (int index = 0; index < _energy.Length; index++) _energy[index] = -_loudness[index] / StepsPerDecibel;
                    return _energy;
                }
            }
        }

        internal SpeechVoiceMarks Marks
        {
            get
            {
                if (!HasMarks) return null;
                lock (_gate) return _marks ??= new SpeechVoiceMarks(_script, WordSpans(), PhoneSegments());
            }
        }

        internal bool Fits(AudioClip clip) => IsAnalysed && clip == _clip && Math.Abs(clip.length - _length) <= LengthTolerance && IsCurrentAudio();

        internal void SetAnalysis(AudioClip clip, float length, float[] energy, string audioHash)
        {
            _clip = clip;
            _length = length;
            _loudness = new byte[energy.Length];
            for (int index = 0; index < energy.Length; index++) _loudness[index] = (byte)Math.Min(255.0, Math.Max(0.0, Math.Round(-energy[index] * StepsPerDecibel)));
            _audioHash = audioHash;
            Changed();
        }

        internal void SetMarks(string script, List<SpeechVoiceTimingWord> words, List<SpeechVoiceTimingPhone> phones, string source)
        {
            _script = script;
            _words = words;
            _phones = phones;
            _marksSource = source;
            _marksAudioHash = _audioHash;
            Changed();
        }

        internal void ClearMarks() => SetMarks(string.Empty, new List<SpeechVoiceTimingWord>(), new List<SpeechVoiceTimingPhone>(), string.Empty);

        private void OnValidate()
        {
            lock (_gate)
            {
                _energy = null;
                _marks = null;
            }
        }

        private void Changed()
        {
            OnValidate();
            var content = new StringBuilder(_audioHash).Append('|').Append(_length.ToString("R", CultureInfo.InvariantCulture)).Append('|').Append(Convert.ToBase64String(_loudness));
            if (HasMarks)
            {
                content.Append('|').Append(_script);
                foreach (var word in _words) content.Append('|').Append(word.CharStart).Append(',').Append(word.CharLength).Append(',').Append(Seconds(word.Start)).Append(',').Append(Seconds(word.End));
                foreach (var phone in _phones) content.Append('|').Append(phone.Arpabet).Append(',').Append(phone.Word).Append(',').Append(Seconds(phone.Start)).Append(',').Append(Seconds(phone.End));
            }
            _contentHash = Hash128.Compute(content.ToString()).ToString();
        }

#if UNITY_EDITOR
        private bool IsCurrentAudio()
        {
            string path = UnityEditor.AssetDatabase.GetAssetPath(_clip);
            return string.IsNullOrEmpty(path) || UnityEditor.AssetDatabase.GetAssetDependencyHash(path).ToString() == _audioHash;
        }
#else
        private static bool IsCurrentAudio() => true;
#endif

        private static string Seconds(float time) => time.ToString("R", CultureInfo.InvariantCulture);

        private SpeechWord[] WordSpans()
        {
            var words = new SpeechWord[_words.Count];
            for (int index = 0; index < words.Length; index++)
                words[index] = new SpeechWord { CharStart = _words[index].CharStart, CharEnd = _words[index].CharStart + _words[index].CharLength, Start = _words[index].Start, End = _words[index].End };
            return words;
        }

        private SpeechSegment[] PhoneSegments()
        {
            var segments = new List<SpeechSegment>(_phones.Count);
            foreach (var phone in _phones)
                if (phone.Word >= 0 && phone.Word < _words.Count && SpeechPhones.TryParse(phone.Arpabet, out byte sound, out byte stress))
                    segments.Add(new SpeechSegment { Kind = SpeechSegmentKind.Phone, Phone = sound, Stress = stress, Start = phone.Start, End = phone.End, Amount = 1f, Word = phone.Word, Timed = true });
            return segments.ToArray();
        }
    }
}
