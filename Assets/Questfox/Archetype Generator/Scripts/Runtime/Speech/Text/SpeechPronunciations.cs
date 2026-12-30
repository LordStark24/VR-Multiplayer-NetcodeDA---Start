using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "Archetype Generator/Speech Pronunciations", fileName = "Speech Pronunciations")]
    public sealed class SpeechPronunciations : ScriptableObject
    {
        public List<SpeechPronunciationEntry> Entries = new List<SpeechPronunciationEntry>();

        [NonSerialized] private SpeechPronunciationTable _table;
        [NonSerialized] private int _built = -1;
        [NonSerialized] private int _revision;

        internal int Revision => _revision;

        internal SpeechPronunciationTable Table
        {
            get
            {
                if (_table != null && _built == Entries.Count) return _table;
                _table = new SpeechPronunciationTable(Entries, this);
                _built = Entries.Count;
                return _table;
            }
        }

        public void Set(string word, string arpabet)
        {
            Entries.RemoveAll(entry => string.Equals(entry.Word, word, StringComparison.OrdinalIgnoreCase));
            Entries.Add(new SpeechPronunciationEntry { Word = word, Phones = arpabet });
            _table = null;
            _revision++;
        }

        private void OnValidate()
        {
            _table = null;
            _revision++;
        }
    }
}
