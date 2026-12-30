using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Categories = QFS.BlendShapeTranslationSO.Categories;

namespace QFS
{
    [Serializable]
    internal sealed class CompiledSamplingPalette
    {
        public string Id;
        public float Weight = 1f;
        public List<ColorDto> Colors = new List<ColorDto>();
    }

    [Serializable]
    internal sealed class CompiledSamplingDefinition
    {
        public string Id;
        public bool Empty;
        public string TopLevelHairId;
        public Slots Slot;
        public bool Supporting;
        public AccessoryTypeEnum AccessoryType;
        public List<string> CompatibleBangs = new List<string>();
        public List<string> Incompatible = new List<string>();
        public List<int> TintChannels = new List<int>();
        public List<CompiledSamplingPalette> Palettes = new List<CompiledSamplingPalette>();
        public ColorPresetDto Defaults;
    }

    [Serializable]
    internal sealed class CompiledSamplingSlot
    {
        public Slots Slot;
        public Categories Category;
        public string Empty;
        public string EmptySupport;
        public List<string> Main = new List<string>();
        public List<string> Support = new List<string>();
    }

    [Serializable]
    internal sealed class CompiledSamplingAccessory
    {
        public AccessoryTypeEnum Type;
        public string Empty;
        public List<string> Choices = new List<string>();
    }

    [Serializable]
    internal sealed class CompiledSamplingTranslation
    {
        public string Positive;
        public string Negative;
        public float Min;
        public float Max;
        public float NegativeMax;
        public float MaxSum = -1f;
        public List<string> Partners = new List<string>();
        public List<bool> InvertedPartners = new List<bool>();
        public List<string> TieSources = new List<string>();
        public List<CompiledSamplingCurve> TieCurves = new List<CompiledSamplingCurve>();
    }

    [Serializable]
    internal sealed class CompiledSamplingCurve
    {
        public List<Vector2> Points = new List<Vector2>();
    }

    [Serializable]
    internal sealed class CompiledSamplingSkin
    {
        public ColorCategory Category;
        public List<CompiledSamplingPalette> Palettes = new List<CompiledSamplingPalette>();
    }

    [Serializable]
    internal sealed class CompiledBodySampling
    {
        public string BodyId;
        public bool UsesBangs;
        public Color EyebrowOffset;
        public string PrototypeJson;
        public List<BlendShapeDto> PrototypeExpressions = new List<BlendShapeDto>();
        public string DefaultArchetypeJson;
        public List<BlendShapeDto> DefaultArchetypeExpressions = new List<BlendShapeDto>();
        public List<CompiledSamplingSlot> Slots = new List<CompiledSamplingSlot>();
        public List<CompiledSamplingAccessory> Accessories = new List<CompiledSamplingAccessory>();
        public List<CompiledSamplingDefinition> Definitions = new List<CompiledSamplingDefinition>();
        public List<CompiledSamplingTranslation> Translations = new List<CompiledSamplingTranslation>();
        public List<CompiledSamplingSkin> Skin = new List<CompiledSamplingSkin>();

        public CompiledBodySampling Copy() => new CompiledBodySampling
        {
            BodyId = BodyId, UsesBangs = UsesBangs, EyebrowOffset = EyebrowOffset,
            PrototypeJson = PrototypeJson, DefaultArchetypeJson = DefaultArchetypeJson,
            PrototypeExpressions = PrototypeExpressions.ConvertAll(shape => shape.Copy()),
            DefaultArchetypeExpressions = DefaultArchetypeExpressions.ConvertAll(shape => shape.Copy()),
            Slots = Slots.ConvertAll(slot => new CompiledSamplingSlot
            {
                Slot = slot.Slot, Category = slot.Category, Empty = slot.Empty, EmptySupport = slot.EmptySupport,
                Main = new List<string>(slot.Main), Support = new List<string>(slot.Support)
            }),
            Accessories = Accessories.ConvertAll(accessory => new CompiledSamplingAccessory
            {
                Type = accessory.Type, Empty = accessory.Empty, Choices = new List<string>(accessory.Choices)
            }),
            Definitions = Definitions.ConvertAll(definition => new CompiledSamplingDefinition
            {
                Id = definition.Id, Empty = definition.Empty, TopLevelHairId = definition.TopLevelHairId,
                Slot = definition.Slot, Supporting = definition.Supporting, AccessoryType = definition.AccessoryType,
                CompatibleBangs = new List<string>(definition.CompatibleBangs), Incompatible = new List<string>(definition.Incompatible),
                TintChannels = new List<int>(definition.TintChannels), Defaults = definition.Defaults?.Copy(),
                Palettes = definition.Palettes.ConvertAll(CopyPalette)
            }),
            Translations = Translations.ConvertAll(translation => new CompiledSamplingTranslation
            {
                Positive = translation.Positive, Negative = translation.Negative, Min = translation.Min,
                Max = translation.Max, NegativeMax = translation.NegativeMax, MaxSum = translation.MaxSum,
                Partners = new List<string>(translation.Partners), InvertedPartners = new List<bool>(translation.InvertedPartners),
                TieSources = new List<string>(translation.TieSources),
                TieCurves = translation.TieCurves.ConvertAll(curve => new CompiledSamplingCurve { Points = new List<Vector2>(curve.Points) })
            }),
            Skin = Skin.ConvertAll(skin => new CompiledSamplingSkin { Category = skin.Category, Palettes = skin.Palettes.ConvertAll(CopyPalette) })
        };

        private static CompiledSamplingPalette CopyPalette(CompiledSamplingPalette palette) => new CompiledSamplingPalette
        {
            Id = palette.Id, Weight = palette.Weight, Colors = palette.Colors.ConvertAll(color => color.Copy())
        };
    }

    internal readonly struct RecipeSamplingMask
    {
        public readonly bool Body, Face, Clothing, ClothingColors, Hair, HairColor, Skin, Accessories;
        public readonly float FullOutfitChance, AccessoryChance;
        // How a hat style and a glasses style are rolled when the archetype leaves it to the caller (the spawner's, the
        // spawn request's or the creator's setting).
        public readonly HatStyleMode HatStyle;
        public readonly GlassesStyleMode GlassesStyle;
        // Freckles: whether this roll decides them (on or off, and a look; by default along with the skin), and the chance
        // of freckles when the archetype has none of its own (below 0: SkinDetailSettings.DefaultFreckleChance). Not
        // rolled, a character keeps its freckles.
        public readonly bool Freckles;
        public readonly float FreckleChance;
        public readonly bool SavedFreckles;
        public RecipeSamplingMask(bool body = true, bool face = true, bool clothing = true, bool clothingColors = true,
            bool hair = true, bool hairColor = true, bool skin = true, bool accessories = true, float fullOutfitChance = .25f, float accessoryChance = .7f,
            HatStyleMode hatStyle = HatStyleMode.Default, GlassesStyleMode glassesStyle = GlassesStyleMode.Default, bool? freckles = null, float freckleChance = -1f,
            bool savedFreckles = false)
        {
            Body = body; Face = face; Clothing = clothing; ClothingColors = clothingColors;
            Hair = hair; HairColor = hairColor; Skin = skin; Accessories = accessories;
            FullOutfitChance = fullOutfitChance; AccessoryChance = accessoryChance; HatStyle = hatStyle; GlassesStyle = glassesStyle;
            Freckles = freckles ?? skin; FreckleChance = freckleChance; SavedFreckles = savedFreckles;
        }
    }

    internal sealed class RecipeSamplingProgram
    {
        public static Vector2 SampleExpression(Vector2 center, float radius, RecipeRandom random)
        {
            if (radius <= Mathf.Epsilon) return center;
            float angle = random.Value("expression/angle") * Mathf.PI * 2f, distance = Mathf.Sqrt(random.Value("expression/distance")) * radius;
            return new Vector2(Mathf.Clamp(center.x + Mathf.Cos(angle) * distance, -1f, 1f), Mathf.Clamp(center.y + Mathf.Sin(angle) * distance, -1f, 1f));
        }
        public static float SampleMouth(float value, float radius, RecipeRandom random)
        {
            if (radius <= Mathf.Epsilon) return Mathf.Clamp01(value);
            float min = Mathf.Clamp01(value - radius), max = Mathf.Clamp01(value + radius);
            return max <= min ? min : random.Range("expression/mouth", min, max);
        }

        private readonly CompiledBodySampling _body;
        private readonly RecipeDto _prototype;
        private readonly RecipeDto _defaultArchetype;
        private readonly Dictionary<string, CompiledSamplingDefinition> _definitions;
        private readonly Dictionary<string, CompiledSamplingTranslation> _translations;
        private readonly Dictionary<string, List<IncomingConstraint>> _constraintOwners;
        private readonly Dictionary<string, List<CompiledSamplingTranslation>> _tieOwners;

        private readonly struct IncomingConstraint
        {
            public readonly CompiledSamplingTranslation Owner;
            public readonly int Partner;

            public IncomingConstraint(CompiledSamplingTranslation owner, int partner)
            {
                Owner = owner;
                Partner = partner;
            }
        }

        public RecipeSamplingProgram(CompiledBodySampling body)
        {
            _body = body.Copy();
            _prototype = Json.Deserialize<RecipeDto>(body.PrototypeJson);
            _prototype.ExpressionBlendShapes = body.PrototypeExpressions.ConvertAll(shape => shape.Copy());
            _defaultArchetype = Json.Deserialize<RecipeDto>(body.DefaultArchetypeJson);
            _defaultArchetype.ExpressionBlendShapes = body.DefaultArchetypeExpressions.ConvertAll(shape => shape.Copy());
            _definitions = _body.Definitions.ToDictionary(definition => definition.Id, StringComparer.Ordinal);
            _translations = new Dictionary<string, CompiledSamplingTranslation>(StringComparer.Ordinal);
            _constraintOwners = new Dictionary<string, List<IncomingConstraint>>(StringComparer.Ordinal);
            _tieOwners = new Dictionary<string, List<CompiledSamplingTranslation>>(StringComparer.Ordinal);
            foreach (var translation in _body.Translations)
            {
                if (!_translations.ContainsKey(translation.Positive)) _translations.Add(translation.Positive, translation);
                if (!string.IsNullOrEmpty(translation.Negative) && !_translations.ContainsKey(translation.Negative)) _translations.Add(translation.Negative, translation);
                if (translation.MaxSum >= 0)
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (int partner = 0; partner < translation.Partners.Count; partner++)
                    {
                        string name = translation.Partners[partner];
                        if (name == null || !seen.Add(name)) continue;
                        if (!_constraintOwners.TryGetValue(name, out var owners))
                        {
                            owners = new List<IncomingConstraint>();
                            _constraintOwners.Add(name, owners);
                        }
                        owners.Add(new IncomingConstraint(translation, partner));
                    }
                }
                foreach (string name in translation.TieSources.Distinct(StringComparer.Ordinal))
                {
                    if (name == null) continue;
                    if (!_tieOwners.TryGetValue(name, out var owners))
                    {
                        owners = new List<CompiledSamplingTranslation>();
                        _tieOwners.Add(name, owners);
                    }
                    owners.Add(translation);
                }
            }
        }

        public RecipeDto Sample(RecipeDto archetype, RecipeDto current, RecipeRandom random, RecipeSamplingMask mask, bool different)
        {
            var working = (current ?? _prototype).Copy();
            if (current == null && archetype != null) { working.BaseArchetypeId = archetype.Id; working.BaseArchetypeName = archetype.Name; }
            var run = new SamplingRun(this, working, archetype, random, different);
            run.Run(mask);
            KeepGlassesStyleWithItsGlasses(current, working, run);
            return working;
        }

        public RecipeDto Edit(RecipeDto archetype, RecipeDto current, RecipeRandom random, bool different, Action<SamplingRun> edit)
        {
            var working = current.Copy();
            var run = new SamplingRun(this, working, archetype, random, different);
            edit(run);
            KeepGlassesStyleWithItsGlasses(current, working, run);
            return working;
        }

        // The glasses style, like the hat style: rolling the accessories (or the glasses alone) rolls how far down the
        // nose the glasses sit, and accessories left alone keep it. A roll that ends with no glasses leaves no value, and
        // glasses changed by anything that did not roll the style (a constraint) go back to as made, so a later pair
        // never sits low with no one having set it.
        static void KeepGlassesStyleWithItsGlasses(RecipeDto before, RecipeDto after, SamplingRun run)
        {
            if (after.GlassesStyle == null || after.IsArchetype) return;
            bool reset = run.GlassesStyleRolled ? WornGlasses(after) != run.GlassesStyleRolledFor
                : before != null && WornGlasses(before) != WornGlasses(after);
            if (reset) after.GlassesStyle = null;
        }

        static string WornGlasses(RecipeDto recipe) =>
            recipe.Accessories?.Find(slot => slot.AccessoryType == AccessoryTypeEnum.Glasses)?.Available?.FirstOrDefault()?.DefinitionId;

        public ColorPresetDto SampleOptionColor(string definition, ColorPresetDto current, Categories category, RecipeDto archetype, RecipeRandom random, bool different)
        {
            var option = new OptionDto { DefinitionId = definition, Color = current.Copy() };
            new SamplingRun(this, _prototype.Copy(), archetype, random, different).RollOptionColor(option, category, archetype);
            return option.Color;
        }

        internal SkinDetailSettings SampleSkinDetails(SkinDetailSettings source, bool overridesBodyColor, RecipeRandom random) =>
            !SkinDetailFeature.Enabled ? default(SkinDetailSettings).Normalized()
                : (overridesBodyColor ? source : _defaultArchetype.SkinColor.Details).WithDefaultRanges().SampleSeeds(random);

        // Every random decision is keyed by what it decides (see RecipeRandom), never by draw order.
        internal sealed class SamplingRun
        {
            private readonly RecipeSamplingProgram _program;
            private readonly RecipeDto _working;
            private readonly RecipeDto _archetype;
            private readonly RecipeRandom _random;
            private readonly bool _different;
            private readonly List<BlendShapeDto> _expressions;
            private readonly Dictionary<RecipeDto, MorphIndex> _morphs = new Dictionary<RecipeDto, MorphIndex>();
            private readonly Dictionary<ColorPresetItemDto, string> _paletteIds = new Dictionary<ColorPresetItemDto, string>();
            private readonly Dictionary<int, string> _colorNumbers = new Dictionary<int, string>();
            private HashSet<string> _globalNames;
            private CompiledBodySampling Body => _program._body;

            // The tool's hat style mode: what the base archetype rolls with, and at Off every hat as made (RollHatStyle).
            public HatStyleMode HatStyleFallback { get; set; }
            // The same for the glasses style.
            public GlassesStyleMode GlassesStyleFallback { get; set; }
            // Whether this run rolled the glasses style (RollGlassesStyle), and for which glasses item.
            public bool GlassesStyleRolled { get; private set; }
            public string GlassesStyleRolledFor { get; private set; }

            public SamplingRun(RecipeSamplingProgram program, RecipeDto working, RecipeDto archetype, RecipeRandom random, bool different)
            {
                _program = program; _working = working; _archetype = archetype; _random = random; _different = different;
                _expressions = working.ExpressionBlendShapes;
            }

            public void Run(RecipeSamplingMask mask)
            {
                if (mask.Body) RollBody();
                if (mask.Face) RollFace();
                if (mask.Clothing) RollClothing(mask.FullOutfitChance);
                if (mask.Hair) RollHair();
                if (mask.HairColor) RollHairColor();
                bool savedFreckles = mask.SavedFreckles && _archetype != null && !_archetype.IsArchetype && !_working.IsArchetype;
                bool freckles = mask.Freckles && SkinDetailFeature.Enabled && !_working.IsArchetype && !savedFreckles;
                bool legacyFreckles = SkinDetailFeature.Enabled && !_working.IsArchetype && HasLegacyFreckles(_archetype);
                var before = _working.SkinColor.Details;
                if (mask.Skin)
                {
                    _working.SkinSamplingSeed = _random.Seed;
                    RollSkin(ColorCategory.Skin, _archetype);
                    var details = _archetype != null
                        ? _program.SampleSkinDetails(_archetype.SkinColor.Details, Overrides(_archetype, Categories.Body, true), _random)
                        : SkinDetailFeature.Enabled ? _working.SkinColor.Details.SampleSeeds(_random) : _working.SkinColor.Details;
                    // The old freckle texture RollSkin just picked from the archetype's list, as in 1.3.0 (RollLegacyFreckles).
                    if (legacyFreckles) details = details.WithFrecklesFrom(_archetype.SkinColor.Details.Normalized());
                    // Freckles left out of this roll stay as they were.
                    if (SkinDetailFeature.Enabled && !freckles && !_working.IsArchetype && !before.Equals(default(SkinDetailSettings)))
                        details = details.WithFrecklesFrom(before.Normalized());
                    if (SkinDetailFeature.Enabled && savedFreckles && !legacyFreckles)
                        details = details.WithFrecklesFrom(FrecklesAsSaved(_archetype.SkinColor.Details, _archetype.SkinColor.UsedTextures));
                    if (details.FreckleMode == FreckleMode.Procedural)
                    {
                        _working.SkinColor.UsedTextures = new List<int> { 0 };
                    }
                    _working.SkinColor.Details = details;
                }
                if (freckles)
                {
                    if (!legacyFreckles) RollFreckles(mask.FreckleChance);
                    else if (!mask.Skin) RollLegacyFreckles();
                }
                if (mask.Accessories) { HatStyleFallback = mask.HatStyle; GlassesStyleFallback = mask.GlassesStyle; RollAccessories(mask.AccessoryChance); }
                if (mask.ClothingColors) RollClothingColors();
                if (!_working.IsArchetype) EnforceConstraints();
            }

            private static SkinDetailSettings FrecklesAsSaved(SkinDetailSettings details, List<int> usedTextures)
            {
                if (details.FreckleMode == FreckleMode.Procedural) return details.Normalized();
                var upgraded = SkinDetailSettings.Default;
                upgraded.Freckles = SkinDetailSettings.LegacyFreckleShare(details, usedTextures) > 0f ? 1f : 0f;
                return upgraded.Normalized();
            }

            // An archetype saved before the freckle controls (1.3.0 and earlier) with the old freckle texture in its list,
            // typically saved from a character with the Freckles checkbox on: its characters keep getting that texture,
            // picked from the list as in 1.3.0 (RollSkin, the same "skin/texture" key, so the same seeds give the same
            // people), instead of the freckle chance and looks. Once its freckle settings are changed in the creator
            // (CharacterRecipeSO.UpgradeLegacyFreckles) it has procedural freckles and follows the chance like any other.
            private bool HasLegacyFreckles(RecipeDto archetype) => archetype != null && archetype.SkinColor != null
                && Overrides(archetype, Categories.Body, true)
                && SkinDetailSettings.LegacyFreckleShare(archetype.SkinColor.Details, archetype.SkinColor.UsedTextures) > 0f;

            // Freckles rolled on their own (the skin colour left as it is) for an archetype with the old freckle texture.
            public void RollLegacyFreckles()
            {
                var current = _working.SkinColor.Details.Equals(default(SkinDetailSettings)) ? default(SkinDetailSettings).Normalized() : _working.SkinColor.Details.Normalized();
                _working.SkinColor.Details = current.WithFrecklesFrom(_archetype.SkinColor.Details.Normalized());
                _working.SkinColor.UsedTextures = new List<int> { _random.Pick("skin/texture", _archetype.SkinColor.UsedTextures, used => used.ToString(CultureInfo.InvariantCulture)) };
            }

            // Freckles on or off by the chance (the archetype's own, else the caller's, else the default), more likely on
            // red hair and light skin. Either way the character gets a freckle look: on, it shows; off, it waits under the
            // character's freckle switch. An archetype with its own freckle amount range (set in the Archetype Designer)
            // is rolled in its ranges; otherwise the look is one of FreckleLooks. The archetype's painting is kept.
            public void RollFreckles(float fallbackChance = -1f)
            {
                var owner = _archetype != null && Overrides(_archetype, Categories.Body, true) ? _archetype : _program._defaultArchetype;
                var source = owner != null && owner.SkinColor != null ? owner.SkinColor.Details : default;
                var own = source.Normalized();
                float chance = own.HasFreckleChance ? own.FreckleChance : fallbackChance >= 0f ? fallbackChance : SkinDetailSettings.DefaultFreckleChance;
                // An archetype that takes its skin from the base archetype but has a Freckle chance of 0 of its own (one saved
                // before 1.4.0 without freckles, RecipeSerializer.ReadFreckleChance) gives no freckles, as it did then.
                if (owner != _archetype && _archetype?.SkinColor != null && _archetype.SkinColor.Details.HasFreckleChance && _archetype.SkinColor.Details.FreckleChance <= 0f) chance = 0f;
                var colouring = FreckleLooks.Colouring.Of(_working);
                bool on = _random.Value("skin/details/freckles/on") < FreckleLooks.ChanceFor(chance, colouring);
                var current = _working.SkinColor.Details.Equals(default(SkinDetailSettings)) ? SkinDetailSettings.Default : _working.SkinColor.Details.Normalized();
                current.FreckleMode = FreckleMode.Procedural;
                bool ranged = own.HasUpperBounds && own.GetUpperBounds().Freckles > 0f;
                var rolled = ranged ? current.WithFrecklesFrom(_program.SampleSkinDetails(source, true, _random))
                    : FreckleLooks.Roll(current, key => _random.Value("skin/details/freckles/look/" + key), colouring, out _);
                rolled.FrecklePaint = own.FrecklePaint;
                rolled.FreckleSource = own.FrecklePaint != null ? own.FreckleSource : FreckleSource.Both;
                rolled.FrecklesOff = !on;
                rolled.HasFreckleChance = false;
                rolled.FreckleChance = 0f;
                _working.SkinColor.Details = rolled.Normalized();
                _working.SkinColor.UsedTextures = new List<int> { 0 };
            }

            private RecipeDto Effective(RecipeDto source, Categories category, bool color = false) => source != null && !Overrides(source, category, color) ? _program._defaultArchetype : source;
            private static bool Overrides(RecipeDto source, Categories category, bool color = false)
            {
                var entry = source.Overrides.Find(item => item.Category == category);
                return entry == null || (color ? entry.ColorOverride : entry.Override);
            }

            public void RollBody()
            {
                float radius = _archetype != null ? _archetype.ExpressionRadius : 0f;
                var point = _archetype != null ? new Vector2(_archetype.ExpressionPositionX, _archetype.ExpressionPositionY) : Vector2.zero;
                point = SampleExpression(point, radius, _random);
                _working.ExpressionPositionX = point.x; _working.ExpressionPositionY = point.y; _working.ExpressionRadius = 0f;
                float mouth = _archetype != null ? _archetype.MouthOpen : 1f;
                _working.MouthOpen = SampleMouth(mouth, radius, _random);
                var source = Effective(_archetype, Categories.Body);
                foreach (var morph in _working.GlobalBlendShapes) RollMorph(morph.Name, source);
                foreach (var slot in _working.Slots.Where(slot => slot.Slot != Slots.Head)) RollNonGlobal(slot.BlendShapes, source);
                foreach (var accessory in _working.Accessories)
                    if (accessory.AccessoryType != AccessoryTypeEnum.Earring && accessory.AccessoryType != AccessoryTypeEnum.Glasses && accessory.AccessoryType != AccessoryTypeEnum.Hat) RollNonGlobal(accessory.BlendShapes, source);
                foreach (var name in new[] { "Height", "HeadSize", "ShoulderSize" })
                {
                    RollHeight(name, source);
                }
            }

            public void RollHeight(string name) => RollHeight(name, _archetype);
            private void RollHeight(string name, RecipeDto source)
            {
                if (!_program._translations.TryGetValue(name, out var translation)) return;
                var range = source == null ? new RangeDto { Min = translation.Min, Max = translation.Max } : HeightRange(source.Height, name);
                float value = RollRange("height/" + name, range.Min, range.Max, HeightRange(_working.Height, name).Min);
                if (name == "Height") _working.Height.Height = Fixed(value);
                else if (name == "HeadSize") _working.Height.HeadSize = Fixed(value);
                else _working.Height.Shoulders = Fixed(value);
                var head = _program._translations["HeadSize"];
                _working.Height.HeadSize = Fixed(Mathf.Lerp(head.Min, head.Max, (_working.Height.Height.Min + .2f) / .4f));
            }

            public void RollFace()
            {
                var source = Effective(_archetype, Categories.Face);
                foreach (var morph in Slot(Slots.Head).BlendShapes) RollMorph(morph.Name, source);
                foreach (var accessory in _working.Accessories)
                    if (accessory.AccessoryType != AccessoryTypeEnum.Backpack && accessory.AccessoryType != AccessoryTypeEnum.Neck && accessory.AccessoryType != AccessoryTypeEnum.Wrist) RollNonGlobal(accessory.BlendShapes, source);
                RollSkin(ColorCategory.Lips, source); RollSkin(ColorCategory.Pupils, source);
                RollEye(source);
            }

            public void RollEye() => RollEye(_archetype);
            private void RollEye(RecipeDto source)
            {
                string[] names = { "IrisRadius", "IrisSoftness", "IrisDepth", "IrisDetail", "IrisDetailDensity", "PupilRadius", "PupilSoftness", "SpecRadius", "SpecSoftness", "ShadowRadius", "ShadowOffset", "ShadowSoftness", "ShadowLightness" };
                foreach (string name in names) RollEyeField(name, source);
            }

            public void RollEyeField(string name) => RollEyeField(name, _archetype);
            private void RollEyeField(string name, RecipeDto source)
            {
                _program._translations.TryGetValue(name, out var translation);
                var input = EyeRange(source?.EyeColor, name);
                var output = EyeRange(_working.EyeColor, name);
                float min = input?.Min ?? translation?.Min ?? 0f;
                float max = input?.Max ?? translation?.Max ?? 1f;
                output.Min = output.Max = RollRange("eye/" + name, min, max, output.Min);
            }

            private void RollNonGlobal(List<BlendShapeDto> morphs, RecipeDto source)
            {
                _globalNames ??= new HashSet<string>(_working.GlobalBlendShapes.Select(morph => morph.Name), StringComparer.Ordinal);
                foreach (var morph in morphs) if (!_globalNames.Contains(morph.Name)) RollMorph(morph.Name, source);
            }

            private BlendShapeDto Morph(string name, RecipeDto source)
            {
                if (source == null) return null;
                if (!_morphs.TryGetValue(source, out var morphs))
                {
                    morphs = new MorphIndex(source);
                    _morphs.Add(source, morphs);
                }
                return morphs.Find(name);
            }

            private sealed class MorphIndex
            {
                private readonly Dictionary<string, BlendShapeDto> _named = new Dictionary<string, BlendShapeDto>(StringComparer.Ordinal);
                private BlendShapeDto _unnamed;

                public MorphIndex(RecipeDto recipe)
                {
                    Add(recipe.GlobalBlendShapes);
                    Add(recipe.ExpressionBlendShapes);
                    foreach (var slot in recipe.Slots) Add(slot.BlendShapes);
                }

                private void Add(List<BlendShapeDto> morphs)
                {
                    foreach (var morph in morphs)
                        if (morph.Name == null) _unnamed ??= morph;
                        else if (!_named.ContainsKey(morph.Name)) _named.Add(morph.Name, morph);
                }

                public BlendShapeDto Find(string name) => name == null ? _unnamed : _named.TryGetValue(name, out var morph) ? morph : null;
            }

            public void RollMorph(string name) => RollMorph(name, _archetype);
            private void RollMorph(string name, RecipeDto source)
            {
                if (!_program._translations.TryGetValue(name, out var translation)) return;
                string key = "morph/" + translation.Positive;
                float min = string.IsNullOrEmpty(translation.Negative) ? translation.Min : -translation.NegativeMax, max = translation.Max;
                var positive = Morph(translation.Positive, source); var negative = Morph(translation.Negative, source);
                float value;
                if (_different)
                {
                    if (source != null)
                    {
                        min = positive == null ? 0 : negative == null ? positive.Min : negative.Max > 0 ? -negative.Max : positive.Min;
                        max = positive == null ? 0 : negative == null || positive.Max > 0 ? positive.Max : negative.Max > 0 ? -negative.Min : 0;
                        if (positive != null && negative != null && negative.Max <= 0 && positive.Max <= 0) min = max = 0;
                    }
                    var currentPositive = Morph(translation.Positive, _working);
                    var currentNegative = Morph(translation.Negative, _working);
                    float current = string.IsNullOrEmpty(translation.Negative) ? currentPositive?.Min ?? 0f
                        : currentNegative != null && currentNegative.Max > 0f ? -currentNegative.Max : currentPositive?.Max ?? 0f;
                    value = RollRange(key, min, max, current);
                }
                else if (source == null) value = _random.Range(key, min, max);
                else if (positive == null) value = 0;
                else if (negative == null) value = _random.Range(key, positive.Min, positive.Max);
                else value = negative.Max > 0 && positive.Max > 0 ? _random.Range(key, -negative.Max, positive.Max)
                    : negative.Max > 0 ? _random.Range(key, -negative.Max, -negative.Min)
                    : positive.Max > 0 ? _random.Range(key, positive.Min, positive.Max) : 0;
                SetSigned(translation.Positive, value);
            }

            public void RollClothing(float fullChance = .25f)
            {
                var source = Effective(_archetype, Categories.Clothing);
                foreach (var slot in _working.Slots)
                {
                    var category = Category(slot.Slot);
                    if (category == Categories.Hair || category == Categories.Accesories) continue;
                    RollOutfit(slot.Slot, Randomizer.RandomizeSlotMode.RandomizeAll, false, source != null && Overrides(source, category) ? source : null);
                }
                Overlap(fullChance);
                if (source == null && Empty(Slot(Slots.Top_Bottom)) && (Empty(Slot(Slots.Top)) || Empty(Slot(Slots.Bottom))))
                {
                    var full = Body.Slots.Find(slot => slot.Slot == Slots.Top_Bottom).Main.Where(id => !_program._definitions[id].Empty).ToList();
                    var top = Body.Slots.Find(slot => slot.Slot == Slots.Top).Main.Where(id => !_program._definitions[id].Empty).ToList();
                    var bottom = Body.Slots.Find(slot => slot.Slot == Slots.Bottom).Main.Where(id => !_program._definitions[id].Empty).ToList();
                    if (full.Count > 0 && (top.Count == 0 || bottom.Count == 0 || _random.Value("outfit/full") < fullChance))
                    { SetGenericSlot(Slot(Slots.Top_Bottom), full); SetEmpty(Slot(Slots.Top)); SetEmpty(Slot(Slots.Bottom)); }
                    else if (top.Count > 0 && bottom.Count > 0)
                    { SetGenericSlot(Slot(Slots.Top), top); SetGenericSlot(Slot(Slots.Bottom), bottom); SetEmpty(Slot(Slots.Top_Bottom)); }
                }
            }

            public void RollHair(bool main = true, bool support = true)
            {
                var head = Slot(Slots.Head); var source = Effective(_archetype, Categories.Hair);
                string previousSupport = head.Supporting.FirstOrDefault()?.DefinitionId;
                if (main) RollSlot(head, source, false);
                if (Body.UsesBangs)
                {
                    if (!main) return;
                    head.Supporting.Clear();
                    var hair = _program._definitions[head.Available[0].DefinitionId];
                    if (hair.CompatibleBangs.Count > 0)
                    {
                        RollSlot(head, source, true, hair, previousSupport);
                    }
                }
                else if (support) RollSlot(head, Effective(_archetype, Categories.FacialHair), true);
            }

            public void RollOutfit(Slots slot, Randomizer.RandomizeSlotMode mode, bool resolveOverlap)
                => RollOutfit(slot, mode, resolveOverlap, _archetype);
            private void RollOutfit(Slots slot, Randomizer.RandomizeSlotMode mode, bool resolveOverlap, RecipeDto source)
            {
                if (resolveOverlap && (slot == Slots.Top_Bottom || (slot == Slots.Top || slot == Slots.Bottom) && !Empty(Slot(Slots.Top_Bottom))))
                {
                    RollOutfit(Slots.Top, mode, false, source); RollOutfit(Slots.Bottom, mode, false, source); RollOutfit(Slots.Top_Bottom, mode, false, source);
                    Overlap(.25f);
                    return;
                }
                var target = Slot(slot);
                if (mode != Randomizer.RandomizeSlotMode.RandomizeSupport) RollSlot(target, source, false);
                if (slot != Slots.Head && mode != Randomizer.RandomizeSlotMode.RandomizeSupport || mode == Randomizer.RandomizeSlotMode.RandomizeSlots) return;
                string current = target.Supporting.FirstOrDefault()?.DefinitionId;
                target.Supporting.Clear();
                var hair = _program._definitions[target.Available[0].DefinitionId];
                if (!Body.UsesBangs || hair.CompatibleBangs.Count > 0) RollSlot(target, source, true, hair, current);
            }

            private void RollSlot(SlotDto slot, RecipeDto source, bool supporting, CompiledSamplingDefinition hair = null, string previous = null)
            {
                var settings = Body.Slots.Find(item => item.Slot == slot.Slot);
                var destination = supporting ? slot.Supporting : slot.Available;
                string current = previous ?? (destination.Count > 0 ? destination[0].DefinitionId : null);
                destination.Clear();
                var sourceSlot = source != null ? source.Slots.Find(item => item.Slot == slot.Slot) : null;
                var options = sourceSlot == null ? null : supporting ? sourceSlot.Supporting : sourceSlot.Available;
                var candidates = source != null ? options ?? new List<OptionDto>() : (supporting ? settings.Support : settings.Main).Select(id => new OptionDto { DefinitionId = id }).ToList();
                bool bang = supporting && Body.UsesBangs && slot.Slot == Slots.Head;
                if (bang)
                {
                    candidates = candidates.Where(option => (option.DefinitionId == settings.EmptySupport || hair != null && hair.CompatibleBangs.Contains(option.DefinitionId)) && Compatible(option.DefinitionId)).ToList();
                    if (candidates.Count == 0) candidates.Add(new OptionDto { DefinitionId = settings.EmptySupport });
                }
                else
                {
                    var compatible = candidates.Where(option => Compatible(option.DefinitionId)).ToList();
                    if (compatible.Count > 0) candidates = compatible;
                }
                string selected = PickDifferent(key => PickOptions(candidates, bang || source != null, bang, key), "slot/" + slot.Slot + (supporting ? "/support" : "/item"), current);
                selected ??= supporting ? settings.EmptySupport : settings.Empty;
                var definition = _program._definitions[selected];
                if (!supporting && slot.Slot == Slots.Head && !string.IsNullOrEmpty(definition.TopLevelHairId)) selected = definition.TopLevelHairId;
                var option = new OptionDto { DefinitionId = selected };
                RollOptionColor(option, settings.Category, source);
                destination.Add(option);
            }

            private string PickOptions(List<OptionDto> options, bool weighted, bool bang, string key)
            {
                if (options.Count == 0) return null;
                if (!weighted) return _random.Pick(key, options, OptionId).DefinitionId;
                if (options.Sum(option => option.Weight) <= 0) return bang ? _random.Pick(key, options, OptionId).DefinitionId : options[0].DefinitionId;
                return _random.Pick(key, options, OptionId, option => option.Weight).DefinitionId;
            }
            private static string OptionId(OptionDto option) => option.DefinitionId;

            private bool Compatible(string candidate)
            {
                if (candidate == null || !_program._definitions.TryGetValue(candidate, out var definition)) return true;
                foreach (var slot in _working.Slots)
                {
                    if (!Compatible(definition, slot.Available) || !Compatible(definition, slot.Supporting)) return false;
                }
                foreach (var slot in _working.Accessories)
                    if (!Compatible(definition, slot.Available)) return false;
                return true;
            }

            private bool Compatible(CompiledSamplingDefinition definition, List<OptionDto> equipped)
            {
                foreach (var option in equipped)
                {
                    if (option.DefinitionId == definition.Id || !_program._definitions.TryGetValue(option.DefinitionId, out var other)) continue;
                    if (definition.Incompatible.Contains(other.Id) || other.Incompatible.Contains(definition.Id)) return false;
                }
                return true;
            }

            public void RollAccessories(float chance = .7f)
            {
                var source = Effective(_archetype, Categories.Accesories);
                foreach (var slot in _working.Accessories)
                {
                    var settings = Body.Accessories.Find(item => item.Type == slot.AccessoryType);
                    if (source == null && _random.Value("accessory/" + slot.AccessoryType + "/present") > chance) { slot.Available = new List<OptionDto> { new OptionDto { DefinitionId = settings.Empty } }; continue; }
                    RollAccessory(slot, source);
                }
                RollSlot(Slot(Slots.Hands), source, false);
                // Rolled accessories come with a newly rolled hat style and glasses style, wherever the roll starts (a
                // whole Randomize, the accessories' dice, a character from an archetype).
                RollHatStyle();
                RollGlassesStyle();
            }

            public void RollAccessory(AccessoryTypeEnum type)
            {
                RollAccessory(_working.Accessories.Find(slot => slot.AccessoryType == type), _archetype);
                // A new hat may be a different kind (a cap, headphones): its style is rolled for it. New glasses the same.
                if (type == AccessoryTypeEnum.Hat) RollHatStyle();
                if (type == AccessoryTypeEnum.Glasses) RollGlassesStyle();
            }

            // How far down the nose the glasses sit: as made, or (Random) for a share of the wearers a value in a range,
            // as the archetype's GlassesStyle rule or the caller's mode says (GlassesStyleSettings.Roll). Every draw is
            // keyed under "glassesstyle/", so this leaves every other roll of a seeded character as it was.
            public void RollGlassesStyle()
            {
                if (_working.IsArchetype) return;
                var source = Effective(_archetype, Categories.Accesories)?.GlassesStyle;
                var rules = source != null ? GlassesStyleSettings.FromDto(source) : null;
                var option = _working.Accessories.Find(slot => slot.AccessoryType == AccessoryTypeEnum.Glasses)?.Available.FirstOrDefault();
                string glasses = option != null ? DefinitionId(option) : null;
                bool wears = glasses != null && _program._definitions.TryGetValue(glasses, out var definition) && !definition.Empty;
                float down = wears ? GlassesStyleSettings.Roll(rules, GlassesStyleFallback, _random) : 0f;
                _working.GlassesStyle = down == 0f ? null : new GlassesStyleDto { Down = down };
                GlassesStyleRolled = true;
                GlassesStyleRolledFor = WornGlasses(_working);
            }

            // The hat style: off, any style inside the hat's limits, or a wearer personality picked by weight. Every
            // draw is keyed under "hatstyle/", so adding this left every other roll of a seeded character as it was.
            // onlyPersonality: wear it that way (the creator's personality chips), whatever the mode says.
            // clicked: the person rolled it (a dice, a chip): Off does not stop it.
            // Who decides: the tool's setting (HatStyleFallback: the spawner's, the spawn request's, the Paint Tool's or the
            // creator's Random hats switch) is a master switch at Off: every hat as made. Otherwise a named archetype
            // decides by its own rule (HatPersonalities.ArchetypeRule; no rule gives the mild mix), and the built-in base
            // archetype (plain Randomize, a spawner without a named archetype) follows the tool, as before.
            public void RollHatStyle(string onlyPersonality = null, bool clicked = false)
            {
                if (_working.IsArchetype) return;
                var archetype = Effective(_archetype, Categories.Accesories);
                var source = archetype?.HatStyle;
                var rules = source != null ? HatStyleSettings.FromDto(source) : null;
                HatStyleMode mode;
                if (HatStyleFallback == HatStyleMode.Off) mode = HatStyleMode.Off;
                else if (archetype == null || IsBaseArchetype(archetype))
                {
                    mode = rules != null && rules.Mode != HatStyleMode.Default ? rules.Mode : HatStyleFallback;
                    if (mode == HatStyleMode.Default) mode = HatStyleMode.Personalities;
                }
                else
                {
                    var rule = HatPersonalities.ArchetypeRule(rules);
                    mode = rule.Mode;
                    rules = new HatStyleSettings { Mode = rule.Mode, Personalities = rule.Personalities };
                }
                // A roll the person clicked always gives a style: at Off it rolls the personalities.
                if (clicked && mode == HatStyleMode.Off) { mode = HatStyleMode.Personalities; rules = null; }
                var hatOption = _working.Accessories.Find(slot => slot.AccessoryType == AccessoryTypeEnum.Hat)?.Available.FirstOrDefault();
                string hat = hatOption != null ? DefinitionId(hatOption) : null;
                bool wearsHat = hat != null && _program._definitions.TryGetValue(hat, out var hatDefinition) && !hatDefinition.Empty;
                var profile = HatProfiles.For(wearsHat ? hat : null);
                var current = HatStyleSettings.FromDto(_working.HatStyle);
                var personality = HatPersonalities.Find(onlyPersonality);
                // No hat, no style: a hat put on later starts as it was made.
                if (!wearsHat) { current.Style = default; current.Personality = ""; }
                else if (personality == null && mode == HatStyleMode.Off) { current.Style = default; current.Personality = ""; }
                else if (personality == null && mode == HatStyleMode.PureRandom) { current.Style = HatPersonalities.RollAny(profile, _random); current.Personality = HatPersonalities.RandomId; }
                else
                {
                    if (personality == null)
                    {
                        var candidates = HatPersonalities.Candidates(rules, wearsHat ? profile.Kind : HatKind.Other);
                        string id = PickDifferent(key => _random.Pick(key, candidates, candidate => candidate.Personality.Id, candidate => candidate.Weight).Personality.Id,
                            "hatstyle/personality", string.IsNullOrEmpty(current.Personality) ? null : current.Personality);
                        personality = HatPersonalities.Find(id);
                    }
                    current.Style = HatPersonalities.Roll(personality, profile, _random);
                    current.Personality = personality.Id;
                }
                _working.HatStyle = current.ToDto();
            }

            // The body's built-in base archetype (Data/Default Recipes, "... Base Archetype"): what plain Randomize and a
            // spawner without a named archetype roll from.
            private bool IsBaseArchetype(RecipeDto archetype) => ReferenceEquals(archetype, _program._defaultArchetype)
                || (!string.IsNullOrEmpty(archetype.Id) && archetype.Id == _program._defaultArchetype.Id);

            private void RollAccessory(SlotDto slot, RecipeDto source)
            {
                    var settings = Body.Accessories.Find(item => item.Type == slot.AccessoryType);
                    string current = slot.Available.FirstOrDefault()?.DefinitionId;
                    var candidates = source?.Accessories.Find(item => item.AccessoryType == slot.AccessoryType)?.Available;
                    if (candidates != null)
                    {
                        var filtered = candidates.Where(option => Compatible(option.DefinitionId)).ToList();
                        if (filtered.Count > 0) candidates = filtered;
                    }
                    List<OptionDto> pool = null;
                    string Pick(string key)
                    {
                        if (candidates != null)
                        {
                            string result = PickOptions(candidates, true, false, key);
                            if (result != null) return result;
                        }
                        if (pool == null)
                        {
                            pool = settings.Choices.Select(id => new OptionDto { DefinitionId = id }).ToList();
                            var compatible = pool.Where(option => Compatible(option.DefinitionId)).ToList();
                            if (compatible.Count > 0) pool = compatible;
                        }
                        return PickOptions(pool, false, false, key);
                    }
                    string selected = PickDifferent(Pick, "accessory/" + slot.AccessoryType + "/item", current);
                    if (selected == null) return;
                    var option = new OptionDto { DefinitionId = selected };
                    slot.Available = new List<OptionDto> { option };
                    RollOptionColor(option, Categories.Accesories, source);
            }

            public void RollOptionColor(OptionDto option, Categories category, RecipeDto source)
            {
                var definition = _program._definitions[DefinitionId(option)];
                source = Effective(source, category, true);
                var pool = source == null ? null : definition.AccessoryType != AccessoryTypeEnum.None
                    ? source.Accessories.Find(slot => slot.AccessoryType == definition.AccessoryType)?.Available
                    : definition.Supporting ? source.Slots.Find(slot => slot.Slot == definition.Slot)?.Supporting : source.Slots.Find(slot => slot.Slot == definition.Slot)?.Available;
                var configured = pool?.LastOrDefault(item => DefinitionId(item) == definition.Id);
                // An item with no palettes of its own still takes the archetype's colors for it.
                if (definition.Palettes.Count == 0 && (configured?.Color?.Presets == null || configured.Color.Presets.Count == 0)) return;
                ColorPresetItemDto Pick(string key) => PickPalette(configured?.Color?.Presets, key) ?? ToPreset(_random.Pick(key, definition.Palettes, palette => palette.Id));
                string colorKey = definition.AccessoryType != AccessoryTypeEnum.None
                    ? "accessory/" + definition.AccessoryType + "/item/" + definition.Id + "/color"
                    : "slot/" + definition.Slot + (definition.Supporting ? "/support/" : "/item/") + definition.Id + "/color";
                var chosen = PickDifferent(Pick, colorKey, option.Color?.Presets.FirstOrDefault(), EqualPalette);
                option.Color = new ColorPresetDto { Presets = chosen.Colors.Count == 0 ? new List<ColorPresetItemDto>() : new List<ColorPresetItemDto> { Remap(chosen, definition.TintChannels) } };
            }

            public void RollClothingColors()
            {
                var source = Effective(_archetype, Categories.Clothing, true);
                foreach (var slot in _working.Slots) RollSlotColors(slot, source);
                foreach (var slot in _working.Accessories) RollSlotColors(slot, source);
            }
            public void RollSlotColors(Slots slot) => RollSlotColors(Slot(slot), _archetype);
            public void RollSlotColors(AccessoryTypeEnum type) => RollSlotColors(_working.Accessories.Find(slot => slot.AccessoryType == type), _archetype);
            private void RollSlotColors(SlotDto slot, RecipeDto source)
            {
                var category = slot.AccessoryType == AccessoryTypeEnum.None ? Category(slot.Slot) : Categories.Accesories;
                foreach (var option in slot.Available) RollOptionColor(option, category, source);
                foreach (var option in slot.Supporting) RollOptionColor(option, category, source);
            }

            public void RollHairColor() => RollCategoryColor(Slots.Head);
            public void RollCategoryColor(Slots slot)
            {
                var head = Slot(slot);
                if (head == null) return;
                var source = Effective(_archetype, Category(slot), true);
                var palettes = slot == Slots.Head ? Body.Skin.Find(pool => pool.Category == ColorCategory.Hair).Palettes
                    : _program._definitions[head.Available[0].DefinitionId].Palettes;
                var configured = source?.Slots.Find(item => item.Slot == slot)?.CategoryWideColor;
                ColorPresetItemDto Pick(string key) => PickPalette(source != null && configured == null
                    ? new List<ColorPresetItemDto> { new ColorPresetItemDto { Colors = new List<ColorChannelDto> { new ColorChannelDto { Color = new ColorDto { R = 1f, G = 1f, B = 1f, A = 1f } } } } }
                    : configured?.Presets, key)
                    ?? (palettes.Count > 0 ? ToPreset(_random.Pick(key, palettes, palette => palette.Id)) : null);
                var chosen = PickDifferent(Pick, "category/" + slot + "/color", head.CategoryWideColor?.Presets.FirstOrDefault(), EqualPalette);
                if (chosen == null) return;
                head.CategoryWideColor = new ColorPresetDto { Presets = chosen.Colors.Count == 0 ? new List<ColorPresetItemDto>() : new List<ColorPresetItemDto> { Remap(chosen, new List<int> { 0, 1, 2, 3 }) } };
                if (slot != Slots.Head) return;
                if (chosen.Colors.Count == 0) { _working.SkinColor.Colors.RemoveAll(item => item.Type == ColorCategory.Eyebrow); return; }
                var eyebrow = chosen.Colors[0].Color.Copy();
                eyebrow.R *= Body.EyebrowOffset.r; eyebrow.G *= Body.EyebrowOffset.g; eyebrow.B *= Body.EyebrowOffset.b; eyebrow.A *= Body.EyebrowOffset.a;
                SetSkin(ColorCategory.Eyebrow, eyebrow, chosen.Weight);
            }

            public void RollSkin(ColorCategory category) => RollSkin(category, _archetype);
            private void RollSkin(ColorCategory category, RecipeDto source)
            {
                if (source != null && (category == ColorCategory.Skin && !Overrides(source, Categories.Body, true)
                    || category == ColorCategory.Lips && !Overrides(source, Categories.Mouth, true)
                    || category == ColorCategory.Pupils && !Overrides(source, Categories.Eyes, true))) source = null;
                var old = _working.SkinColor.Colors.Find(color => color.Type == category);
                var configured = source?.SkinColor.Colors.Where(color => color.Type == category).Select(color => new ColorPresetItemDto { Weight = color.Weight,
                    Colors = new List<ColorChannelDto> { new ColorChannelDto { Color = color.Color.Copy() } } }).ToList();
                ColorPresetItemDto Pick(string key)
                {
                    var chosen = PickPalette(configured, key);
                    if (chosen != null) return chosen;
                    var pool = Body.Skin.Find(item => item.Category == category).Palettes;
                    return ToPreset(_random.Pick(key, pool, palette => palette.Id));
                }
                var current = old == null ? null : new ColorPresetItemDto { Colors = new List<ColorChannelDto> { new ColorChannelDto { Color = old.Color } } };
                var selected = PickDifferent(Pick, "skin/" + category, current, EqualPalette);
                _working.SkinColor.Colors.RemoveAll(item => item.Type == category);
                if (selected.Colors.Count > 0) SetSkin(category, selected.Colors[0].Color.Copy(), selected.Weight);
                if (category == ColorCategory.Skin)
                {
                    int previous = _working.SkinColor.UsedTextures.FirstOrDefault();
                    int texture = _different ? previous == 0 ? 1 : 0 : source != null ? source.SkinColor.UsedTextures.Count == 0 ? 0
                        : _random.Pick("skin/texture", source.SkinColor.UsedTextures, used => used.ToString(CultureInfo.InvariantCulture))
                        : _random.Value("skin/texture") > .5f ? 1 : 0;
                    _working.SkinColor.UsedTextures = new List<int> { texture };
                }
            }

            private void SetSkin(ColorCategory category, ColorDto color, float weight)
            {
                _working.SkinColor.Colors.RemoveAll(item => item.Type == category);
                _working.SkinColor.Colors.Add(new SkinColorEntryDto { Type = category, Color = color, Weight = weight });
            }

            private ColorPresetItemDto PickPalette(List<ColorPresetItemDto> pool, string key)
            {
                if (pool == null || pool.Count == 0) return null;
                var picked = pool.Sum(palette => palette.Weight) <= 0
                    ? _random.Pick(key, pool, PresetId)
                    : _random.Pick(key, pool, PresetId, palette => palette.Weight);
                return picked.Copy();
            }
            private string PresetId(ColorPresetItemDto preset)
            {
                if (!_paletteIds.TryGetValue(preset, out string id))
                {
                    id = RecipeRandom.ColorsId(preset.Colors.Select(channel => channel.Color), _colorNumbers);
                    _paletteIds.Add(preset, id);
                }
                return id;
            }

            // Retries in "different from current" mode use their own keys, so they stay order-independent too.
            private T PickDifferent<T>(Func<string, T> pick, string key, T current, Func<T, T, bool> equal) where T : class
            {
                var result = pick(key);
                if (_different && current != null) for (int attempt = 0; attempt < 8 && result != null && equal(result, current); attempt++) result = pick(key + "/retry/" + attempt);
                return result;
            }
            private string PickDifferent(Func<string, string> pick, string key, string current) => PickDifferent(pick, key, current, (left, right) => left == right);
            private static bool EqualPalette(ColorPresetItemDto left, ColorPresetItemDto right)
            {
                if (right.Colors.Count == 0) return false;
                for (int index = 0; index < left.Colors.Count && index < right.Colors.Count; index++)
                {
                    var a = left.Colors[index].Color; var b = right.Colors[index].Color;
                    if (new Color(a.R, a.G, a.B, a.A) != new Color(b.R, b.G, b.B, b.A)) return false;
                }
                return true;
            }

            private float RollRange(string key, float min, float max, float current)
            {
                if (!_different) return _random.Range(key, min, max);
                if (max <= min) return min;
                current = Mathf.Clamp(current, min, max);
                float distance = (max - min) * .5f, low = current - distance, high = current + distance;
                if (low > min && high < max) return _random.Value(key + "/side") < (low - min) / (low - min + max - high) ? _random.Range(key, min, low) : _random.Range(key, high, max);
                if (low > min) return _random.Range(key, min, low);
                if (high < max) return _random.Range(key, high, max);
                return current - min > max - current ? min : max;
            }

            public void Overlap(float chance)
            {
                if ((Empty(Slot(Slots.Top)) && Empty(Slot(Slots.Bottom))) || Empty(Slot(Slots.Top_Bottom))) return;
                if (_random.Value("outfit/overlap") < chance) { SetEmpty(Slot(Slots.Top)); SetEmpty(Slot(Slots.Bottom)); }
                else SetEmpty(Slot(Slots.Top_Bottom));
            }
            private void SetEmpty(SlotDto slot)
            {
                string id = Body.Slots.Find(item => item.Slot == slot.Slot).Empty;
                slot.Available = new List<OptionDto> { new OptionDto { DefinitionId = id, Color = _program._definitions[id].Defaults.Copy() } };
            }
            private void SetGenericSlot(SlotDto slot, List<string> ids)
            {
                string current = slot.Available.FirstOrDefault()?.DefinitionId;
                var pool = ids.Where(Compatible).ToList();
                if (pool.Count == 0) pool = ids;
                var option = new OptionDto { DefinitionId = PickDifferent(key => _random.Pick(key, pool, id => id), "slot/" + slot.Slot + "/item", current) };
                RollOptionColor(option, Category(slot.Slot), null); slot.Available = new List<OptionDto> { option };
            }
            private static string DefinitionId(OptionDto option) => string.IsNullOrEmpty(option.ResolvedDefinitionId) ? option.DefinitionId : option.ResolvedDefinitionId;
            private bool Empty(SlotDto slot) => slot.Available.Count == 0 || slot.Available.Count == 1 && _program._definitions[DefinitionId(slot.Available[0])].Empty;
            private SlotDto Slot(Slots slot) => _working.Slots.Find(item => item.Slot == slot);
            private Categories Category(Slots slot) => Body.Slots.Find(item => item.Slot == slot).Category;

            private float Signed(string name)
            {
                if (!_program._translations.TryGetValue(name, out var translation)) return 0;
                var positive = Morph(translation.Positive, _working); var negative = Morph(translation.Negative, _working);
                if (positive == null) return 0;
                return negative != null && negative.Min > 0 ? -negative.Min : positive.Max;
            }
            private void SetSigned(string name, float value)
            {
                var translation = _program._translations[name];
                var positive = Morph(translation.Positive, _working); var negative = Morph(translation.Negative, _working);
                if (positive == null) return;
                positive.Min = positive.Max = negative == null ? value : Mathf.Max(0, value);
                if (negative != null) negative.Min = negative.Max = Mathf.Max(0, -value);
            }
            private void EnforceConstraints()
            {
                var names = _working.GlobalBlendShapes.Concat(_expressions).Concat(_working.Slots.SelectMany(slot => slot.BlendShapes))
                    .Concat(_working.Accessories.SelectMany(slot => slot.BlendShapes)).Select(morph => morph.Name).ToArray();
                foreach (string changed in names)
                {
                    if (!_program._translations.TryGetValue(changed, out var translation)) continue;
                    if (translation.MaxSum >= 0)
                        for (int partner = 0; partner < translation.Partners.Count; partner++) Adjust(changed, translation.Partners[partner], translation.MaxSum, translation.InvertedPartners[partner]);
                    if (!_program._constraintOwners.TryGetValue(changed, out var incoming)) continue;
                    foreach (var incomingConstraint in incoming)
                    {
                        var owner = incomingConstraint.Owner;
                        if (owner != translation) Adjust(changed, owner.Positive, owner.MaxSum, owner.InvertedPartners[incomingConstraint.Partner]);
                    }
                }
                foreach (string changed in names)
                {
                    if (!_program._tieOwners.TryGetValue(changed, out var owners)) continue;
                    foreach (var owner in owners)
                    {
                        float combined = 100; bool any = false;
                        for (int source = 0; source < owner.TieSources.Count; source++)
                        {
                            string name = owner.TieSources[source];
                            if (string.IsNullOrEmpty(name) || name == owner.Positive || name == owner.Negative) continue;
                            any = true; combined = combined * RecipeConstraintMath.Evaluate(owner.TieCurves[source].Points, Signed(name)) / 100f;
                        }
                        if (any) SetSigned(owner.Positive, Mathf.Clamp(combined, owner.Min, owner.Max));
                    }
                }
            }
            private void Adjust(string changed, string other, float sum, bool invert)
            {
                if (string.IsNullOrEmpty(other) || other == changed || !_program._translations.TryGetValue(other, out var translation) || Morph(translation.Positive, _working) == null) return;
                if (RecipeConstraintMath.TryAdjust(Signed(changed), Signed(other), sum, invert, translation.Min, translation.Max, out float value)) SetSigned(other, value);
            }

            private static RangeDto Fixed(float value) => new RangeDto { Min = value, Max = value };
            private static RangeDto HeightRange(HeightDto value, string name) => name == "Height" ? value.Height : name == "HeadSize" ? value.HeadSize : value.Shoulders;
            private static RangeDto EyeRange(EyeColorDto eye, string name)
            {
                if (eye == null) return null;
                return name switch
                {
                    nameof(EyeColorDto.IrisRadius) => eye.IrisRadius, nameof(EyeColorDto.IrisSoftness) => eye.IrisSoftness,
                    nameof(EyeColorDto.IrisDepth) => eye.IrisDepth, nameof(EyeColorDto.IrisDetail) => eye.IrisDetail,
                    nameof(EyeColorDto.IrisDetailDensity) => eye.IrisDetailDensity, nameof(EyeColorDto.PupilRadius) => eye.PupilRadius,
                    nameof(EyeColorDto.PupilSoftness) => eye.PupilSoftness, nameof(EyeColorDto.SpecRadius) => eye.SpecRadius,
                    nameof(EyeColorDto.SpecSoftness) => eye.SpecSoftness, nameof(EyeColorDto.ShadowRadius) => eye.ShadowRadius,
                    nameof(EyeColorDto.ShadowOffset) => eye.ShadowOffset, nameof(EyeColorDto.ShadowSoftness) => eye.ShadowSoftness,
                    nameof(EyeColorDto.ShadowLightness) => eye.ShadowLightness,
                    _ => throw new ArgumentException("Unknown eye field " + name)
                };
            }
            private static ColorPresetItemDto ToPreset(CompiledSamplingPalette palette) => new ColorPresetItemDto { Weight = palette.Weight,
                Colors = palette.Colors.Select(color => new ColorChannelDto { Color = color.Copy() }).ToList() };
            private static ColorPresetItemDto Remap(ColorPresetItemDto palette, List<int> channels) => new ColorPresetItemDto { Weight = palette.Weight,
                Colors = palette.Colors.Take(channels.Count).Select((color, index) => new ColorChannelDto { Channel = (ColorPresetInfo.PaintChannelEnum)channels[index], Color = color.Color.Copy() }).ToList() };
        }
    }

    internal static class RecipeConstraintMath
    {
        public static bool TryAdjust(float changed, float other, float sum, bool invert, float min, float max, out float value)
        {
            float target = sum - changed;
            value = Mathf.Clamp(target, min, max);
            return invert ? other < target - .0001f : other > target + .0001f;
        }

        public static float Evaluate(IReadOnlyList<Vector2> points, float value)
        {
            if (points.Count == 0) return 100;
            if (value <= points[0].x) return points[0].y;
            for (int index = 0; index < points.Count - 1; index++)
                if (value <= points[index + 1].x)
                {
                    float span = points[index + 1].x - points[index].x;
                    return span <= 0 ? points[index].y : Mathf.Lerp(points[index].y, points[index + 1].y, (value - points[index].x) / span);
                }
            return points[points.Count - 1].y;
        }
    }
}
