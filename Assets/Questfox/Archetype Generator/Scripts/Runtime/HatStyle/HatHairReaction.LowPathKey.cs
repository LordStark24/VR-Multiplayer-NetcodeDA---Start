using System;

namespace QFS
{
    internal static partial class HatHairReaction
    {
        readonly struct LowPathKey : IEquatable<LowPathKey>
        {
            readonly FreeAnswer _top;
            readonly int _group;
            readonly string _scalpKey;
            readonly BodySlab _body;

            internal LowPathKey(FreeAnswer top, int group, string scalpKey, BodySlab body)
            {
                _top = top;
                _group = group;
                _scalpKey = scalpKey;
                _body = body;
            }

            public bool Equals(LowPathKey other) => ReferenceEquals(_top, other._top) && _group == other._group && _scalpKey == other._scalpKey && ReferenceEquals(_body, other._body);

            public override bool Equals(object other) => other is LowPathKey key && Equals(key);

            public override int GetHashCode() => HashCode.Combine(_top, _group, _scalpKey, _body);
        }
    }
}
