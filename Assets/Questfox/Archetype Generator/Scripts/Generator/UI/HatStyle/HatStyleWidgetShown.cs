using System;

namespace QFS
{
    internal readonly struct HatStyleWidgetShown : IEquatable<HatStyleWidgetShown>
    {
        readonly bool _hasHat;
        readonly string _hat;
        readonly HatStyle _style;
        readonly string _personality;
        readonly HatStyleMode _mode;

        internal HatStyleWidgetShown(bool hasHat, string hat, HatStyle style, string personality, HatStyleMode mode)
        {
            _hasHat = hasHat;
            _hat = hat;
            _style = style;
            _personality = personality;
            _mode = mode;
        }

        public bool Equals(HatStyleWidgetShown other) => _hasHat == other._hasHat && string.Equals(_hat, other._hat, StringComparison.Ordinal)
            && _style == other._style && string.Equals(_personality, other._personality, StringComparison.Ordinal) && _mode == other._mode;

        public override bool Equals(object obj) => obj is HatStyleWidgetShown other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_hasHat, _hat, _style, _personality, _mode);
    }
}
