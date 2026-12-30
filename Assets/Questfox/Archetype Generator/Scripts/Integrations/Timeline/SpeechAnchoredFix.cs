using System;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public struct SpeechAnchoredFix : IEquatable<SpeechAnchoredFix>
    {
        [SerializeField] private string _source;
        [SerializeField] private int _word;
        [SerializeField] private float _shift;
        [SerializeField] private float _amount;

        public SpeechAnchoredFix(string source, int word, float shift, float amount)
        {
            _source = source;
            _word = word;
            _shift = shift;
            _amount = amount;
        }

        public string Source => _source;

        public int Word => _word;

        public float Shift => _shift;

        public float Amount => _amount;

        internal SpeechAnchoredFix At(string source, int word) => new SpeechAnchoredFix(source, word, _shift, _amount);

        public bool Equals(SpeechAnchoredFix other)
            => string.Equals(_source, other._source, StringComparison.Ordinal) && _word == other._word && _shift.Equals(other._shift) && _amount.Equals(other._amount);

        public override bool Equals(object obj) => obj is SpeechAnchoredFix other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_source, _word, _shift, _amount);
    }
}
