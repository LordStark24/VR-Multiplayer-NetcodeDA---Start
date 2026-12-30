using System;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace QFS
{
    internal sealed class HatFinishStencil : IDisposable
    {
        internal const int FirstRowCost = 3;
        internal const int CertifiedRowCostUlps = 2;

        NativeArray<int> _edgeOffsets, _edgeFeet, _reachOffsets, _reachFeet, _edgeFixOffsets, _edgeFixes, _reachFixOffsets, _reachFixes;
        bool _matchesAuthoredCosts;

        internal static float Edge => HatHairReaction.FreeEdgeDegrees * Mathf.Deg2Rad;
        internal static float Reach => HatHairReaction.BridgeDegrees * Mathf.Deg2Rad;

        internal static int[] Constants(int width, int height)
        {
            using var constants = new NativeArray<int>(FirstRowCost + 2 * height, Allocator.TempJob);
            new HatFinishConstantsJob { Constants = constants, Width = width, Height = height, Edge = Edge, Reach = Reach }.Run();
            return constants.ToArray();
        }

        internal static bool MatchCertifiedCosts(int[] baked, int[] actual)
        {
            if (baked == null || baked.Length != actual.Length) return false;
            for (int i = 0; i < FirstRowCost; i++)
                if (baked[i] != actual[i]) return false;
            for (int i = FirstRowCost; i < actual.Length; i++)
                if (Math.Abs((long)actual[i] - baked[i]) > CertifiedRowCostUlps) return false;
            return true;
        }

        internal static HatFinishStencil Load()
        {
            var asset = Resources.Load<HatFinishStencilSO>(HatFinishStencilSO.ResourcePath);
            if (asset == null)
            {
                Debug.LogWarning("Archetype Generator: Resources/" + HatFinishStencilSO.ResourcePath + " is missing; hat style edits use the slower finish.");
                return null;
            }
            try
            {
                if (asset.Width != HatFinishSparseJob.Width || asset.Height != DirectionGrid.Height || asset.Width != DirectionGrid.Width) return null;
                if (!MatchCertifiedCosts(asset.Constants, Constants(asset.Width, asset.Height))) return null;
                return new HatFinishStencil
                {
                    _matchesAuthoredCosts = MatchCertifiedCosts(asset.Constants, DirectionGrid.FinishCosts()),
                    _edgeOffsets = new NativeArray<int>(asset.EdgeOffsets, Allocator.Persistent),
                    _edgeFeet = new NativeArray<int>(asset.EdgeFeet, Allocator.Persistent),
                    _reachOffsets = new NativeArray<int>(asset.ReachOffsets, Allocator.Persistent),
                    _reachFeet = new NativeArray<int>(asset.ReachFeet, Allocator.Persistent),
                    _edgeFixOffsets = new NativeArray<int>(asset.EdgeFixOffsets, Allocator.Persistent),
                    _edgeFixes = new NativeArray<int>(asset.EdgeFixes, Allocator.Persistent),
                    _reachFixOffsets = new NativeArray<int>(asset.ReachFixOffsets, Allocator.Persistent),
                    _reachFixes = new NativeArray<int>(asset.ReachFixes, Allocator.Persistent),
                };
            }
            finally
            {
                Resources.UnloadAsset(asset);
            }
        }

        internal HatFinishSparseJob Job(NativeArray<float> raw, NativeArray<float> hard, float open) => new HatFinishSparseJob
        {
            Raw = raw, Hard = hard, Height = DirectionGrid.Height, Open = open,
            EdgeOffsets = _edgeOffsets, EdgeFeet = _edgeFeet, ReachOffsets = _reachOffsets, ReachFeet = _reachFeet,
            EdgeFixOffsets = _edgeFixOffsets, EdgeFixes = _edgeFixes, ReachFixOffsets = _reachFixOffsets, ReachFixes = _reachFixes,
        };

        // A second set of the same tables, for hat map jobs (HatPrep): a job worker cannot read tables that a job scheduled
        // by the main thread is holding.
        internal HatFinishStencil ForJobs() => new HatFinishStencil
        {
            _edgeOffsets = new NativeArray<int>(_edgeOffsets, Allocator.Persistent), _edgeFeet = new NativeArray<int>(_edgeFeet, Allocator.Persistent),
            _reachOffsets = new NativeArray<int>(_reachOffsets, Allocator.Persistent), _reachFeet = new NativeArray<int>(_reachFeet, Allocator.Persistent),
            _edgeFixOffsets = new NativeArray<int>(_edgeFixOffsets, Allocator.Persistent), _edgeFixes = new NativeArray<int>(_edgeFixes, Allocator.Persistent),
            _reachFixOffsets = new NativeArray<int>(_reachFixOffsets, Allocator.Persistent), _reachFixes = new NativeArray<int>(_reachFixes, Allocator.Persistent),
            _matchesAuthoredCosts = _matchesAuthoredCosts
        };

        internal bool TryFinishAuthored(float[] hits, out float[] hard)
        {
            hard = null;
            if (!_matchesAuthoredCosts) return false;
            var scratch = HatPrep.OnWorker ? Allocator.Temp : Allocator.TempJob;
            using var raw = new NativeArray<float>(hits, scratch);
            using var interior = new NativeArray<float>(hits.Length, scratch, NativeArrayOptions.UninitializedMemory);
            var job = Job(raw, interior, DirectionGrid.Open);
            if (HatPrep.OnWorker) HatNativeKernels.Direct.Finish(ref job); else job.Run();
            raw.CopyTo(hits);
            hard = interior.ToArray();
            return true;
        }

        public void Dispose()
        {
            _edgeOffsets.Dispose(); _edgeFeet.Dispose(); _reachOffsets.Dispose(); _reachFeet.Dispose();
            _edgeFixOffsets.Dispose(); _edgeFixes.Dispose(); _reachFixOffsets.Dispose(); _reachFixes.Dispose();
        }
    }
}
