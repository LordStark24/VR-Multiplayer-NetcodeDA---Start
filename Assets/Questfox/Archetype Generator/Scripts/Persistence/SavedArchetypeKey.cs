using System;

namespace QFS
{
    internal readonly struct SavedArchetypeKey : IEquatable<SavedArchetypeKey>
    {
        private readonly string _id;
        private readonly string _name;

        public SavedArchetypeKey(string id, string name)
        {
            _id = id;
            _name = name;
        }

        public bool Equals(SavedArchetypeKey other) => _id == other._id && _name == other._name;
        public override bool Equals(object other) => other is SavedArchetypeKey key && Equals(key);
        public override int GetHashCode() => HashCode.Combine(_id, _name);
    }
}
