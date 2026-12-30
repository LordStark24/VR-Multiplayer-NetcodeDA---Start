using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterPartSelection
    {
        public sealed class PartEntry
        {
            public string DefinitionId;
            public int PartIndex;
            public int AnchorIndex = -1;
            public string AnchorPath;
            public GameObject ShellInstance;
            public Transform AnchorTransform;
            public bool OwnsAnchor;
            public Transform RigRoot;
            public string AnchorName;
            public Matrix4x4 AnchorToRig = Matrix4x4.identity;
            public GameObject OwnedObject => ShellInstance != null ? ShellInstance : OwnsAnchor && AnchorTransform != null ? AnchorTransform.gameObject : null;
        }

        private readonly Dictionary<string, PartEntry> _byDefinitionId = new Dictionary<string, PartEntry>(StringComparer.Ordinal);
        private readonly Dictionary<int, PartEntry> _byPartIndex = new Dictionary<int, PartEntry>();

        public event Action<PartEntry> PartAttached;
        public event Action<PartEntry> PartDetached;

        public bool TryGetEntry(string definitionId, out PartEntry entry)
        {
            return _byDefinitionId.TryGetValue(definitionId, out entry);
        }

        public bool TryGetEntryByPart(int partIndex, out PartEntry entry)
        {
            return _byPartIndex.TryGetValue(partIndex, out entry);
        }

        public Transform GetPartAnchor(string definitionId)
        {
            if (!_byDefinitionId.TryGetValue(definitionId, out var entry)) return null;
            if (entry.AnchorTransform == null && entry.RigRoot != null && entry.AnchorName != null)
            {
                var anchor = new GameObject(entry.AnchorName);
                anchor.transform.SetParent(entry.RigRoot, false);
                anchor.transform.localPosition = entry.AnchorToRig.GetColumn(3);
                anchor.transform.localRotation = entry.AnchorToRig.rotation;
                anchor.transform.localScale = entry.AnchorToRig.lossyScale;
                entry.AnchorTransform = anchor.transform; entry.OwnsAnchor = true;
            }
            return entry.AnchorTransform;
        }

        public GameObject TryGetPartInstance(string definitionId)
        {
            return _byDefinitionId.TryGetValue(definitionId, out var entry) ? entry.ShellInstance : null;
        }

        public IEnumerable<PartEntry> Entries => _byPartIndex.Values;

        internal void Register(PartEntry entry, Transform actorRoot, bool notify = true)
        {
            if (!_byDefinitionId.ContainsKey(entry.DefinitionId)) _byDefinitionId.Add(entry.DefinitionId, entry);
            _byPartIndex[entry.PartIndex] = entry;
            entry.RigRoot = actorRoot;
            if (entry.AnchorTransform == null && !string.IsNullOrEmpty(entry.AnchorPath) && actorRoot != null)
            {
                Transform anchor = actorRoot.Find(entry.AnchorPath);
                entry.AnchorTransform = anchor;
            }
            if (notify) PartAttached?.Invoke(entry);
        }

        internal void NotifyAttached(HashSet<GameObject> retainedOwners = null, Func<bool> isCurrent = null)
        {
            var notified = new HashSet<GameObject>();
            foreach (var entry in new List<PartEntry>(_byPartIndex.Values))
            {
                if (isCurrent != null && !isCurrent()) return;
                if (entry.ShellInstance != null && (retainedOwners == null || !retainedOwners.Contains(entry.ShellInstance))
                    && notified.Add(entry.ShellInstance)) PartAttached?.Invoke(entry);
            }
        }

        internal void ClearAll(HashSet<GameObject> retainedOwners = null)
        {
            var detached = new HashSet<GameObject>();
            var entries = new List<PartEntry>(_byPartIndex.Values);
            _byDefinitionId.Clear();
            _byPartIndex.Clear();
            foreach (var entry in entries)
            {
                if (entry.OwnsAnchor && entry.AnchorTransform != null
                    && (retainedOwners == null || !retainedOwners.Contains(entry.AnchorTransform.gameObject))) RuntimeObjects.Destroy(entry.AnchorTransform.gameObject);
                if (entry.ShellInstance != null)
                {
                    if ((retainedOwners == null || !retainedOwners.Contains(entry.ShellInstance)) && detached.Add(entry.ShellInstance))
                    {
                        PartDetached?.Invoke(entry);
                        RuntimeObjects.Destroy(entry.ShellInstance);
                    }
                }
            }
        }
    }
}
