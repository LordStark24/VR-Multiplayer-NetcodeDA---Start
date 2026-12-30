using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // Freckles and aging are not released yet. While this is off, the generator builds no Skin & Age controls,
    // rolls give every character no skin details, and skin details already stored in a recipe load and save
    // unchanged but are not drawn. Set it to true to bring the whole feature back.
    internal static class SkinDetailFeature
    {
        // Not const: the skin detail tests turn it on for their own fixtures.
        internal static bool Enabled = true;

        // Age is parked for a later update: while this is off (and Enabled is on), the creator shows only the freckles
        // (no Age & wrinkles tab), random characters and archetype rolls get no age, and age already stored in a recipe
        // (Age, Wrinkles, Pigment, Form, Expression wrinkles, Hair grey, the age pattern and regions) loads and saves
        // unchanged but is not drawn: no wrinkles, age spots, age shapes, expression wrinkles or grey hair. Set it to
        // true to bring age back as it was. Not const: the age tests turn it on for their own fixtures.
        internal static bool AgeEnabled = false;

        // Set by the creator while the Freckles tab shows a preview on the face (the Start point markers): faces with
        // nothing to draw keep their skin detail shader on, so the markers show at Freckles 0 too. Characters built
        // while it is set carry it in their face records (AppearanceRecord.SkinDetailPreview); it is never saved.
        internal static bool FacePreview;
    }

    /// <summary>
    /// Experimental: may change or be removed in a future update.
    /// Skin detail values of a character: freckles, age and expression lines.
    /// </summary>
    [Serializable]
    public struct SkinDetailSettings : IEquatable<SkinDetailSettings>
    {
        public FreckleMode FreckleMode;
        public float Freckles;
        public int Seed;
        public float Size;
        public float Tone;
        public float Age;
        public int AgeSeed;
        public float Pigment;
        public float Wrinkles;
        public float Form;
        public float ExpressionLines;
        public float HairGrey;
        public Vector4 Regions;
        public Vector4 FreckleRegions;
        public bool HasFreckleRegions;
        public SkinDetailUpperBounds UpperBounds;
        public bool HasUpperBounds;
        // Freckle zones: how much each face area takes part (x nose, y cheeks, z forehead, w chin and mouth; 0 keeps it clean).
        // Nose and cheek freckles start at the nose tip and beside the nose (see FreckleStart) and spread as the amount goes up.
        public Vector4 FreckleZones;
        // How far freckles reach from their starting areas at a given amount (0 stays close, 1 covers the zones early).
        public float FreckleSpread;
        // How patchy freckles grow: 0 an even sprinkle, 1 dense clusters with gaps and a ragged edge.
        public float FreckleClusters;
        // Freckles on the legs. Freckle Regions z is the arms (shoulders included).
        public float FreckleLegs;
        // Saves made before freckle zones existed have this false and get the default zones, with legs following the arms.
        public bool HasFreckleZones;
        // Where nose and cheek freckles start on their growth line: 0 at the nose tip and the inner cheeks beside the nose,
        // 1 up the bridge and out on the cheeks. Saves without it get 0.
        public float FreckleStart;
        // Freckles painted on or erased by hand on the face (FrecklePaintMap: a grey PNG in base64, face-rect UV), drawn
        // with the same size, tone, clusters and pattern as the generated ones. Erased skin stays clean of every freckle,
        // generated or painted, in every Freckle source. Null when nothing is painted, so saves without paint keep their
        // old form.
        public string FrecklePaint;
        // Which freckles show: generated and painted together (Both: also every save made before this choice), only the
        // generated ones, or only the painted ones. The hidden kind is kept, so switching back brings it again.
        public FreckleSource FreckleSource;
        // The character's freckles switched off: none drawn, but every freckle setting and the painting are kept, so
        // switching them on again brings the same freckles. False in saves made before the switch, so they look as before.
        public bool FrecklesOff;
        // Archetypes: the chance (0..1) that a character rolled from this archetype gets freckles. Without it
        // (HasFreckleChance false) the caller's chance is used: the creator's Randomize list, else DefaultFreckleChance.
        public float FreckleChance;
        public bool HasFreckleChance;

        /// <summary>
        /// Archetypes saved before the freckle controls (1.3.0 and earlier) keep their freckles in the skin's texture
        /// list: 1 is the old freckle texture, and each character made from the archetype got one entry of the list
        /// (an archetype saved from a character with the Freckles checkbox on holds only 1, so every character had
        /// freckles). Returns the share of characters that got the old texture, or 0 when the archetype has its own
        /// freckle settings (procedural, from the freckle controls) or no freckle texture in its list.
        /// </summary>
        internal static float LegacyFreckleShare(SkinDetailSettings details, List<int> usedTextures)
        {
            if (details.FreckleMode != FreckleMode.Legacy || usedTextures == null || usedTextures.Count == 0) return 0f;
            int freckled = 0;
            foreach (int texture in usedTextures) if (texture == 1) freckled++;
            return freckled / (float)usedTextures.Count;
        }

        /// <summary>
        /// An archetype's skin details as the creator edits them: the default ranges (WithDefaultRanges). An archetype with
        /// the old freckle texture (LegacyFreckleShare) keeps its old freckles, which the ranges alone would make procedural,
        /// until its freckle settings are changed (CharacterRecipeSO.UpgradeLegacyFreckles); its characters stay the same.
        /// </summary>
        internal static SkinDetailSettings WithArchetypeRanges(SkinDetailSettings details, List<int> usedTextures)
        {
            var ranged = details.WithDefaultRanges();
            return LegacyFreckleShare(details, usedTextures) > 0f ? ranged.WithFrecklesFrom(details.Normalized()) : ranged;
        }

        public static Vector4 DefaultFreckleZones => new Vector4(1.2f, 1f, .2f, .5f);
        public const float DefaultFreckleSpread = .5f;
        public const float DefaultFreckleClusters = .5f;
        public const float DefaultFreckleChance = .25f;
        // The smallest freckle size: below about this the marks stop reading as freckles at the creator's usual zoom
        // and read as grain or dirt on the face instead (.25, then .5, raised to .9 on 2026-11-24). The Size slider, the
        // looks, archetype ranges and older saves (clamped when read) all keep to it, and so does the shader.
        public const float MinimumFreckleSize = .9f;

        public static SkinDetailSettings Default => new SkinDetailSettings
        {
            FreckleMode = FreckleMode.Procedural, Seed = 29, Size = 1f, Tone = .35f,
            AgeSeed = 17, Pigment = 1f, Wrinkles = 1f, Form = 1f, HairGrey = 1f, Regions = Vector4.one,
            FreckleRegions = Vector4.one, HasFreckleRegions = true,
            FreckleZones = DefaultFreckleZones, FreckleSpread = DefaultFreckleSpread, FreckleClusters = DefaultFreckleClusters,
            FreckleLegs = 1f, HasFreckleZones = true
        };

        public bool HasEffect => ShowsGeneratedFreckles || Age > 0f || ExpressionLines > 0f || HasFrecklePaint;
        // Whether the generated freckles (amount above 0) and the painting are drawn: the freckles switched on, and the
        // Freckle source including them.
        public bool ShowsGeneratedFreckles => FreckleMode == FreckleMode.Procedural && Freckles > 0f && !FrecklesOff && FreckleSource != FreckleSource.Painted;
        // Generated still draws the painting's erasing (the painted freckles stay hidden).
        public bool HasFrecklePaint => FreckleMode == FreckleMode.Procedural && !string.IsNullOrEmpty(FrecklePaint) && !FrecklesOff;

        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// The values as drawn: the freckles switched off, or the kind the Freckle source leaves out, cleared (amount 0,
        /// or no painting when off). Generated keeps the painting: its erasing still applies, its painted freckles are
        /// hidden where it is drawn. While age is parked, no age and no expression wrinkles. Everything else as it is.
        /// </summary>
        public SkinDetailSettings Drawn()
        {
            bool hideAge = !SkinDetailFeature.AgeEnabled && (Age != 0f || ExpressionLines != 0f);
            if (!FrecklesOff && FreckleSource == FreckleSource.Both && !hideAge) return this;
            var drawn = this;
            // Age parked (SkinDetailFeature.AgeEnabled off): every age effect (wrinkles, age spots, age shapes, grey hair
            // and brows, aged lips) needs Age above 0 and expression wrinkles need Expression wrinkles above 0, so both
            // drawn as 0 draw the character as one with no age. The stored values stay as they are.
            if (hideAge) { drawn.Age = 0f; drawn.ExpressionLines = 0f; }
            if (FrecklesOff && FreckleMode == FreckleMode.Legacy)
            {
                // The legacy freckle texture can only be hidden by drawing procedurally with no freckles.
                drawn = Normalized();
                drawn.FreckleMode = FreckleMode.Procedural;
            }
            if (FrecklesOff || FreckleSource == FreckleSource.Painted) drawn.Freckles = 0f;
            if (FrecklesOff) drawn.FrecklePaint = null;
            return drawn;
        }

        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// These values with every freckle value taken from another (amount, pattern, size, tone, zones, body areas,
        /// Start point, painting, source, on or off); age and the rest stay.
        /// </summary>
        public SkinDetailSettings WithFrecklesFrom(SkinDetailSettings other)
        {
            var result = this;
            result.FreckleMode = other.FreckleMode;
            result.Freckles = other.Freckles; result.Seed = other.Seed; result.Size = other.Size; result.Tone = other.Tone;
            result.FreckleRegions = other.GetFreckleRegions(); result.HasFreckleRegions = true;
            result.FreckleZones = other.GetFreckleZones(); result.FreckleSpread = other.GetFreckleSpread();
            result.FreckleClusters = other.GetFreckleClusters(); result.FreckleLegs = other.GetFreckleLegs(); result.HasFreckleZones = true;
            result.FreckleStart = other.FreckleStart; result.FrecklePaint = other.FrecklePaint;
            result.FreckleSource = other.FreckleSource; result.FrecklesOff = other.FrecklesOff;
            return result;
        }

        public Vector4 GetFreckleRegions() => HasFreckleRegions ? FreckleRegions : Regions;
        public Vector4 GetFreckleZones() => HasFreckleZones ? FreckleZones : DefaultFreckleZones;
        public float GetFreckleSpread() => HasFreckleZones ? FreckleSpread : DefaultFreckleSpread;
        public float GetFreckleClusters() => HasFreckleZones ? FreckleClusters : DefaultFreckleClusters;
        public float GetFreckleLegs() => HasFreckleZones ? FreckleLegs : GetFreckleRegions().z;

        public static SkinDetailSettings MinimumValues => new SkinDetailSettings
        {
            FreckleMode = FreckleMode.Procedural, Seed = 29, AgeSeed = 17, Size = MinimumFreckleSize,
            HasFreckleRegions = true, HasFreckleZones = true, HasFreckleChance = true
        };

        public static SkinDetailSettings MaximumValues => new SkinDetailSettings
        {
            FreckleMode = FreckleMode.Procedural, Seed = 29, AgeSeed = 17,
            Freckles = 2, Size = 3, Tone = 1, Age = 1, Pigment = 2, Wrinkles = 2,
            Form = 2, ExpressionLines = 2, HairGrey = 1,
            Regions = Vector4.one * 2, FreckleRegions = Vector4.one * 2, HasFreckleRegions = true,
            FreckleZones = Vector4.one * 2, FreckleSpread = 1, FreckleClusters = 1, FreckleLegs = 2, HasFreckleZones = true,
            FreckleStart = 1, FreckleChance = 1, HasFreckleChance = true
        };

        public SkinDetailSettings WithDefaultRanges()
        {
            var settings = Normalized();
            if (settings.HasUpperBounds) return settings;
            var minimum = MinimumValues;
            minimum.Seed = settings.Seed;
            minimum.AgeSeed = settings.AgeSeed;
            minimum.FrecklePaint = settings.FrecklePaint;
            minimum.FreckleSource = settings.FreckleSource;
            minimum.FreckleChance = settings.FreckleChance;
            minimum.HasFreckleChance = settings.HasFreckleChance;
            var maximum = MaximumValues;
            // Random characters keep the natural zone layout and a moderate spread and patchiness;
            // the amount and the body areas still vary over their whole range.
            minimum.FreckleZones = maximum.FreckleZones = DefaultFreckleZones;
            minimum.FreckleSpread = .3f; maximum.FreckleSpread = .7f;
            minimum.FreckleClusters = .3f; maximum.FreckleClusters = .7f;
            minimum.FreckleStart = 0f; maximum.FreckleStart = .3f;
            // Freckle tone runs from light ginger to dark brown; random characters stay off both ends.
            minimum.Tone = .1f; maximum.Tone = .85f;
            return minimum.WithUpperBounds(maximum).WithoutParkedAgeRange();
        }

        /// <summary>
        /// While age is parked (SkinDetailFeature.AgeEnabled off): these values with no age range, so an archetype made or
        /// saved now rolls characters with no age once age is back, unless someone sets an age range on it. Age and
        /// Expression wrinkles become 0 at both ends, the age multipliers (Pigment, Wrinkles, Form, Hair grey, the age
        /// regions) the values a new character starts with. Freckles and the age pattern seed stay. With age on: unchanged.
        /// </summary>
        internal SkinDetailSettings WithoutParkedAgeRange()
        {
            // An archetype with no skin details at all (a save from before them) stays as it is: it already has no age.
            if (SkinDetailFeature.AgeEnabled || Equals(default(SkinDetailSettings))) return this;
            var bounded = HasUpperBounds;
            var maximum = bounded ? GetUpperBounds() : default;
            var result = WithoutAge(this);
            if (bounded) result = result.WithUpperBounds(WithoutAge(maximum));
            return result;

            static SkinDetailSettings WithoutAge(SkinDetailSettings settings)
            {
                var unaged = Default;
                settings.Age = 0f; settings.ExpressionLines = 0f;
                settings.Pigment = unaged.Pigment; settings.Wrinkles = unaged.Wrinkles; settings.Form = unaged.Form;
                settings.HairGrey = unaged.HairGrey; settings.Regions = unaged.Regions;
                return settings;
            }
        }

        private SkinDetailUpperBounds EffectiveUpperBounds => HasUpperBounds ? UpperBounds : new SkinDetailUpperBounds(this, this);

        public SkinDetailSettings GetUpperBounds()
        {
            var maximum = HasUpperBounds ? UpperBounds.Apply(this) : this;
            maximum.HasUpperBounds = false;
            maximum.UpperBounds = default;
            return maximum;
        }

        public SkinDetailSettings WithUpperBounds(SkinDetailSettings maximum)
        {
            var result = this;
            result.UpperBounds = new SkinDetailUpperBounds(this, maximum);
            result.HasUpperBounds = true;
            return result;
        }

        internal SkinDetailSettings SampleSeeds(RecipeRandom random)
        {
            var sampled = Normalized();
            if (sampled.HasUpperBounds)
            {
                var maximum = sampled.GetUpperBounds();
                sampled.Freckles = random.Range("skin/details/amount/freckles", sampled.Freckles, maximum.Freckles);
                sampled.Size = random.Range("skin/details/amount/size", sampled.Size, maximum.Size);
                sampled.Tone = random.Range("skin/details/amount/tone", sampled.Tone, maximum.Tone);
                if (SkinDetailFeature.AgeEnabled)
                {
                    sampled.Age = random.Range("skin/details/amount/age", sampled.Age, maximum.Age);
                    sampled.Pigment = random.Range("skin/details/amount/pigment", sampled.Pigment, maximum.Pigment);
                    sampled.Wrinkles = random.Range("skin/details/amount/wrinkles", sampled.Wrinkles, maximum.Wrinkles);
                    sampled.Form = random.Range("skin/details/amount/form", sampled.Form, maximum.Form);
                    sampled.ExpressionLines = random.Range("skin/details/amount/expression", sampled.ExpressionLines, maximum.ExpressionLines);
                    sampled.HairGrey = random.Range("skin/details/amount/hairGrey", sampled.HairGrey, maximum.HairGrey);
                    sampled.Regions = new Vector4(random.Range("skin/details/age/face", sampled.Regions.x, maximum.Regions.x),
                        random.Range("skin/details/age/torso", sampled.Regions.y, maximum.Regions.y),
                        random.Range("skin/details/age/limbs", sampled.Regions.z, maximum.Regions.z),
                        random.Range("skin/details/age/hands", sampled.Regions.w, maximum.Regions.w));
                }
                else
                {
                    // Age parked: a rolled character gets no age, with the age values a new character starts with.
                    // Rolls are keyed by what they decide (RecipeRandom), so the freckles and the rest roll as before.
                    var unaged = Default;
                    sampled.Age = 0f; sampled.Pigment = unaged.Pigment; sampled.Wrinkles = unaged.Wrinkles; sampled.Form = unaged.Form;
                    sampled.ExpressionLines = 0f; sampled.HairGrey = unaged.HairGrey; sampled.Regions = unaged.Regions;
                }
                sampled.FreckleRegions = new Vector4(random.Range("skin/details/freckles/face", sampled.FreckleRegions.x, maximum.FreckleRegions.x),
                    random.Range("skin/details/freckles/torso", sampled.FreckleRegions.y, maximum.FreckleRegions.y),
                    random.Range("skin/details/freckles/limbs", sampled.FreckleRegions.z, maximum.FreckleRegions.z),
                    random.Range("skin/details/freckles/hands", sampled.FreckleRegions.w, maximum.FreckleRegions.w));
                sampled.FreckleZones = new Vector4(random.Range("skin/details/freckles/nose", sampled.FreckleZones.x, maximum.FreckleZones.x),
                    random.Range("skin/details/freckles/cheeks", sampled.FreckleZones.y, maximum.FreckleZones.y),
                    random.Range("skin/details/freckles/forehead", sampled.FreckleZones.z, maximum.FreckleZones.z),
                    random.Range("skin/details/freckles/chin", sampled.FreckleZones.w, maximum.FreckleZones.w));
                sampled.FreckleSpread = random.Range("skin/details/freckles/spread", sampled.FreckleSpread, maximum.FreckleSpread);
                sampled.FreckleClusters = random.Range("skin/details/freckles/clusters", sampled.FreckleClusters, maximum.FreckleClusters);
                sampled.FreckleLegs = random.Range("skin/details/freckles/legs", sampled.FreckleLegs, maximum.FreckleLegs);
                sampled.FreckleStart = random.Range("skin/details/freckles/start", sampled.FreckleStart, maximum.FreckleStart);
                sampled.HasUpperBounds = false;
                sampled.UpperBounds = default;
            }
            if (sampled.FreckleMode == FreckleMode.Procedural) sampled.Seed = random.Int("skin/details/freckles") ^ Seed;
            if (sampled.Age > 0f && SkinDetailFeature.AgeEnabled) sampled.AgeSeed = random.Int("skin/details/age") ^ AgeSeed;
            // The chance belongs to the archetype, not to the characters made from it.
            sampled.FreckleChance = 0f;
            sampled.HasFreckleChance = false;
            return sampled;
        }

        public SkinDetailSettings Normalized()
        {
            if (Equals(default(SkinDetailSettings)))
            {
                var legacy = Default;
                legacy.FreckleMode = FreckleMode.Legacy;
                return legacy;
            }
            var result = this;
            var defaults = Default;
            if (result.FreckleMode != FreckleMode.Legacy && result.FreckleMode != FreckleMode.Procedural) result.FreckleMode = FreckleMode.Legacy;
            result.Freckles = Clamp(Freckles, 0f, 2f, defaults.Freckles);
            result.Size = Clamp(Size, MinimumFreckleSize, 3f, defaults.Size);
            result.Tone = Clamp(Tone, 0f, 1f, defaults.Tone);
            result.Age = Clamp(Age, 0f, 1f, defaults.Age);
            result.Pigment = Clamp(Pigment, 0f, 2f, defaults.Pigment);
            result.Wrinkles = Clamp(Wrinkles, 0f, 2f, defaults.Wrinkles);
            result.Form = Clamp(Form, 0f, 2f, defaults.Form);
            result.ExpressionLines = Clamp(ExpressionLines, 0f, 2f, defaults.ExpressionLines);
            result.HairGrey = Clamp(HairGrey, 0f, 1f, defaults.HairGrey);
            result.Regions = new Vector4(Clamp(Regions.x, 0f, 2f, 1f), Clamp(Regions.y, 0f, 2f, 1f),
                Clamp(Regions.z, 0f, 2f, 1f), Clamp(Regions.w, 0f, 2f, 1f));
            var freckles = GetFreckleRegions();
            result.FreckleRegions = new Vector4(Clamp(freckles.x, 0f, 2f, 1f), Clamp(freckles.y, 0f, 2f, 1f),
                Clamp(freckles.z, 0f, 2f, 1f), Clamp(freckles.w, 0f, 2f, 1f));
            result.HasFreckleRegions = true;
            var zones = GetFreckleZones();
            var zoneDefaults = DefaultFreckleZones;
            result.FreckleZones = new Vector4(Clamp(zones.x, 0f, 2f, zoneDefaults.x), Clamp(zones.y, 0f, 2f, zoneDefaults.y),
                Clamp(zones.z, 0f, 2f, zoneDefaults.z), Clamp(zones.w, 0f, 2f, zoneDefaults.w));
            result.FreckleSpread = Clamp(GetFreckleSpread(), 0f, 1f, DefaultFreckleSpread);
            result.FreckleClusters = Clamp(GetFreckleClusters(), 0f, 1f, DefaultFreckleClusters);
            result.FreckleLegs = Clamp(GetFreckleLegs(), 0f, 2f, result.FreckleRegions.z);
            result.FreckleStart = Clamp(FreckleStart, 0f, 1f, 0f);
            result.HasFreckleZones = true;
            if (string.IsNullOrEmpty(result.FrecklePaint)) result.FrecklePaint = null;
            if (result.FreckleSource != FreckleSource.Both && result.FreckleSource != FreckleSource.Generated && result.FreckleSource != FreckleSource.Painted)
                result.FreckleSource = FreckleSource.Both;
            result.FreckleChance = HasFreckleChance ? Clamp(FreckleChance, 0f, 1f, DefaultFreckleChance) : 0f;
            if (HasUpperBounds)
                result.UpperBounds = new SkinDetailUpperBounds(result, GetUpperBounds().Normalized());
            return result;
        }

        public bool Validate(out string error)
        {
            if (Equals(default(SkinDetailSettings)) || Equals(Normalized())) { error = null; return true; }
            error = "Invalid skin detail settings";
            return false;
        }

        private static float Clamp(float value, float min, float max, float fallback) =>
            float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max);

        public bool Equals(SkinDetailSettings other) => FreckleMode == other.FreckleMode && Freckles.Equals(other.Freckles)
            && Seed == other.Seed && Size.Equals(other.Size) && Tone.Equals(other.Tone) && Age.Equals(other.Age)
            && AgeSeed == other.AgeSeed && Pigment.Equals(other.Pigment) && Wrinkles.Equals(other.Wrinkles)
            && Form.Equals(other.Form) && ExpressionLines.Equals(other.ExpressionLines) && HairGrey.Equals(other.HairGrey)
            && Regions.x.Equals(other.Regions.x) && Regions.y.Equals(other.Regions.y) && Regions.z.Equals(other.Regions.z) && Regions.w.Equals(other.Regions.w)
            && GetFreckleRegions().Equals(other.GetFreckleRegions()) && GetFreckleZones().Equals(other.GetFreckleZones())
            && GetFreckleSpread().Equals(other.GetFreckleSpread()) && GetFreckleClusters().Equals(other.GetFreckleClusters())
            && GetFreckleLegs().Equals(other.GetFreckleLegs()) && FreckleStart.Equals(other.FreckleStart)
            && EffectiveUpperBounds.Equals(other.EffectiveUpperBounds)
            && FreckleSource == other.FreckleSource && FrecklesOff == other.FrecklesOff
            && HasFreckleChance == other.HasFreckleChance && (!HasFreckleChance || FreckleChance.Equals(other.FreckleChance))
            && (string.IsNullOrEmpty(FrecklePaint) ? string.IsNullOrEmpty(other.FrecklePaint) : string.Equals(FrecklePaint, other.FrecklePaint, StringComparison.Ordinal));

        public override bool Equals(object obj) => obj is SkinDetailSettings other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)FreckleMode;
                hash = hash * 31 + Freckles.GetHashCode(); hash = hash * 31 + Seed; hash = hash * 31 + Size.GetHashCode();
                hash = hash * 31 + Tone.GetHashCode(); hash = hash * 31 + Age.GetHashCode(); hash = hash * 31 + AgeSeed;
                hash = hash * 31 + Pigment.GetHashCode(); hash = hash * 31 + Wrinkles.GetHashCode(); hash = hash * 31 + Form.GetHashCode();
                hash = hash * 31 + ExpressionLines.GetHashCode(); hash = hash * 31 + HairGrey.GetHashCode();
                hash = hash * 31 + Regions.x.GetHashCode(); hash = hash * 31 + Regions.y.GetHashCode();
                hash = hash * 31 + Regions.z.GetHashCode(); hash = hash * 31 + Regions.w.GetHashCode();
                hash = hash * 31 + GetFreckleRegions().GetHashCode();
                hash = hash * 31 + GetFreckleZones().GetHashCode(); hash = hash * 31 + GetFreckleSpread().GetHashCode();
                hash = hash * 31 + GetFreckleClusters().GetHashCode(); hash = hash * 31 + GetFreckleLegs().GetHashCode();
                hash = hash * 31 + FreckleStart.GetHashCode();
                hash = hash * 31 + (string.IsNullOrEmpty(FrecklePaint) ? 0 : FrecklePaint.Length);
                hash = hash * 31 + (int)FreckleSource; hash = hash * 31 + (FrecklesOff ? 1 : 0);
                hash = hash * 31 + (HasFreckleChance ? FreckleChance.GetHashCode() : -1);
                return hash * 31 + EffectiveUpperBounds.GetHashCode();
            }
        }
    }

    /// <summary>
    /// Experimental: may change or be removed in a future update.
    /// Upper ends of the skin detail ranges.
    /// </summary>
    [Serializable]
    public struct SkinDetailUpperBounds : IEquatable<SkinDetailUpperBounds>
    {
        public float Freckles, Size, Tone, Age, Pigment, Wrinkles, Form, ExpressionLines, HairGrey;
        public Vector4 Regions, FreckleRegions;
        public Vector4 FreckleZones;
        public float FreckleSpread, FreckleClusters, FreckleLegs;
        // Upper end of the Start point (ranges saved without it read 0).
        public float FreckleStart;
        // False in ranges saved before freckle zones existed: their zone upper ends are the lower ends.
        public bool HasFreckleZones;

        internal SkinDetailUpperBounds(SkinDetailSettings minimum, SkinDetailSettings maximum)
        {
            Freckles = Mathf.Max(minimum.Freckles, maximum.Freckles);
            Size = Mathf.Max(minimum.Size, maximum.Size);
            Tone = Mathf.Max(minimum.Tone, maximum.Tone);
            Age = Mathf.Max(minimum.Age, maximum.Age);
            Pigment = Mathf.Max(minimum.Pigment, maximum.Pigment);
            Wrinkles = Mathf.Max(minimum.Wrinkles, maximum.Wrinkles);
            Form = Mathf.Max(minimum.Form, maximum.Form);
            ExpressionLines = Mathf.Max(minimum.ExpressionLines, maximum.ExpressionLines);
            HairGrey = Mathf.Max(minimum.HairGrey, maximum.HairGrey);
            Regions = Vector4.Max(minimum.Regions, maximum.Regions);
            FreckleRegions = Vector4.Max(minimum.GetFreckleRegions(), maximum.GetFreckleRegions());
            FreckleZones = Vector4.Max(minimum.GetFreckleZones(), maximum.GetFreckleZones());
            FreckleSpread = Mathf.Max(minimum.GetFreckleSpread(), maximum.GetFreckleSpread());
            FreckleClusters = Mathf.Max(minimum.GetFreckleClusters(), maximum.GetFreckleClusters());
            FreckleLegs = Mathf.Max(minimum.GetFreckleLegs(), maximum.GetFreckleLegs());
            FreckleStart = Mathf.Max(minimum.FreckleStart, maximum.FreckleStart);
            HasFreckleZones = true;
        }

        internal SkinDetailSettings Apply(SkinDetailSettings settings)
        {
            settings.Freckles = Freckles;
            settings.Size = Size;
            settings.Tone = Tone;
            settings.Age = Age;
            settings.Pigment = Pigment;
            settings.Wrinkles = Wrinkles;
            settings.Form = Form;
            settings.ExpressionLines = ExpressionLines;
            settings.HairGrey = HairGrey;
            settings.Regions = Regions;
            settings.FreckleRegions = FreckleRegions;
            settings.HasFreckleRegions = true;
            if (HasFreckleZones)
            {
                settings.FreckleZones = FreckleZones;
                settings.FreckleSpread = FreckleSpread;
                settings.FreckleClusters = FreckleClusters;
                settings.FreckleLegs = FreckleLegs;
                settings.FreckleStart = Mathf.Max(settings.FreckleStart, FreckleStart);
            }
            else
            {
                settings.FreckleZones = settings.GetFreckleZones();
                settings.FreckleSpread = settings.GetFreckleSpread();
                settings.FreckleClusters = settings.GetFreckleClusters();
                settings.FreckleLegs = settings.GetFreckleLegs();
            }
            settings.HasFreckleZones = true;
            return settings;
        }

        public bool Equals(SkinDetailUpperBounds other) => Freckles.Equals(other.Freckles) && Size.Equals(other.Size)
            && Tone.Equals(other.Tone) && Age.Equals(other.Age) && Pigment.Equals(other.Pigment) && Wrinkles.Equals(other.Wrinkles)
            && Form.Equals(other.Form) && ExpressionLines.Equals(other.ExpressionLines) && HairGrey.Equals(other.HairGrey)
            && Regions.Equals(other.Regions) && FreckleRegions.Equals(other.FreckleRegions)
            && HasFreckleZones == other.HasFreckleZones && (!HasFreckleZones || FreckleZones.Equals(other.FreckleZones)
                && FreckleSpread.Equals(other.FreckleSpread) && FreckleClusters.Equals(other.FreckleClusters) && FreckleLegs.Equals(other.FreckleLegs)
                && FreckleStart.Equals(other.FreckleStart));

        public override bool Equals(object obj) => obj is SkinDetailUpperBounds other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Freckles.GetHashCode();
                hash = hash * 31 + Size.GetHashCode(); hash = hash * 31 + Tone.GetHashCode();
                hash = hash * 31 + Age.GetHashCode(); hash = hash * 31 + Pigment.GetHashCode();
                hash = hash * 31 + Wrinkles.GetHashCode(); hash = hash * 31 + Form.GetHashCode();
                hash = hash * 31 + ExpressionLines.GetHashCode(); hash = hash * 31 + HairGrey.GetHashCode();
                hash = hash * 31 + Regions.GetHashCode(); hash = hash * 31 + FreckleRegions.GetHashCode();
                if (HasFreckleZones)
                {
                    hash = hash * 31 + FreckleZones.GetHashCode(); hash = hash * 31 + FreckleSpread.GetHashCode();
                    hash = hash * 31 + FreckleClusters.GetHashCode(); hash = hash * 31 + FreckleLegs.GetHashCode();
                    hash = hash * 31 + FreckleStart.GetHashCode();
                }
                return hash;
            }
        }
    }
}
