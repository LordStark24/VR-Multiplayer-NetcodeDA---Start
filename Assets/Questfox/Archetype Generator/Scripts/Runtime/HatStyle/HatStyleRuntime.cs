using System;
using UnityEngine;

namespace QFS
{
    internal static partial class HatStyleRuntime
    {
        internal static bool Enabled { get; private set; } = true;
        internal static bool DirectionalHair { get; private set; }

        internal static IDisposable Compare(bool enabled, bool directionalHair = false)
        {
            var host = CharacterRuntimeHost.Instance;
            if (host.RegisteredActors.Count != 0 || host.HasWorkInFlight)
                throw new InvalidOperationException("Switch hat evaluation only between quiescent cohorts");
            var comparison = new Comparison(Enabled, DirectionalHair);
            host.ReleaseUnusedContent();
            ClearMaps();
            Enabled = enabled;
            DirectionalHair = enabled && directionalHair;
            return comparison;
        }

        static void ClearMaps()
        {
            HatFit.ClearCaches();
            HatHairReaction.ClearCaches();
            HatSkinTuck.ClearCaches();
        }

        internal static bool Affects(RenderGroupPlan group, ResolvedCharacter resolved, CharacterCatalogSO catalog) =>
            !string.IsNullOrEmpty(resolved.HatDefinitionId) && HeadWorn(group, resolved, catalog, hatToo: true);

        internal static bool Restyles(RenderGroupPlan group, ResolvedCharacter resolved, CharacterCatalogSO catalog) =>
            Affects(group, resolved, catalog) || resolved.GlassesDefinitionId != null && HeadWorn(group, resolved, catalog, hatToo: false);

        static bool HeadWorn(RenderGroupPlan group, ResolvedCharacter resolved, CharacterCatalogSO catalog, bool hatToo)
        {
            var body = catalog.BodyAssets[resolved.BodyIndex];
            if (!HatStylePlacement.TryHeadRest(body, out _)) return false;
            foreach (var source in group.Sources)
            {
                var entry = catalog.Parts[source.PartIndex];
                bool candidate = entry.DefinitionId == resolved.GlassesDefinitionId
                    || hatToo && (entry.DefinitionId == resolved.HatDefinitionId || resolved.HairReacts && (entry.Category == (int)PartCategory.Hair || HatSkinTuck.Tucks(entry)));
                if (!candidate) continue;
                var part = catalog.PartAssets[source.PartIndex];
                var map = part.BodyBoneMaps.Find(value => value.BodyIndex == resolved.BodyIndex);
                if (map != null && Array.IndexOf(map.BoneIndices, body.HeadIndex) >= 0) return true;
            }
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { Enabled = true; DirectionalHair = false; }
    }
}
