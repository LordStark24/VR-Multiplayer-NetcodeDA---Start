using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class CharacterMorphState
    {
        private readonly Dictionary<int, float> _values = new Dictionary<int, float>();
        private readonly Dictionary<int, uint> _revisions = new Dictionary<int, uint>();

        public event Action<int> MorphChanged;

        public float GetValue(MorphId morph, float fallback = 0f)
        {
            return _values.TryGetValue(morph.Value, out float value) ? value : fallback;
        }

        public bool TryGetValue(MorphId morph, out float value)
        {
            return _values.TryGetValue(morph.Value, out value);
        }

        public uint Revision(MorphId morph)
        {
            return _revisions.TryGetValue(morph.Value, out uint revision) ? revision : 0;
        }

        public void SetValue(MorphId morph, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), "nonfinite morph value");
            if (_values.TryGetValue(morph.Value, out float current) && MathfApprox(current, value))
                return;
            _values[morph.Value] = value;
            _revisions[morph.Value] = (_revisions.TryGetValue(morph.Value, out uint revision) ? revision : 0) + 1;
            MorphChanged?.Invoke(morph.Value);
        }

        public void ApplyResolved(IEnumerable<ResolvedMorph> morphs)
        {
            var remaining = new HashSet<int>(_values.Keys);
            foreach (var morph in morphs)
            {
                remaining.Remove(morph.MorphIndex);
                SetValue(new MorphId(morph.MorphIndex), morph.Value);
            }
            foreach (int index in remaining) SetValue(new MorphId(index), 0f);
        }

        public void Clear()
        {
            _values.Clear();
            _revisions.Clear();
        }

        public IReadOnlyDictionary<int, float> Values => _values;

        private static bool MathfApprox(float a, float b)
        {
            return UnityEngine.Mathf.Approximately(a, b);
        }
    }
}
