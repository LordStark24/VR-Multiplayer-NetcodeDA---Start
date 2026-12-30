using System;
using System.Collections.Generic;
using System.Text;

namespace QFS
{
    internal sealed partial class GeometryKey
    {
        public sealed class KeySource
        {
            public int PartIndex;
            public string OrdinaryContentKey;
            public int RecordIndex;
            public int DescriptorIndex;
            public int SubmeshIndex;
            public int Role;
            public int Slot;
        }

        public readonly string BindingHash;
        public readonly string Layout;
        public readonly int BodyIndex;
        public readonly bool StandaloneSegment;
        public readonly int StandalonePartIndex;
        private readonly List<KeySource> _sources;
        private readonly float[] _stableValues;
        private string _canonical;
        private string _portableCanonical;

        public string Canonical => _canonical ??= BuildCanonical();

        private readonly int _hashCode;
        private readonly int _liveHatSolver;

        public GeometryKey(string bindingHash, string layout, int bodyIndex, bool standalone, int standalonePartIndex, List<KeySource> sources, float[] stableValues)
        {
            BindingHash = bindingHash;
            _liveHatSolver = LiveHatSolver();
            Layout = layout;
            BodyIndex = bodyIndex;
            StandaloneSegment = standalone;
            StandalonePartIndex = standalonePartIndex;
            _sources = sources.ConvertAll(source => new KeySource { PartIndex = source.PartIndex,
                OrdinaryContentKey = source.OrdinaryContentKey, RecordIndex = source.RecordIndex, DescriptorIndex = source.DescriptorIndex,
                SubmeshIndex = source.SubmeshIndex, Role = source.Role, Slot = source.Slot });
            _stableValues = new float[stableValues.Length];
            for (int i = 0; i < stableValues.Length; i++) _stableValues[i] = CanonicalFloat(stableValues[i]);
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(BindingHash ?? "");
                hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Layout ?? "");
                hash = hash * 31 + BodyIndex;
                hash = hash * 31 + StandalonePartIndex;
                hash = hash * 31 + (StandaloneSegment ? 1 : 0);
                foreach (var source in _sources)
                    hash = ((hash * 31 + source.PartIndex) * 31 + source.Role) * 31 + source.Slot;
                foreach (float value in _stableValues)
                    hash = hash * 31 + BitConverter.SingleToInt32Bits(value);
                hash = hash * 31 + _liveHatSolver;
                _hashCode = hash;
            }
        }

        public static float CanonicalFloat(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), "nonfinite stable morph value");
            if (value == 0f)
                return 0f;
            return value;
        }

        internal string PortableCanonical(CharacterCatalogSO catalog) => _portableCanonical ??= BuildPortableCanonical(catalog);

        private string BuildCanonical()
        {
            var builder = new StringBuilder(256);
            builder.Append(BindingHash).Append('|').Append(Layout).Append('|').Append(BodyIndex).Append('|')
                .Append(StandaloneSegment ? 'S' : 'M').Append('|').Append(StandalonePartIndex).Append('|');
            foreach (var source in _sources)
                builder.Append(source.PartIndex).Append(',').Append(source.OrdinaryContentKey).Append(',')
                    .Append(source.Role).Append(',').Append(source.Slot).Append(',').Append(source.RecordIndex).Append(',').Append(source.DescriptorIndex).Append(',').Append(source.SubmeshIndex).Append(';');
            AppendStableValues(builder);
            return builder.ToString();
        }

        private string BuildPortableCanonical(CharacterCatalogSO catalog)
        {
            var builder = new StringBuilder(256);
            builder.Append(Layout).Append('|').Append(catalog.Bodies[BodyIndex].DefinitionId).Append('|')
                .Append(StandaloneSegment ? 'S' : 'M').Append('|').Append(StandalonePartIndex >= 0 ? catalog.Parts[StandalonePartIndex].PartGuid : "-").Append('|');
            foreach (var source in _sources)
                builder.Append(catalog.Parts[source.PartIndex].PartGuid).Append(',').Append(source.OrdinaryContentKey).Append(',')
                    .Append(source.Role).Append(',').Append(source.Slot).Append(',').Append(source.RecordIndex).Append(',')
                    .Append(source.DescriptorIndex >= 0 ? catalog.Materials[source.DescriptorIndex].MaterialResourceAddress : "-").Append(',').Append(source.SubmeshIndex).Append(';');
            AppendStableValues(builder);
            return builder.ToString();
        }

        private void AppendStableValues(StringBuilder builder)
        {
            builder.Append('#');
            foreach (float value in _stableValues)
                builder.Append(value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
        }

        private static int LiveHatSolver()
        {
            if (!HatStyleRuntime.Enabled) return 0;
            return HatStyleRuntime.DirectionalHair ? 2 : 1;
        }

        public override int GetHashCode() => _hashCode;

        public override bool Equals(object obj)
        {
            if (!(obj is GeometryKey other)) return false;
            if (ReferenceEquals(this, other)) return true;
            if (_hashCode != other._hashCode || _liveHatSolver != other._liveHatSolver || StandaloneSegment != other.StandaloneSegment
                || StandalonePartIndex != other.StandalonePartIndex || BodyIndex != other.BodyIndex
                || !string.Equals(BindingHash, other.BindingHash, StringComparison.Ordinal) || !string.Equals(Layout, other.Layout, StringComparison.Ordinal)
                || _sources.Count != other._sources.Count || _stableValues.Length != other._stableValues.Length)
                return false;
            for (int i = 0; i < _sources.Count; i++)
            {
                KeySource a = _sources[i], b = other._sources[i];
                if (a.PartIndex != b.PartIndex || a.RecordIndex != b.RecordIndex || a.DescriptorIndex != b.DescriptorIndex || a.SubmeshIndex != b.SubmeshIndex
                    || a.Role != b.Role || a.Slot != b.Slot || !string.Equals(a.OrdinaryContentKey, b.OrdinaryContentKey, StringComparison.Ordinal))
                    return false;
            }
            for (int i = 0; i < _stableValues.Length; i++)
                if (BitConverter.SingleToInt32Bits(_stableValues[i]) != BitConverter.SingleToInt32Bits(other._stableValues[i])) return false;
            return true;
        }
    }
}
