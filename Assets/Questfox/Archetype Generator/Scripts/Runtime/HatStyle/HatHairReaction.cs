using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace QFS
{
    // How a character's hair reacts to the hat she wears: Off, or Tuck (On; ArchetypeGenerator.HatFitEnabled). The
    // numbers are part of geometry keys and stay as they are.
    internal enum HatHairReactionMode
    {
        // As before the reaction existed: the hairstyle's hat version is swapped in and nothing follows how the hat sits.
        Off = 0,
        // Tucked: the hairstyle's hat version as shipped (the full hairstyle if it has none), then the press, only where
        // the hat covers the hair and with nothing carried past the rims.
        Tuck = 5
    }

    // Hair under a hat, computed: every hair vertex stays on the head's side of the hat wherever the hat sits (turned,
    // tipped, sunk, sized), and hair the hat doesn't reach is left alone. Nothing is authored per hat or per hairstyle.
    //
    // Three maps, each a distance per direction from the middle of the skull (the point a hat turns about):
    //   hat    the first hat surface, measured once on the hat as made. A cap's strap opening and everything below a
    //          rim have no surface, so they come out open by themselves. Around every edge the limit rises in a slope.
    //   scalp  the head's own surface: the floor hair is pressed towards, never through.
    //   hair   the hairstyle's own outer surface, so a thick hairstyle is squeezed in proportion and its layers keep
    //          their order instead of all landing on the hat's inside.
    // A hair vertex is brought into the hat's as-made frame with the inverse of the hat style, so turning the hat only
    // turns the lookup: the hair follows continuously. It runs in the geometry build, so it holds at every LOD level
    // and for any hat mesh.
    //
    // The hat itself yields to the head (HatHeadClearanceJob): where it would cut into the skull as it sits now, it is
    // lifted to a small clearance over the scalp. Without that a turned cap disappears into the head in places, and
    // no way of pressing the hair there looks right.
    internal static partial class HatHairReaction
    {
        // The switch. The same for every character built from now on, wherever it is built (the creator, a Character
        // Spawner, a batch of spawns, the Paint Tool, Export as Prefab): the same saved character looks the same in all
        // of them. No recipe carries it and no random stream reads it. It starts On (Tuck) and is never read from a saved
        // value; buyers' code sets it with ArchetypeGenerator.HatFitEnabled (not saved), and a character's own setting
        // (CharacterSpawner.HatFitEnabled) can switch it off for that character (RecipeSnapshot.HatFitOff).
        public static HatHairReactionMode Mode = Default;
        public const HatHairReactionMode Default = HatHairReactionMode.Tuck;

        // The creator's On.
        public const HatHairReactionMode On = HatHairReactionMode.Tuck;

        // Work that must see the stock behaviour whatever the switch says (the cloth preparation builds the stock hat
        // versions) suspends the reaction while it runs.
        private static int _suspended;
        public static IDisposable Suspend()
        {
            _suspended++;
            return new Suspension();
        }

        private sealed class Suspension : IDisposable
        {
            private bool _ended;
            public void Dispose()
            {
                if (_ended) return;
                _ended = true;
                _suspended--;
            }
        }

        // For measuring only (the dev lab sets it; nothing in the product does): characters are built as the switch
        // says (the same hair version, the same hat fit) but nothing presses their hair. What the press did to a
        // character is the difference to that. Hair built like this has a geometry key of its own.
        internal static bool LabLeavesHair;
        // For measuring only (the dev lab sets it; hair built with it has a geometry key of its own): what happens to
        // the pressing past the rims. 0: as shipped (carried on, down to its limit). 1: carried on with no limit, as
        // it was until 2026-11-18 (thin hair below a rim was pressed onto the scalp and under the skin). 2: not
        // carried on at all (hair is pressed only where the hat covers it).
        internal static int LabPastRims;
        // For measuring: 1 = the press and the hold under the hat read the hat's map with no opening bridged.
        internal static int LabPressOpen;
        // For measuring, off by default: 1 = hair under a brim or visor is not pressed (HatOverhead). It removes the
        // bare skin under a tipped brim but lets hair through crown walls (sweep of 2026-11-19, tag brim): not a rule yet.
        internal static int LabBrim;
        // The rim rule (HatRim) is on: hair below the hat's rim has come out through the hat's opening and is left alone
        // by the press and the surface pass. It removes the bare skin under a tipped brim; hair below the rim that comes
        // up through a brim is left through it (sweep of 2026-11-19, tag rim: women's Straw Hat 2 from 0 to 107 cases,
        // mostly Pigtails Up). On by the requester's decision, 2026-11-19, to be judged in the editor.
        // For measuring: 1 = the press as before the rule (no HatRim).
        internal static int LabRim;
        // For measuring (the dev lab sets them; hair built with them has a geometry key of its own), 2026-11-19 night:
        // LabPressFree = 1: pieces of a hair model that stand off the head (FreePieces) are pressed like the rest, as
        // before the rule that leaves them as made. LabSurface = 1: no surface pass (only the press moves hair).
        internal static int LabPressFree;
        internal static int LabSurface;
        // LabBowl = 1: the bowl ends at the band (no sloping brim joins it), as before round 2. LabBowlDegrees: another
        // value for BowlDegrees (0: the constant).
        internal static int LabBowl;
        internal static float LabBowlDegrees;
        // LabEdgePush = 1: the surface pass pushes every corner of a triangle that crosses the hat, also those outside it
        // (as before round 2; it gave a fringe strand a step on the hat's edge line).
        internal static int LabEdgePush;
        // LabSkin = 1: no skin guard (HatHairSkinJob), as before 2026-11-19 night round 2.
        internal static int LabSkin;
        // LabFloor (metres): the press measures heights from the scalp map lifted by this much (0: as built).
        internal static float LabFloor;
        // LabKeepFloor = 1: the room under the hat never drops its floor under the scalp (HatRoom.KeepFloor).
        internal static int LabKeepFloor;
        // LabBand = 1: no band rule (HatRim.Under): hair below the rim is left alone over a brim too, as before 2026-11-24.
        internal static int LabBand;

        // ---------- the few numbers ----------

        // Hair stays this far inside the hat's inner surface (metres).
        public const float Margin = 0.002f;
        // The part of the room between scalp and hat (from the scalp up) that is left as it is; the hair above it is
        // squeezed into the rest. Keeps the hair nearest the scalp, the part the rim shows, from moving.
        public const float Keep = 0.5f;
        // The hat yields to the head: where the hat style brings it closer to the scalp than this (metres), or into it,
        // its vertices are lifted to this clearance (softly, starting HatSoft before it), less what they would need on
        // the hat as made. So the hat as made never moves, the edge of a band or a hidden floor that its maker sank
        // into the head stays that deep, and a cap turned sideways is lifted off the forehead it would cut.
        public const float HatClearance = 0.005f;
        public const float HatSoft = 0.002f;
        // A hat vertex that had to be lifted out of the head gets this much more (metres, reached once it was
        // HatExtraOver under the clearance): the flat faces between lifted vertices sag towards the round skull. Each
        // LOD level down adds it once more, as a reduced hat's faces are bigger and sag further.
        public const float HatExtra = 0.0025f;
        public const float HatExtraOver = 0.004f;
        // The thinnest hair layer on the scalp: what the lifted hat leaves under its margin (metres).
        public const float MinGap = HatClearance - Margin;
        // Under a hat that really sits closer to the scalp than that (as made, or a reduced hat's flat face) the layer
        // goes down to this, so the hair never reaches through the hat (metres).
        public const float MinLayer = 0.0005f;
        // Hair the hat holds moves with the head, not with the hairstyle's own swinging bones: fully once the hairstyle
        // would reach this far past the hat on that line (metres), in part below that.
        public const float HeldOver = 0.01f;
        // What the hat yields to is the skull, not everything on it: a copy of the scalp map with everything narrower
        // than twice this angle (seen from the skull's middle; 11 degrees is about 1.8 cm on the head) taken off, which
        // removes the ears. A hat pulled over an ear's top keeps its shape; hair stays outside the real ear.
        public const float SkullFeatureDegrees = 11f;
        // The pressing is worked out once per character on a coarser grid than the maps (it is smooth by construction).
        public const int PressWidth = 128, PressHeight = 64;
        // Body surface farther than this from the skull's middle is not scalp (shoulders, chest).
        const float HeadRadius = 0.17f;
        // A hat surface that lies under the scalp by more than this (metres) is hidden inside the head and presses
        // nothing: the floor that closes a panama's crown, the inner edge of a band sunk into the skin. The hat's limit
        // is its first surface outside the head.
        public const float HiddenUnder = 0.002f;
        // Pressed hair keeps its relief. The hairstyle's height is taken from a smooth cover laid over its strands (every
        // groove narrower than twice HairGrooveDegrees is spanned; 5 degrees is about 9 mm on the head), and the outer
        // shell of the hair, this thick (metres), is moved down in one piece: its strands and ridges stay as they were
        // made. Only the hair under that shell is squeezed together. Without this a pressed fringe seen through a cap's
        // strap opening is one flat, evenly lit slab.
        public const float HairGrooveDegrees = 5f;
        public const float HairShell = 0.008f;
        // A small opening in a hat (a cap's strap opening) is bridged for the pressing: the hair in it is held level
        // with the hat's inside around it, as if the cloth went on across, and shows through the opening from under
        // the hat instead of bulging out of it. Only openings no point of which is farther than this from the hat (an
        // angle seen from the skull's middle; 15 degrees is about 2.6 cm on the head): a hat with an open top is left open.
        public const float BridgeDegrees = 15f;
        // The hair's surface, not only its points, stays inside the hat (HatHairSurfaceJob): points about this far apart
        // on every hair triangle near the hat are held under it (metres), with this much to spare under the hat's
        // inside, in up to this many rounds.
        public const float SurfaceStep = 0.004f;
        public const float SurfaceMargin = 0.001f;
        public const int SurfaceRounds = 4;
        // The skin guard (HatHairSkinJob), the last pass: the surface of pressed hair, not only its points, stays this far
        // over the scalp (metres), tested at points about SkinStep apart on each triangle, in up to SkinRounds rounds. The
        // scalp is a feature on the skull (an ear) where it stands more than SkinFeature (to SkinFeature + SkinFeatureSoft)
        // off the skull map; there the floor is the skull's, as for a hat pushed down over an ear. Less than that is the
        // skull's own round shape, which the skull map shaves by a millimetre or two.
        // The hat's bowl (HatRim) goes on below the band down faces steeper than this (degrees from the hat's own
        // level): a bucket hat's sloping brim belongs to it, a flat brim does not.
        public const float BowlDegrees = 40f;
        public const float SkinLayer = 0.0005f;
        public const float SkinStep = 0.004f;
        public const int SkinRounds = 3;
        public const float SkinFeature = 0.004f, SkinFeatureSoft = 0.002f;
        // That holds everywhere but in a strip this wide along a hat's free edge (an angle seen from the skull's middle;
        // 3 degrees is about 5 mm on the head): hair that bulges out below a rim may lap over the rim's edge, the way
        // thick hair does. Where a brim meets a crown there is no free edge, so nothing may cross there.
        public const float FreeEdgeDegrees = 3f;

        // ---------- which characters react ----------

        // The mode for a character wearing this hat: Off when there is no hat, or the hat is marked as one hair ignores
        // (headphones).
        public static HatHairReactionMode ModeFor(CharacterCatalogSO catalog, string hatDefinitionId)
        {
            if (Mode == HatHairReactionMode.Off || _suspended > 0 || string.IsNullOrEmpty(hatDefinitionId)) return HatHairReactionMode.Off;
            if (!catalog.TryGetDefinition(hatDefinitionId, out var hat) || hat.IgnoreHatAdaptations || hat.PartIndices.Count == 0) return HatHairReactionMode.Off;
            return Mode;
        }

        // Marks where the reaction's values start among a geometry key's stable values (no morph weight is ever this).
        const float KeyMark = -987655f;
        // In the worn hat's key while the reaction is on: a hat that yields to the head is different geometry.
        public const float HatKeyMark = -987656f;
        // In a hair part's key while LabLeavesHair is set; the next two numbers down while LabPastRims is.
        const float LeftKeyMark = -987659f;

        // Everything the pressed hair depends on besides its own mesh: the mode, how the hat sits, the hat's own shape
        // (its shape keys, e.g. head width) and every hair part worn with it (their outer surface is shared). A hair
        // part's key carries these only while it reacts, so with the switch off its key is what it always was.
        internal static void AppendOperators(List<float> values)
        {
            if (LabLeavesHair) values.Add(LeftKeyMark);
            if (LabPastRims != 0) values.Add(LeftKeyMark - LabPastRims);
            if (LabPressOpen != 0) values.Add(LeftKeyMark - 20f - LabPressOpen);
            if (LabBrim != 0) values.Add(LeftKeyMark - 30f - LabBrim);
            if (LabRim != 0) values.Add(LeftKeyMark - 40f - LabRim);
            if (LabPressFree != 0) values.Add(LeftKeyMark - 50f - LabPressFree);
            if (LabSurface != 0) values.Add(LeftKeyMark - 60f - LabSurface);
            if (LabFloor != 0f) { values.Add(LeftKeyMark - 70f); values.Add(LabFloor); }
            if (LabKeepFloor != 0) values.Add(LeftKeyMark - 80f - LabKeepFloor);
            if (LabSkin != 0) values.Add(LeftKeyMark - 90f - LabSkin);
            if (LabEdgePush != 0) values.Add(LeftKeyMark - 100f - LabEdgePush);
            if (LabBowl != 0 || LabBowlDegrees != 0f) { values.Add(LeftKeyMark - 110f - LabBowl); values.Add(LabBowlDegrees); }
            if (LabSlide != 0) values.Add(LeftKeyMark - 120f - LabSlide);
            if (LabHide != 0) values.Add(LeftKeyMark - 130f - LabHide);
            if (LabHideFrom != 0f || LabHideAt != 0f) { values.Add(LeftKeyMark - 140f); values.Add(LabHideFrom); values.Add(LabHideAt); }
            if (LabFadeSlide != 0) values.Add(LeftKeyMark - 150f - LabFadeSlide);
            if (LabRound4 != 0 || LabSlideLimit != 0f) { values.Add(LeftKeyMark - 160f - LabRound4); values.Add(LabSlideLimit); }
            if (LabAsMade != 0 || LabMadeAll != 0) { values.Add(LeftKeyMark - 170f - LabAsMade); values.Add(LabMadeAll); }
            if (LabPieceTest != 0) values.Add(LeftKeyMark - 180f - LabPieceTest);
            if (LabLow != 0) values.Add(LeftKeyMark - 190f - LabLow);
            if (LabBand != 0) values.Add(LeftKeyMark - 200f - LabBand);
        }

        public static void AppendKey(List<float> values, ResolvedCharacter resolved, CharacterCatalogSO catalog, List<int> offsets = null)
        {
            values.Add(KeyMark);
            AppendOperators(values);
            values.Add((float)resolved.HairReaction);
            GeometryKey.AppendHatStyle(values, resolved.HatStyle, offsets);
            foreach (var part in resolved.Parts)
            {
                bool hat = part.DefinitionId == resolved.HatDefinitionId;
                if (!hat && part.Category != (int)PartCategory.Hair) continue;
                values.Add(hat ? -1f - part.PartIndex : part.PartIndex);
                foreach (var channel in catalog.Parts[part.PartIndex].StableChannels)
                    values.Add(GeometryKey.CanonicalFloat(resolved.MorphValue(channel.MorphIndex)));
            }
        }

        // ---------- the field one character's hair is pressed by ----------

        internal sealed class Field
        {
            // Press: two maps of PressWidth x PressHeight, one after the other. Per direction on the head, how far the
            // hairstyle's top is pressed down by what is carried on from the hair the hat presses (metres; 0 = free),
            // then how low that may bring the top (metres over the scalp). The same for every LOD level of a character.
            // HatRaw: the hat's inside in its as-made frame (infinity = open), small openings bridged. HatHard: the
            // hat's inside away from its free edges, which no part of the hair's surface may cross. Both from this
            // level's own hat mesh.
            // Skull: the scalp without the ears, which the hat yields to.
            public float[] Press, HatRaw, HatHard, Scalp, Skull, HairTop;
            // The hat's inside as its cloth really is: first hits, no opening bridged (a cap's back opening is open).
            public float[] HatOpen;
            // The hat seen from below in its as-made frame (HatOverhead's grid): per cell, the lowest face that lies flat
            // (a brim, a visor, a crown's top); null: none.
            public float[] Under;
            // The hat seen from above in its as-made frame (HatOverhead), from this level's hat mesh; null: none.
            public float[] Over;
            // The hat's rim (HatRim): per slice around the turn axis, its height in the as-made frame; null: none.
            public float[] Rim;
            // The full-detail hat seen from below (Under of level 0), for the rim's band rule (HatRim.Under); null: none,
            // which is so for every hat but a brimmed one tipped forward or pulled down (BandRule).
            public float[] RimUnder;
            public Vector3 Pivot;
            // The hat style: from where the hat sits to its as-made frame, and back (rig space).
            public Matrix4x4 RigToHat, HatToRig;
            // From the rig to the frame the hat maps are measured in: RigToHat for the hat as made, the identity for a
            // fitted hat (HatFit), whose maps are measured on the hat as it is worn.
            public Matrix4x4 Frame;
            // Names the head the scalp map was measured on (for the caches that depend on it).
            public string ScalpKey;
            public int Version;
            public Unity.Collections.NativeArray<float> NativePress, NativeRaw, NativeHard, NativeOpen, NativeUnder;
        }

        sealed class FieldBox
        {
            public readonly Dictionary<int, Field> Levels = new Dictionary<int, Field>();
            public float[] Press;
            // The full-detail hat seen from below (Field.RimUnder), held like the press for the later levels.
            public float[] RimUnder;
            public bool RimUnderMade;
            // The head and hair maps every level of this character reads, held here so that a level built later (in the
            // frames after the first, or once many other characters have gone through the map caches) does not build
            // them again: the same keys always give the same maps.
            public string ScalpKey, HairKey;
            public float[] Scalp, Skull, Hair;
            // Per hair part, the cases of its free groups (PiecesFor); null: none.
            public readonly Dictionary<int, PieceCases> Pieces = new Dictionary<int, PieceCases>();
            // The same character under the hat as made, and its field (PiecesFor's reference; made ahead in a hat map
            // job, AsMadeAhead).
            public ResolvedCharacter AsMade;
            public Field MadeField;
            public bool MadeBuilt;
            public Field Roof;
            public Site RoofSite;
            public bool RoofMade;
            public readonly Dictionary<int, bool> RoofOnHead = new Dictionary<int, bool>();
        }
        static readonly ConditionalWeakTable<ResolvedCharacter, FieldBox> Fields = new ConditionalWeakTable<ResolvedCharacter, FieldBox>();

        // Null when nothing presses this character's hair (no hat, switch off, or a hat that isn't on the head bone).
        // level: the LOD level being built. Each level's hair is pressed by that level's own hat mesh (a reduced hat's
        // flat faces lie closer to the head than the full one's); scalp and hair height are the full-detail ones.
        public static Field FieldFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, int level)
        {
            if (!resolved.HairReacts) return null;
            HatPrep.Wait(resolved);
            var box = Fields.GetValue(resolved, _ => new FieldBox());
            if (!box.Levels.TryGetValue(level, out var field)) box.Levels.Add(level, field = BuildField(resolved, catalog, level, box, false));
            return field;
        }

        static bool UnderRoofOnly(ResolvedCharacter resolved, CharacterCatalogSO catalog, Site site)
        {
            if (!HatStyleRuntime.Enabled || !HatStyleRuntime.DirectionalHair) return false;
            foreach (int part in site.HairParts)
                if (FreeTop(resolved, catalog, site.ScalpKey, site.Scalp, site.Pivot, part) != null) return false;
            return true;
        }

        static Field RoofOf(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!resolved.HairReacts) return null;
            HatPrep.Wait(resolved);
            var box = Fields.GetValue(resolved, _ => new FieldBox());
            if (box.RoofMade) return box.Roof;
            var site = SiteFor(resolved, catalog, box, false);
            if (site != null && HatStyleRuntime.Enabled && HatStyleRuntime.DirectionalHair)
            {
                var hatToRig = HatStylePlacement.RigMatrix(resolved.HatStyle, site.Pivot);
                var rigToHat = hatToRig.inverse;
                box.Roof = new Field
                {
                    Scalp = site.Scalp, Skull = site.Skull, Pivot = site.Pivot, HatToRig = hatToRig, RigToHat = rigToHat,
                    Frame = site.Fit == null ? rigToHat : Matrix4x4.identity, ScalpKey = site.ScalpKey
                };
                box.RoofSite = site;
            }
            box.RoofMade = true;
            return box.Roof;
        }

        static bool RoofOnly(ResolvedCharacter resolved, CharacterCatalogSO catalog) =>
            RoofOf(resolved, catalog) != null && UnderRoofOnly(resolved, catalog, Fields.GetValue(resolved, _ => new FieldBox()).RoofSite);

        internal static Field RoofFieldFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, int level)
        {
            var roof = RoofOf(resolved, catalog);
            if (roof == null) return null;
            var box = Fields.GetValue(resolved, _ => new FieldBox());
            var site = box.RoofSite;
            if (site.Fit != null) return roof;
            int at = resolved.HatMapsFromTop ? 0 : level;
            if (!box.RoofOnHead.TryGetValue(at, out bool onHead))
            {
                foreach (int part in site.HatParts)
                {
                    if (!TryHeadSource(catalog, resolved.BodyIndex, site.Body, part, at, out _, out _, out _)) continue;
                    onHead = true;
                    break;
                }
                box.RoofOnHead.Add(at, onHead);
            }
            return onHead ? roof : null;
        }

        // The head and hair maps every level reads, made ahead on a job worker (HatPrep); the hat maps are made by
        // FieldFor as before.
        internal static void HeadMapsFor(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!resolved.HairReacts) return;
            BuildField(resolved, catalog, 0, Fields.GetValue(resolved, _ => new FieldBox()), true);
        }

        // The fields of these LOD levels (each level's hat map and the press), made ahead in a hat map job (HatPrep).
        internal static void FieldsAhead(ResolvedCharacter resolved, CharacterCatalogSO catalog, int[] levels)
        {
            if (!resolved.HairReacts || levels == null || RoofOnly(resolved, catalog)) return;
            foreach (int level in levels) FieldFor(resolved, catalog, level);
        }

        internal static bool HasHeadMaps(ResolvedCharacter resolved) => Fields.TryGetValue(resolved, out var box) && box.Scalp != null && box.Hair != null;

        internal static void ShareBasis(ResolvedCharacter from, ResolvedCharacter to)
        {
            HatPrep.Wait(from);
            if (!Fields.TryGetValue(from, out var held)) return;
            var target = Fields.GetValue(to, value => new FieldBox());
            target.ScalpKey = held.ScalpKey; target.HairKey = held.HairKey;
            target.Scalp = held.Scalp; target.Skull = held.Skull; target.Hair = held.Hair;
            if (from.HatFits == to.HatFits)
            {
                target.AsMade = held.AsMade; target.MadeField = held.MadeField; target.MadeBuilt = held.MadeBuilt;
            }
        }

        // Whether a later level's field can be made from what the character holds (its head and hair maps and the press,
        // made with its first levels), reading no mesh but that level's hat (HatPrep.StartLevels).
        internal static bool HoldsPress(ResolvedCharacter resolved) => Fields.TryGetValue(resolved, out var box) && box.Scalp != null && box.Hair != null && box.Press != null;
        internal static bool HasField(ResolvedCharacter resolved, int level) => Fields.TryGetValue(resolved, out var box) && box.Levels.ContainsKey(level);

        // After a build (HatPrep.LetGo): the fields of the LOD levels it built (each one's own hat maps) and the field under
        // the hat as made are let go; the head and hair maps and the press stay for the levels still to build. all: the
        // whole box. Anything read again later is made again from the same keys, so the same. Main thread, no job running.
        internal static void LetGo(ResolvedCharacter resolved, int builtLevels, bool all)
        {
            if (all) { Fields.Remove(resolved); return; }
            if (!Fields.TryGetValue(resolved, out var box)) return;
            for (int level = 0; level < 31; level++) if ((builtLevels & (1 << level)) != 0) box.Levels.Remove(level);
            box.AsMade = null; box.MadeField = null; box.MadeBuilt = false;
        }

        static Site SiteFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, FieldBox box, bool headOnly)
        {
            var body = HatPrep.Body(catalog, resolved.BodyIndex);
            if (!HatStylePlacement.TryHeadRest(body, out var headRest)) return null;
            var profile = HatProfiles.For(resolved.HatDefinitionId);
            var pivot = HatStylePlacement.Pivot(resolved.BodyDefinitionId, headRest.MultiplyPoint3x4(Vector3.zero), profile);

            var hatParts = new List<int>(); var hairParts = new List<int>(); var bodyParts = new List<int>();
            foreach (var part in resolved.Parts)
            {
                if (part.DefinitionId == resolved.HatDefinitionId) hatParts.Add(part.PartIndex);
                else if (part.Category == (int)PartCategory.Hair) hairParts.Add(part.PartIndex);
                else if (part.Role == (int)PartRole.BodyPart) bodyParts.Add(part.PartIndex);
            }
            if (hatParts.Count == 0) return null;

            // The head follows the hat's shape keys only (head width and the like): those are what the hat was made to
            // follow, and what a hair part's key carries.
            var hatMorphs = new HashSet<int>();
            foreach (int part in hatParts)
                foreach (var channel in catalog.Parts[part].StableChannels) hatMorphs.Add(channel.MorphIndex);

            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            string place = PlaceKey(catalog, resolved.BodyIndex, pivot);
            string scalpKey = place + "|scalp" + PartsKey(resolved, catalog, bodyParts, hatMorphs);
            if (box.ScalpKey != scalpKey)
            {
                var scalpMap = Cached(ScalpMaps, scalpKey, () => BuildScalp(resolved, catalog, body, headRest, pivot, bodyParts, hatMorphs));
                box.Skull = Cached(ScalpMaps, scalpKey + "|skull", () =>
                {
                    var skullOnly = (float[])scalpMap.Clone();
                    DirectionGrid.RemoveNarrow(skullOnly, SkullFeatureDegrees * Mathf.Deg2Rad);
                    return skullOnly;
                });
                box.Scalp = scalpMap; box.ScalpKey = scalpKey;
            }
            // The hair's top leaves out the pieces that stand off the head (they are not pressed, so they do not make the
            // hair under them look thicker than it is).
            string freeWord = LabPressFree == 0 ? "|nofree" : "";
            var site = new Site
            {
                Body = body, HeadRest = headRest, Profile = profile, Pivot = pivot, HatParts = hatParts, HairParts = hairParts, Place = place, ScalpKey = scalpKey,
                HairKey = place + "|hair" + freeWord + PartsKey(resolved, catalog, hairParts, null), Scalp = box.Scalp, Skull = box.Skull
            };
            if (headOnly) return site;
            // A fitted hat (HatFit) is measured as it is worn: its own points, moved by the fit, give the map, so the
            // hair is pressed under the hat where it really is. Mapping hair points back through the fit did not hold:
            // the fit moves what lies on the head and what stands off it differently, and hair under a rigid crown wall
            // was taken to where the wall would be had it slid with the head (hair came through the men's straw hats).
            site.Fit = HatFit.FieldFor(resolved, catalog);
            var style = resolved.HatStyle;
            string worn = site.Fit == null ? "" : "|worn" + style.TiltForward.ToString("R", invariant) + "," + style.TiltSide.ToString("R", invariant) + "," + style.Turn.ToString("R", invariant)
                + "," + style.Raise.ToString("R", invariant) + "," + style.Size.ToString("R", invariant) + "," + style.Width.ToString("R", invariant);
            // The hat's maps depend on the head too: what lies under the scalp is not part of the hat's limit.
            string bowlWord = LabBowl != 0 || LabBowlDegrees != 0f ? "|bowl" + LabBowl + "," + LabBowlDegrees.ToString("R", invariant) : "";
            // Only a hat map made while the lab brim rule was on holds its overhead map (HatMap.Over).
            if (LabBrim == 1) bowlWord += "|brim";
            string hatPartsKey = PartsKey(resolved, catalog, hatParts, null);
            site.HatTail = hatPartsKey + scalpKey + worn + bowlWord;
            site.HatBasis = place + hatPartsKey + scalpKey + bowlWord + site.HairKey;
            return site;
        }

        static float[] HairOf(ResolvedCharacter resolved, CharacterCatalogSO catalog, FieldBox box, Site site)
        {
            if (box.HairKey != site.HairKey)
            {
                box.Hair = Cached(HairMaps, site.HairKey, () => BuildHair(resolved, catalog, site.Body, site.HeadRest, site.Pivot, site.HairParts, site.ScalpKey, site.Scalp));
                box.HairKey = site.HairKey;
            }
            return box.Hair;
        }

        static HatMap HatMapAt(ResolvedCharacter resolved, CharacterCatalogSO catalog, Site site, int at) =>
            Cached(HatMaps, site.HatKey(at), () => BuildHat(resolved, catalog, site.Body, site.HeadRest, site.Pivot, site.HatParts, at, site.Head, site.Fit));

        static Field BuildField(ResolvedCharacter resolved, CharacterCatalogSO catalog, int level, FieldBox box, bool headOnly)
        {
            var site = SiteFor(resolved, catalog, box, headOnly);
            if (site == null) return null;
            if (headOnly) { HairOf(resolved, catalog, box, site); return null; }
            HatMap HatAt(int at) => HatMapAt(resolved, catalog, site, at);
            // A hat style drag preview (ResolvedCharacter.HatMapsFromTop): lower levels read the top level's hat map.
            var hat = HatAt(resolved.HatMapsFromTop ? 0 : level);
            if (hat == null) return null;
            var hair = HairOf(resolved, catalog, box, site);
            var pivot = site.Pivot; var scalp = site.Scalp; var skull = site.Skull; var scalpKey = site.ScalpKey; var fit = site.Fit; var profile = site.Profile;
            var style = resolved.HatStyle;
            var hatToRig = HatStylePlacement.RigMatrix(resolved.HatStyle, pivot);
            var rigToHat = hatToRig.inverse;
            var frame = fit == null ? rigToHat : Matrix4x4.identity;
            // Measuring (LabLeavesHair): a hat that covers no direction and a press of nothing, so every job runs and
            // moves no hair; the hat itself is built as always (it reads the skull, not these).
            Field Unpressed(float[] top) => new Field
            {
                Press = new float[PressWidth * PressHeight * 2], HatRaw = DirectionGrid.New(float.PositiveInfinity), HatOpen = DirectionGrid.New(float.PositiveInfinity), HatHard = DirectionGrid.New(DirectionGrid.Open),
                Scalp = scalp, Skull = skull, HairTop = top, Pivot = pivot, HatToRig = hatToRig, RigToHat = rigToHat, Frame = frame, ScalpKey = scalpKey
            };
            if (LabLeavesHair) return Unpressed(hair);
            // The pressing follows the full-detail hat at every level; each level's own hat mesh is what its hair
            // surface is then held under.
            float[] Covering(HatMap map) => LabPressOpen == 1 ? map.Open : map.Raw;
            // Tuck: the hat version (swapped in by the resolver) or the full hair, pressed with nothing carried past the rims.
            // The full-detail hat map is only looked up while the press is still to be made.
            box.Press ??= BuildPress(Covering((level == 0 ? hat : HatAt(0)) ?? hat), scalp, skull, hair, pivot, frame, NoCarry);
            // The band rule (HatRim.Under) only where a brim can come down below the rim: a brimmed hat tipped forward or
            // pulled down (BandRule). Any other hat, or a brimmed hat worn straight, back or up, keeps every mesh it had.
            if (!box.RimUnderMade)
            {
                box.RimUnder = BandRule(profile, style) ? ((level == 0 ? hat : HatAt(0)) ?? hat).Under : null;
                box.RimUnderMade = true;
            }
            return new Field { Press = box.Press, HatRaw = Covering(hat), HatOpen = hat.Open, HatHard = hat.Hard, Over = hat.Over, Under = hat.Under, Rim = hat.Rim, RimUnder = box.RimUnder, Scalp = scalp, Skull = skull, HairTop = hair, Pivot = pivot, HatToRig = hatToRig, RigToHat = rigToHat, Frame = frame, ScalpKey = scalpKey };
        }

        // Whether the band rule (HatRim.Under) is wanted: a hat with a brim that droops in front (a fedora, a wide straw
        // hat, or a buyer's hat the profiles do not know) tipped forward or pulled down further than a straight hat's
        // small give (Neat rolls up to 6 % of the hat's tilt limit and 8 % of its pull down). Caps, beanies, bucket hats
        // and berets never showed the fringe tip on the band in the sweep (2026-11-24) and keep their meshes.
        internal const float BandStraight = 0.1f;
        internal static bool BandRule(HatProfile profile, HatStyle style) =>
            (profile.Kind & (HatKind.Brimmed | HatKind.WideBrim | HatKind.Other)) != 0
            && (profile.TiltFraction(style.TiltForward) > BandStraight || profile.RaiseFraction(style.Raise) < -BandStraight);

        // A fade so steep that nothing is carried past a rim.
        const float NoCarry = 1e6f;

        // ---------- pieces of a hair model that stand off the head ----------
        // A tail, a braid, a bun, pigtails: pieces of a hair model that stand off the head are left as made under a hat.
        // They are not pressed, not pushed by the surface pass and not held to the head bone (they keep their bones and
        // cloth), and they are left out of the hair's top that the rest is squeezed by. A hat's wall or brim may pass
        // into such a piece's root: it reads as hair coming out from under the hat. Decided per piece at the top level
        // (FreePieces), carried to the lower levels by nearest point (FreeFor).

        // A piece stands off the head when 90% of its points stand this far or less over the scalp, measured along the
        // line from the skull's middle as the press measures (metres): its 90th percentile is at least this.
        public const float FreeHeight = 0.045f;
        // A piece this close to a piece that stands off goes with it, metres.
        public const float FreeTouch = 0.002f;
        // A small piece (no wider than FreeSmall in any axis, metres) at least half of whose points lie this close to a
        // piece that stands off goes with it too (a hair tie around a tail, a little apart from it), metres.
        public const float FreeBelong = 0.01f;
        public const float FreeSmall = 0.05f;
        // A point of a reduced level lies on a top-level point when it is this close to it (metres).
        public const float FreeKept = 0.001f;

        // Per point of one hair model (rig space): 1 where its piece stands off the head, else 0. Pieces are triangles
        // joined through shared points (points closer than 0.05 mm count as one). The piece that spans most of the head
        // (seen from the skull's middle) is the hair's cover and never stands off. Nothing here names a hairstyle.
        internal static float[] FreePieces(Vector3[] points, int[] triangles, float[] scalp, Vector3 pivot) => FreePieces(points, triangles, scalp, pivot, out _, out _);

        internal static float[] FreePieces(Vector3[] points, int[] triangles, float[] scalp, Vector3 pivot, out int[] piece, out int count) =>
            FreePieces(points, triangles, scalp, pivot, out piece, out count, out _);

        // cover: the piece that is the hair's cover (-1: one piece or none).
        internal static float[] FreePieces(Vector3[] points, int[] triangles, float[] scalp, Vector3 pivot, out int[] piece, out int count, out int coverPiece) =>
            FreePieces(points, triangles, scalp, pivot, out piece, out count, out coverPiece, out _, out _);

        // group: per point, the free group it belongs to (a piece that stands off and what goes with it, its hair tie;
        // numbered from 0), -1 for a point that is not free. groups: how many.
        internal static float[] FreePieces(Vector3[] points, int[] triangles, float[] scalp, Vector3 pivot, out int[] piece, out int count, out int coverPiece, out int[] group, out int groups)
        {
            coverPiece = -1;
            group = new int[points.Length];
            for (int v = 0; v < group.Length; v++) group[v] = -1;
            groups = 0;
            int n = points.Length;
            var welded = new int[n];
            var key = new Dictionary<(long, long, long), int>();
            for (int v = 0; v < n; v++)
            {
                var k = ((long)Math.Round(points[v].x * 20000f), (long)Math.Round(points[v].y * 20000f), (long)Math.Round(points[v].z * 20000f));
                if (!key.TryGetValue(k, out int w)) key.Add(k, w = v);
                welded[v] = w;
            }
            var parent = new int[n];
            for (int v = 0; v < n; v++) parent[v] = v;
            int Root(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                int a = Root(welded[triangles[t]]), b = Root(welded[triangles[t + 1]]), c = Root(welded[triangles[t + 2]]);
                if (a != b) parent[a] = b;
                b = Root(b); c = Root(c);
                if (b != c) parent[c] = b;
            }
            var ids = new Dictionary<int, int>();
            piece = new int[n];
            for (int v = 0; v < n; v++) { int r = Root(welded[v]); if (!ids.TryGetValue(r, out int id)) ids.Add(r, id = ids.Count); piece[v] = id; }
            count = ids.Count;
            var free = new float[n];
            if (count < 2) return free;
            // Per piece: how much of the head it spans (64 x 32 direction cells) and its heights over the scalp.
            var spans = new HashSet<int>[count];
            var heights = new List<float>[count];
            for (int p = 0; p < count; p++) { spans[p] = new HashSet<int>(); heights[p] = new List<float>(); }
            for (int v = 0; v < n; v++)
            {
                var d = points[v] - pivot; float r = d.magnitude;
                if (r < 1e-5f) continue;
                d /= r;
                float latitude = Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)), longitude = Mathf.Atan2(d.x, d.z);
                spans[piece[v]].Add(Mathf.Clamp((int)((latitude / Mathf.PI + 0.5f) * 32), 0, 31) * 64 + Mathf.Clamp((int)((longitude / (2f * Mathf.PI) + 0.5f) * 64), 0, 63));
                int i = Mathf.Clamp((int)((longitude / (2f * Mathf.PI) + 0.5f) * DirectionGrid.Width), 0, DirectionGrid.Width - 1);
                int j = Mathf.Clamp((int)((latitude / Mathf.PI + 0.5f) * DirectionGrid.Height), 0, DirectionGrid.Height - 1);
                heights[piece[v]].Add(r - scalp[j * DirectionGrid.Width + i]);
            }
            int cover = 0;
            for (int p = 1; p < count; p++) if (spans[p].Count > spans[cover].Count) cover = p;
            coverPiece = cover;
            var stands = new bool[count];
            for (int p = 0; p < count; p++)
            {
                if (p == cover || heights[p].Count == 0) continue;
                heights[p].Sort();
                stands[p] = heights[p][(int)(0.9f * (heights[p].Count - 1))] >= FreeHeight;
            }
            // Pieces that belong to a piece that stands off go with it: one that touches it, or a small one (a hair tie)
            // most of whose points lie close to it, around it or with the piece passing through it. Never the cover.
            var near = new Dictionary<(int, int, int), List<int>>();
            (int, int, int) Cell(Vector3 p) => ((int)Mathf.Floor(p.x / FreeBelong), (int)Mathf.Floor(p.y / FreeBelong), (int)Mathf.Floor(p.z / FreeBelong));
            for (int v = 0; v < n; v++)
            {
                if (!stands[piece[v]]) continue;
                var c = Cell(points[v]);
                if (!near.TryGetValue(c, out var list)) near.Add(c, list = new List<int>());
                list.Add(v);
            }
            // The piece that stands off a joined piece is nearest to (its group).
            var joins = new int[count]; var joinDistance = new float[count];
            for (int p = 0; p < count; p++) { joins[p] = p; joinDistance[p] = float.PositiveInfinity; }
            var lower = new Vector3[count]; var upper = new Vector3[count];
            for (int p = 0; p < count; p++) { lower[p] = Vector3.positiveInfinity; upper[p] = Vector3.negativeInfinity; }
            for (int v = 0; v < n; v++) { lower[piece[v]] = Vector3.Min(lower[piece[v]], points[v]); upper[piece[v]] = Vector3.Max(upper[piece[v]], points[v]); }
            var touches = new bool[count];
            var close = new int[count]; var all = new int[count];
            for (int v = 0; v < n && near.Count > 0; v++)
            {
                int p = piece[v];
                if (stands[p] || p == cover) continue;
                all[p]++;
                var c = Cell(points[v]);
                float nearest = float.PositiveInfinity; int nearestPiece = -1;
                for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                    if (near.TryGetValue((c.Item1 + x, c.Item2 + y, c.Item3 + z), out var list))
                        foreach (int q in list) { float d = (points[q] - points[v]).sqrMagnitude; if (d < nearest) { nearest = d; nearestPiece = piece[q]; } }
                if (nearest <= FreeTouch * FreeTouch) touches[p] = true;
                if (nearest <= FreeBelong * FreeBelong) close[p]++;
                if (nearest < joinDistance[p]) { joinDistance[p] = nearest; joins[p] = nearestPiece; }
            }
            var joined = new bool[count];
            for (int p = 0; p < count; p++)
            {
                var size = upper[p] - lower[p];
                bool small = all[p] > 0 && Mathf.Max(size.x, Mathf.Max(size.y, size.z)) <= FreeSmall;
                if (!stands[p] && p != cover && (touches[p] || (small && close[p] * 2 >= all[p]))) joined[p] = true;
            }
            // Groups: each piece that stands off by itself, and the pieces joined to it.
            var groupOf = new int[count];
            for (int p = 0; p < count; p++) groupOf[p] = stands[p] ? groups++ : -1;
            for (int p = 0; p < count; p++) if (joined[p]) { stands[p] = true; groupOf[p] = groupOf[joins[p]]; }
            for (int v = 0; v < n; v++) { free[v] = stands[piece[v]] ? 1f : 0f; group[v] = groupOf[piece[v]]; }
            return free;
        }

        // The answer of FreePieces for one hair part at one LOD level, decided at the top level (with the character's
        // shape keys) and carried to this level's pieces, so no piece changes its answer when the level switches: a
        // piece of this level stands off when most of its points' nearest top-level points do. Its cover never does
        // (a reduced cover passes close to a tail's root). pointCount: this level's points; mesh: this level's points in
        // rig space and its triangles, asked for only the first time a lower level is carried. Worked out once per hair
        // model, shape and level and kept, so a hat style step costs a lookup. Null: nothing stands off.
        // The answer carries each free point's group (FreeAnswer.Group): a lower level's point takes the group of its
        // nearest top-level point, so a group is treated the same at every level (PiecesFor).
        internal static FreeAnswer FreeFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, Field field, int partIndex, int level, int pointCount, Func<(Vector3[] Points, int[] Triangles)> mesh)
        {
            var top = FreeTop(resolved, catalog, field.ScalpKey, field.Scalp, field.Pivot, partIndex);
            if (top == null) return null;
            if (level == 0 && top.Points.Length == pointCount) return top;
            var parts = new List<int> { partIndex };
            var carried = Cached(FreeAnswers, field.ScalpKey + "|free" + PartsKey(resolved, catalog, parts, null) + "|level" + level + "|" + pointCount, () =>
            {
                var (points, triangles) = mesh();
                var free = CarryFree(top, points, triangles, field.Scalp, field.Pivot, out var group);
                return new FreeAnswer { Free = free, Group = group, Groups = top.Groups };
            });
            return carried.Free.Length == pointCount ? carried : null;
        }

        internal static float[] CarryFree(FreeAnswer top, Vector3[] points, int[] triangles, float[] scalp, Vector3 pivot) => CarryFree(top, points, triangles, scalp, pivot, out _);

        internal static float[] CarryFree(FreeAnswer top, Vector3[] points, int[] triangles, float[] scalp, Vector3 pivot, out int[] group)
        {
            var free = FreePieces(points, triangles, scalp, pivot, out var piece, out int count, out int cover);
            var votes = new int[count]; var all = new int[count];
            var kept = new bool[points.Length];
            var nearestOf = new int[points.Length];
            for (int v = 0; v < points.Length; v++)
            {
                all[piece[v]]++;
                int nearest = nearestOf[v] = top.Nearest(points[v]);
                if (top.Free[nearest] <= 0f) continue;
                votes[piece[v]]++;
                kept[v] = (top.Points[nearest] - points[v]).sqrMagnitude <= FreeKept * FreeKept;
            }
            // The cover of a reduced level may have a tail fused to it: there only the points kept from a piece that
            // stands off (lying where one of its top-level points lies) go free.
            group = new int[points.Length];
            for (int v = 0; v < points.Length; v++)
            {
                free[v] = piece[v] == cover ? (kept[v] ? 1f : 0f) : votes[piece[v]] * 2 > all[piece[v]] ? 1f : 0f;
                // A free point's group: its nearest top-level point's, or the nearest free one's if that is not free.
                int g = top.Group != null ? top.Group[nearestOf[v]] : -1;
                if (free[v] > 0f && g < 0 && top.Group != null) g = top.NearestGroup(points[v]);
                group[v] = free[v] > 0f ? g : -1;
            }
            return free;
        }

        internal sealed class FreeAnswer
        {
            public Vector3[] Points;
            public float[] Free;
            // Per point, its free group (-1: not free), and how many groups (FreePieces).
            public int[] Group;
            public int Groups;
            // The mesh's edges inside free groups, two point indices each (both ends in the same group).
            public int[] Edges;
            internal PieceTopology[] Topology;

            // The group of the free top-level point nearest to p (a slow search, for the few points that need it).
            public int NearestGroup(Vector3 p)
            {
                int best = -1; float bestDistance = float.PositiveInfinity;
                for (int v = 0; v < Points.Length; v++)
                {
                    if (Group[v] < 0) continue;
                    float d = (Points[v] - p).sqrMagnitude;
                    if (d < bestDistance) { bestDistance = d; best = Group[v]; }
                }
                return best;
            }
            Dictionary<(int, int, int), List<int>> _cells;
            const float Size = 0.01f;
            static (int, int, int) Cell(Vector3 p) => ((int)Mathf.Floor(p.x / Size), (int)Mathf.Floor(p.y / Size), (int)Mathf.Floor(p.z / Size));

            // The top-level point nearest to p.
            public int Nearest(Vector3 p)
            {
                if (_cells == null)
                {
                    _cells = new Dictionary<(int, int, int), List<int>>();
                    for (int v = 0; v < Points.Length; v++)
                    {
                        var c = Cell(Points[v]);
                        if (!_cells.TryGetValue(c, out var list)) _cells.Add(c, list = new List<int>());
                        list.Add(v);
                    }
                }
                var at = Cell(p);
                int best = 0; float bestDistance = float.PositiveInfinity;
                for (int ring = 1; ring <= 8; ring++)
                {
                    for (int x = -ring; x <= ring; x++) for (int y = -ring; y <= ring; y++) for (int z = -ring; z <= ring; z++)
                    {
                        if (Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z))) < ring - 1) continue;
                        if (!_cells.TryGetValue((at.Item1 + x, at.Item2 + y, at.Item3 + z), out var list)) continue;
                        foreach (int v in list) { float d = (Points[v] - p).sqrMagnitude; if (d < bestDistance) { bestDistance = d; best = v; } }
                    }
                    // Found within the cells searched so far: nothing farther out can be nearer.
                    if (bestDistance <= (ring * Size) * (ring * Size)) break;
                }
                if (float.IsInfinity(bestDistance))
                    for (int v = 0; v < Points.Length; v++) { float d = (Points[v] - p).sqrMagnitude; if (d < bestDistance) { bestDistance = d; best = v; } }
                return best;
            }
        }

        static readonly Dictionary<string, FreeAnswer> FreeAnswers = new Dictionary<string, FreeAnswer>(StringComparer.Ordinal);

        // The top level's answer for one hair part (null: nothing stands off), kept per part, shape and head.
        internal static FreeAnswer FreeTop(ResolvedCharacter resolved, CharacterCatalogSO catalog, string scalpKey, float[] scalp, Vector3 pivot, int partIndex)
        {
            if (LabPressFree != 0) return null;
            var parts = new List<int> { partIndex };
            string key = scalpKey + "|free" + PartsKey(resolved, catalog, parts, null);
            var answer = Cached(FreeAnswers, key, () =>
            {
                var body = HatPrep.Body(catalog, resolved.BodyIndex);
                if (!HatStylePlacement.TryHeadRest(body, out var headRest)
                    || !TryRigGeometry(resolved, catalog, body, headRest, partIndex, null, out var points, out var triangles)) return new FreeAnswer();
                var free = FreePieces(points, triangles, scalp, pivot, out _, out _, out _, out var group, out int groups);
                if (!Array.Exists(free, f => f > 0f)) return new FreeAnswer();
                var edges = new List<int>(); var seen = new HashSet<long>();
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                    for (int k = 0; k < 3; k++)
                    {
                        int a = triangles[t + k], b = triangles[t + (k + 1) % 3];
                        if (group[a] < 0 || group[a] != group[b]) continue;
                        if (seen.Add(Math.Min(a, b) * (long)points.Length + Math.Max(a, b))) { edges.Add(a); edges.Add(b); }
                    }
                return new FreeAnswer { Points = points, Free = free, Group = group, Groups = groups, Edges = edges.ToArray(), Topology = PieceTopology.Build(points, group, groups, edges, scalp, pivot) };
            });
            return answer.Free == null ? null : answer;
        }

        // ---------- a free piece and the hat: three cases ----------
        // Per free group (a piece that stands off and its hair tie), decided once per character as it wears the hat (one
        // hat style step), from the top level's points and the full-detail hat, and used the same at every level:
        //   a. the hat does not reach the piece: left as made;
        //   b. the hat hides the piece (nearly all of its points lie over the hat: above its rim, HatRim, on a line from the
        //      skull's middle that the hat covers, however far out): pressed with the rest of the hair, its tie with it;
        //   c. the hat comes down on part of it: left as made (c1), or slid along the head as one rigid piece, just far
        //      enough to be clear of the hat (c2, PieceSlide). A piece that cannot get clear within the limit is pressed
        //      with the rest, as in case b: never left as made through the hat's cloth.
        // No piece rests between two of these: at HideAt of its points over the hat it is pressed, below it slid or as
        // made; at the slide's limit it goes from slid to pressed. Each is a switch, not a blend: a blend from the slid
        // place (out under the hat's edge) to the pressed one (under the crown) passes through the cloth on the way and
        // showed as shards at rest (sweeps and pictures of 2026-11-20, round 5); a jump while the hat is dragged across
        // one of these lines is the price. "Clear" for c2 (PieceTest): since 2026-11-20 (round 6) no mesh edge of the piece
        // crosses the hat's real cloth, brim included, openings open (Crossings); before, no point above the rim, on a
        // covered line, within CoverReach out past the hat's inside (the bowl, LabPieceTest 1).
        // Numbers from the lean sweeps of 2026-11-20 (rounds 3 and 4): a bun under a cap worn backwards 0.94-1.00 over
        // the hat, a tail under a cap tipped back 0.05-0.62, a bun half under a bucket's brim about 0.84, a men's
        // ponytail under a cap worn backwards 0.66-0.90.
        public const float HideAt = 0.9f;
        // Round 4's blend (LabRound4): pressed more and more from RoundFourHideFrom to RoundFourHideAt.
        const float RoundFourHideFrom = 0.8f, RoundFourHideAt = 0.95f, RoundFourSlide = 0.06f;
        public const float CoverReach = 0.03f;
        // c2: how far a piece may slide (metres): SlideFixed, or (LabSlide 2) as far as the hat moved at the piece's root
        // plus SlideExtra; a piece that needs more is pressed. (Round 4, LabRound4: up to SlideFade more slides less
        // and less, then the piece stays as made.) SlideFixed covers both caps' whole range (round 5: a tail under the
        // women's cap tipped back and sunk to their limits needs 66 mm, the men's ponytail 54 mm; round 4 had 6 cm).
        public const float SlideExtra = 0.01f, SlideFixed = 0.07f, SlideFade = 0.01f, SlideStep = 0.005f;
        // The slide is what the piece's root (its points nearest the scalp, this share of them) does along the scalp.
        const float RootShare = 0.1f;
        // At most this many points per group decide (evenly picked): the decision costs the same for any mesh.
        const int CaseSamples = 400;
        // The slide is tested on at most this many of them (every few), found in SlideStep steps, then halved this often.
        const int SlideSamples = 120, SlideHalvings = 5;
        // c1 or c2 (LabSlide's numbers). Default: c2 with the fixed limit (pictures of 2026-11-20: a bun under a bucket hat as
        // made, which has not moved, gets clear under the brim only with it).
        public const int PieceSlide = 3;
        // For measuring (hair built with them has a geometry key of its own): LabSlide 1 = c1, 2 = c2 with the limit
        // above, 3 = c2 with SlideFixed; 0 = PieceSlide. LabHide = 1: no case b (every piece as made, as in round 2).
        // LabPieceNotes: when set, one line per group and decision.
        internal static int LabSlide;
        internal static int LabHide;
        // LabHideFrom, LabHideAt: a blend from LabHideFrom to LabHideAt in place of the switch at HideAt (0: the constants).
        internal static float LabHideFrom, LabHideAt;
        // LabFadeSlide = 1: a piece going over to pressed slides less and less (round 3), instead of keeping its whole slide.
        internal static int LabFadeSlide;
        // LabRound4 = 1: round 4's way (pressed more and more between 0.80 and 0.95 over the hat; a piece that cannot get
        // clear fades back to as made over SlideFade and stays as made). LabSlideLimit: another fixed slide limit
        // (metres; 0: SlideFixed), for measuring how far pieces need to go.
        internal static int LabRound4;
        internal static float LabSlideLimit;
        internal static List<string> LabPieceNotes;

        // Per free group of one hair part: how far it is pressed (0 as made or slid, 1 pressed with the rest), and the
        // slide: a point p (rig) goes to Pivot + Turn * (p - Pivot) + Shift.
        internal sealed class PieceCases
        {
            public float[] Press;
            public Vector3[] Shift;
            public Quaternion[] Turn;
            // The measures the cases came from: the share over the hat, and the slide that gets it clear (-1: none
            // within the limit, or the hat does not reach it).
            public float[] Share, Need;
            // The share of its points in the bowl (near or through the hat's cloth).
            public float[] Bowl;
            // The cloth test: how many of its edges cross the hat's cloth.
            public int[] Cross;
            // How many of those crossings only graze the cloth's inside (see PieceCrossings).
            public int[] Graze;
            // Round 7: 1 where the group is a hanging piece moved along the path to its low place (moved before the press).
            public byte[] Low;
            public BodySlab Slab;
        }

        // Round 7: does the point p (rig), moved by its group's turn and shift, lie under the hat's cloth (inside it by more
        // than ClothSlack on its line from the pivot: under the crown or a brim)? Such points of a hanging piece at its
        // place are treated like lying hair (the press, the surface pass, the skin guard; below the rim the press leaves
        // hair alone, so under a brim nothing changes).
        internal static int LowUnder(Field field, Matrix4x4 toRig, NativeArray<float3> points, NativeArray<float> free,
            NativeArray<int> groups, NativeArray<byte> low, NativeArray<float3> shifts, NativeArray<quaternion> turns)
        {
            if (field?.HatOpen == null) return 0;
            using var owned = field.NativeOpen.IsCreated ? default : new NativeArray<float>(field.HatOpen, Allocator.Temp);
            var query = new LowPoints { ToRig = toRig, Frame = field.Frame, Pivot = field.Pivot,
                Scale = 1f / Mathf.Max(1e-6f, Mathf.Pow(Mathf.Abs(field.Frame.determinant), 1f / 3f)), Open = field.NativeOpen.IsCreated ? field.NativeOpen : owned,
                Points = points.Reinterpret<Vector3>(), Free = free, Groups = groups, Low = low, Shifts = shifts.Reinterpret<Vector3>(), Turns = turns.Reinterpret<Quaternion>() };
            LowPoints.Apply(ref query);
            return query.Under;
        }

        // A hanging piece's path to its low place (round 7): At(0) as made, At(1) the low place; a point p (rig) goes to
        // Pivot + Turn * (p - Pivot) + Shift. Reach: about how far its root or far end moves on the whole path (metres).
        internal sealed class LowPlace
        {
            public Vector3 Root, Tip;
            public float Reach;
            public Func<float, (Vector3 Shift, Quaternion Turn)> At;
        }

        // The hat as made is taken as the artists' choice only for a piece they made to fit it: as made, no more than this
        // share of its points lies near or through the cloth (in the bowl). One that stands through the hat even as made
        // (data of 2026-11-20, round 5b: such pieces 0.49-0.58 in the bowl as made, a tail through a cap's back opening
        // 0.25) is treated as in round 5 in every pose, the as-made one included.
        public const float AsMadeFit = 0.4f;
        // LabMadeAll = 1: every piece's as-made pose is kept, whatever its share in the bowl (the rule without AsMadeFit).
        internal static int LabMadeAll;

        // The hat as made is what the artists chose: a piece that cannot slide clear is pressed only when the hat worn
        // now covers it more than the hat as made does, by more than AsMadeShareTolerance of its points, or covers a
        // piece the hat as made let slide clear. Otherwise it stays as made. (Data of 2026-11-20, round 5b: the share
        // over the hat moves by 0.00-0.03 over poses that look alike.)
        public const float AsMadeShareTolerance = 0.05f;
        // The cases of the hat as made, per hair part, head shape and hat (a hat style step costs a lookup).
        static readonly Dictionary<string, PieceCases> AsMadePieces = new Dictionary<string, PieceCases>(StringComparer.Ordinal);
        // LabAsMade = 1: no comparison with the hat as made (round 5: every piece that cannot get clear is pressed).
        internal static int LabAsMade;

        // What "the hat comes down on the piece" and "clear" mean. 1, the bowl (rounds 3 to 5): a point above the rim, on a
        // line the hat covers with its small openings bridged, under the hat or up to CoverReach past it; under a brim and
        // through a flat one count as clear. 2, the cloth: the hat comes down on a piece when one of its mesh edges crosses
        // the hat's real surface (HatOpen: crown, band and brim; an opening such as a cap's back opening is open): one end
        // under the cloth on its line from the pivot, the other past it, each by more than ClothSlack (Crossings). A piece that comes out through an opening, or lies on the cloth's outside, or under a brim,
        // is clear. The slide looks for the nearest place along the head where no edge crosses.
        public const int PieceTest = 2;
        // For measuring: 0 = PieceTest, 1 = the bowl, 2 = the cloth.
        internal static int LabPieceTest;
        // The cloth test's slack: a point within this of the cloth counts as on it (an artist's fit that grazes the
        // cloth by a few millimetres is not a crossing; data of 2026-11-20, round 6: a tail through a cap's back opening
        // as made grazes it by 1-3 mm, the same cap tipped back 9 cuts it by 5 mm and more).
        public const float ClothSlack = 0.003f;
        // Where the cloth's distance on two neighbouring lines differs by this much, the first surface changes there
        // (band to brim, crown to brim): no sheet to cross.
        public const float ClothJump = 0.015f;
        // A piece made to fit the hat may cross its cloth this many times as often as under the hat as made (data of
        // 2026-11-20, round 6: a tail through a cap's back opening crosses at 3 edges as made; slid along with the
        // opening as the cap tips back 3 to 16, at 2 to 6; where the cloth cuts it, at 8 to 29).
        public const int AsMadeCross = 2;

        // ---------- a hanging piece the hat touches: its low place (round 7, 2026-11-20) ----------
        // A free piece that hangs (its far end lies below its root by at least HangDrop and by at least HangRatio times
        // its width: a tail, a braid, a pigtail; decided at the top level, so the same at every level) and that the hat comes down on goes down the
        // back of the head along one path, turning about a level axis: its root follows the scalp down to the nape (the
        // first place where the head's outline has come in by LowInset from its farthest point, the hollow over the
        // neck) and the piece tips with it until it hangs, at the steepest angle from straight down (HangStep steps, up
        // to HangMost) at which none of its points enters the head, the neck or what is worn on the body (BodySlab,
        // HangClear); where it cannot hang from the nape without entering the shoulders (a pigtail at the side), its root
        // stops higher, at the first place up from the nape where it can. The piece keeps its mesh, its bones and its swing. PieceLow 2: the piece goes along the path just
        // as far as it must to be clear of the cloth (a hat dragged further moves it on down), on past the low place down
        // the neck by up to SlideFixed where a low brim still covers it there, and rests at the low place when nothing is
        // clear; PieceLow 1: as made or at the low place, nothing in between. A hanging piece is never pressed whole; buns and other pieces that do not hang keep the rules above.
        public const int PieceLow = 2;
        // For measuring: 0 = PieceLow; 1 = no low place (the rules of round 6); 2 = PieceLow 1; 3 = PieceLow 2.
        // Data of 2026-11-20 (round 7, every hairstyle's free pieces, far end below the root / width, mm): tails, braids and
        // pigtails 66/71 to 381/86 (0.93 to 4.4); buns and knots -51/91 to 45/89 (0.51 at most); short dreadlock bundles
        // 28/30 and 33/30 (drop under 5 cm); a bow with ribbons 147/122 (hangs).
        static bool Hangs(float drop, float width) => drop >= HangDrop && drop >= HangRatio * width;
        internal static int LabLow;
        public const float HangRatio = 0.8f, HangDrop = 0.05f;
        public const float LowInset = 0.015f, HangClear = 0.003f, HangStep = 5f, HangMost = 60f;
        // How far the root may go down the head at most (degrees of the turn), and the walk's step.
        const float LowMost = 100f, LowWalk = 2f;
        // Points within this of the scalp map are judged by it alone (hair on the head is outside the body's slab).
        const float HangNearScalp = 0.015f;
        // A hang may enter the head or body with at most this share of its points (the root's own points graze the scalp).
        const float HangInto = 0.02f;

        // What is worn on the body and the body itself, seen from behind: per cell of a grid in the rig's x and y
        // around and below the pivot, the frontmost and the rearmost surface (z). A point between them is inside.
        internal sealed class BodySlab
        {
            public const float Cell = 0.005f, HalfWidth = 0.22f, Above = 0.05f, Below = 0.55f;
            public const int Columns = (int)(2f * HalfWidth / Cell), Rows = (int)((Above + Below) / Cell);
            public Vector3 Pivot;
            public float[] Front, Rear;
            public bool Empty = true;

            public bool Inside(Vector3 p, float margin)
            {
                int x = Mathf.FloorToInt((p.x - Pivot.x + HalfWidth) / Cell), y = Mathf.FloorToInt((Pivot.y + Above - p.y) / Cell);
                if (x < 0 || y < 0 || x >= Columns || y >= Rows) return false;
                int at = y * Columns + x;
                return Rear[at] <= Front[at] && p.z > Rear[at] - margin && p.z < Front[at] + margin;
            }

            public void Add(Vector3[] points, int[] triangles)
            {
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    Vector3 a = points[triangles[t]], b = points[triangles[t + 1]], c = points[triangles[t + 2]];
                    float x0 = Mathf.Min(a.x, Mathf.Min(b.x, c.x)), x1 = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                    float y0 = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), y1 = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                    int cx0 = Mathf.Max(0, Mathf.CeilToInt((x0 - Pivot.x + HalfWidth) / Cell - 0.5f)), cx1 = Mathf.Min(Columns - 1, Mathf.FloorToInt((x1 - Pivot.x + HalfWidth) / Cell - 0.5f));
                    int cy0 = Mathf.Max(0, Mathf.CeilToInt((Pivot.y + Above - y1) / Cell - 0.5f)), cy1 = Mathf.Min(Rows - 1, Mathf.FloorToInt((Pivot.y + Above - y0) / Cell - 0.5f));
                    if (cx0 > cx1 || cy0 > cy1) continue;
                    float d = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
                    if (Mathf.Abs(d) < 1e-12f) continue;
                    for (int y = cy0; y <= cy1; y++)
                        for (int x = cx0; x <= cx1; x++)
                        {
                            float px = Pivot.x - HalfWidth + (x + 0.5f) * Cell, py = Pivot.y + Above - (y + 0.5f) * Cell;
                            float u = ((b.y - c.y) * (px - c.x) + (c.x - b.x) * (py - c.y)) / d;
                            float v = ((c.y - a.y) * (px - c.x) + (a.x - c.x) * (py - c.y)) / d;
                            if (u < 0f || v < 0f || u + v > 1f) continue;
                            float z = u * a.z + v * b.z + (1f - u - v) * c.z;
                            int at = y * Columns + x;
                            if (z > Front[at]) Front[at] = z;
                            if (z < Rear[at]) Rear[at] = z;
                            Empty = false;
                        }
                }
            }
        }

        static readonly Dictionary<string, BodySlab> BodySlabs = new Dictionary<string, BodySlab>(StringComparer.Ordinal);
        static readonly Dictionary<string, BodySlab> PartSlabs = new Dictionary<string, BodySlab>(StringComparer.Ordinal);
        // A hanging piece's path does not depend on the hat: kept per piece (its top-level answer and group), head (the
        // scalp key, which names the pivot too) and outfit (the slab), so a hat style step costs a lookup and the search
        // for the place along it.
        static readonly Dictionary<LowPathKey, KnownLowPath> LowPlaces = new Dictionary<LowPathKey, KnownLowPath>();

        // The slab of everything the character wears but hair and the hat, and the body (rig space, at the character's
        // shape). Kept per outfit and shape: a hat style step costs a lookup.
        static BodySlab BodySlabFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, Vector3 pivot)
        {
            var body = HatPrep.Body(catalog, resolved.BodyIndex);
            var parts = new List<int>();
            foreach (var part in resolved.Parts)
                if (part.DefinitionId != resolved.HatDefinitionId && part.Category != (int)PartCategory.Hair) parts.Add(part.PartIndex);
            var drawn = new List<int>();
            var slabs = new List<BodySlab>();
            foreach (int part in parts)
            {
                var own = PartSlabFor(resolved, catalog, body, pivot, part);
                if (own.Empty) continue;
                drawn.Add(part);
                slabs.Add(own);
            }
            string key = PlaceKey(catalog, resolved.BodyIndex, pivot) + "|slab" + PartsKey(resolved, catalog, drawn, null);
            return Cached(BodySlabs, key, () =>
            {
                var slab = EmptySlab(pivot);
                slab.Empty = slabs.Count == 0;
                foreach (var own in slabs)
                {
                    for (int i = 0; i < slab.Front.Length; i++)
                    {
                        if (own.Front[i] > slab.Front[i]) slab.Front[i] = own.Front[i];
                        if (own.Rear[i] < slab.Rear[i]) slab.Rear[i] = own.Rear[i];
                    }
                }
                return slab;
            });
        }

        internal static bool SameSlab(BodySlab kept, ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            var now = BodySlabFor(resolved, catalog, kept.Pivot);
            if (ReferenceEquals(now, kept)) return true;
            for (int i = 0; i < kept.Front.Length; i++)
                if (now.Front[i] != kept.Front[i] || now.Rear[i] != kept.Rear[i]) return false;
            return true;
        }

        static BodySlab PartSlabFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Vector3 pivot, int part)
        {
            string key = PlaceKey(catalog, resolved.BodyIndex, pivot) + "|slab" + PartsKey(resolved, catalog, new List<int> { part }, null);
            return Cached(PartSlabs, key, () =>
            {
                if (HatPrep.OnWorker) throw new InvalidOperationException("The body's slab is made on the main thread");
                var slab = EmptySlab(pivot);
                if (TryRigGeometryAnyBone(resolved, catalog, body, part, out var points, out var triangles)) slab.Add(points, triangles);
                return slab;
            });
        }

        static BodySlab EmptySlab(Vector3 pivot)
        {
            var slab = new BodySlab { Pivot = pivot, Front = new float[BodySlab.Columns * BodySlab.Rows], Rear = new float[BodySlab.Columns * BodySlab.Rows] };
            for (int i = 0; i < slab.Front.Length; i++) { slab.Front[i] = float.NegativeInfinity; slab.Rear[i] = float.PositiveInfinity; }
            return slab;
        }

        // As TryRigGeometry, through the first bone of the part that the body has (a garment need not hang on the head).
        static bool TryRigGeometryAnyBone(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, int partIndex, out Vector3[] points, out int[] triangles)
        {
            points = null; triangles = null;
            var asset = catalog.PartAssets[partIndex];
            var mesh = asset.GeometryAt(0).SourceMesh;
            if (mesh == null || !mesh.isReadable) return false;
            var map = asset.BodyBoneMaps.Find(candidate => candidate.BodyIndex == resolved.BodyIndex);
            if (map == null || map.BoneIndices == null) return false;
            var bindposes = mesh.bindposes;
            for (int b = 0; b < map.BoneIndices.Length && b < bindposes.Length; b++)
            {
                if (!TryBoneRest(body, map.BoneIndices[b], out var rest)) continue;
                // As TryRigGeometry (which goes through the head bone), through this bone's rest.
                points = mesh.vertices;
                var geometry = asset.GeometryAt(0);
                foreach (var channel in geometry.Channels)
                {
                    if (channel.IsLive || !channel.HasNonEmptyFrame) continue;
                    float value = resolved.MorphValue(channel.MorphIndex);
                    if (value == 0f) continue;
                    var coefficients = new float[channel.Frames.Count];
                    StableMorphSampler.SampleCoefficients(value, channel.FrameWeights, coefficients);
                    for (int f = 0; f < coefficients.Length; f++)
                    {
                        if (coefficients[f] == 0f) continue;
                        var frame = channel.Frames[f];
                        for (int sample = 0; sample < frame.Count; sample++) points[frame.Vertices[sample]] += frame.DeltaPositions[sample] * coefficients[f];
                    }
                }
                var toRig = rest * bindposes[b];
                for (int v = 0; v < points.Length; v++) points[v] = toRig.MultiplyPoint3x4(points[v]);
                var indices = new List<int>();
                for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                    if (mesh.GetTopology(submesh) == MeshTopology.Triangles) indices.AddRange(mesh.GetIndices(submesh));
                triangles = indices.ToArray();
                return true;
            }
            return false;
        }

        // A bone's rest pose in the rig shell (as HatStylePlacement.TryHeadRest, for any bone).
        static bool TryBoneRest(CompiledBody body, int boneIndex, out Matrix4x4 rest)
        {
            rest = Matrix4x4.identity;
            if (body == null || body.RigShellPrefab == null || boneIndex < 0 || boneIndex >= body.BoneChildPaths.Count) return false;
            var current = body.RigShellPrefab.transform;
            var path = body.BoneChildPaths[boneIndex];
            for (int i = 0; i < path.Count; i++)
            {
                if (path[i] < 0 || path[i] >= current.childCount) return false;
                current = current.GetChild(path[i]);
            }
            rest = current.localToWorldMatrix;
            return true;
        }

        // The hat as made on the same head: it reads the head and hair maps this character holds (the same keys, so the
        // same maps), not the caches, which a crowd has long since filled with others.
        static void MakeAsMade(ResolvedCharacter resolved, CharacterCatalogSO catalog, FieldBox box)
        {
            var asMade = resolved.WithHatStyle(default);
            HatFit.ShareHeld(resolved, asMade);
            var madeBox = new FieldBox { ScalpKey = box.ScalpKey, Scalp = box.Scalp, Skull = box.Skull, HairKey = box.HairKey, Hair = box.Hair };
            box.MadeField = BuildField(asMade, catalog, 0, madeBox, false);
            box.AsMade = asMade; box.MadeBuilt = true;
        }

        static PieceCases MadePieces(ResolvedCharacter resolved, CharacterCatalogSO catalog, int partIndex, FreeAnswer top, FieldBox box, Func<BodySlab> slab)
        {
            string key = box.ScalpKey + "|" + resolved.HatDefinitionId + "|" + resolved.HatFits + "|" + PartsKey(resolved, catalog, new List<int> { partIndex }, null) + "|" + LabPieceKey();
            lock (CacheGate) if (AsMadePieces.TryGetValue(key, out var known)) return known;
            if (!box.MadeBuilt) MakeAsMade(resolved, catalog, box);
            var field = box.MadeField;
            var reference = field != null ? FreeTop(box.AsMade, catalog, field.ScalpKey, field.Scalp, field.Pivot, partIndex) : null;
            var notes = LabPieceNotes;
            LabPieceNotes = null;
            PieceCases made;
            try { made = reference?.Group != null && reference.Groups == top.Groups ? DecidePieces(reference, field, catalog.Parts[partIndex].DefinitionId, null, true, slab) : null; }
            finally { LabPieceNotes = notes; }
            lock (CacheGate) AsMadePieces[key] = made;
            return made;
        }

        // In a hat map job (HatPrep), after the character's own fields: the field under the hat as made, which the hair
        // pieces that stand off the head are decided against (PiecesFor), when the hat is styled.
        internal static void AsMadeAhead(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!resolved.HairReacts || resolved.HatStyle.IsDefault || LabAsMade != 0 || LabRound4 != 0 || LabLeavesHair) return;
            if (!Fields.TryGetValue(resolved, out var box) || box.MadeBuilt || box.Scalp == null || RoofOnly(resolved, catalog)) return;
            MakeAsMade(resolved, catalog, box);
        }

        // In a hat map job (HatPrep), after the fields and the field under the hat as made: every hair part's piece cases
        // (PiecesFor), which the main thread would otherwise decide when it first prepares the part, with the same
        // functions and maps. A part whose cases cannot be made here is left to the main thread, as before.
        internal static void PiecesAhead(ResolvedCharacter resolved, CharacterCatalogSO catalog)
        {
            if (!resolved.HairReacts || LabPieceNotes != null || LabLeavesHair || RoofOnly(resolved, catalog)) return;
            foreach (var part in resolved.Parts)
            {
                if (part.Category != (int)PartCategory.Hair) continue;
                try { PiecesFor(resolved, catalog, part.PartIndex); }
                catch (Exception) { }
            }
        }

        // Null: nothing free, or no hat.
        internal static PieceCases PiecesFor(ResolvedCharacter resolved, CharacterCatalogSO catalog, int partIndex)
        {
            HatPrep.Wait(resolved);
            if (!Fields.TryGetValue(resolved, out var box)) return null;
            if (box.Pieces.TryGetValue(partIndex, out var known)) return known;
            PieceCases result = null;
            var field = FieldFor(resolved, catalog, 0);
            if (field != null && !LabLeavesHair)
            {
                var top = FreeTop(resolved, catalog, field.ScalpKey, field.Scalp, field.Pivot, partIndex);
                if (top != null && top.Groups > 0 && top.Group != null)
                {
                    string hairId = catalog.Parts[partIndex].DefinitionId;
                    BodySlab bodySlab = null;
                    BodySlab slab() => bodySlab ??= BodySlabFor(resolved, catalog, field.Pivot);
                    // In the as-made pose the cases are their own reference (nothing is past it), unless the hair version
                    // was made for another hat: then nothing of it is taken as fitted, as for a hat that was moved.
                    PieceCases made = null;
                    if (!resolved.HatStyle.IsDefault && LabAsMade == 0 && LabRound4 == 0)
                        made = MadePieces(resolved, catalog, partIndex, top, box, slab);
                    bool asMadePose = resolved.HatStyle.IsDefault && !HatProfiles.BorrowsHair(resolved.HatDefinitionId, hairId);
                    result = DecidePieces(top, field, hairId, made, asMadePose, slab);
                    result.Slab ??= made?.Slab;
                }
            }
            box.Pieces[partIndex] = result;
            return result;
        }

        static float ReadGrid(float[] grid, Vector3 direction)
        {
            var at = DirectionLookup.Find(direction, DirectionGrid.Width, DirectionGrid.Height);
            return Mathf.Lerp(Mathf.Lerp(grid[at.C00], grid[at.C10], at.U), Mathf.Lerp(grid[at.C01], grid[at.C11], at.U), at.V);
        }

        // As DirectionLookup.ReadCovered.
        static float ReadGridCovered(float[] grid, Vector3 direction, float open)
        {
            var at = DirectionLookup.Find(direction, DirectionGrid.Width, DirectionGrid.Height);
            float w00 = (1f - at.U) * (1f - at.V), w10 = at.U * (1f - at.V), w01 = (1f - at.U) * at.V, w11 = at.U * at.V;
            float v00 = grid[at.C00], v10 = grid[at.C10], v01 = grid[at.C01], v11 = grid[at.C11];
            float nearest = v00, most = w00;
            if (w10 > most) { most = w10; nearest = v10; }
            if (w01 > most) { most = w01; nearest = v01; }
            if (w11 > most) nearest = v11;
            if (nearest >= open) return open;
            float sum = 0f, weight = 0f;
            if (v00 < open) { sum += v00 * w00; weight += w00; }
            if (v10 < open) { sum += v10 * w10; weight += w10; }
            if (v01 < open) { sum += v01 * w01; weight += w01; }
            if (v11 < open) { sum += v11 * w11; weight += w11; }
            return weight > 0f ? sum / weight : open;
        }

        // The lab switches the piece cases depend on (part of the as-made cache's key).
        static string LabPieceKey() => string.Join(",", LabSlide, LabHide, LabHideFrom, LabHideAt, LabSlideLimit, LabRim, LabBowl, LabBowlDegrees, LabPressOpen, LabPressFree, LabPieceTest, LabLow);

        static float HeightOver(Vector3 p, Vector3 pivot, float[] scalp)
        {
            var d = p - pivot; float r = d.magnitude;
            return r < 1e-5f ? 0f : r - ReadGrid(scalp, d / r);
        }

        static string HangText(float drop, float width) => string.Format(System.Globalization.CultureInfo.InvariantCulture, ":hang{0:0}/{1:0}={2}", drop * 1000f, width * 1000f, Hangs(drop, width) ? "yes" : "no");

        static LowPlace LowPath(PieceTopology piece, BodySlab body, Vector3 pivot, float[] scalpMap, out string text)
        {
            var points = piece.Samples; var root = piece.Root; var tip = piece.Tip;
            float rootHeight = piece.RootHeight, drop = piece.Drop, width = piece.Width;
            text = HangText(drop, width);
            if (!Hangs(drop, width)) return null;
            var up = Vector3.up;
            var outward = Vector3.ProjectOnPlane(tip - pivot, up);
            if (outward.sqrMagnitude < 1e-6f) outward = Vector3.ProjectOnPlane(root - pivot, up);
            if (outward.sqrMagnitude < 1e-6f) outward = Vector3.back;
            outward.Normalize();
            var level = Vector3.Cross(up, outward).normalized;
            float sense = Vector3.Dot(Quaternion.AngleAxis(1f, level) * up, outward) > 0f ? 1f : -1f;
            Quaternion Rot(float degrees) => Quaternion.AngleAxis(sense * degrees, level);
            var rootDirection = (root - pivot).normalized;
            float rootRadius = (root - pivot).magnitude;
            Vector3 Surface(Vector3 direction) => pivot + direction * ReadGrid(scalpMap, direction);
            Vector3 Landed(Vector3 direction) => pivot + direction * (ReadGrid(scalpMap, direction) + rootHeight);

            float farthest = Vector3.Dot(Surface(rootDirection) - pivot, outward), down = 0f;
            for (float t = LowWalk; t <= LowMost; t += LowWalk)
            {
                down = t;
                float o = Vector3.Dot(Surface(Rot(t) * rootDirection) - pivot, outward);
                if (o < farthest - LowInset) break;
                farthest = Mathf.Max(farthest, o);
            }
            var line = (tip - root).normalized;
            float below = Mathf.Atan2(-Vector3.Dot(line, up), Vector3.Dot(line, outward)) * Mathf.Rad2Deg;
            int Intrusions(Vector3 at0, float turn)
            {
                var q = Rot(turn); int n = 0;
                foreach (var p in points)
                {
                    var at = at0 + q * (p - root);
                    float h = HeightOver(at, pivot, scalpMap);
                    if (h < -0.002f || (body != null && h > HangNearScalp && body.Inside(at, HangClear))) n++;
                }
                return n;
            }
            int allowedInto = Mathf.FloorToInt(HangInto * points.Count);
            float hang = 0f, nape = down; int fewest = int.MaxValue; var lowRoot = Landed(Rot(down) * rootDirection);
            for (float d = nape; d >= 0f; d -= LowWalk)
            {
                var at0 = Landed(Rot(d) * rootDirection);
                float bestHang = 0f; int bestN = int.MaxValue;
                for (float f = 0f; f <= HangMost + 1e-3f; f += HangStep)
                {
                    int n = Intrusions(at0, 90f - f - below);
                    if (n < bestN) { bestN = n; bestHang = f; }
                    if (n <= allowedInto) break;
                }
                if (bestN < fewest) { fewest = bestN; hang = bestHang; down = d; lowRoot = at0; }
                if (bestN <= allowedInto) break;
            }
            float tipTurn = 90f - hang - below;
            var start = root - Landed(rootDirection);
            float past = SlideFixed / Mathf.Max(0.01f, (lowRoot - pivot).magnitude) * Mathf.Rad2Deg;
            text += string.Format(System.Globalization.CultureInfo.InvariantCulture, ":out{0:0.00},{1:0.00}:nape{7:0}:down{2:0}:line{3:0}:hangs{4:0}:tipturn{5:0}:into{6}", outward.x, outward.z, down, below, hang, tipTurn, fewest, nape);
            return new LowPlace
            {
                Root = root, Tip = tip,
                Reach = Mathf.Max(down * Mathf.Deg2Rad * rootRadius, Mathf.Abs(tipTurn) * Mathf.Deg2Rad * (tip - root).magnitude),
                At = s =>
                {
                    float along = s <= 1f ? s * down : down + (s - 1f) * past;
                    var landed = Landed(Rot(along) * rootDirection) + (1f - Mathf.Min(s, 1f)) * start;
                    var turn = Rot(Mathf.Min(s, 1f) * tipTurn);
                    return (landed - (pivot + turn * (root - pivot)), turn);
                }
            };
        }

        static KnownLowPath LowPathFor(FreeAnswer top, int group, string scalpKey, float[] scalp, Vector3 pivot, BodySlab body)
        {
            var key = new LowPathKey(top, group, scalpKey, body);
            lock (CacheGate) if (LowPlaces.TryGetValue(key, out var cached)) return cached;
            var path = LowPath(top.Topology[group], body, pivot, scalp, out string text);
            lock (CacheGate)
            {
                if (LowPlaces.Count >= CacheSize * 4) LowPlaces.Clear();
                var known = new KnownLowPath(path, text);
                LowPlaces[key] = known;
                return known;
            }
        }

        // made: the cases of the same piece under the hat as made (null: none known). asMadePose: this is the as-made pose.
        static PieceCases DecidePieces(FreeAnswer top, Field field, string hairId, PieceCases made, bool asMadePose, Func<BodySlab> slab)
        {
            int groups = top.Groups;
            var cases = new PieceCases { Press = new float[groups], Shift = new Vector3[groups], Turn = new Quaternion[groups], Share = new float[groups], Need = new float[groups], Bowl = new float[groups], Cross = new int[groups], Graze = new int[groups], Low = new byte[groups] };
            bool compare = LabAsMade == 0 && !asMadePose && made != null && made.Share != null && made.Share.Length == groups;
            for (int g = 0; g < groups; g++) cases.Turn[g] = Quaternion.identity;
            var pivot = field.Pivot;
            var rim = LabRim == 0 ? field.Rim : null;
            var toAxis = Quaternion.Inverse(RimAxis);
            Matrix4x4 rigToHat = field.RigToHat, frame = field.Frame;
            float frameScale = 1f / Mathf.Max(1e-6f, Mathf.Pow(Mathf.Abs(frame.determinant), 1f / 3f));
            float open = DirectionGrid.Open * 0.5f;
            // How far a point lies over the rim (metres, in the hat's frame; infinity: no rim known).
            float OverRim(Vector3 p)
            {
                if (rim == null || rim.Length != HatRim.Slices) return float.PositiveInfinity;
                var local = toAxis * (rigToHat.MultiplyPoint3x4(p) - pivot);
                float at = (Mathf.Atan2(local.x, local.z) + Mathf.PI) / (2f * Mathf.PI) * HatRim.Slices - 0.5f;
                int s0 = Mathf.FloorToInt(at);
                float height = Mathf.Lerp(rim[(s0 % HatRim.Slices + HatRim.Slices) % HatRim.Slices], rim[((s0 + 1) % HatRim.Slices + HatRim.Slices) % HatRim.Slices], at - s0);
                return local.y - (height - 0.5f * HatRim.Soft);
            }
            // In the bowl: above the rim, on a line the hat covers, no farther than reach past its inside.
            bool InBowl(Vector3 p, float reach)
            {
                if (OverRim(p) < 0f) return false;
                var inHat = frame.MultiplyPoint3x4(p) - pivot;
                float radius = inHat.magnitude;
                if (radius < 1e-4f) return false;
                float inside = ReadGridCovered(field.HatRaw, inHat / radius, open);
                if (inside >= open) return false;
                return (radius - inside) * frameScale <= reach;
            }
            // The cloth (PieceTest 2). A point's side of the hat's real surface on its line from the pivot: 0 no cloth on
            // that line (an opening, or past the hat's edge), 1 under it by more than ClothSlack (inside the crown, or
            // under a brim), 2 past it by more than ClothSlack, 3 on it (within ClothSlack).
            int test = LabPieceTest != 0 ? LabPieceTest : PieceTest;
            var openMap = field.HatOpen;
            bool cloth = test == 2 && openMap != null && top.Edges != null;
            int slide = LabSlide != 0 ? LabSlide : PieceSlide;
            var hatUp = field.HatToRig.MultiplyVector(RimAxis * Vector3.up).normalized;
            for (int g = 0; g < groups; g++)
            {
                var piece = top.Topology[g];
                var samples = piece.Samples;
                if (samples.Count == 0) continue;
                using var query = cloth ? new PieceCrossings(piece, field, frameScale) : default;
                int inBowl = 0, over = 0;
                foreach (var p in samples)
                {
                    if (OverRim(p) < 0f) continue;
                    var inHat = frame.MultiplyPoint3x4(p) - pivot;
                    float radius = inHat.magnitude;
                    if (radius < 1e-4f) continue;
                    float inside = ReadGridCovered(field.HatRaw, inHat / radius, open);
                    if (inside >= open) continue;
                    over++;
                    if ((radius - inside) * frameScale <= CoverReach) inBowl++;
                }
                float share = over / (float)samples.Count;
                // Does the hat come down on it: the bowl (some point in it), or the cloth (some edge through it).
                int deep = 0;
                int crossing = cloth ? query.Count(Vector3.zero, Quaternion.identity, out deep) : 0;
                // A piece made to fit the hat (AsMadeFit) may cross the cloth up to AsMadeCross times as often as under the
                // hat as made (an artist's fit grazes the cloth here and there, and the count moves by a few as the cloth
                // passes over the mesh); any other piece not at all.
                float bowlShare = inBowl / (float)samples.Count;
                bool madeFits = asMadePose ? LabMadeAll != 0 || bowlShare <= AsMadeFit
                    : compare && made.Bowl != null && made.Bowl.Length == groups && (LabMadeAll != 0 || made.Bowl[g] <= AsMadeFit);
                int allowed = !cloth || !madeFits ? 0 : asMadePose ? crossing : made.Cross != null && made.Cross.Length == groups ? AsMadeCross * made.Cross[g] : 0;
                if (allowed > 0 && !asMadePose && Hangs(piece.Drop, piece.Width))
                {
                    var rootRay = (frame.MultiplyPoint3x4(piece.Root) - pivot).normalized;
                    if (ReadGridCovered(openMap, rootRay, open) < open) allowed = 0;
                }
                // A piece that stands out of the hat as made (a tail through a cap's opening, lying on the strap) may graze
                // the cloth's inside as it does as made (AsMadeCross times as often once the hat is moved), never go deeper.
                int graze = !cloth || madeFits ? 0 : asMadePose ? crossing - deep : compare && made.Graze != null && made.Graze.Length == groups ? AsMadeCross * made.Graze[g] : 0;
                bool reached = !cloth ? inBowl > 0 : graze > 0 ? deep > 0 || crossing > graze : crossing > allowed;
                bool roundFour = LabRound4 != 0;
                float hideFrom = LabHideFrom > 0f ? LabHideFrom : roundFour ? RoundFourHideFrom : HideAt;
                float hideAt = LabHideAt > 0f ? LabHideAt : roundFour ? RoundFourHideAt : HideAt;
                float press = LabHide != 0 ? 0f : hideAt > hideFrom ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(hideFrom, hideAt, share)) : share >= hideAt ? 1f : 0f;
                string note = null;
                float needed = -1f, limit = 0f, turned = 0f;
                bool slid = false;
                // A hanging piece the hat comes down on: along the path to its low place (round 7), never pressed whole.
                int lowWay = LabLow != 0 ? LabLow - 1 : PieceLow;
                string lowNote = null;
                bool lowered = false;
                if (lowWay > 0 && reached && slide >= 2 && !roundFour)
                {
                    var reachedSlab = slab?.Invoke();
                    cases.Slab ??= reachedSlab;
                    var known = LowPathFor(top, g, field.ScalpKey, field.Scalp, pivot, reachedSlab);
                    var low = known.Place; lowNote = known.Text;
                    if (low != null)
                    {
                        float at = 1f;
                        if (lowWay == 2)
                        {
                            // As far along as it must go to be clear: to the low place, then on down past it by up to
                            // SlideFixed; at the low place when nothing is clear.
                            int steps = Mathf.Max(8, Mathf.CeilToInt(low.Reach / SlideStep)), pastSteps = Mathf.CeilToInt(SlideFixed / SlideStep);
                            bool ClearAt(float s) { var ms = low.At(s); return cloth ? query.Count(ms.Shift, ms.Turn, allowed) <= allowed : true; }
                            float Step(int i) => i <= steps ? i / (float)steps : 1f + (i - steps) / (float)pastSteps;
                            for (int i = 1; i <= steps + pastSteps; i++)
                            {
                                float s = Step(i);
                                if (!ClearAt(s)) continue;
                                float lo = Step(i - 1), hi = s;
                                for (int h = 0; h < SlideHalvings; h++) { float mid = 0.5f * (lo + hi); if (ClearAt(mid)) hi = mid; else lo = mid; }
                                at = hi;
                                break;
                            }
                        }
                        var m = low.At(at);
                        cases.Shift[g] = m.Shift; cases.Turn[g] = m.Turn;
                        cases.Low[g] = 1;
                        press = 0f; slid = true; lowered = true; needed = at * low.Reach; turned = at;
                        if (LabPieceNotes != null)
                        {
                            var end = low.At(1f);
                            lowNote += string.Format(System.Globalization.CultureInfo.InvariantCulture, ":way{0}:at{1:0.000}:xlow{2}", lowWay, at, cloth ? query.Count(end.Shift, end.Turn) : -1);
                            // The place along the path (root / tip, rig mm) at 0, 0.25, .., 1, and where it ended.
                            var path = new List<string>();
                            foreach (float s in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f, at })
                            {
                                var ms = low.At(s);
                                Vector3 r = pivot + ms.Turn * (low.Root - pivot) + ms.Shift, t = pivot + ms.Turn * (low.Tip - pivot) + ms.Shift;
                                path.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.00}={1:0},{2:0},{3:0}/{4:0},{5:0},{6:0}", s, r.x * 1000f, r.y * 1000f, r.z * 1000f, t.x * 1000f, t.y * 1000f, t.z * 1000f));
                            }
                            lowNote += ":lowpath[" + string.Join(" ", path) + "]";
                        }
                    }
                }
                if (reached && press < 1f && slide >= 2 && !slid)
                {
                    // The root: the points nearest the scalp, and its path along the scalp away from the hat (down the
                    // hat's own axis, along the head).
                    var heights = piece.Heights; var root = piece.Root; float rootHeight = piece.RootHeight;
                    var rootDirection = (root - pivot).normalized;
                    var away = -(hatUp - Vector3.Dot(hatUp, rootDirection) * rootDirection);
                    limit = slide == 3 ? (LabSlideLimit > 0f ? LabSlideLimit : roundFour ? RoundFourSlide : SlideFixed) : (field.HatToRig.MultiplyPoint3x4(root) - root).magnitude + SlideExtra;
                    // How far the search goes: the limit (round 4: and the fade past it).
                    float searchTo = limit + (roundFour ? SlideFade : 0f);
                    if (away.sqrMagnitude > 1e-6f)
                    {
                        var axis = Vector3.Cross(rootDirection, away.normalized).normalized;
                        float rootRadius = (root - pivot).magnitude;
                        // The piece at distance d along the path: turned by share f of the path's own turn (0: a pure shift).
                        (Vector3 Shift, Quaternion Turn) At(float d, float f)
                        {
                            var path = Quaternion.AngleAxis(d / rootRadius * Mathf.Rad2Deg, axis);
                            var direction = path * rootDirection;
                            var landed = pivot + direction * (ReadGrid(field.Scalp, direction) + rootHeight);
                            var turn = Quaternion.AngleAxis(f * d / rootRadius * Mathf.Rad2Deg, axis);
                            return (landed - (pivot + turn * (root - pivot)), turn);
                        }
                        var tested = new List<Vector3>();
                        for (int k = 0; k < samples.Count; k += Mathf.Max(1, samples.Count / SlideSamples)) tested.Add(samples[k]);
                        bool Clear((Vector3 Shift, Quaternion Turn) m, List<Vector3> points)
                        {
                            if (cloth) return query.Count(m.Shift, m.Turn, allowed) <= allowed;
                            foreach (var p in points) if (InBowl(pivot + m.Turn * (p - pivot) + m.Shift, CoverReach)) return false;
                            return true;
                        }
                        // Sinks into the head (a point that was over the scalp goes more than 2 mm under it) or lifts off
                        // it (the points that lay on it rise by more than 5 mm on average).
                        bool Wrong((Vector3 Shift, Quaternion Turn) m)
                        {
                            float rise = 0f; int near = 0;
                            for (int k = 0; k < samples.Count; k++)
                            {
                                float after = HeightOver(pivot + m.Turn * (samples[k] - pivot) + m.Shift, pivot, field.Scalp);
                                if (heights[k] >= 0f && after < -0.002f) return true;
                                if (heights[k] < 0.01f) { rise += after - heights[k]; near++; }
                            }
                            return near > 0 && rise / near > 0.005f;
                        }
                        float Find(float f)
                        {
                            for (float d = SlideStep; d <= searchTo + 1e-5f; d += SlideStep)
                            {
                                if (!Clear(At(d, f), tested)) continue;
                                float lo = d - SlideStep, hi = d;
                                for (int i = 0; i < SlideHalvings; i++) { float mid = 0.5f * (lo + hi); if (Clear(At(mid, f), tested)) hi = mid; else lo = mid; }
                                // Then every decision point (a thin piece slips between the tested ones), a millimetre at a time.
                                while (!Clear(At(hi, f), samples)) { hi += 0.001f; if (hi > searchTo) return -1f; }
                                return hi;
                            }
                            return -1f;
                        }
                        float shareTurned = 0f;
                        needed = Find(0f);
                        // Measuring: the crossings along the path (every 5 mm, pure shift), and whether the first clear place is wrong.
                        if (cloth && LabPieceNotes != null)
                        {
                            var path = new List<string>();
                            for (float d = 0f; d <= searchTo + 1e-5f; d += 0.005f) path.Add(query.Count(At(d, 0f).Shift, At(d, 0f).Turn).ToString());
                            LabPieceNotes.Add("path#" + g + ":" + string.Join(",", path) + (needed > 0f ? (Wrong(At(needed, 0f)) ? ":wrong" : ":right") + (needed * 1000f).ToString("0") : ""));
                        }
                        // One refinement: a piece the pure shift sinks into the head or lifts off it follows the scalp by the
                        // smallest turn that cures it (half the path's turn, else all of it).
                        if (needed > 0f && Wrong(At(needed, 0f)))
                        {
                            float half = Find(0.5f);
                            if (half > 0f && !Wrong(At(half, 0.5f))) { needed = half; shareTurned = 0.5f; }
                            else { float whole = Find(1f); if (whole > 0f) { needed = whole; shareTurned = 1f; } }
                        }
                        turned = shareTurned;
                        if (!roundFour)
                        {
                            if (needed > 0f && needed <= limit)
                            {
                                // Slid clear, in full (a piece going over to pressed is pressed in full, so no blend).
                                var m = At(needed, shareTurned);
                                cases.Shift[g] = m.Shift;
                                cases.Turn[g] = m.Turn;
                                slid = true;
                            }
                        }
                        else if (needed > 0f)
                        {
                            float fade = needed <= limit ? 1f : 1f - (needed - limit) / SlideFade;
                            var m = At(needed * Mathf.Clamp01(fade) , shareTurned * Mathf.Clamp01(fade) );
                            if (fade > 0f)
                            {
                                // A piece going over to pressed keeps its whole slide: what is not yet pressed is already out
                                // from under the hat, never half pressed where the hat comes down on it (pictures and sweeps
                                // of 2026-11-20, round 4: the slide fading with the press left shards at a cap's brim).
                                float keep = LabFadeSlide != 0 ? 1f - press : 1f;
                                cases.Shift[g] = m.Shift * keep;
                                cases.Turn[g] = Quaternion.Slerp(Quaternion.identity, m.Turn, keep);
                            }
                        }
                    }
                }
                // The hat comes down on it and it cannot get clear: pressed with the rest (as on 2026-11-19), never left
                // as made through the cloth.
                // Unless the hat as made already covers it as much (the artists' choice): then it stays as made.
                bool stuck = !roundFour && reached && press < 1f && slide >= 2 && !slid;
                bool past = LabAsMade != 0 || !madeFits || (!asMadePose && (made.Need[g] > 0f || share > made.Share[g] + AsMadeShareTolerance));
                bool keptMade = stuck && !past;
                if (stuck && past) press = 1f; else stuck = false;
                cases.Press[g] = press;
                cases.Share[g] = share;
                cases.Need[g] = reached ? needed : -1f;
                cases.Bowl[g] = bowlShare;
                cases.Cross[g] = crossing;
                cases.Graze[g] = crossing - deep;
                if (LabPieceNotes != null)
                {
                    int under = 0, cone = 0;
                    foreach (var p in samples)
                    {
                        var inHat = frame.MultiplyPoint3x4(p) - pivot; float radius = inHat.magnitude;
                        if (radius < 1e-4f) continue;
                        float inside = ReadGridCovered(field.HatRaw, inHat / radius, open);
                        if (inside >= open) continue;
                        cone++;
                        if (radius <= inside) under++;
                    }
                    string kind = !reached ? "a" : stuck ? "cp" : keptMade ? "cm" : press >= 1f ? "b" : press > 0f ? "bc" : "c";
                    // Round 7: lw = along the path to the low place, lo = at it, lp = past it.
                    if (lowered) kind = turned > 1f ? "lp" : turned >= 1f ? "lo" : "lw";
                    lowNote ??= HangText(piece.Drop, piece.Width);
                    kind += lowNote;
                    // Where its root and far end are now, and where the hat carries the as-made root (rig mm), for drag strips.
                    {
                        var root0 = piece.Root; var tip0 = piece.Tip;
                        Vector3 root1 = pivot + cases.Turn[g] * (root0 - pivot) + cases.Shift[g], tip1 = pivot + cases.Turn[g] * (tip0 - pivot) + cases.Shift[g], hatAt = field.HatToRig.MultiplyPoint3x4(root0);
                        kind += string.Format(System.Globalization.CultureInfo.InvariantCulture, ":place{0:0.0},{1:0.0},{2:0.0}/{3:0.0},{4:0.0},{5:0.0}:hatat{6:0.0},{7:0.0},{8:0.0}",
                            root1.x * 1000f, root1.y * 1000f, root1.z * 1000f, tip1.x * 1000f, tip1.y * 1000f, tip1.z * 1000f, hatAt.x * 1000f, hatAt.y * 1000f, hatAt.z * 1000f);
                    }
                    if (compare) kind += string.Format(System.Globalization.CultureInfo.InvariantCulture, ":made{0:0.00}/{1:0}", made.Share[g], made.Need[g] * 1000f);
                    // Where the piece's points lie against the hat's real cloth, before any slide (round 6): under the crown
                    // (uc), past the cloth within CoverReach in the band's lowest 15 mm (pb) or higher (pc), in an opening the
                    // bridged map closes (op), under a brim (ub), through or on a brim (tb).
                    int uc = 0, pb = 0, pc = 0, op = 0, ub = 0, tb = 0;
                    var real = openMap ?? field.HatRaw;
                    foreach (var p in samples)
                    {
                        var inHat = frame.MultiplyPoint3x4(p) - pivot; float radius = inHat.magnitude;
                        if (radius < 1e-4f) continue;
                        float atReal = ReadGridCovered(real, inHat / radius, open), atBridged = ReadGridCovered(field.HatRaw, inHat / radius, open);
                        float overRim = OverRim(p);
                        if (atReal >= open) { if (atBridged < open && overRim >= 0f && (radius - atBridged) * frameScale <= CoverReach) op++; continue; }
                        float beyond = (radius - atReal) * frameScale;
                        if (beyond > CoverReach) continue;
                        if (overRim >= 0f) { if (beyond < 0f) uc++; else if (overRim < 0.015f) pb++; else pc++; }
                        else if (beyond > -ClothSlack) tb++; else ub++;
                    }
                    kind += string.Format(System.Globalization.CultureInfo.InvariantCulture, ":uc{0}:pb{1}:pc{2}:op{3}:ub{4}:tb{5}:test{6}:x{7}/{8}", uc, pb, pc, op, ub, tb, cloth ? 2 : 1, crossing, allowed);
                    // The crossing edges as made: how deep each end lies on its side (mm) and the edge's height over the rim (mm).
                    if (cloth && crossing > 0)
                    {
                        var pairs = new List<(int, int)>();
                        query.Count(Vector3.zero, Quaternion.identity, found: pairs);
                        float Beyond(Vector3 p) { var h = frame.MultiplyPoint3x4(p) - pivot; float r = h.magnitude; return (r - ReadGridCovered(openMap, h / r, open)) * frameScale; }
                        var found = new List<(float Depth, string Text)>();
                        foreach (var (ia, ib) in pairs)
                        {
                            Vector3 a = piece.Points[ia], b = piece.Points[ib];
                            float da = Beyond(a), db = Beyond(b);
                            float depth = Mathf.Min(Mathf.Abs(da), Mathf.Abs(db));
                            found.Add((depth, string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0}/{1:0.0}@{2:0}", da * 1000f, db * 1000f, OverRim(0.5f * (a + b)) * 1000f)));
                        }
                        found.Sort((x, y) => y.Depth.CompareTo(x.Depth));
                        kind += ":edges[" + string.Join(" ", found.GetRange(0, Mathf.Min(8, found.Count)).ConvertAll(f => f.Text)) + "]";
                    }
                    // The middle of the hat's openings over the rim (rig, mm), where the bridged map closes what the real one leaves open.
                    var fromFrame = frame.inverse; var directions = DirectionGrid.Directions; var middle = Vector3.zero; int cells = 0;
                    for (int cell = 0; cell < DirectionGrid.Count && openMap != null; cell++)
                    {
                        if (field.HatRaw[cell] >= open || openMap[cell] < open) continue;
                        var at = fromFrame.MultiplyPoint3x4(pivot + directions[cell] * field.HatRaw[cell]);
                        if (OverRim(at) < 0f) continue;
                        middle += at; cells++;
                    }
                    if (cells > 0) { middle /= cells; kind += string.Format(System.Globalization.CultureInfo.InvariantCulture, ":opening{0}@{1:0},{2:0},{3:0}", cells, middle.x * 1000f, middle.y * 1000f, middle.z * 1000f); }
                    note = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}#{1}:{2}:n{3}:bowl{4:0.00}:under{5:0.00}:cone{6:0.00}:over{12:0.00}:press{7:0.00}:need{8:0}:limit{9:0}:turn{10:0.0}:shift{11:0}",
                        hairId, g, kind, piece.Points.Length, inBowl / (float)samples.Count, under / (float)samples.Count, cone / (float)samples.Count, press, needed * 1000f, limit * 1000f, turned, cases.Shift[g].magnitude * 1000f, share);
                    LabPieceNotes.Add(note);
                }
            }
            return cases;
        }

        static readonly List<KnownPlace> Places = new List<KnownPlace>();

        internal static string PlaceKey(CharacterCatalogSO catalog, int bodyIndex, Vector3 pivot)
        {
            lock (Places)
            {
                foreach (var known in Places)
                    if (known.Catalog == catalog && known.Hash == catalog.CatalogHash && known.Body == bodyIndex && known.Pivot.x.Equals(pivot.x) && known.Pivot.y.Equals(pivot.y) && known.Pivot.z.Equals(pivot.z)) return known.Key;
                var invariant = System.Globalization.CultureInfo.InvariantCulture;
                string key = catalog.CatalogHash + "|" + bodyIndex + "|" + pivot.x.ToString("R", invariant) + "," + pivot.y.ToString("R", invariant) + "," + pivot.z.ToString("R", invariant);
                if (Places.Count >= CacheSize) Places.RemoveAt(0);
                Places.Add(new KnownPlace { Catalog = catalog, Hash = catalog.CatalogHash, Body = bodyIndex, Pivot = pivot, Key = key });
                return key;
            }
        }

        static readonly ConditionalWeakTable<List<ResolvedMorph>, List<KnownPartsKey>> PartsKeys = new ConditionalWeakTable<List<ResolvedMorph>, List<KnownPartsKey>>();

        internal static string PartsKey(ResolvedCharacter resolved, CharacterCatalogSO catalog, List<int> parts, HashSet<int> onlyMorphs)
        {
            lock (PartsKeys)
            {
                var known = PartsKeys.GetValue(resolved.Morphs, _ => new List<KnownPartsKey>());
                foreach (var entry in known)
                    if (entry.MorphCount == resolved.Morphs.Count && entry.Catalog == catalog && entry.Hash == catalog.CatalogHash && SameParts(entry, parts, onlyMorphs)) return entry.Key;
                string key = BuildPartsKey(resolved, catalog, parts, onlyMorphs);
                known.Add(new KnownPartsKey { MorphCount = resolved.Morphs.Count, Catalog = catalog, Hash = catalog.CatalogHash, Parts = parts.ToArray(), Only = onlyMorphs?.ToArray(), Key = key });
                return key;
            }
        }

        static bool SameParts(KnownPartsKey entry, List<int> parts, HashSet<int> onlyMorphs)
        {
            if (entry.Parts.Length != parts.Count || (entry.Only == null) != (onlyMorphs == null)) return false;
            for (int i = 0; i < parts.Count; i++) if (entry.Parts[i] != parts[i]) return false;
            if (onlyMorphs == null) return true;
            if (entry.Only.Length != onlyMorphs.Count) return false;
            foreach (int morph in entry.Only) if (!onlyMorphs.Contains(morph)) return false;
            return true;
        }

        static string BuildPartsKey(ResolvedCharacter resolved, CharacterCatalogSO catalog, List<int> parts, HashSet<int> onlyMorphs)
        {
            var builder = new StringBuilder();
            foreach (int part in parts)
            {
                builder.Append('|').Append(part).Append(':');
                foreach (var channel in catalog.Parts[part].StableChannels)
                {
                    if (onlyMorphs != null && !onlyMorphs.Contains(channel.MorphIndex)) continue;
                    builder.Append(resolved.MorphValue(channel.MorphIndex).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
                }
            }
            return builder.ToString();
        }

        // ---------- map caches (main thread) ----------

        const int CacheSize = 32;
        // Raw: first hits, small openings bridged. Hard: away from free edges. Open: first hits, openings left open.
        // Over: the hat seen from above in its as-made frame (HatOverhead): per cell, the highest hat surface; made only
        // while the lab brim rule (LabBrim) is on, the one thing that reads it. Under: only on the top level's map, the
        // only one the pieces that stand off the head are decided on (PiecesFor).
        internal sealed class HatMap { public float[] Raw, Hard, Open, Over, Under, Rim; }

        // The hat seen from above, in its as-made frame around the pivot: per cell of a square grid (x, z), the height
        // (y over the pivot) of the highest hat surface over it; -infinity where there is none. points: rig space;
        // toMade: from there to the hat's as-made frame.
        static float[] BuildOver(Vector3[] points, int[] triangles, Matrix4x4 toMade, Vector3 pivot, float[] over)
        {
            over ??= NewOver();
            int n = HatOverhead.Cells;
            float cell = 2f * HatOverhead.Half / n;
            var made = new Vector3[points.Length];
            for (int v = 0; v < points.Length; v++) made[v] = toMade.MultiplyPoint3x4(points[v]) - pivot;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                Vector3 a = made[triangles[t]], b = made[triangles[t + 1]], c = made[triangles[t + 2]];
                int x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) + HatOverhead.Half) / cell));
                int x1 = Mathf.Min(n - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + HatOverhead.Half) / cell));
                int z0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) + HatOverhead.Half) / cell));
                int z1 = Mathf.Min(n - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + HatOverhead.Half) / cell));
                float area = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
                if (Mathf.Abs(area) < 1e-12f) continue;
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = (x + 0.5f) * cell - HatOverhead.Half, pz = (z + 0.5f) * cell - HatOverhead.Half;
                        float u = ((b.x - px) * (c.z - pz) - (c.x - px) * (b.z - pz)) / area;
                        float w = ((c.x - px) * (a.z - pz) - (a.x - px) * (c.z - pz)) / area;
                        float s = 1f - u - w;
                        if (u < 0f || w < 0f || s < 0f) continue;
                        float y = a.y * u + b.y * w + c.y * s;
                        int at = z * n + x;
                        if (y > over[at]) over[at] = y;
                    }
            }
            return over;
        }

        // The hat seen from below, in its as-made frame around the pivot (HatOverhead's grid): per cell, the height of the
        // lowest hat face over it that lies flatter than BowlDegrees (a brim, a visor, a crown's top; not a wall, whose
        // sides the lines from the pivot tell apart); +infinity where there is none.
        static float[] BuildUnder(Vector3[] points, int[] triangles, Matrix4x4 toMade, Vector3 pivot, float[] under)
        {
            if (HatStyleRuntime.Enabled) return HatNativeKernels.Under(points, triangles, toMade, pivot, under);
            int n = HatOverhead.Cells;
            if (under == null) { under = new float[n * n]; for (int i = 0; i < under.Length; i++) under[i] = float.PositiveInfinity; }
            float cell = 2f * HatOverhead.Half / n, flat = Mathf.Cos(BowlDegrees * Mathf.Deg2Rad);
            var made = new Vector3[points.Length];
            for (int v = 0; v < points.Length; v++) made[v] = toMade.MultiplyPoint3x4(points[v]) - pivot;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                Vector3 a = made[triangles[t]], b = made[triangles[t + 1]], c = made[triangles[t + 2]];
                var normal = Vector3.Cross(b - a, c - a);
                float length = normal.magnitude;
                if (length < 1e-12f || Mathf.Abs(normal.y) < flat * length) continue;
                int x0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) + HatOverhead.Half) / cell));
                int x1 = Mathf.Min(n - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + HatOverhead.Half) / cell));
                int z0 = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) + HatOverhead.Half) / cell));
                int z1 = Mathf.Min(n - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + HatOverhead.Half) / cell));
                float area = (b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z);
                if (Mathf.Abs(area) < 1e-12f) continue;
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = (x + 0.5f) * cell - HatOverhead.Half, pz = (z + 0.5f) * cell - HatOverhead.Half;
                        float u = ((b.x - px) * (c.z - pz) - (c.x - px) * (b.z - pz)) / area;
                        float w = ((c.x - px) * (a.z - pz) - (a.x - px) * (c.z - pz)) / area;
                        float s = 1f - u - w;
                        if (u < 0f || w < 0f || s < 0f) continue;
                        float y = a.y * u + b.y * w + c.y * s;
                        int at = z * n + x;
                        if (y < under[at]) under[at] = y;
                    }
            }
            return under;
        }

        // The hat's rim (HatRim), found the way HatFit finds its band: the hat's faces that lie on the head (all three
        // corners within HatFit.BandNear over it and HatFit.BandSunk under it, judged on the hat as made) and, per slice
        // around the turn axis, the lowest of them. Faces, not corners: a crown has a column of corners only every few
        // slices, and a slice that caught only a corner high on the band read the rim far too high. asMade: the points
        // as made (rig space); made: the same points in the hat's as-made frame as worn (for a fitted hat, its worn
        // points taken back through the hat style), which give the heights, so the rim is where the band really is.
        // lowest: per slice, so far (null: start).
        static float[] AddRim(Vector3[] asMade, Vector3[] made, int[] triangles, Vector3 pivot, float[] head, float[] lowest)
        {
            if (HatStyleRuntime.Enabled) return HatNativeKernels.Rim(asMade, made, triangles, pivot, head, lowest);
            if (lowest == null)
            {
                lowest = new float[HatRim.Slices];
                for (int s = 0; s < lowest.Length; s++) lowest[s] = float.PositiveInfinity;
            }
            var toAxis = Quaternion.Inverse(RimAxis);
            var onHead = new bool[asMade.Length];
            var local = new Vector3[asMade.Length];
            for (int v = 0; v < asMade.Length; v++)
            {
                var fromPivot = asMade[v] - pivot;
                float radius = fromPivot.magnitude;
                local[v] = toAxis * (made[v] - pivot);
                if (radius < 1e-6f) continue;
                float over = radius - HatFit.Read(head, fromPivot / radius);
                onHead[v] = over < HatFit.BandNear && over > -HatFit.BandSunk;
            }
            void Mark(Vector3 at, float[] into)
            {
                int slice = Mathf.Clamp(Mathf.FloorToInt((Mathf.Atan2(at.x, at.z) + Mathf.PI) / (2f * Mathf.PI) * HatRim.Slices), 0, HatRim.Slices - 1);
                if (at.y < into[slice]) into[slice] = at.y;
            }
            // The bowl goes on below the band for as long as the hat's surface still faces the head: from the faces on the
            // head, through faces joined to them that stand steeper than BowlDegrees (in the hat's own frame, around its
            // turn axis), down a sloping brim. A flat brim turns away from the head and ends it at the band.
            int faces = triangles.Length / 3;
            var inBowl = new bool[faces];
            var queue = new Queue<int>();
            for (int f = 0; f < faces; f++)
                if (onHead[triangles[f * 3]] && onHead[triangles[f * 3 + 1]] && onHead[triangles[f * 3 + 2]]) { inBowl[f] = true; queue.Enqueue(f); }
            float bowl = LabBowlDegrees > 0f ? LabBowlDegrees : BowlDegrees;
            if (LabBowl == 0 && bowl < 90f && queue.Count > 0)
            {
                // Faces joined through points at the same place (meshes split their points along seams).
                var welded = new Dictionary<Vector3Int, int>();
                var weld = new int[local.Length];
                for (int v = 0; v < local.Length; v++)
                {
                    var key = Vector3Int.RoundToInt(made[v] * 20000f);
                    if (!welded.TryGetValue(key, out int w)) welded.Add(key, w = v);
                    weld[v] = w;
                }
                var byPoint = new Dictionary<int, List<int>>();
                for (int f = 0; f < faces; f++)
                    for (int k = 0; k < 3; k++)
                    {
                        int p = weld[triangles[f * 3 + k]];
                        if (!byPoint.TryGetValue(p, out var list)) byPoint.Add(p, list = new List<int>());
                        list.Add(f);
                    }
                float flat = Mathf.Cos(bowl * Mathf.Deg2Rad);
                bool Steep(int f)
                {
                    var n = Vector3.Cross(local[triangles[f * 3 + 1]] - local[triangles[f * 3]], local[triangles[f * 3 + 2]] - local[triangles[f * 3]]);
                    float length = n.magnitude;
                    return length > 1e-12f && Mathf.Abs(n.y) / length < flat;
                }
                while (queue.Count > 0)
                {
                    int f = queue.Dequeue();
                    for (int k = 0; k < 3; k++)
                        foreach (int next in byPoint[weld[triangles[f * 3 + k]]])
                        {
                            if (inBowl[next] || !Steep(next)) continue;
                            inBowl[next] = true;
                            queue.Enqueue(next);
                        }
                }
            }
            // The bowl's faces in runs, side by side, each run marking its own slices from nothing; the runs are then taken
            // in order with the same strict test, so every slice keeps exactly what one pass over the faces kept.
            int runs = Math.Max(1, Math.Min(16, faces / 64)), perRun = (faces + runs - 1) / runs;
            var marked = new float[runs][];
            DirectionGridWork.For(runs, 1, run =>
            {
                var own = new float[HatRim.Slices];
                for (int s = 0; s < own.Length; s++) own[s] = float.PositiveInfinity;
                for (int t = run * perRun * 3; t + 2 < triangles.Length && t < (run + 1) * perRun * 3; t += 3)
                {
                    int ia = triangles[t], ib = triangles[t + 1], ic = triangles[t + 2];
                    if (!inBowl[t / 3]) continue;
                    Vector3 a = local[ia], b = local[ib], c = local[ic];
                    float longest = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
                    int steps = Mathf.Clamp(Mathf.CeilToInt(longest / 0.004f), 1, 32);
                    for (int u = 0; u <= steps; u++)
                        for (int w = 0; u + w <= steps; w++)
                            Mark(a + (b - a) * (u / (float)steps) + (c - a) * (w / (float)steps), own);
                }
                marked[run] = own;
            });
            foreach (var own in marked)
                for (int s = 0; s < lowest.Length; s++)
                    if (own[s] < lowest[s]) lowest[s] = own[s];
            return lowest;
        }

        // A slice with no point on the head (an open back) takes what lies between its neighbours. Null: no rim found.
        static float[] FinishRim(float[] lowest)
        {
            if (lowest == null) return null;
            int slices = lowest.Length, known = 0;
            for (int s = 0; s < slices; s++) if (!float.IsInfinity(lowest[s])) known++;
            if (known == 0) return null;
            var rim = (float[])lowest.Clone();
            for (int s = 0; s < slices; s++)
            {
                if (!float.IsInfinity(lowest[s])) continue;
                int before = 1, after = 1;
                while (float.IsInfinity(lowest[(s - before + slices * 2) % slices])) before++;
                while (float.IsInfinity(lowest[(s + after) % slices])) after++;
                rim[s] = Mathf.Lerp(lowest[(s - before + slices * 2) % slices], lowest[(s + after) % slices], before / (float)(before + after));
            }
            return rim;
        }

        // The hat's turn axis (as HatFit and HatStylePlacement use it), in the hat's as-made frame.
        internal static readonly Quaternion RimAxis = Quaternion.Euler(-HatStylePlacement.TurnAxisLean, 0f, 0f);

        static float[] NewOver()
        {
            var over = new float[HatOverhead.Cells * HatOverhead.Cells];
            for (int i = 0; i < over.Length; i++) over[i] = float.NegativeInfinity;
            return over;
        }
        static readonly Dictionary<string, HatMap> HatMaps = new Dictionary<string, HatMap>(StringComparer.Ordinal);
        internal static readonly Dictionary<string, float[]> ScalpMaps = new Dictionary<string, float[]>(StringComparer.Ordinal);
        static readonly Dictionary<string, float[]> HairMaps = new Dictionary<string, float[]>(StringComparer.Ordinal);
        static readonly Dictionary<object, Queue<string>> Orders = new Dictionary<object, Queue<string>>();
        internal static int MapsBuilt { get; private set; }

        // The caches are shared with the hat map jobs (HatPrep), so they are only read and written under this lock; a map
        // is made outside it (two threads may both make one, the same keys give the same map, the first one is kept).
        internal static readonly object CacheGate = new object();

        static bool Holds<T>(Dictionary<string, T> cache, string key) { lock (CacheGate) return cache.ContainsKey(key); }

        internal static T Cached<T>(Dictionary<string, T> cache, string key, Func<T> build) where T : class
        {
            lock (CacheGate) if (cache.TryGetValue(key, out var known)) return known;
            var found = build();
            lock (CacheGate)
            {
                MapsBuilt++;
                if (cache.TryGetValue(key, out var first)) return first;
                if (!Orders.TryGetValue(cache, out var order)) Orders.Add(cache, order = new Queue<string>());
                while (order.Count >= CacheSize) cache.Remove(order.Dequeue());
                cache[key] = found;
                order.Enqueue(key);
                return found;
            }
        }

        internal static void ClearCaches()
        {
            lock (CacheGate) { HatMaps.Clear(); AsMadePieces.Clear(); HatSurfaces.Clear(); BodySlabs.Clear(); PartSlabs.Clear(); LowPlaces.Clear(); ScalpMaps.Clear(); HairMaps.Clear(); FreeAnswers.Clear(); Orders.Clear(); }
        }

        // ---------- geometry of a part, in rig space, at the character's shape ----------

        // The part's mesh (full detail unless a level is given) with the character's shape keys applied, in the rig's space at bind time, found
        // the way the hat style finds the hat: through the part's own bind pose for the head bone.
        internal static bool TryRigGeometry(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, int partIndex,
            HashSet<int> onlyMorphs, out Vector3[] points, out int[] triangles, int level = 0) =>
            TryRigGeometry(resolved, resolved.BodyIndex, catalog, body, headRest, partIndex, onlyMorphs, out points, out triangles, level);

        static bool TryHeadSource(CharacterCatalogSO catalog, int bodyIndex, CompiledBody body, int partIndex, int level, out CompiledPartGeometry geometry, out HatMeshCopy mesh, out int head)
        {
            var asset = HatPrep.Part(catalog, partIndex);
            geometry = asset.GeometryAt(Mathf.Clamp(level, 0, asset.LevelVariants.Length - 1));
            mesh = HatPrep.Mesh(geometry.SourceMesh);
            var map = mesh == null || !mesh.Readable ? null : asset.BodyBoneMaps.Find(candidate => candidate.BodyIndex == bodyIndex);
            head = map == null || body.HeadIndex < 0 ? -1 : Array.IndexOf(map.BoneIndices, body.HeadIndex);
            return head >= 0 && head < mesh.Bindposes.Length;
        }

        // resolved null: the mesh as made, no shape keys.
        static bool TryRigGeometry(ResolvedCharacter resolved, int bodyIndex, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, int partIndex,
            HashSet<int> onlyMorphs, out Vector3[] points, out int[] triangles, int level = 0)
        {
            points = null; triangles = null;
            if (!TryHeadSource(catalog, bodyIndex, body, partIndex, level, out var geometry, out var mesh, out int head)) return false;
            var bindposes = mesh.Bindposes;
            points = mesh.Shared ? (Vector3[])mesh.Vertices.Clone() : mesh.Vertices;
            foreach (var channel in geometry.Channels)
            {
                if (resolved == null) break;
                if (channel.IsLive || !channel.HasNonEmptyFrame) continue;
                if (onlyMorphs != null && !onlyMorphs.Contains(channel.MorphIndex)) continue;
                float value = resolved.MorphValue(channel.MorphIndex);
                if (value == 0f) continue;
                var coefficients = new float[channel.Frames.Count];
                StableMorphSampler.SampleCoefficients(value, channel.FrameWeights, coefficients);
                for (int f = 0; f < coefficients.Length; f++)
                {
                    if (coefficients[f] == 0f) continue;
                    var frame = channel.Frames[f];
                    for (int sample = 0; sample < frame.Count; sample++) points[frame.Vertices[sample]] += frame.DeltaPositions[sample] * coefficients[f];
                }
            }
            var toRig = headRest * bindposes[head];
            for (int v = 0; v < points.Length; v++) points[v] = toRig.MultiplyPoint3x4(points[v]);
            triangles = mesh.Shared ? (int[])mesh.Triangles.Clone() : mesh.Triangles;
            return true;
        }

        // head: what the hat's hidden parts lie under. The scalp for the hat as made. For a fitted hat (fit given: the
        // map is of the hat as worn, at this level's lift) the skull without the ears: the fit leaves nothing under
        // the skull but what the hat's maker sank into the head, while a hat pushed down over an ear is under the
        // ear's skin and still presses (HatRoom).
        static float[] Hidden(float[] head)
        {
            var hidden = new float[head.Length];
            for (int cell = 0; cell < hidden.Length; cell++) hidden[cell] = head[cell] - HiddenUnder;
            return hidden;
        }

        static HatMap BuildHat(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, Vector3 pivot, List<int> parts, int level, float[] head, HatFit.Field fit)
        {
            if (fit != null && HatStyleRuntime.Enabled) return BuildFittedHat(resolved, catalog, body, headRest, pivot, parts, level, head, fit);
            if (fit != null) return CastFittedHat(resolved, catalog, body, headRest, pivot, parts, level, head, fit);
            var surface = SurfaceFor(resolved, catalog, body, headRest, pivot, parts, level);
            if (surface.Points.Count == 0) return null;
            var limit = surface.Nearest(Hidden(head));
            float[] over = null, under = null, rim = null;
            for (int part = 0; part < surface.Points.Count; part++)
            {
                var points = surface.Points[part]; var triangles = surface.Triangles[part];
                if (LabBrim == 1) over = BuildOver(points, triangles, Matrix4x4.identity, pivot, over);
                if (level == 0) under = BuildUnder(points, triangles, Matrix4x4.identity, pivot, under);
                rim = AddRim(points, points, triangles, pivot, head, rim);
            }
            var open = (float[])limit.Clone();
            var stencil = HatStyleRuntime.Enabled ? HatPrep.FinishStencil : null;
            if (stencil == null || !stencil.TryFinishAuthored(limit, out var hard))
            {
                hard = DirectionGrid.LeastAround(DirectionGrid.AwayFromEdges(limit, HatFinishStencil.Edge));
                DirectionGrid.BridgeOpenings(limit, HatFinishStencil.Reach);
            }
            return new HatMap { Raw = limit, Hard = hard, Open = open, Over = over, Under = under, Rim = FinishRim(rim) };
        }

        // The maps' native buffers: TempJob on the main thread as always, Temp in a hat map job (HatPrep; a job may only
        // make Temp ones).
        static Unity.Collections.Allocator MapAllocator => HatPrep.OnWorker ? Unity.Collections.Allocator.Temp : Unity.Collections.Allocator.TempJob;

        // The numbers of the room hair has under a hat, for a LOD level (a reduced hat is lifted a little more).
        public static HatRoom RoomFor(int level) => new HatRoom
        {
            Margin = Margin, MinGap = MinGap, MinLayer = MinLayer, KeepFloor = LabKeepFloor == 1,
            Yield = new HatYield { Clearance = HatClearance, Soft = HatSoft, Extra = HatExtra * (1 + level), ExtraOver = HatExtraOver }
        };

        // How far the hairstyle's top is pressed down in every direction on the head, for the hat as it sits now, and
        // how low that pressing may bring it (HatHairFieldJob's two maps).
        static float[] BuildPress(float[] hatRaw, float[] scalp, float[] skull, float[] hairTop, Vector3 pivot, Matrix4x4 rigToHat, float fade)
        {
            var job = new HatHairFieldJob
            {
                HatRaw = new Unity.Collections.NativeArray<float>(hatRaw, MapAllocator),
                Scalp = new Unity.Collections.NativeArray<float>(scalp, MapAllocator),
                Skull = new Unity.Collections.NativeArray<float>(skull, MapAllocator),
                HairTop = new Unity.Collections.NativeArray<float>(hairTop, MapAllocator),
                Press = new Unity.Collections.NativeArray<float>(PressWidth * PressHeight * 2, MapAllocator),
                Frame = HatFrame.From(rigToHat), Pivot = pivot, Room = RoomFor(0), Fade = fade,
                Width = DirectionGrid.Width, Height = DirectionGrid.Height, PressWidth = PressWidth, PressHeight = PressHeight
            };
            if (HatPrep.OnWorker) HatMapsDirect.Press(ref job); else Unity.Jobs.IJobExtensions.Run(job);
            var press = job.Press.ToArray();
            job.HatRaw.Dispose(); job.Scalp.Dispose(); job.Skull.Dispose(); job.HairTop.Dispose(); job.Press.Dispose();
            // Measuring: no limit.
            if (LabPastRims == 1) Array.Clear(press, PressWidth * PressHeight, PressWidth * PressHeight);
            return press;
        }

        internal static float[] BuildScalp(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, Vector3 pivot, List<int> parts, HashSet<int> morphs)
        {
            var scalp = DirectionGrid.New(0f);
            foreach (int part in parts)
                if (TryRigGeometry(resolved, catalog, body, headRest, part, morphs, out var points, out var triangles))
                    DirectionGrid.Cast(points, triangles, pivot, scalp, true, HeadRadius);
            DirectionGrid.FillEmpty(scalp, 0.09f);
            return scalp;
        }

        // scalpKey, scalp: given, the pieces that stand off the head (FreeTop) are left out.
        static float[] BuildHair(ResolvedCharacter resolved, CharacterCatalogSO catalog, CompiledBody body, Matrix4x4 headRest, Vector3 pivot, List<int> parts, string scalpKey = null, float[] scalp = null)
        {
            var top = DirectionGrid.New(0f);
            foreach (int part in parts)
                if (TryRigGeometry(resolved, catalog, body, headRest, part, null, out var points, out var triangles))
                {
                    var free = scalp == null ? null : FreeTop(resolved, catalog, scalpKey, scalp, pivot, part);
                    if (free != null && free.Free.Length == points.Length)
                    {
                        var lying = new List<int>(triangles.Length);
                        for (int t = 0; t + 2 < triangles.Length; t += 3)
                            if (free.Free[triangles[t]] <= 0f) { lying.Add(triangles[t]); lying.Add(triangles[t + 1]); lying.Add(triangles[t + 2]); }
                        triangles = lying.ToArray();
                    }
                    DirectionGrid.Cast(points, triangles, pivot, top, true, float.PositiveInfinity);
                }
            // A smooth cover over the strands: the grooves between them are spanned, broad shapes stay exactly.
            DirectionGrid.FillNarrow(top, HairGrooveDegrees * Mathf.Deg2Rad);
            return top;
        }
    }

    // A distance per direction around a point, on a longitude/latitude grid (longitude wraps; x right, y up, z front).
    internal static class DirectionGrid
    {
        public const int Width = 256, Height = 128, Count = Width * Height;
        const float CellAngle = Mathf.PI / Height;
        // What an open direction holds once the band around the covered ones is filled: far beyond any hair.
        public const float Open = 10f;

        static Vector3[] _directions;
        internal static Vector3[] Directions
        {
            get
            {
                if (_directions != null) return _directions;
                var directions = new Vector3[Count];
                for (int j = 0; j < Height; j++)
                {
                    float latitude = ((j + 0.5f) / Height - 0.5f) * Mathf.PI;
                    float c = Mathf.Cos(latitude), s = Mathf.Sin(latitude);
                    for (int i = 0; i < Width; i++)
                    {
                        float longitude = ((i + 0.5f) / Width - 0.5f) * 2f * Mathf.PI;
                        directions[j * Width + i] = new Vector3(Mathf.Sin(longitude) * c, s, Mathf.Cos(longitude) * c);
                    }
                }
                return _directions = directions;
            }
        }

        public static float[] New(float value)
        {
            var grid = new float[Count];
            for (int cell = 0; cell < Count; cell++) grid[cell] = value;
            return grid;
        }

        // Rays from the centre against the triangles: keeps the first hit per direction, or the last one (farthest).
        // Triangles with a corner farther than maxDistance are left out. Each triangle is tested only against the
        // directions its corners span.
        // atLeast, when given: per direction, hits nearer than this are passed over.
        public static void Cast(Vector3[] points, int[] triangles, Vector3 center, float[] grid, bool farthest, float maxDistance, float[] atLeast = null)
        {
            // Spread over the job workers, equal to the bit to one pass over every triangle (DirectionGridWork).
            DirectionGridWork.Cast(points, triangles, center, grid, farthest, maxDistance, atLeast);
        }

        // Möller–Trumbore from the origin, both faces.
        internal static bool Hit(Vector3 direction, Vector3 a, Vector3 e1, Vector3 e2, out float distance)
        {
            distance = 0f;
            var p = Vector3.Cross(direction, e2);
            float det = Vector3.Dot(e1, p);
            if (det > -1e-12f && det < 1e-12f) return false;
            float inverse = 1f / det;
            var s = -a;
            float u = Vector3.Dot(s, p) * inverse;
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(s, e1);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f) return false;
            distance = Vector3.Dot(e2, q) * inverse;
            return distance > 0f;
        }

        // A copy of a first-hit map (infinity = open) that keeps only the directions farther than "edge" (an angle) from
        // every open one; the rest is Open. What is left is the hat's cover away from its free edges.
        public static float[] AwayFromEdges(float[] hits, float edge)
        {
            var angle = new float[Count];
            var none = new float[Count];
            for (int cell = 0; cell < Count; cell++) angle[cell] = float.IsInfinity(hits[cell]) ? 0f : 1e6f;
            LimitRise(none, angle, 0f);
            var kept = new float[Count];
            for (int cell = 0; cell < Count; cell++) kept[cell] = float.IsInfinity(hits[cell]) || angle[cell] < edge ? Open : hits[cell];
            return kept;
        }

        // Fills the small openings of a first-hit map (infinity = open) with a surface that carries on from their edges.
        // An opening is a patch of open directions that does not reach the open space below the hat (the patch around
        // the downward pole and everything joined to it); it is filled when none of its directions is farther than
        // "reach" (an angle) from the hat. Filled from the edge inwards with the mean of the neighbours, then smoothed.
        public static void BridgeOpenings(float[] hits, float reach)
        {
            // Open directions joined to the open space below the hat (four neighbours, so a thin strap keeps them apart).
            var outside = new bool[Count];
            var queue = new Queue<int>();
            for (int i = 0; i < Width; i++)
                if (float.IsInfinity(hits[i])) { outside[i] = true; queue.Enqueue(i); }
            while (queue.Count > 0)
            {
                int cell = queue.Dequeue(), i = cell % Width, j = cell / Width;
                void Visit(int next)
                {
                    if (outside[next] || !float.IsInfinity(hits[next])) return;
                    outside[next] = true;
                    queue.Enqueue(next);
                }
                Visit(j * Width + (i + 1) % Width);
                Visit(j * Width + (i + Width - 1) % Width);
                if (j > 0) Visit(cell - Width);
                if (j < Height - 1) Visit(cell + Width);
            }
            // The angle from every open direction to the hat.
            var angle = new float[Count];
            var none = new float[Count];
            for (int cell = 0; cell < Count; cell++) angle[cell] = float.IsInfinity(hits[cell]) ? 1e6f : 0f;
            LimitRise(none, angle, 0f);
            // Each opening on its own: fill it only when all of it is near the hat.
            var seen = new bool[Count];
            var patch = new List<int>();
            for (int start = 0; start < Count; start++)
            {
                if (seen[start] || outside[start] || !float.IsInfinity(hits[start])) continue;
                patch.Clear();
                queue.Enqueue(start); seen[start] = true;
                float farthest = 0f;
                while (queue.Count > 0)
                {
                    int cell = queue.Dequeue(), i = cell % Width, j = cell / Width;
                    patch.Add(cell);
                    farthest = Mathf.Max(farthest, angle[cell]);
                    void Visit(int next)
                    {
                        if (seen[next] || outside[next] || !float.IsInfinity(hits[next])) return;
                        seen[next] = true;
                        queue.Enqueue(next);
                    }
                    Visit(j * Width + (i + 1) % Width);
                    Visit(j * Width + (i + Width - 1) % Width);
                    if (j > 0) Visit(cell - Width);
                    if (j < Height - 1) Visit(cell + Width);
                }
                if (farthest > reach) continue;
                // From the edge inwards: each cell takes the mean of the neighbours that already hold a value.
                var pending = new List<int>(patch);
                var values = new List<(int Cell, float Value)>();
                while (pending.Count > 0)
                {
                    values.Clear();
                    foreach (int cell in pending)
                    {
                        int i = cell % Width, j = cell / Width;
                        float sum = 0f; int count = 0;
                        for (int dj = -1; dj <= 1; dj++)
                        {
                            int nj = j + dj;
                            if (nj < 0 || nj >= Height) continue;
                            for (int di = -1; di <= 1; di++)
                            {
                                float value = hits[nj * Width + (i + di + Width) % Width];
                                if (!float.IsInfinity(value)) { sum += value; count++; }
                            }
                        }
                        if (count > 0) values.Add((cell, sum / count));
                    }
                    if (values.Count == 0) break;
                    foreach (var (cell, value) in values) hits[cell] = value;
                    pending.RemoveAll(cell => !float.IsInfinity(hits[cell]));
                }
                // Smoothed, the edge held: a membrane across the opening.
                for (int round = 0; round < 24; round++)
                    foreach (int cell in patch)
                    {
                        if (float.IsInfinity(hits[cell])) continue;
                        int i = cell % Width, j = cell / Width;
                        float sum = 0f; int count = 0;
                        void Take(int next) { if (!float.IsInfinity(hits[next])) { sum += hits[next]; count++; } }
                        Take(j * Width + (i + 1) % Width);
                        Take(j * Width + (i + Width - 1) % Width);
                        if (j > 0) Take(cell - Width);
                        if (j < Height - 1) Take(cell + Width);
                        if (count > 0) hits[cell] = sum / count;
                    }
            }
        }

        // A copy of a map with open cells (Open) where every covered cell holds the least of itself and its eight
        // neighbours; open cells stay open.
        public static float[] LeastAround(float[] grid)
        {
            var least = new float[Count];
            for (int j = 0; j < Height; j++)
                for (int i = 0; i < Width; i++)
                {
                    float value = grid[j * Width + i];
                    if (value < Open)
                        for (int dj = -1; dj <= 1; dj++)
                        {
                            int nj = j + dj;
                            if (nj < 0 || nj >= Height) continue;
                            for (int di = -1; di <= 1; di++) value = Mathf.Min(value, grid[nj * Width + (i + di + Width) % Width]);
                        }
                    least[j * Width + i] = value;
                }
            return least;
        }

        // Holds the map's rise to "slope" in every direction: each value becomes the least of itself and its
        // neighbours' values carried over (two chamfer sweeps, run twice for the longitude seam). "angle", when given,
        // is relaxed alongside: the angle to the nearest direction it holds 0 for.
        static float AcrossAngle(int row) => 2f * Mathf.PI / Width * Mathf.Cos(((row + 0.5f) / Height - 0.5f) * Mathf.PI);
        static float DiagonalAngle(float across) => Mathf.Sqrt(across * across + CellAngle * CellAngle);

        internal static int[] FinishCosts()
        {
            var costs = new int[HatFinishStencil.FirstRowCost + 2 * Height];
            costs[0] = math.asint(CellAngle);
            costs[1] = math.asint(HatFinishStencil.Edge);
            costs[2] = math.asint(HatFinishStencil.Reach);
            for (int j = 0; j < Height; j++)
            {
                float across = AcrossAngle(j);
                int row = HatFinishStencil.FirstRowCost + 2 * j;
                costs[row] = math.asint(across);
                costs[row + 1] = math.asint(DiagonalAngle(across));
            }
            return costs;
        }

        public static void LimitRise(float[] limit, float[] angle, float slope)
        {
            var across = new float[Height];
            for (int j = 0; j < Height; j++) across[j] = AcrossAngle(j);
            void Relax(int cell, int neighbour, float step)
            {
                if (angle != null && angle[neighbour] + step < angle[cell]) angle[cell] = angle[neighbour] + step;
                float carried = limit[neighbour] * (1f + slope * step);
                if (carried < limit[cell]) limit[cell] = carried;
            }
            // A row changes only where a neighbour (in it or the row it is relaxed from) carries less than a cell holds.
            // Carrying never lowers a value (a value >= 0 times 1 + slope * step >= 1; an angle plus a step >= 0), so a
            // row that holds one value, next to a row that holds no less, stays as it is and is passed over (most rows of
            // a map that is open away from a hat). Every other row is relaxed exactly as before, in the same order.
            var still = new bool[Height];
            var least = new float[Height]; var leastAngle = new float[Height];
            void Measure(int j)
            {
                float low = float.PositiveInfinity, high = float.NegativeInfinity, lowAngle = float.PositiveInfinity, highAngle = float.NegativeInfinity;
                bool ordered = true;
                for (int i = 0, cell = j * Width; i < Width; i++, cell++)
                {
                    float value = limit[cell];
                    if (float.IsNaN(value)) { ordered = false; break; }
                    if (value < low) low = value;
                    if (value > high) high = value;
                    if (angle == null) continue;
                    float a = angle[cell];
                    if (float.IsNaN(a)) { ordered = false; break; }
                    if (a < lowAngle) lowAngle = a;
                    if (a > highAngle) highAngle = a;
                }
                still[j] = ordered && slope >= 0f && low >= 0f && high == low && (angle == null || highAngle == lowAngle);
                least[j] = ordered ? low : float.NegativeInfinity;
                leastAngle[j] = ordered ? lowAngle : float.NegativeInfinity;
            }
            bool Passed(int j, int from) => still[j] && (from < 0 || from >= Height || least[from] >= least[j] && (angle == null || leastAngle[from] >= leastAngle[j]));
            for (int j = 0; j < Height; j++) Measure(j);
            for (int sweep = 0; sweep < 2; sweep++)
            {
                for (int j = 0; j < Height; j++)
                {
                    if (Passed(j, j - 1)) continue;
                    float diagonal = DiagonalAngle(across[j]);
                    for (int n = 0; n < Width + 1; n++)
                    {
                        int i = n % Width, cell = j * Width + i, before = (i + Width - 1) % Width, after = (i + 1) % Width;
                        Relax(cell, j * Width + before, across[j]);
                        if (j == 0) continue;
                        Relax(cell, cell - Width, CellAngle);
                        Relax(cell, (j - 1) * Width + before, diagonal);
                        Relax(cell, (j - 1) * Width + after, diagonal);
                    }
                    Measure(j);
                }
                for (int j = Height - 1; j >= 0; j--)
                {
                    if (Passed(j, j + 1)) continue;
                    float diagonal = DiagonalAngle(across[j]);
                    for (int n = Width; n >= 0; n--)
                    {
                        int i = n % Width, cell = j * Width + i, before = (i + Width - 1) % Width, after = (i + 1) % Width;
                        Relax(cell, j * Width + after, across[j]);
                        if (j == Height - 1) continue;
                        Relax(cell, cell + Width, CellAngle);
                        Relax(cell, (j + 1) * Width + before, diagonal);
                        Relax(cell, (j + 1) * Width + after, diagonal);
                    }
                    Measure(j);
                }
            }
        }

        // Takes off everything that stands out of the map over less than twice "radius" (an angle): the least value
        // around each direction, then the greatest of those (a morphological opening, with a box for the neighbourhood).
        // Broad shapes come back exactly; narrow ones (an ear on a skull) are gone.
        public static void RemoveNarrow(float[] grid, float radius) => Narrow(grid, radius, true);

        // The other way round: fills everything that dips into the map over less than twice "radius" (the greatest value
        // around each direction, then the least of those: a closing). Broad shapes stay exactly; narrow grooves are spanned.
        public static void FillNarrow(float[] grid, float radius) => Narrow(grid, radius, false);

        static void Narrow(float[] grid, float radius, bool remove)
        {
            var reach = new int[Height];
            for (int j = 0; j < Height; j++)
            {
                float across = 2f * Mathf.PI / Width * Mathf.Cos(((j + 0.5f) / Height - 0.5f) * Mathf.PI);
                reach[j] = Mathf.Min(Width / 2, Mathf.RoundToInt(radius / Mathf.Max(across, 1e-5f)));
            }
            int up = Mathf.RoundToInt(radius / CellAngle);
            // In blocks, with the same result as the cell-by-cell passes below (DirectionGridWork).
            if (!DirectionGridWork.HasUnordered(grid))
            {
                var rows = new float[Count];
                DirectionGridWork.NarrowPass(grid, rows, reach, up, remove);
                DirectionGridWork.NarrowPass(grid, rows, reach, up, !remove);
                return;
            }
            var scratch = new float[Count];
            void Pass(bool least)
            {
                for (int j = 0; j < Height; j++)
                    for (int i = 0; i < Width; i++)
                    {
                        float value = grid[j * Width + i];
                        for (int d = -reach[j]; d <= reach[j]; d++)
                        {
                            float other = grid[j * Width + (i + d + Width) % Width];
                            if (least ? other < value : other > value) value = other;
                        }
                        scratch[j * Width + i] = value;
                    }
                for (int j = 0; j < Height; j++)
                    for (int i = 0; i < Width; i++)
                    {
                        float value = scratch[j * Width + i];
                        for (int d = Mathf.Max(-up, -j); d <= up && j + d < Height; d++)
                        {
                            float other = scratch[(j + d) * Width + i];
                            if (least ? other < value : other > value) value = other;
                        }
                        grid[j * Width + i] = value;
                    }
            }
            Pass(remove);
            Pass(!remove);
        }

        // Directions nothing was hit in (0) take the mean of their neighbours, ring by ring; a map with no hit at all
        // takes the fallback.
        public static void FillEmpty(float[] grid, float fallback)
        {
            var pending = new List<int>();
            for (int cell = 0; cell < Count; cell++) if (grid[cell] <= 0f) pending.Add(cell);
            if (pending.Count == Count) { for (int cell = 0; cell < Count; cell++) grid[cell] = fallback; return; }
            var values = new List<(int Cell, float Value)>();
            for (int pass = 0; pass < 2 * Width && pending.Count > 0; pass++)
            {
                values.Clear();
                foreach (int cell in pending)
                {
                    int i = cell % Width, j = cell / Width;
                    float sum = 0f; int count = 0;
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        int nj = j + dj;
                        if (nj < 0 || nj >= Height) continue;
                        for (int di = -1; di <= 1; di++)
                        {
                            float value = grid[nj * Width + (i + di + Width) % Width];
                            if (value > 0f) { sum += value; count++; }
                        }
                    }
                    if (count > 0) values.Add((cell, sum / count));
                }
                if (values.Count == 0) break;
                foreach (var (cell, value) in values) grid[cell] = value;
                pending.RemoveAll(cell => grid[cell] > 0f);
            }
        }
    }
}
