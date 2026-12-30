using System;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class MaterialRenderState : IEquatable<MaterialRenderState>
    {
        [Serializable]
        public struct Member : IEquatable<Member>
        {
            public string Name;
            public int Type;
            public Vector4 Value;
            public string Text;
            public bool Equals(Member other) => Name == other.Name && Type == other.Type && Value.Equals(other.Value) && Text == other.Text;
            public override bool Equals(object obj) => obj is Member other && Equals(other);
            public override int GetHashCode()
            {
                unchecked { return (((Name?.GetHashCode() ?? 0) * 397 ^ Type) * 397 ^ Value.GetHashCode()) * 397 ^ (Text?.GetHashCode() ?? 0); }
            }
        }

        [SerializeField] private Member[] _members = Array.Empty<Member>();
        [SerializeField] private bool _doubleSidedGI;
        public MaterialRenderState(Member[] members) { _members = (Member[])members.Clone(); }
        internal MaterialRenderState(Member[] members, bool doubleSidedGI) : this(members) { _doubleSidedGI = doubleSidedGI; }
        public System.Collections.Generic.IReadOnlyList<Member> Members => Array.AsReadOnly(_members);
        internal int CullMode => (int)Float("_Cull", Float("_CullMode", 2));
        internal bool ZWrite => Float("_ZWrite", 1) != 0;
        internal int ZTest => (int)Float("_ZTest", Float("_ZTestTransparent", 4));
        internal int BlendSrc => (int)Float("_SrcBlend", 1);
        internal int BlendDst => (int)Float("_DstBlend", 0);
        internal bool AlphaClip => Float("_AlphaClip", Float("_AlphaCutoffEnable", 0)) != 0
            || Array.Exists(_members, member => member.Name == "keyword:_ALPHATEST_ON");
        internal bool DoubleSided => _doubleSidedGI;

        private float Float(string property, float fallback)
        {
            string name = "property:" + property;
            foreach (var member in _members)
                if (member.Name == name) return member.Value.x;
            return fallback;
        }
        public bool Equals(MaterialRenderState other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null || _members.Length != other._members.Length) return false;
            for (int i = 0; i < _members.Length; i++) if (!_members[i].Equals(other._members[i])) return false;
            return true;
        }
        public override bool Equals(object obj) => obj is MaterialRenderState other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                foreach (var member in _members) hash = hash * 397 ^ member.GetHashCode();
                return hash;
            }
        }
    }
}
