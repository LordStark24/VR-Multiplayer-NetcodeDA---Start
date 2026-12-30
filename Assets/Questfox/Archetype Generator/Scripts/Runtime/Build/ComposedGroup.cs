using System;

namespace QFS
{
    internal readonly struct ComposedGroup
    {
        internal readonly string Level;
        internal readonly GeometryKey Key;

        internal ComposedGroup(string level, GeometryKey key)
        {
            Level = level;
            Key = key;
        }

        internal bool Same(ComposedGroup other) => string.Equals(Level, other.Level, StringComparison.Ordinal) && Key.Equals(other.Key);
    }
}
