using System.Collections.Generic;

namespace QFS
{
    internal sealed class AuthoredExpression
    {
        internal static readonly AuthoredExpression None = new AuthoredExpression(0, new float[ExpressionBlendSpace.WeightCount]);

        private readonly int _slots;
        private readonly float[] _weights;

        internal bool IsEmpty => _slots == 0;

        private AuthoredExpression(int slots, float[] weights)
        {
            _slots = slots;
            _weights = weights;
        }

        internal AuthoredExpression With(IReadOnlyDictionary<int, float> weights)
        {
            var copy = (float[])_weights.Clone();
            int slots = _slots;
            foreach (var (slot, weight) in weights)
            {
                copy[slot] = weight * .01f;
                slots |= 1 << slot;
            }
            return new AuthoredExpression(slots, copy);
        }

        internal void Overlay(float[] weights)
        {
            for (int slot = 0; slot < weights.Length; slot++)
                if (Covers(slot)) weights[slot] = _weights[slot];
        }

        internal bool Matches(AuthoredExpression other)
        {
            if (_slots != other._slots) return false;
            for (int slot = 0; slot < _weights.Length; slot++)
                if (Covers(slot) && _weights[slot] != other._weights[slot]) return false;
            return true;
        }

        private bool Covers(int slot) => (_slots & (1 << slot)) != 0;
    }
}
