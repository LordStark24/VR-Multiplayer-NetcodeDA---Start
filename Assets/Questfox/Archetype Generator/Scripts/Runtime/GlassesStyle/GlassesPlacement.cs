using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace QFS
{
    // Where the worn glasses sit when they are worn further down the nose (GlassesStyleSettings.Down).
    //
    // The glasses are moved the way the hat style moves a hat: their vertices are moved in rig space at bind time,
    // before skinning, so they stay rigid with the head at every LOD level and in every exported mesh. The move is the
    // one real glasses make: the frame turns about the line through the two ear rests and slides along its arms, so
    // its bridge follows the nose's own line down (whatever the nose sliders made of it) while the arms stay on the ears.
    //
    // Where the look begins is measured on this face with these glasses, not set per model: the place where, with the
    // chin down ChinAtFull, the wearer looks over the rims at someone level with her eyes (the look place); or the last
    // good place before that, if the frame would sink into the nose or the cheeks first, push its arms off the ears, or
    // the bridge would reach the round of the nose tip, where nothing holds it up. Down 1 goes further, on down the nose by
    // the same rules until the bridge is Further times as low as at the look place, or a rule stops it first; the look
    // place then sits at about 1 / Further of the slider (later where the nose stops the frame early). Everything is
    // worked out once from the top LOD level's meshes at the character's shape (cached), so each level and each export
    // gets the same move.
    //
    // The same value also tips the chin down a little (Character Look's head, the eyes kept on what she looks at): level
    // over the first part of the slider, then up to ChinAtFull at the look place and level from there, scaled by how much
    // of the look the glasses reach, so a frame that cannot go low never gets a bowed head for nothing (ChinDegrees). A
    // frame that never reaches the look gets up to ChinMost at the end, as much as the look needs.
    internal static class GlassesPlacement
    {
        // The chin's largest angle (degrees, at Down 1 on glasses that reach the look) and the share of the way the
        // glasses have gone to the look before it starts to tip: level before, then a smooth rise.
        public const float ChinAtFull = 10f;
        public const float ChinFrom = 0.4f;
        // "Looks over the rims": with the chin down ChinAtFull and the eyes on a point level with them, the line of sight
        // passes this far over the rims' top (at the rims). 3 mm is what the look test's strongest look that still read as
        // an attitude had (2026-11-20: women's Round, chin 12, 2.8 mm); 0 shows only the top half of the iris.
        public const float OverRims = 0.003f;
        // The frame may press this much deeper into the skin than it does as made (nose pads, a rim on the cheek).
        public const float SinkAllowance = 0.001f;
        // The bridge stops before the round of the nose tip, where nothing holds it up: where the nose's line leans this far
        // from upright, and at most this far (along the line) before its front-most point.
        public const float TipLeanDegrees = 62f;
        public const float TipKeep = 0.01f;
        // Lower down the nose is wider: the frame rests on it, pushed out along its arms (never into the nose). Past the
        // look place the push stays within this (or the push the look place needed, if more).
        public const float MaxPush = 0.006f;
        // On the way to the look the arms may slide further forward on the ears, the way real glasses worn low ride
        // forward: until the arms' back ends have come this share of the way to the middle of the ears (measured on this
        // face from the meshes: the ear is the skin under an arm that sticks out sideways past it). The arms then still
        // rest on the ears.
        public const float EarSlideShare = 0.5f;
        // Pushed out past MaxPush, the frame's middle (over the nose's ridge) must stay this close to the nose (more than
        // as made), or it would float in front of it, held only by the wide nose base.
        public const float RestAllowance = 0.0015f;
        const float RidgeLook = 0.008f, RidgeDepth = 0.015f;
        public const float PushStep = 0.00025f;
        // Search step and the longest slide looked at, metres along the nose.
        public const float Step = 0.0005f;
        public const float MaxTravel = 0.045f;
        // Past the look the slider goes on down: at 1 the frame's front (the bridge) sits this much lower than at the look
        // place, measured as its drop from where it sits as made. The look place then sits at about 1 / Further of the slider.
        public const float Further = 1.35f;
        // A frame that cannot get low enough for the look may get a little more chin, up to this (degrees): 12 still reads
        // as an attitude, 16 as a bowed head (look test 2026-11-20).
        public const float ChinMost = 12f;

        internal sealed class Analysis
        {
            public string Glasses;
            public Vector3 Bridge;          // the bridge's middle (front of the frame, middle), as made
            public Vector3 Ear;             // a point on the line through the ear rests (x: the frame's middle)
            public Vector3 Offset;          // bridge minus the nose point at its height
            public float[] ProfileY, ProfileZ, ProfileS; // the nose's middle line, top down, with its length from the bridge's height
            public float[] Pushes = new float[1]; // per Step down the nose: how far the frame is pushed out along its arms
            public float LookDrop = float.NaN, SinkDrop = float.NaN, TipDrop = float.NaN, Full;
            // The look place (the slider's end before 2026-11-20): its slide, the bridge's drop there and why it stopped.
            public float LookFull, LookPlaceDrop;
            public string LookStop = "";
            // The slider's end: the bridge's drop, and the drop wanted (Further times the look place's).
            public float EndDrop, WantedDrop;
            public string Stop = "";
            public float NoseSinkMadeMm, CheekSinkMadeMm, NoseSinkFullMm, CheekSinkFullMm, PushFullMm;
            // How far the arms may slide over the ears on the way to the look (metres, along the arms; 0: no more than MaxPush).
            public float EarSlideLimit;
            // The frame needed more than MaxPush on the way to the look (it rides forward on the ears).
            public bool PushedOnEars;
            // The frame's middle front to the nose, as made and at the slider's end (mm; NaN: none within reach).
            public float RidgeGapMadeMm = float.NaN, RidgeGapFullMm = float.NaN;
            // How far the arms slide over the ears with a move, metres.
            internal float ArmSlide(Matrix4x4 move) => (move.MultiplyPoint3x4(Ear) - Ear).magnitude;
            public float EyeY, EyeZ, RimTopY;
            public Vector3[] RimTops = new Vector3[0]; // the rims' top over the eyes, as made
            // How far the line of sight (chin at ChinAtFull) passes over the rims' top, as made and at the slider's end
            // (negative: under it); and the share of the look the glasses reach (1 when they get there).
            public float ClearMade = float.NaN, ClearFull = float.NaN, Ability;
            // The chin at the end of its rise, and the slide where the rise ends: the look place, or the slider's end.
            public float ChinTop = ChinAtFull, ChinAt;
            public int SkinTriangles, GlassesPoints;

            // The slider value where the look place sits (where the slider ended before), 0 to 1.
            public float LookPlaceSlider => Full > 0f ? Mathf.Clamp01(LookFull / Full) : 1f;

            // How far the line of sight to a point level with the eyes passes over the rims' top with the chin down by
            // chin degrees, the frame moved by move. NaN without eyes or rims.
            public float Clearance(Matrix4x4 move, float chin)
            {
                if (float.IsNaN(EyeY) || RimTops.Length == 0) return float.NaN;
                float rise = Mathf.Tan(chin * Mathf.Deg2Rad), least = float.PositiveInfinity;
                foreach (var p in RimTops)
                {
                    var q = move.MultiplyPoint3x4(p);
                    least = Mathf.Min(least, EyeY + Mathf.Max(0f, q.z - EyeZ) * rise - q.y);
                }
                return least;
            }

            // The share of the look reached at a slider value: how far along the way to where the chin's rise ends, times
            // what these glasses reach there.
            public float LookShare(float down) => ChinAt > 0f ? Mathf.Clamp01(Mathf.Clamp01(down) * Full / ChinAt) * Ability : 0f;

            // The chin at a slider value, degrees.
            public float Chin(float down) => ChinFor(LookShare(down), ChinTop);

            // The move for a share of the full slide: rig space to rig space.
            public Matrix4x4 Matrix(float down)
            {
                if (down <= 0f || Full <= 0f) return Matrix4x4.identity;
                return Move(Mathf.Min(down, 1f) * Full);
            }

            internal Matrix4x4 Move(float distance) => Move(distance, PushAt(distance));

            // How far the bridge comes down with a move, metres.
            internal float BridgeDrop(Matrix4x4 move) => Bridge.y - move.MultiplyPoint3x4(Bridge).y;

            internal float PushAt(float distance)
            {
                float index = distance / Step;
                int i = Mathf.Clamp(Mathf.FloorToInt(index), 0, Pushes.Length - 1), j = Mathf.Min(i + 1, Pushes.Length - 1);
                return Mathf.Lerp(Pushes[i], Pushes[j], Mathf.Clamp01(index - i));
            }

            // Slid down the nose by distance (along its line) and pushed out along the arms by push.
            internal Matrix4x4 Move(float distance, float push)
            {
                if (distance <= 0f && push <= 0f) return Matrix4x4.identity;
                Vector3 nose = NosePoint(distance);
                Vector3 target = nose + Offset;
                Vector2 from = new Vector2(Bridge.y - Ear.y, Bridge.z - Ear.z), to = new Vector2(target.y - Ear.y, target.z - Ear.z);
                // Angle in the side view, positive when the front goes down (a turn about +x tips +z towards -y).
                float angle = (Mathf.Atan2(-to.x, to.y) - Mathf.Atan2(-from.x, from.y)) * Mathf.Rad2Deg;
                float slide = to.magnitude - from.magnitude + push;
                var turn = Quaternion.AngleAxis(angle, Vector3.right);
                Vector3 along = turn * new Vector3(0f, from.x, from.y).normalized;
                return Matrix4x4.Translate(Ear + along * slide) * Matrix4x4.Rotate(turn) * Matrix4x4.Translate(-Ear);
            }

            // The nose's middle line at a distance down it from the bridge's height (its length, not its height).
            internal Vector3 NosePoint(float distance)
            {
                int n = ProfileS.Length;
                if (n == 0) return new Vector3(Bridge.x, Bridge.y, Bridge.z - Offset.z);
                if (distance <= ProfileS[0]) return new Vector3(Bridge.x - Offset.x, ProfileY[0], ProfileZ[0]);
                for (int i = 1; i < n; i++)
                    if (ProfileS[i] >= distance)
                    {
                        float t = Mathf.InverseLerp(ProfileS[i - 1], ProfileS[i], distance);
                        return new Vector3(Bridge.x - Offset.x, Mathf.Lerp(ProfileY[i - 1], ProfileY[i], t), Mathf.Lerp(ProfileZ[i - 1], ProfileZ[i], t));
                    }
                return new Vector3(Bridge.x - Offset.x, ProfileY[n - 1], ProfileZ[n - 1]);
            }

            public string Describe()
            {
                var inv = CultureInfo.InvariantCulture;
                string Mm(float m) => float.IsNaN(m) ? "-" : (m * 1000f).ToString("0.0", inv);
                var endMove = Move(Full);
                var end = endMove * new Vector4(Bridge.x, Bridge.y, Bridge.z, 1f);
                float tilt = Vector3.Angle(Vector3.forward, endMove.MultiplyVector(Vector3.forward));
                float rimDrop = (RimTopY - EyeY) * 1000f;
                float earSlide = (endMove.MultiplyPoint3x4(Ear) - Ear).magnitude * 1000f;
                return string.Format(inv, "full slide {0} mm (stops: {1}); tip limit {2} mm; at full: bridge down {3:0.0} mm, forward {4:0.0} mm, tilt {5:0.0} deg, push {6:0.0} mm, arms slid over the ears " + earSlide.ToString("0.0", inv) + " mm; rim top over the eyes as made {7:0.0} mm; sink as made nose {8:0.0} cheek {9:0.0} mm, at full nose {10:0.0} cheek {11:0.0} mm; bridge {12}, ear line y {13:0.0000} z {14:0.0000}, gap to nose {15} mm; {16} skin triangles, {17} glasses points",
                    Mm(Full), Stop, Mm(TipDrop), (Bridge.y - end.y) * 1000f, (end.z - Bridge.z) * 1000f, tilt, PushFullMm, rimDrop,
                    NoseSinkMadeMm, CheekSinkMadeMm, NoseSinkFullMm, CheekSinkFullMm, Vec(Bridge), Ear.y, Ear.z, Mm(Offset.z), SkinTriangles, GlassesPoints)
                    + string.Format(inv, "; line of sight over the rims at chin {0:0}: as made {1} mm, at the end {2} mm (wanted {3}); reaches {4:0.00} of the look", ChinAtFull, Mm(ClearMade), Mm(ClearFull), Mm(OverRims), Ability)
                    + string.Format(inv, "; look place: slide {0} mm, bridge down {1} mm (stopped: {2}), at slider {3:0.000}; end: bridge down {4} mm of {5} wanted ({6:0}% of the extra); chin top {7:0.0} deg, its rise ends at slider {8:0.000}",
                        Mm(LookFull), Mm(LookPlaceDrop), LookStop, LookPlaceSlider, Mm(EndDrop), Mm(WantedDrop), ExtraShare * 100f, ChinTop, Full > 0f ? ChinAt / Full : 0f)
                    + string.Format(inv, "; arms may slide over the ears {0} mm on the way to the look{1}; frame middle to the nose as made {2:0.0} mm, at the end {3:0.0} mm", Mm(EarSlideLimit), PushedOnEars ? " (used: pushed past " + Mm(MaxPush) + " mm)" : "", RidgeGapMadeMm, RidgeGapFullMm);
            }

            // How much of the extra drop (Further) the slider's end reached, 0 to 1.
            public float ExtraShare => WantedDrop > LookPlaceDrop ? Mathf.Clamp01((EndDrop - LookPlaceDrop) / (WantedDrop - LookPlaceDrop)) : 0f;

            static string Vec(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:0.0000}, {1:0.0000}, {2:0.0000})", v.x, v.y, v.z);
        }

        // ---------- what the build asks ----------

        // Marks where the glasses' place starts among a geometry key's stable values (no shape key value is ever this),
        // and where the hat that may push them starts.
        const float KeyMark = -987667f, RoomKeyMark = -987668f, FaceKeyMark = -987669f;

        // Whether this part is the worn glasses and may sit other than as made: lowered by the style, or a styled hat may
        // push them down (ResolvedCharacter.GlassesRoomAsked). Reads no measuring.
        internal static bool MayMove(ResolvedCharacter resolved, string definitionId)
        {
            if (definitionId == null || definitionId != resolved.GlassesDefinitionId) return false;
            return resolved.GlassesRoomAsked != null || resolved.GlassesDown > 0f;
        }

        // The key of the glasses' place: everything their move is worked out from, so that two characters with the same
        // key always get the same move (the analysis's own cache key, Measured, and what HatGlassesRoom reads), without
        // measuring anything. The style that was set; under a hat that may push them, the hat, its style and its shape
        // keys; the glasses' and the body's shape keys (the face), part by part.
        internal static void AppendKey(List<float> values, ResolvedCharacter resolved, CharacterCatalogSO catalog, List<int> offsets = null, List<int> chinOffsets = null)
        {
            values.Add(KeyMark);
            chinOffsets?.Add(values.Count);
            values.Add(GeometryKey.CanonicalFloat(resolved.GlassesChinDown));
            if (resolved.GlassesRoomAsked != null)
            {
                values.Add(RoomKeyMark);
                values.Add(catalog.FindDefinitionIndex(resolved.HatDefinitionId));
                GeometryKey.AppendHatStyle(values, resolved.HatStyle, offsets);
                if (resolved.HatBack130) values.Add(HatStylePlacement.Back130KeyMark);
                foreach (var part in resolved.Parts)
                    if (part.DefinitionId == resolved.HatDefinitionId) AddPart(values, resolved, catalog, part.PartIndex);
            }
            values.Add(FaceKeyMark);
            foreach (var part in resolved.Parts)
                if (part.DefinitionId == resolved.GlassesDefinitionId) AddPart(values, resolved, catalog, part.PartIndex);
            values.Add(FaceKeyMark);
            foreach (var part in resolved.Parts)
                if (part.DefinitionId != resolved.GlassesDefinitionId && part.Role == (int)PartRole.BodyPart) AddPart(values, resolved, catalog, part.PartIndex);
        }

        static void AddPart(List<float> values, ResolvedCharacter resolved, CharacterCatalogSO catalog, int partIndex)
        {
            values.Add(partIndex);
            foreach (var channel in catalog.Parts[partIndex].StableChannels) values.Add(GeometryKey.CanonicalFloat(resolved.MorphValue(channel.MorphIndex)));
        }

        // The move of the worn glasses for this character, rig space to rig space; identity when they sit as made.
        public static Matrix4x4 RigMatrix(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (resolved == null || resolved.GlassesDown <= 0f || resolved.GlassesDefinitionId == null) return Matrix4x4.identity;
            var analysis = Analyse(resolved, catalog, resolved.GlassesDefinitionId, out _);
            return analysis != null ? analysis.Matrix(resolved.GlassesDown) : Matrix4x4.identity;
        }

        // How far the chin goes down (degrees) for this character's glasses style: 0 without glasses or at Down 0. The style
        // that was set, not where a low hat pushed the glasses (ResolvedCharacter.GlassesChinDown).
        public static float ChinDegrees(ResolvedCharacter resolved, CharacterCatalogSO catalog) =>
            resolved != null ? ChinDegrees(resolved, catalog, resolved.GlassesChinDown) : 0f;

        // The same for another glasses style value on this character's face and glasses (the creator's box asks ahead).
        public static float ChinDegrees(ResolvedCharacter resolved, CharacterCatalogSO catalog, float down)
        {
            if (resolved == null || down <= 0f || resolved.GlassesDefinitionId == null || catalog == null) return 0f;
            var analysis = Analyse(resolved, catalog, resolved.GlassesDefinitionId, out _);
            return analysis != null ? analysis.Chin(down) : 0f;
        }

        // What the creator's box tells about a value on this character's face and glasses: the chin (degrees), how far the
        // bridge comes down (mm), and whether these glasses stop before the look on this face (the nose stops them).
        internal static void BoxState(ResolvedCharacter resolved, CharacterCatalogSO catalog, float down, out float chin, out float dropMm, out bool stopsShort)
        {
            chin = dropMm = 0f; stopsShort = false;
            if (resolved == null || down <= 0f || resolved.GlassesDefinitionId == null || catalog == null) return;
            var analysis = Analyse(resolved, catalog, resolved.GlassesDefinitionId, out _);
            if (analysis == null) return;
            chin = analysis.Chin(down);
            dropMm = analysis.BridgeDrop(analysis.Matrix(down)) * 1000f;
            stopsShort = analysis.Ability < 1f;
        }

        // The chin for a share of the look reached: level up to ChinFrom, then a smooth rise to top (no corner), level
        // again from where the look is reached to the slider's end.
        public static float ChinFor(float lookShare) => ChinFor(lookShare, ChinAtFull);

        public static float ChinFor(float lookShare, float top)
        {
            float t = Mathf.Clamp01((lookShare - ChinFrom) / (1f - ChinFrom));
            return top * t * t * (3f - 2f * t);
        }

        static readonly Dictionary<string, Analysis> Analyses = new Dictionary<string, Analysis>(StringComparer.Ordinal);
        static readonly Queue<string> Order = new Queue<string>();
        const int CacheSize = 16;
        internal static int AnalysesBuilt { get; private set; }
        internal static void ClearCaches() { lock (HatHairReaction.CacheGate) { Analyses.Clear(); Order.Clear(); } _generation++; }

        // Each character also holds the analysis of its glasses (a resolved character's parts and shape keys never change,
        // as for the hat maps it holds), so its later LOD levels, keys and the glasses rule read it without the key's
        // text and without measuring again once other characters have pushed it out of the cache above.
        sealed class Held { public string GlassesId; public int Generation; public Analysis Value; }
        static int _generation;
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ResolvedCharacter, Held> HeldAnalyses = new System.Runtime.CompilerServices.ConditionalWeakTable<ResolvedCharacter, Held>();

        // Worked out once per glasses on a face at its shape: the glasses' and the body's shape keys are the key.
        public static Analysis Analyse(ResolvedCharacter resolved, CharacterCatalogSO catalog, string glassesId, out string why)
        {
            why = null;
            // Measured ahead on a job worker for a streamed or batch build (HatPrep): wait for it.
            HatPrep.Wait(resolved);
            var held = HeldAnalyses.GetValue(resolved, _ => new Held { Generation = -1 });
            if (held.GlassesId == glassesId && held.Generation == _generation) return held.Value;
            var found = Measured(resolved, catalog, glassesId, out why);
            held.GlassesId = glassesId; held.Generation = _generation; held.Value = found;
            return found;
        }

        // Whether this character's glasses analysis is made (HatPrep starts a job for it otherwise).
        internal static bool HasAnalysis(ResolvedCharacter resolved) =>
            HeldAnalyses.TryGetValue(resolved, out var held) && held.GlassesId == resolved.GlassesDefinitionId && held.Generation == _generation;

        // The rig's eye bones of a body (EyeHeight), read once on the main thread: a hat map job reads them too.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CompiledBody, Vector3[]> EyeBones = new System.Runtime.CompilerServices.ConditionalWeakTable<CompiledBody, Vector3[]>();

        internal static void ReadEyeBones(CompiledBody body)
        {
            if (body == null || EyeBones.TryGetValue(body, out _)) return;
            Vector3[] found = null;
            if (body.RigShellPrefab != null)
            {
                var points = new List<Vector3>();
                foreach (var t in body.RigShellPrefab.GetComponentsInChildren<Transform>(true))
                {
                    string name = t.name.ToLowerInvariant();
                    if (!name.EndsWith("eye") && !name.EndsWith("eye_l") && !name.EndsWith("eye_r") && name != "lefteye" && name != "righteye") continue;
                    points.Add(t.position);
                }
                found = points.ToArray();
            }
            EyeBones.Add(body, found);
        }

        static Analysis Measured(ResolvedCharacter resolved, CharacterCatalogSO catalog, string glassesId, out string why)
        {
            why = null;
            var glassesParts = new List<int>(); var bodyParts = new List<int>();
            foreach (var part in resolved.Parts)
            {
                if (part.DefinitionId == glassesId) glassesParts.Add(part.PartIndex);
                else if (part.Role == (int)PartRole.BodyPart) bodyParts.Add(part.PartIndex);
            }
            if (glassesParts.Count == 0) { why = "no glasses parts"; return null; }
            string key = catalog.CatalogHash + "|" + resolved.BodyIndex + "|" + glassesId + HatHairReaction.PartsKey(resolved, catalog, glassesParts, null) + "#" + HatHairReaction.PartsKey(resolved, catalog, bodyParts, null);
            // Shared with the hat map jobs: read and written under the maps' lock, measured outside it.
            lock (HatHairReaction.CacheGate) if (Analyses.TryGetValue(key, out var known)) return known;
            var found = Build(resolved, catalog, glassesId, glassesParts, bodyParts, out why);
            lock (HatHairReaction.CacheGate)
            {
                AnalysesBuilt++;
                if (Analyses.TryGetValue(key, out var first)) return first;
                while (Order.Count >= CacheSize) Analyses.Remove(Order.Dequeue());
                Analyses[key] = found;
                Order.Enqueue(key);
                return found;
            }
        }

        // ---------- the measuring ----------

        static Analysis Build(ResolvedCharacter resolved, CharacterCatalogSO catalog, string glassesId, List<int> glassesParts, List<int> bodyParts, out string why)
        {
            why = null;
            var body = HatPrep.Body(catalog, resolved.BodyIndex);
            if (!HatStylePlacement.TryHeadRest(body, out var headRest)) { why = "no head rest"; return null; }

            // The glasses at the character's shape, in rig space.
            var glasses = new List<Vector3>();
            foreach (int part in glassesParts)
                if (HatHairReaction.TryRigGeometry(resolved, catalog, body, headRest, part, null, out var points, out _)) glasses.AddRange(points);
            if (glasses.Count == 0) { why = "glasses not on the head bone"; return null; }
            Vector3 lo = glasses[0], hi = glasses[0];
            foreach (var p in glasses) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            float middle = (lo.x + hi.x) * 0.5f, half = (hi.x - lo.x) * 0.5f, depth = hi.z - lo.z;

            // The skin of the face around them (the body's skin materials only: not the eyes, lashes or mouth).
            var skin = new List<Vector3>(); var skinTriangles = new List<int>();
            Vector3 boxLo = lo - new Vector3(0.03f, 0.05f, 0.03f), boxHi = hi + new Vector3(0.03f, 0.03f, 0.03f);
            foreach (int part in bodyParts)
            {
                if (!HatHairReaction.TryRigGeometry(resolved, catalog, body, headRest, part, null, out var points, out _)) continue;
                // The mesh's data as read on the main thread (or copied for a hat map job, HatPrep).
                var mesh = HatPrep.Mesh(HatPrep.Part(catalog, part).GeometryAt(0).SourceMesh);
                int offset = skin.Count;
                skin.AddRange(points);
                foreach (var material in catalog.Parts[part].Materials)
                {
                    if (material.DescriptorIndex < 0 || material.DescriptorIndex >= catalog.Materials.Count || !catalog.Materials[material.DescriptorIndex].IsBodyMaterial) continue;
                    if (material.SubmeshIndex < 0 || material.SubmeshIndex >= mesh.Submeshes.Length || mesh.Submeshes[material.SubmeshIndex] == null) continue;
                    var indices = mesh.Submeshes[material.SubmeshIndex];
                    for (int i = 0; i + 2 < indices.Length; i += 3)
                    {
                        Vector3 a = points[indices[i]], b = points[indices[i + 1]], c = points[indices[i + 2]];
                        if (!Inside(a, boxLo, boxHi) && !Inside(b, boxLo, boxHi) && !Inside(c, boxLo, boxHi)) continue;
                        skinTriangles.Add(indices[i] + offset); skinTriangles.Add(indices[i + 1] + offset); skinTriangles.Add(indices[i + 2] + offset);
                    }
                }
            }
            if (skinTriangles.Count == 0) { why = "no skin near the glasses"; return null; }

            // The bridge: the front of the frame, in the middle.
            Vector3 bridge = Vector3.zero; int bridgeCount = 0;
            foreach (var p in glasses)
                if (Mathf.Abs(p.x - middle) < 0.12f * half && p.z > hi.z - 0.02f) { bridge += p; bridgeCount++; }
            if (bridgeCount == 0) { why = "no bridge"; return null; }
            bridge /= bridgeCount;
            var front = new ForwardRays(skin, skinTriangles, 0.003f, new Vector2(middle, bridge.y - 0.01f));

            // The line through the ear rests: the back of the arms (their last 40 percent), both sides together.
            Vector3 ear = Vector3.zero; int earCount = 0;
            foreach (var p in glasses)
                if (p.z < lo.z + 0.4f * depth && Mathf.Abs(p.x - middle) > 0.5f * half) { ear += p; earCount++; }
            if (earCount == 0) { why = "no arms"; return null; }
            ear /= earCount; ear.x = middle;

            // The nose's middle line: the skin cut by the frame's middle plane, the front-most skin per height.
            var a0 = new Analysis { Glasses = glassesId, Bridge = bridge, Ear = ear, SkinTriangles = skinTriangles.Count / 3, GlassesPoints = glasses.Count };
            if (!Profile(skin, skinTriangles, middle, bridge.y + 0.01f, bridge.y - 0.07f, out var profileY, out var profileZ)) { why = "no nose line"; return null; }
            float noseZ = Interpolate(profileY, profileZ, bridge.y);
            a0.Offset = new Vector3(0f, 0f, bridge.z - noseZ);
            // Lengths along the line from the bridge's height down.
            var ys = new List<float>(); var zs = new List<float>(); var ss = new List<float>();
            float s = 0f; Vector2 last = new Vector2(bridge.y, noseZ);
            for (int i = 0; i < profileY.Length; i++)
            {
                if (profileY[i] > bridge.y) continue;
                var here = new Vector2(profileY[i], profileZ[i]);
                s += (here - last).magnitude; last = here;
                ys.Add(here.x); zs.Add(here.y); ss.Add(s);
            }
            ys.Insert(0, bridge.y); zs.Insert(0, noseZ); ss.Insert(0, 0f);
            a0.ProfileY = ys.ToArray(); a0.ProfileZ = zs.ToArray(); a0.ProfileS = ss.ToArray();

            // Where the line leans over into the tip (measured over 3 mm of the line, so one step of the mesh doesn't count).
            // The tip's front-most point, and the bridge kept TipKeep (along the line) above it.
            int apex = 0;
            for (int i = 1; i < ss.Count; i++) if (zs[i] > zs[apex]) apex = i;
            a0.TipDrop = Mathf.Max(0f, ss[apex] - TipKeep);
            for (int i = 1; i < apex; i++)
            {
                int j = i; while (j > 0 && ss[i] - ss[j] < 0.003f) j--;
                float dy = ys[j] - ys[i], dz = zs[i] - zs[j];
                if (dy <= 0f && dz <= 0f) continue;
                float lean = Mathf.Atan2(dz, Mathf.Max(dy, 0f)) * Mathf.Rad2Deg;
                if (ss[i] > 0.004f && lean > TipLeanDegrees) { a0.TipDrop = Mathf.Min(a0.TipDrop, ss[j]); break; }
            }

            // The eyes' middle height and the rims' top over the eyes, to know when she looks over them.
            float eyeY = EyeHeight(body, middle, out float eyeX, out float eyeZ);
            float rimTop = float.NegativeInfinity;
            foreach (var p in glasses)
                if (p.z > hi.z - 0.025f && Mathf.Abs(Mathf.Abs(p.x - middle) - eyeX) < 0.006f) rimTop = Mathf.Max(rimTop, p.y);
            if (float.IsNaN(eyeY) || float.IsInfinity(rimTop)) { eyeY = float.NaN; }
            a0.EyeY = eyeY; a0.EyeZ = eyeZ; a0.RimTopY = rimTop;

            // The front of the frame, split into what rests on the nose and what is over the cheeks.
            var noseRegion = new List<Vector3>(); var cheekRegion = new List<Vector3>(); var rimTops = new List<Vector3>(); var ridgeRegion = new List<Vector3>();
            // Each place once (a mesh repeats a point where its UVs or normals split): the measures are maxima and minima
            // over the points, so this changes no result, only the time.
            var distinct = new HashSet<Vector3>();
            foreach (var p in glasses)
            {
                if (!distinct.Add(p)) continue;
                if (p.z < hi.z - 0.025f) continue;
                if (Mathf.Abs(p.x - middle) < 0.25f * half) noseRegion.Add(p); else cheekRegion.Add(p);
                if (Mathf.Abs(p.x - middle) < 0.15f * half && p.z >= hi.z - RidgeDepth) ridgeRegion.Add(p);
                if (!float.IsNaN(eyeY) && Mathf.Abs(Mathf.Abs(p.x - middle) - eyeX) < 0.006f && p.y > rimTop - 0.002f) rimTops.Add(p);
            }
            float noseMade = front.Sink(noseRegion, Matrix4x4.identity), cheekMade = front.Sink(cheekRegion, Matrix4x4.identity);
            a0.NoseSinkMadeMm = noseMade * 1000f; a0.CheekSinkMadeMm = cheekMade * 1000f;
            float ridgeMade = front.Gap(ridgeRegion, Matrix4x4.identity, RidgeLook);
            a0.RidgeGapMadeMm = float.IsInfinity(ridgeMade) ? float.NaN : ridgeMade * 1000f;
            a0.RimTops = rimTops.ToArray();
            a0.ClearMade = a0.Clearance(Matrix4x4.identity, ChinAtFull);
            // Down the nose a step at a time: the frame rests on the nose and, lower down, on the cheeks (pushed out along
            // its arms as far as it must, never back, the way low glasses ride out on the cheeks), and stops when it would
            // need more push than the arms allow (they would leave the ears, the bridge would lift off the nose), reach the
            // tip, or when the wearer looks over the rims: the look place. Past it the same way on down, until the bridge is
            // Further times as low as at the look place.
            float limit = Mathf.Min(MaxTravel, a0.TipDrop);
            var pushes = new List<float> { 0f };
            float push = 0f, reached = 0f, lookAt = float.NaN, lookPush = 0f;
            bool atLook = false;
            a0.EarSlideLimit = EarSlideLimit(glasses, skin, middle, half, lo.z + 0.4f * depth);
            a0.Stop = a0.TipDrop <= MaxTravel ? "tip" : "travel";
            for (float d = Step; d <= limit + 1e-6f; d += Step)
            {
                string blocked = null;
                while (true)
                {
                    // The push allowed here: MaxPush; on the way to the look as far as the arms may slide over the ears; past
                    // the look as much as the look place needed.
                    if (!(push <= MaxPush || (atLook ? push <= lookPush : a0.ArmSlide(a0.Move(d, push)) <= a0.EarSlideLimit))) { blocked = blocked ?? "ears"; break; }
                    var tried = a0.Move(d, push);
                    blocked = front.Sink(noseRegion, tried, noseMade + SinkAllowance) > noseMade + SinkAllowance ? "nose"
                            : front.Sink(cheekRegion, tried, cheekMade + SinkAllowance) > cheekMade + SinkAllowance ? "cheeks" : null;
                    if (blocked == null)
                    {
                        if (push > MaxPush && !float.IsInfinity(ridgeMade) && float.IsInfinity(front.Gap(ridgeRegion, tried, ridgeMade + RestAllowance))) blocked = "nose";
                        break;
                    }
                    push += PushStep;
                }
                if (blocked == null && push > MaxPush && !atLook) a0.PushedOnEars = true;
                if (blocked != null) { a0.SinkDrop = reached; a0.Stop = blocked; break; }
                var move = a0.Move(d, push);
                pushes.Add(push);
                reached = d;
                float here = a0.BridgeDrop(move);
                if (!atLook)
                {
                    float clear = a0.Clearance(move, ChinAtFull);
                    if (!float.IsNaN(clear) && clear >= OverRims)
                    {
                        atLook = true; a0.LookDrop = d; lookAt = d; lookPush = push;
                        a0.LookFull = d; a0.LookPlaceDrop = here; a0.LookStop = "looks over"; a0.WantedDrop = Further * here;
                    }
                }
                if (atLook && here >= a0.WantedDrop) { a0.Stop = "low enough"; break; }
            }
            a0.Pushes = pushes.ToArray();
            a0.Full = reached;
            var full = a0.Move(a0.Full);
            a0.EndDrop = a0.BridgeDrop(full);
            if (!atLook) { a0.LookFull = reached; a0.LookPlaceDrop = a0.EndDrop; a0.LookStop = a0.Stop; a0.WantedDrop = Further * a0.EndDrop; }
            a0.ClearFull = a0.Clearance(full, ChinAtFull);

            // The chin: its rise ends at the look place. A frame that never gets there may get a little more chin at the
            // slider's end (up to ChinMost), as much as the look needs; the share of the look it reaches scales it.
            if (float.IsNaN(a0.ClearMade)) { a0.Ability = 0f; a0.ChinAt = a0.Full; }
            else if (atLook) { a0.Ability = 1f; a0.ChinTop = ChinAtFull; a0.ChinAt = lookAt; }
            else
            {
                a0.ChinAt = a0.Full;
                a0.ChinTop = ChinMost;
                for (float c = ChinAtFull + 0.25f; c <= ChinMost + 1e-4f; c += 0.25f)
                    if (a0.Clearance(full, c) >= OverRims) { a0.ChinTop = c; break; }
                float made = a0.Clearance(Matrix4x4.identity, a0.ChinTop), end = a0.Clearance(full, a0.ChinTop);
                a0.Ability = made >= OverRims ? 1f : Mathf.Clamp01((end - made) / (OverRims - made));
            }
            a0.PushFullMm = a0.PushAt(a0.Full) * 1000f;
            float ridgeFull = front.Gap(ridgeRegion, full, RidgeLook);
            a0.RidgeGapFullMm = float.IsInfinity(ridgeFull) ? float.NaN : ridgeFull * 1000f;
            a0.NoseSinkFullMm = front.Sink(noseRegion, full) * 1000f; a0.CheekSinkFullMm = front.Sink(cheekRegion, full) * 1000f;
            return a0;
        }

        // How far the arms may slide forward over the ears (metres along them): EarSlideShare of the way from each arm's
        // back end to the middle of its ear, the nearer side. The ear: the arm's points (its back part, behind = z under
        // back) with skin under them (within EarBelow) that sticks out sideways past the arm by more than EarOut. 0 when
        // an arm has no ear under it.
        const float EarBelow = 0.025f, EarOut = 0.003f, EarBand = 0.002f;
        static float EarSlideLimit(List<Vector3> glasses, List<Vector3> skin, float middle, float half, float back)
        {
            float limit = float.PositiveInfinity;
            for (int side = -1; side <= 1; side += 2)
            {
                var arm = new List<Vector3>();
                foreach (var p in glasses) if ((p.x - middle) * side > 0.5f * half && p.z < back) arm.Add(p);
                if (arm.Count == 0) return 0f;
                Vector3 lo = arm[0], hi = arm[0], end = arm[0];
                foreach (var p in arm) { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); if (p.z < end.z) end = p; }
                var near = new List<Vector3>();
                foreach (var s in skin)
                    if (s.z >= lo.z - EarBand && s.z <= hi.z + EarBand && s.y >= lo.y - EarBelow && s.y <= hi.y && (s.x - middle) * side > 0.25f * half) near.Add(s);
                float earBack = float.PositiveInfinity, earFront = float.NegativeInfinity;
                foreach (var p in arm)
                {
                    float armOut = (p.x - middle) * side;
                    foreach (var s in near)
                        if (Mathf.Abs(s.z - p.z) < EarBand && s.y < p.y && s.y > p.y - EarBelow && (s.x - middle) * side > armOut + EarOut)
                        {
                            earBack = Mathf.Min(earBack, p.z); earFront = Mathf.Max(earFront, p.z);
                            break;
                        }
                }
                if (float.IsInfinity(earBack)) return 0f;
                limit = Mathf.Min(limit, EarSlideShare * Mathf.Max(0f, (earBack + earFront) * 0.5f - end.z));
            }
            return limit;
        }

        static bool Inside(Vector3 p, Vector3 lo, Vector3 hi) => p.x >= lo.x && p.y >= lo.y && p.z >= lo.z && p.x <= hi.x && p.y <= hi.y && p.z <= hi.z;

        // The skin cut by the plane x = middle: per 0.5 mm of height, the front-most cut point, from top to bottom.
        static bool Profile(List<Vector3> points, List<int> triangles, float middle, float top, float bottom, out float[] ys, out float[] zs)
        {
            const float bin = 0.0005f;
            int count = Mathf.CeilToInt((top - bottom) / bin) + 1;
            var best = new float[count];
            for (int i = 0; i < count; i++) best[i] = float.NegativeInfinity;
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                Vector3 a = points[triangles[t]], b = points[triangles[t + 1]], c = points[triangles[t + 2]];
                var cut = new List<Vector3>(2);
                Cross(a, b, middle, cut); Cross(b, c, middle, cut); Cross(c, a, middle, cut);
                if (cut.Count < 2) continue;
                Vector3 p = cut[0], q = cut[1];
                int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(p.y - q.y) / (bin * 0.5f)));
                for (int k = 0; k <= steps; k++)
                {
                    var r = Vector3.Lerp(p, q, k / (float)steps);
                    int index = Mathf.RoundToInt((top - r.y) / bin);
                    if (index < 0 || index >= count) continue;
                    if (r.z > best[index]) best[index] = r.z;
                }
            }
            var yl = new List<float>(); var zl = new List<float>();
            for (int i = 0; i < count; i++)
                if (!float.IsNegativeInfinity(best[i])) { yl.Add(top - i * bin); zl.Add(best[i]); }
            ys = yl.ToArray(); zs = zl.ToArray();
            return ys.Length >= 4;
        }

        static void Cross(Vector3 a, Vector3 b, float x, List<Vector3> cut)
        {
            if ((a.x - x) * (b.x - x) > 0f || a.x == b.x) return;
            float t = (x - a.x) / (b.x - a.x);
            if (t < 0f || t > 1f) return;
            cut.Add(Vector3.Lerp(a, b, t));
        }

        // ys from top to bottom.
        static float Interpolate(float[] ys, float[] zs, float y)
        {
            if (y >= ys[0]) return zs[0];
            for (int i = 1; i < ys.Length; i++)
                if (ys[i] <= y) return Mathf.Lerp(zs[i - 1], zs[i], Mathf.InverseLerp(ys[i - 1], ys[i], y));
            return zs[zs.Length - 1];
        }

        // The middle of the eyes from the rig's eye bones: height, and how far each is from the middle. NaN without them.
        static float EyeHeight(CompiledBody body, float middle, out float eyeX, out float eyeZ)
        {
            eyeX = eyeZ = 0f;
            if (!HatPrep.OnWorker) ReadEyeBones(body);
            if (!EyeBones.TryGetValue(body, out var eyes)) throw new InvalidOperationException("Eye bones were not read for the hat map job");
            if (eyes == null) return float.NaN;
            float y = 0f, x = 0f, z = 0f; int count = 0;
            foreach (var p in eyes)
            {
                if (Mathf.Abs(p.x - middle) < 0.01f) continue;
                y += p.y; x += Mathf.Abs(p.x - middle); z += p.z; count++;
            }
            if (count == 0) return float.NaN;
            eyeX = x / count; eyeZ = z / count;
            return y / count;
        }

        // Rays straight forward (+z) from points to the skin: how deep a point is under the skin it would come out of.
        // The triangles are sorted into square cells across x and y (each into every cell its bounds touch, in triangle
        // order), held in one flat table over the cells they cover; a far larger spread (never seen) keeps a table of
        // touched cells instead. Both give every cell the same triangles in the same order.
        sealed class ForwardRays
        {
            readonly Vector3[] _points; readonly int[] _triangles;
            // Flat table: cells _x0.._x0+_w-1 by _y0.._y0+_h-1; a cell's triangles are _list[_start[i].._start[i + 1]].
            readonly int _x0, _y0, _w, _h;
            readonly int[] _start, _list;
            // Per cell the front-most z of its triangles: a point in front of that meets none of them going forward.
            readonly float[] _tops;
            // The spread case: per touched cell its triangles and front-most z.
            readonly Dictionary<long, List<int>> _cells;
            readonly Dictionary<long, float> _top;
            readonly float _cell; readonly float _outward;
            public const float Reach = 0.02f;
            const long MaxFlatCells = 1 << 22;
            // Gap's marks of the triangles already measured for the current point.
            int[] _seen; int _stamp;

            public ForwardRays(List<Vector3> points, List<int> triangles, float cell, Vector2 probe)
            {
                _points = points.ToArray(); _triangles = triangles.ToArray(); _cell = cell;
                var pts = _points; var tris = _triangles;
                int count = tris.Length / 3;
                var bounds = new int[count * 4];
                int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
                for (int t = 0, k = 0; t + 2 < tris.Length; t += 3, k += 4)
                {
                    Vector3 a = pts[tris[t]], b = pts[tris[t + 1]], c = pts[tris[t + 2]];
                    int x0 = Cell(Mathf.Min(a.x, Mathf.Min(b.x, c.x))), x1 = Cell(Mathf.Max(a.x, Mathf.Max(b.x, c.x)));
                    int y0 = Cell(Mathf.Min(a.y, Mathf.Min(b.y, c.y))), y1 = Cell(Mathf.Max(a.y, Mathf.Max(b.y, c.y)));
                    bounds[k] = x0; bounds[k + 1] = x1; bounds[k + 2] = y0; bounds[k + 3] = y1;
                    if (x0 > x1 || y0 > y1) continue;
                    if (x0 < minX) minX = x0;
                    if (x1 > maxX) maxX = x1;
                    if (y0 < minY) minY = y0;
                    if (y1 > maxY) maxY = y1;
                }
                long width = minX <= maxX ? (long)maxX - minX + 1 : 0, height = minY <= maxY ? (long)maxY - minY + 1 : 0;
                if (width * height <= MaxFlatCells)
                {
                    _x0 = minX; _y0 = minY; _w = (int)width; _h = (int)height;
                    int cells = _w * _h;
                    _start = new int[cells + 1];
                    _tops = new float[cells];
                    for (int k = 0; k < bounds.Length; k += 4)
                        for (int x = bounds[k]; x <= bounds[k + 1]; x++)
                            for (int y = bounds[k + 2]; y <= bounds[k + 3]; y++) _start[(x - _x0) * _h + (y - _y0) + 1]++;
                    for (int i = 0; i < cells; i++) _start[i + 1] += _start[i];
                    _list = new int[_start[cells]];
                    var fill = (int[])_start.Clone();
                    for (int t = 0, k = 0; t + 2 < tris.Length; t += 3, k += 4)
                    {
                        float top = Mathf.Max(pts[tris[t]].z, Mathf.Max(pts[tris[t + 1]].z, pts[tris[t + 2]].z));
                        for (int x = bounds[k]; x <= bounds[k + 1]; x++)
                            for (int y = bounds[k + 2]; y <= bounds[k + 3]; y++)
                            {
                                int i = (x - _x0) * _h + (y - _y0);
                                // As a table of touched cells: the first triangle's top, then any higher one.
                                if (fill[i] == _start[i] || top > _tops[i]) _tops[i] = top;
                                _list[fill[i]++] = t;
                            }
                    }
                }
                else
                {
                    _cells = new Dictionary<long, List<int>>(); _top = new Dictionary<long, float>();
                    for (int t = 0, k = 0; t + 2 < tris.Length; t += 3, k += 4)
                    {
                        float top = Mathf.Max(pts[tris[t]].z, Mathf.Max(pts[tris[t + 1]].z, pts[tris[t + 2]].z));
                        for (int x = bounds[k]; x <= bounds[k + 1]; x++)
                            for (int y = bounds[k + 2]; y <= bounds[k + 3]; y++)
                            {
                                long key = ((long)x << 32) ^ (uint)y;
                                if (!_cells.TryGetValue(key, out var list)) _cells.Add(key, list = new List<int>());
                                list.Add(t);
                                if (!_top.TryGetValue(key, out float known) || top > known) _top[key] = top;
                            }
                    }
                }
                // Which way the skin's outside faces in the triangles' winding: the first skin met coming from the front,
                // on a grid of rays around the probe (a point on the nose) over the nose and the cheeks, by majority. One
                // ray alone can meet a fold that some face shapes make on the nose's middle line and read the winding
                // backwards; then no point of the frame would ever count as inside the skin.
                float frontZ = float.NegativeInfinity;
                for (int t = 0; t < tris.Length; t++) frontZ = Mathf.Max(frontZ, pts[tris[t]].z);
                int vote = 0;
                for (int i = -OrientRaysAcross; i <= OrientRaysAcross; i++)
                    for (int j = -OrientRaysDown; j <= 1; j++)
                    {
                        var start = new Vector3(probe.x + i * OrientSpacing, probe.y + j * OrientSpacing, frontZ + 0.05f);
                        if (!Find(Cell(start.x), Cell(start.y), out int from, out int to, out _, out var list)) continue;
                        float best = float.PositiveInfinity; int hit = -1;
                        for (int n = from; n < to; n++)
                        {
                            int t = list == null ? _list[n] : list[n];
                            if (Ray(start, Vector3.back, t, out float d) && d < best) { best = d; hit = t; }
                        }
                        if (hit >= 0) vote += Vector3.Dot(TriangleNormal(hit), Vector3.forward) >= 0f ? 1 : -1;
                    }
                _outward = vote >= 0 ? 1f : -1f;
            }

            const int OrientRaysAcross = 6, OrientRaysDown = 4;
            const float OrientSpacing = 0.004f;

            int Cell(float v) => Mathf.FloorToInt(v / _cell);

            // The triangles of cell (x, y): list[from..to) (list null: the flat table), and the cell's front-most z.
            bool Find(int x, int y, out int from, out int to, out float top, out List<int> list)
            {
                from = to = 0; top = 0f; list = null;
                if (_cells != null)
                {
                    long key = ((long)x << 32) ^ (uint)y;
                    if (!_cells.TryGetValue(key, out list)) return false;
                    to = list.Count; top = _top[key];
                    return true;
                }
                long cx = (long)x - _x0, cy = (long)y - _y0;
                if (cx < 0 || cx >= _w || cy < 0 || cy >= _h) return false;
                int i = (int)(cx * _h + cy);
                from = _start[i]; to = _start[i + 1];
                if (from == to) return false;
                top = _tops[i];
                return true;
            }

            Vector3 TriangleNormal(int t) => Vector3.Cross(_points[_triangles[t + 1]] - _points[_triangles[t]], _points[_triangles[t + 2]] - _points[_triangles[t]]);

            bool Ray(Vector3 origin, Vector3 dir, int t, out float distance) =>
                RayTriangle(origin, dir, _points[_triangles[t]], _points[_triangles[t + 1]], _points[_triangles[t + 2]], out distance);

            // The deepest any of the points (moved) lies under the skin, metres; 0 when none does. With stopAbove: returns
            // as soon as one point lies deeper than that (the search only asks whether the frame sinks too far).
            public float Sink(List<Vector3> points, Matrix4x4 move, float stopAbove = float.PositiveInfinity)
            {
                float deepest = 0f;
                foreach (var source in points)
                {
                    var p = move.MultiplyPoint3x4(source);
                    if (!Find(Cell(p.x), Cell(p.y), out int from, out int to, out float top, out var list) || p.z > top) continue;
                    float first = float.PositiveInfinity; int hit = -1;
                    for (int n = from; n < to; n++)
                    {
                        int t = list == null ? _list[n] : list[n];
                        if (Ray(p, Vector3.forward, t, out float d) && d < first) { first = d; hit = t; }
                    }
                    if (hit < 0 || first > Reach) continue;
                    // Coming out through skin that faces forward: the point is under it.
                    if (Vector3.Dot(TriangleNormal(hit), Vector3.forward) * _outward > 0f) deepest = Mathf.Max(deepest, first);
                    if (deepest > stopAbove) return deepest;
                }
                return deepest;
            }

            // How close the points (moved) come to the skin, metres (the nearest skin triangle, looked for up to within);
            // infinity when none is that close.
            public float Gap(List<Vector3> points, Matrix4x4 move, float within)
            {
                float least = float.PositiveInfinity, squared = within * within;
                int reach = Mathf.CeilToInt(within / _cell);
                // Per triangle the point it was last measured for (each triangle once per point, as a set of seen ones).
                var seen = _seen ??= new int[_triangles.Length / 3 + 1];
                foreach (var source in points)
                {
                    var p = move.MultiplyPoint3x4(source);
                    int cx = Cell(p.x), cy = Cell(p.y);
                    int stamp = ++_stamp;
                    for (int x = cx - reach; x <= cx + reach; x++)
                        for (int y = cy - reach; y <= cy + reach; y++)
                        {
                            if (!Find(x, y, out int from, out int to, out _, out var list)) continue;
                            for (int n = from; n < to; n++)
                            {
                                int t = list == null ? _list[n] : list[n];
                                if (seen[t / 3] == stamp) continue;
                                seen[t / 3] = stamp;
                                float d = (Closest(p, _points[_triangles[t]], _points[_triangles[t + 1]], _points[_triangles[t + 2]]) - p).sqrMagnitude;
                                if (d < squared) { squared = d; least = Mathf.Sqrt(d); }
                            }
                        }
                }
                return least;
            }
        }

        // The closest point of a triangle to p (Ericson, Real-Time Collision Detection 5.1.5).
        static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            Vector3 bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            Vector3 cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            float den = 1f / (va + vb + vc);
            return a + ab * (vb * den) + ac * (vc * den);
        }

        // Moller-Trumbore, both faces.
        static bool RayTriangle(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-14f) return false;
            float inv = 1f / det;
            Vector3 s = origin - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float w = Vector3.Dot(dir, q) * inv;
            if (w < 0f || u + w > 1f) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t >= 0f;
        }
    }
}
