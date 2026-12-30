using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class GeometryStore
    {
        public enum EntryState { Building, Ready, Failed }

        public sealed class Entry
        {
            public GeometryKey Key;
            public GeometryArtifact Artifact;
            public EntryState State;
            public int WaiterCount;
            public ulong LastUsedFrame;
            public GeometryBuild Build;
            public Dictionary<int, MeshSourceView> Views;
            public Dictionary<int, CapturePayloadView> Captures;
            public RenderGroupPlan Group;
            public ResolvedCharacter Resolved;
            public int SourceCursor;
            internal bool Exclusive;
        }

        public const long SoftBudgetBytes = 128 * 1024 * 1024;

        private readonly Dictionary<GeometryKey, Entry> _entries = new Dictionary<GeometryKey, Entry>();
        private readonly List<Entry> _lru = new List<Entry>();
        private long _trackedBytes;
        private ulong _frameCounter;
        private int _liveLeases;
        private long _liveBytes;
        private long _sharedLiveBytes;

        public int ReadyCount { get; private set; }
        public long TrackedBytes => _trackedBytes;
        public int EntryCount => _entries.Count;
        public int LiveLeaseCount => _liveLeases;
        public int BuildMisses { get; private set; }
        public int InFlightJoins { get; private set; }
        public int ReadyHits { get; private set; }
        public long LiveGeometryBytes => _liveBytes;

        public bool TryGetReady(GeometryKey key, out GeometryArtifact artifact)
        {
            artifact = null;
            if (!_entries.TryGetValue(key, out var entry) || entry.State != EntryState.Ready)
                return false;
            entry.LastUsedFrame = _frameCounter;
            ReadyHits++;
            artifact = entry.Artifact;
            return true;
        }

        public bool TryStartBuild(GeometryKey key, out Entry entry)
        {
            if (_entries.TryGetValue(key, out entry))
            {
                entry.WaiterCount++;
                InFlightJoins++;
                return false;
            }
            entry = new Entry { Key = key, State = EntryState.Building, WaiterCount = 1, LastUsedFrame = _frameCounter };
            _entries[key] = entry;
            BuildMisses++;
            return true;
        }

        public void PublishReady(Entry entry, GeometryArtifact artifact)
        {
            if (entry.Exclusive)
            {
                entry.Artifact = artifact; entry.State = EntryState.Ready;
                artifact.Exclusive = true;
                return;
            }
            entry.Artifact = artifact;
            entry.State = EntryState.Ready;
            artifact.Building = false;
            artifact.ReferenceCount = 0;
            _trackedBytes += (long)artifact.EstimateMemory(true);
            _lru.Add(entry);
            ReadyCount++;
        }

        public void PublishFailed(Entry entry)
        {
            entry.State = EntryState.Failed;
            entry.Artifact = null;
            if (_entries.TryGetValue(entry.Key, out var current) && ReferenceEquals(entry, current)) _entries.Remove(entry.Key);
        }

        public GeometryArtifact Lease(GeometryArtifact artifact)
        {
            if (artifact.ReferenceCount == 0)
            {
                _liveBytes += artifact.EstimatedMemoryBytes;
                if (!artifact.Exclusive) _sharedLiveBytes += artifact.EstimatedMemoryBytes;
            }
            artifact.ReferenceCount++;
            _liveLeases++;
            return artifact;
        }

        public void Release(GeometryArtifact artifact)
        {
            if (artifact == null)
                return;
            artifact.ReferenceCount--;
            if (artifact.ReferenceCount < 0) throw new InvalidOperationException("Geometry artifact released without a lease");
            if (artifact.ReferenceCount == 0)
            {
                _liveBytes -= (long)artifact.EstimatedMemoryBytes;
                if (!artifact.Exclusive) _sharedLiveBytes -= artifact.EstimatedMemoryBytes;
                if (artifact.Exclusive)
                {
                    artifact.EditableBuild?.Dispose(); artifact.EditableBuild = null;
                    RuntimeObjects.Destroy(artifact.Mesh);
                }
            }
            _liveLeases--;
            if (_entries.TryGetValue(artifact.Key, out var entry)) entry.LastUsedFrame = _frameCounter;
        }

        // Lets go of one unused entry per call. The geometry of characters removed a moment ago stays for a while,
        // so spawning them again soon reuses it.
        public void Tick(ulong frame)
        {
            _frameCounter = frame;
            long idleBytes = _trackedBytes - _sharedLiveBytes;
            if (idleBytes <= SoftBudgetBytes) return;
            int oldest = -1;
            for (int i = 0; i < _lru.Count; i++)
            {
                var entry = _lru[i];
                if (entry.State != EntryState.Ready || entry.Artifact == null || entry.Artifact.ReferenceCount > 0 || entry.WaiterCount > 0)
                    continue;
                if (oldest < 0 || entry.LastUsedFrame < _lru[oldest].LastUsedFrame) oldest = i;
            }
            if (oldest < 0) return;
            var unused = _lru[oldest];
            _trackedBytes -= (long)unused.Artifact.EstimatedMemoryBytes;
            ReadyCount--;
            RuntimeObjects.Destroy(unused.Artifact.Mesh);
            unused.Artifact = null; unused.State = EntryState.Failed;
            _entries.Remove(unused.Key); _lru.RemoveAt(oldest);
        }

        public int ReleaseUnusedContent()
        {
            if (_liveLeases != 0)
                throw new InvalidOperationException("GeometryStore reset requested with live artifact leases");
            foreach (var entry in _entries.Values)
                if (entry.State == EntryState.Building || entry.WaiterCount > 0) throw new InvalidOperationException("GeometryStore reset requested with in-flight consumers");

            int destroyed = 0;
            foreach (var entry in _entries)
            {
                if (entry.Value.Artifact == null)
                    continue;
                if (entry.Value.Artifact.Mesh != null)
                {
                    RuntimeObjects.Destroy(entry.Value.Artifact.Mesh);
                    destroyed++;
                }
            }
            _entries.Clear();
            _lru.Clear();
            _trackedBytes = 0;
            _liveLeases = 0;
            _liveBytes = 0;
            _sharedLiveBytes = 0;
            ReadyCount = 0;
            BuildMisses = 0; InFlightJoins = 0; ReadyHits = 0;
            return destroyed;
        }
    }
}
