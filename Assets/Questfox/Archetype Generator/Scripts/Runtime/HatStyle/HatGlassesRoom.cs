using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // A hat styled so low that it would touch the worn glasses pushes them down the nose, along the glasses style's own
    // path, just far enough that the hat's lowest front edge (a cap's peak, a beanie's band) stays a small gap above the
    // frame. Read from the two shapes as this character wears them, not from a number per hat. The recipe keeps the
    // glasses style that was set; a lower one set by hand wins; hat off or raised again, the glasses are back where they
    // were set. What the hat as made already reaches is not counted: a hat that never comes down to the glasses, and a
    // hat as made, change nothing.
    internal static partial class HatGlassesRoom
    {
        // Metres. The gap kept between the hat and the top of the frame.
        const float Gap = 0.003f;
        // Metres. The frame's front: its points this far behind the glasses' front-most point (the arms are further back).
        const float FrontDepth = 0.008f;
        // Metres. Hat points this far behind the frame's front also count (a beanie's band lies on the forehead behind it).
        const float Behind = 0.010f;
        // Metres. Hat points up to this far in front of the frame count too.
        const float Ahead = 0.004f;
        // Metres. Width of the strips across the frame, each with its own top.
        const float Strip = 0.004f;
        const int Steps = 7;

        // Whether the hat may push the glasses down: a styled hat that fits, worn with glasses not already as low as they
        // go. Only then does GlassesDownFor measure anything. Main thread, at resolve.
        public static bool MayPush(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (catalog == null || resolved.GlassesDefinitionId == null || resolved.HatDefinitionId == null || resolved.HatStyle.IsDefault || resolved.GlassesChinDown >= 1f) return false;
            if (!HatProfiles.For(resolved.HatDefinitionId).Fits) return false;
            return HatStylePlacement.TryHeadRest(catalog.BodyAssets[resolved.BodyIndex], out _);
        }

        // The glasses style the build uses: the one set, or further down when the hat needs it. Asked for once per
        // character (ResolvedCharacter.GlassesRoom), on its hat map job when it has one: what it reads of the meshes
        // goes through HatPrep.
        public static float GlassesDownFor(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            float set = resolved.GlassesChinDown;
            if (catalog == null || resolved.GlassesDefinitionId == null || resolved.HatDefinitionId == null || resolved.HatStyle.IsDefault || set >= 1f) return set;
            var profile = HatProfiles.For(resolved.HatDefinitionId);
            if (!profile.Fits) return set;
            var body = HatPrep.Body(catalog, resolved.BodyIndex);
            if (!HatStylePlacement.TryHeadRest(body, out var headRest)) return set;
            // The glasses' analysis (a measuring of the face, the slowest part of this) is only needed where the glasses
            // move: at the style that was set when it lowers them, or once the hat is found to touch them. Glasses worn as
            // made under a hat that stays clear of them, the common case, need none.
            GlassesPlacement.Analysis analysis = null;
            if (set > 0f)
            {
                analysis = GlassesPlacement.Analyse(resolved, catalog, resolved.GlassesDefinitionId, out _);
                if (analysis == null) return set;
            }

            var shapes = ShapesFor(resolved, catalog, body, headRest, profile, analysis, set);
            if (shapes == null) return set;
            var styleMove = HatStylePlacement.RigMatrix(resolved.HatStyle, shapes.Pivot);
            lock (shapes)
            {
                for (int i = 0; i < shapes.Made.Count; i++) shapes.Placed[i] = styleMove.MultiplyPoint3x4(shapes.Made[i]);
                if (shapes.Start.Reach(shapes.Placed, shapes.Allowed) <= shapes.Allowed) return set;
                if (analysis == null)
                {
                    analysis = GlassesPlacement.Analyse(resolved, catalog, resolved.GlassesDefinitionId, out _);
                    if (analysis == null) return set;
                }
                if (shapes.Touches(0, analysis, 1f)) return 1f;
                float lo = set, hi = 1f;
                for (int node = 1; node < shapes.Rims.Length;)
                {
                    float mid = (lo + hi) * .5f;
                    if (shapes.Touches(node, analysis, mid)) { lo = mid; node = 2 * node + 1; }
                    else { hi = mid; node *= 2; }
                }
                return Mathf.Min(1f, Mathf.Ceil(hi * 100f - .001f) / 100f);
            }
        }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<ResolvedPart>, Shapes> Measured =
            new System.Runtime.CompilerServices.ConditionalWeakTable<List<ResolvedPart>, Shapes>();

        static Shapes ShapesFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, HatProfile profile, GlassesPlacement.Analysis analysis, float set)
        {
            if (Measured.TryGetValue(resolved.Parts, out var kept) && kept.Morphs == resolved.Morphs && kept.Set == set && kept.Back == resolved.HatBack130) return kept;
            var glasses = new List<Vector3>();
            var made = new List<Vector3>();
            foreach (var part in resolved.Parts)
            {
                bool isGlasses = part.DefinitionId == resolved.GlassesDefinitionId, isHat = part.DefinitionId == resolved.HatDefinitionId;
                if (!isGlasses && !isHat) continue;
                if (!HatHairReaction.TryRigGeometry(resolved, catalog, body, headRest, part.PartIndex, null, out var points, out _)) continue;
                (isGlasses ? glasses : made).AddRange(points);
            }
            if (glasses.Count == 0 || made.Count == 0) return null;
            var pivot = HatStylePlacement.Pivot(resolved.BodyDefinitionId, headRest.MultiplyPoint3x4(Vector3.zero), profile);
            // Hat fit off: a hat put back where 1.3.0 had it is measured there, as it is drawn.
            if (resolved.HatBack130)
            {
                var back = HatStylePlacement.Back130(resolved.HatDefinitionId, pivot);
                for (int i = 0; i < made.Count; i++) made[i] = back.MultiplyPoint3x4(made[i]);
            }
            var start = new Rim(glasses, analysis, set);
            var placed = made.ToArray();
            var shapes = new Shapes { Morphs = resolved.Morphs, Set = set, Back = resolved.HatBack130, Glasses = glasses, Made = made, Pivot = pivot,
                Start = start, Placed = placed, Allowed = start.Reach(placed, float.PositiveInfinity) + .0005f };
            lock (Measured) { Measured.Remove(resolved.Parts); Measured.Add(resolved.Parts, shapes); }
            return shapes;
        }
    }
}
