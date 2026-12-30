using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class CharacterGeometry
    {
        private readonly List<RenderGroupInstance> _held = new List<RenderGroupInstance>();
        private readonly Dictionary<int, List<RenderGroupInstance>> _byPart = new Dictionary<int, List<RenderGroupInstance>>();

        public IReadOnlyList<RenderGroupInstance> Held => _held;

        internal sealed class SourceLease : IDisposable
        {
            private readonly GeometryStore _store;
            private GeometryArtifact _artifact;

            public SourceLease(GeometryStore store, GeometryArtifact artifact)
            {
                _store = store;
                if (artifact.EditableBuild != null)
                    artifact = new GeometryArtifact { Key = artifact.Key, Mesh = UnityEngine.Object.Instantiate(artifact.Mesh), Exclusive = true,
                        RigBoneIndices = artifact.RigBoneIndices, LiveChannels = artifact.LiveChannels, Envelopes = artifact.Envelopes,
                        EstimatedMemoryBytes = artifact.EstimatedMemoryBytes, InfluenceBytes = artifact.InfluenceBytes, FaceEligible = artifact.FaceEligible };
                _artifact = store.Lease(artifact);
            }

            internal UnityEngine.Mesh Mesh => _artifact.Mesh;
            internal SourceLease Retain() => new SourceLease(_store, _artifact);

            public void Dispose()
            {
                if (_artifact == null) return;
                _store.Release(_artifact);
                _artifact = null;
            }
        }

        public void Hold(RenderGroupInstance group)
        {
            _held.Add(group);
            foreach (var source in group.Plan.Sources)
            {
                if (!_byPart.TryGetValue(source.PartIndex, out var list))
                {
                    list = new List<RenderGroupInstance>();
                    _byPart[source.PartIndex] = list;
                }
                if (!list.Contains(group))
                    list.Add(group);
            }
        }

        public bool TryGetGroupsForPart(int partIndex, out List<RenderGroupInstance> groups)
        {
            return _byPart.TryGetValue(partIndex, out groups) && groups.Count > 0;
        }

        public bool ContainsPart(int partIndex)
        {
            return _byPart.ContainsKey(partIndex);
        }

        public IEnumerable<int> HeldPartIndices => _byPart.Keys;

        public void Clear()
        {
            _held.Clear();
            _byPart.Clear();
        }
    }
}
