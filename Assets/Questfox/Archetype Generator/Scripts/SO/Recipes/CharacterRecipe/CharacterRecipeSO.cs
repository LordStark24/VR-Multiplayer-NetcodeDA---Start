using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using static QFS.ColorPresetInfo;
using static QFS.UICategoriesHandler;
using Debug = UnityEngine.Debug;
using Random = System.Random;

namespace QFS
{
    public class CharacterRecipeSO : ScriptableObject
    {
        public string Id;
        public long CreatedDate; // Unix seconds (UTC)
        [SerializeField, HideInInspector] private bool _hasSkinSamplingSeed;
        [SerializeField, HideInInspector] private int _skinSamplingSeed;

        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// Seed used to sample this recipe's skin details.
        /// </summary>
        public int? SkinSamplingSeed
        {
            get => _hasSkinSamplingSeed ? _skinSamplingSeed : null;
            set { _hasSkinSamplingSeed = value.HasValue; _skinSamplingSeed = value.GetValueOrDefault(); }
        }

        private CharacterRecipeSO _baseArchetype;
        // Archetype clones are megabytes of serialized data (tens of ms each), so every recipe
        // derived from one capture (runtime clones, a batch of sampled previews) shares one
        // immutable snapshot and the last owner destroys it.
        internal sealed class CapturedArchetype
        {
            public readonly CharacterRecipeSO Archetype;
            private RecipeDto _samplingSource;
            private int _owners;

            public CapturedArchetype(CharacterRecipeSO archetype) => Archetype = archetype;

            public CapturedArchetype(CharacterRecipeSO archetype, RecipeDto samplingSource)
            {
                Archetype = archetype;
                _samplingSource = samplingSource;
            }

            public CharacterRecipeSO Snapshot { get; private set; }
            public RecipeDto SamplingSource => _samplingSource ??= RecipeSampler.CaptureSamplingSource(Archetype);

            public void Acquire()
            {
                if (_owners++ == 0) Snapshot = Archetype.CloneRuntime();
            }

            public void Release()
            {
                if (--_owners > 0) return;
                RuntimeObjects.Destroy(Snapshot);
                Snapshot = null;
            }
        }

        [NonSerialized] private CapturedArchetype _originalBaseArchetype;
        public CharacterRecipeSO BaseArchetype
        {
            get
            {
                if (_baseArchetype == null)
                    BaseArchetype = DefinitionsManager.Instance.GetFirstDefaultArchetypesForBodyType(BodyDefinitionData);
                return _baseArchetype;
            }
            set => AdoptBaseArchetype(value == null ? null : RecipeLoadBatch.CaptureFor(value));
        }

        public CharacterRecipeSO OriginalBaseArchetype
        {
            get
            {
                _ = BaseArchetype;
                return _originalBaseArchetype?.Snapshot;
            }
        }

        private void AdoptBaseArchetype(CapturedArchetype captured)
        {
            ReleaseOriginalBaseArchetype();
            _baseArchetype = captured?.Archetype;
            _originalBaseArchetype = captured;
            captured?.Acquire();
        }

        public bool HasExplicitBaseArchetype => _baseArchetype != null;
        public BodyDefinitionSO BodyDefinitionData;
        public List<BlendShapesData> GlobalBlendShapesData = new();
        public List<BlendShapesData> ExpressionBlendShapesData = new();
        public List<CharacterRecipeBodySlotData> SlotData = new();
        public List<CharacterRecipeAccessorySlotData> AccessoryData = new();
        public Vector2 ExpressionPosition;
        public float ExpressionRadius;
        // 1 = fully open (base "EX_" shapes), 0 = fully closed ("EX_..._MClosed" shapes). Randomization
        // spread around this value reuses ExpressionRadius above rather than its own field.
        public float MouthOpen = 1f;
        public EyeColorPreset EyeColor = new();
        public SkinColorPreset SkinColor = new();
        public HeightControlData HeightData = new();
        public Texture2D Texture;
        public Texture2D FaceTexture;
        public bool IsArchetype = false;
        [SerializeField] private HatStyleSettings _hatStyle = new HatStyleSettings();
        // A character: how its hat sits. An archetype: how its characters roll a hat style.
        internal HatStyleSettings HatStyle { get => _hatStyle ??= new HatStyleSettings(); set => _hatStyle = value ?? new HatStyleSettings(); }
        [SerializeField] private GlassesStyleSettings _glassesStyle = new GlassesStyleSettings();
        // A character: how far down the nose her glasses sit (kept whatever glasses she wears). An archetype: how its
        // characters roll one.
        internal GlassesStyleSettings GlassesStyle { get => _glassesStyle ??= new GlassesStyleSettings(); set => _glassesStyle = value ?? new GlassesStyleSettings(); }
        // By id: a character loaded from a file brings its own copy of the default archetype.
        public bool HasLoadedArchetype => BaseArchetype?.Id != DefinitionsManager.Instance.GetFirstDefaultArchetypesForBodyType(BodyDefinitionData)?.Id;

        public const string ARCHETYPE_SUFFIX = " Archetype";
        public const string RECIPE_SUFFIX = " Recipe";

        public string NameWithoutSuffix
        {
            get
            {
                var result = name;
                if (result.EndsWith("(Clone)"))
                    result = result.Substring(0, result.Length - "(Clone)".Length);

                string suffix = NameSuffix;
                //remove zero-width spaces
                result = result.Replace("\u200b", "");

                if (result.EndsWith(suffix))
                {
                    result = result.Substring(0, result.Length - suffix.Length);
                }
                return result;
            }
        }

        public string NameSuffix
        {
            get
            {
                string suffix;
                if (IsArchetype)
                    suffix = ARCHETYPE_SUFFIX;
                else
                    suffix = RECIPE_SUFFIX;
                return suffix;
            }
        }

        [Serializable]
        public class CategoryOverride
        {
            public BlendShapeTranslationSO.Categories Category;
            public bool Override;
            public bool ColorOverride;
        }

        [SerializeField]
        private List<CategoryOverride> _overrides = new();

        private void OnEnable()
        {
            RewireParents();
        }

        public void RewireParents()
        {
            foreach (var slot in SlotData)
            {
                foreach (var option in slot.AvailableOptions.SlotOptions)
                    option.Slot = slot;
                foreach (var option in slot.SupportingOptions.SlotOptions)
                    option.Slot = slot;
            }

            foreach (var accessory in AccessoryData)
                foreach (var option in accessory.AvailableOptions.SlotOptions)
                    option.Slot = accessory;
        }

        public CharacterRecipeSO CloneRuntime()
        {
            var clone = CreateInstance<CharacterRecipeSO>();
            clone.name = name;
            clone.hideFlags = hideFlags;
            clone.Id = Id;
            clone.CreatedDate = CreatedDate;
            clone.SkinSamplingSeed = SkinSamplingSeed;
            clone.BodyDefinitionData = BodyDefinitionData;
            clone.GlobalBlendShapesData = GlobalBlendShapesData.ConvertAll(shape => shape.Copy());
            clone.ExpressionBlendShapesData = ExpressionBlendShapesData.ConvertAll(shape => shape.Copy());
            clone.SlotData = SlotData.ConvertAll(slot =>
            {
                var copy = new CharacterRecipeBodySlotData
                {
                    Slot = slot.Slot,
                    BlendShapeData = slot.BlendShapeData.ConvertAll(shape => shape.Copy()),
                    CategoryWideColorData = CopyColorPresets(slot.CategoryWideColorData)
                };
                copy.AvailableOptions = CopyOptions(slot.AvailableOptions, copy);
                copy.SupportingOptions = CopyOptions(slot.SupportingOptions, copy);
                return copy;
            });
            clone.AccessoryData = AccessoryData.ConvertAll(slot =>
            {
                var copy = new CharacterRecipeAccessorySlotData(slot.AccessoryType, null)
                {
                    BlendShapeData = slot.BlendShapeData.ConvertAll(shape => shape.Copy())
                };
                copy.AvailableOptions = CopyOptions(slot.AvailableOptions, copy);
                return copy;
            });
            clone.ExpressionPosition = ExpressionPosition;
            clone.ExpressionRadius = ExpressionRadius;
            clone.MouthOpen = MouthOpen;
            clone.EyeColor = EyeColor?.Copy();
            clone.SkinColor = SkinColor == null ? null : new SkinColorPreset
            {
                Details = SkinColor.Details,
                UsedTextures = SkinColor.UsedTextures == null ? null : new List<int>(SkinColor.UsedTextures),
                SkinColors = SkinColor.SkinColors.ConvertAll(color => new SkinColorPreset.SkinColor
                {
                    Type = color.Type, Weight = color.Weight, Color = color.Color?.Copy()
                })
            };
            clone.HeightData = HeightData == null ? null : new HeightControlData
            {
                HeightValue = CopyRange(HeightData.HeightValue),
                HeadSizeValue = CopyRange(HeightData.HeadSizeValue),
                ShouldersValue = CopyRange(HeightData.ShouldersValue)
            };
            clone.Texture = Texture;
            clone.FaceTexture = FaceTexture;
            clone.IsArchetype = IsArchetype;
            clone._hatStyle = HatStyle.Copy();
            clone._glassesStyle = GlassesStyle.Copy();
            clone._overrides = _overrides.ConvertAll(entry => new CategoryOverride
            {
                Category = entry.Category, Override = entry.Override, ColorOverride = entry.ColorOverride
            });
            clone._baseArchetype = _baseArchetype;
            clone._originalBaseArchetype = _originalBaseArchetype;
            _originalBaseArchetype?.Acquire();

            return clone;

            static RangedFloat CopyRange(RangedFloat range) => range == null ? null : new RangedFloat(range.Min, range.Max);

            static ColorPresetInfo CopyColorPresets(ColorPresetInfo presets) => presets == null ? null : new ColorPresetInfo
            {
                ColorPresets = presets.ColorPresets?.ConvertAll(preset => preset.CloneValue())
            };

            static CharacterRecipeSlotData.Options CopyOptions(CharacterRecipeSlotData.Options options, CharacterRecipeSlotData parent) => new CharacterRecipeSlotData.Options
            {
                SlotOptions = options.SlotOptions.ConvertAll(option => new CharacterRecipeSlotData.Options.SlotOption(parent, option.Definition)
                {
                    ColorPresetData = CopyColorPresets(option.ColorPresetData),
                    Weight = option.Weight,
                    UnresolvedDefinitionId = option.UnresolvedDefinitionId
                })
            };
        }

        private void OnDestroy()
        {
            ReleaseOriginalBaseArchetype();
        }

        private void ReleaseOriginalBaseArchetype()
        {
            _originalBaseArchetype?.Release();
            _originalBaseArchetype = null;
        }

        public void CopyExpressionFrom(CharacterRecipeSO source)
        {
            if (source == null) return;
            ExpressionPosition = source.ExpressionPosition;
            ExpressionRadius = source.ExpressionRadius;
            MouthOpen = source.MouthOpen;
        }

        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// Sets the skin details stored in this recipe.
        /// </summary>
        public void SetSkinDetails(SkinDetailSettings details)
        {
            if (!details.Validate(out string error)) throw new ArgumentException(error, nameof(details));
            SkinColor.Details = details;
        }

        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// Turns the legacy freckle texture into procedural skin details.
        /// </summary>
        public void UpgradeLegacyFreckles()
        {
            var details = SkinColor.Details;
            if (details.FreckleMode != FreckleMode.Legacy) return;
            // An archetype from before the freckle controls gave the old freckle texture to this share of its characters
            // (every one when saved from a freckled character): its Freckle chance keeps that share under the new rules.
            float legacyShare = IsArchetype ? SkinDetailSettings.LegacyFreckleShare(details, SkinColor.UsedTextures) : 0f;
            if (details.Equals(default(SkinDetailSettings)))
            {
                details = SkinDetailSettings.Default;
                details.Freckles = SkinColor.UsedTextures != null && SkinColor.UsedTextures.Contains(1) ? 1f : 0f;
            }
            else
            {
                details.FreckleMode = FreckleMode.Procedural;
                details.Freckles = SkinColor.UsedTextures != null && SkinColor.UsedTextures.Contains(1) ? 1f : 0f;
            }
            if (legacyShare > 0f && !details.HasFreckleChance) { details.HasFreckleChance = true; details.FreckleChance = legacyShare; }
            SkinColor.Details = details.Normalized();
            var cleanTexture = new List<int> { 0 };
            SkinColor.SetUsedTextures(cleanTexture);
        }

        internal void ApplySample(RecipeDto sample)
        {
            SkinSamplingSeed = sample.SkinSamplingSeed;
            ApplyMorphs(GlobalBlendShapesData, sample.GlobalBlendShapes);
            ApplyMorphs(ExpressionBlendShapesData, sample.ExpressionBlendShapes);
            foreach (var slot in SlotData)
            {
                var input = sample.Slots.Find(item => item.Slot == slot.Slot);
                ApplyOptions(slot, slot.AvailableOptions, input.Available, false);
                ApplyOptions(slot, slot.SupportingOptions, input.Supporting, true);
                ApplyMorphs(slot.BlendShapeData, input.BlendShapes);
                if (input.CategoryWideColor == null) slot.CategoryWideColorData = null;
                else
                {
                    slot.CategoryWideColorData ??= new ColorPresetInfo();
                    slot.CategoryWideColorData.ColorPresets = RecipeSerializer.FromColorPresetDto(input.CategoryWideColor).ColorPresets;
                }
            }
            foreach (var slot in AccessoryData)
            {
                var input = sample.Accessories.Find(item => item.AccessoryType == slot.AccessoryType);
                ApplyOptions(slot, slot.AvailableOptions, input.Available, false);
                ApplyMorphs(slot.BlendShapeData, input.BlendShapes);
            }
            ExpressionPosition = new Vector2(sample.ExpressionPositionX, sample.ExpressionPositionY);
            ExpressionRadius = sample.ExpressionRadius; MouthOpen = sample.MouthOpen;
            SkinColor.SkinColors.Clear();
            foreach (var color in sample.SkinColor.Colors)
                SkinColor.AddSkinColor(color.Type, ColorDtoMapping.FromDto(color.Color), color.Weight);
            SkinColor.SetUsedTextures(new List<int>(sample.SkinColor.UsedTextures));
            SkinColor.Details = sample.SkinColor.Details;
            EyeColorDtoMapping.ApplyTo(sample.EyeColor, EyeColor);
            HeightData.HeightValue = new RangedFloat(sample.Height.Height.Min, sample.Height.Height.Max);
            HeightData.HeadSizeValue = new RangedFloat(sample.Height.HeadSize.Min, sample.Height.HeadSize.Max);
            HeightData.ShouldersValue = new RangedFloat(sample.Height.Shoulders.Min, sample.Height.Shoulders.Max);
            var hatStyle = HatStyleSettings.FromDto(sample.HatStyle);
            HatStyle.Style = hatStyle.Style;
            HatStyle.Personality = hatStyle.Personality;
            // As for the hat style: a sample carries a character's value; an archetype's own rule stays.
            GlassesStyle.Down = GlassesStyleSettings.FromDto(sample.GlassesStyle).Down;

            void ApplyMorphs(List<BlendShapesData> target, List<BlendShapeDto> input)
            {
                for (int index = 0; index < target.Count; index++)
                    target[index].BlendShapeWeight = new RangedFloat(input[index].Min, input[index].Max);
            }
            void ApplyOptions(CharacterRecipeSlotData slot, CharacterRecipeSlotData.Options target, List<OptionDto> input, bool supporting)
            {
                for (int index = 0; index < input.Count; index++)
                {
                    var value = input[index];
                    var color = RecipeSerializer.FromColorPresetDto(value.Color);
                    if (index < target.SlotOptions.Count && (target.SlotOptions[index].UnresolvedDefinitionId ?? target.SlotOptions[index].Definition?.Id) == value.DefinitionId)
                    {
                        target.SlotOptions[index].ColorPresetData.ColorPresets = color.ColorPresets;
                        target.SlotOptions[index].Weight = value.Weight;
                    }
                    else
                    {
                        var definition = RecipeSerializer.ResolveOrEmpty(value.DefinitionId, slot is CharacterRecipeBodySlotData bodySlot ? bodySlot.Slot : Slots.None,
                            slot is CharacterRecipeAccessorySlotData accessory ? accessory.AccessoryType : AccessoryTypeEnum.None, supporting, BodyDefinitionData, out bool resolved);
                        var option = new CharacterRecipeSlotData.Options.SlotOption(slot, definition, color) { Weight = value.Weight, UnresolvedDefinitionId = resolved ? null : value.DefinitionId };
                        if (index < target.SlotOptions.Count) target.SlotOptions[index] = option;
                        else target.SlotOptions.Add(option);
                    }
                }
                if (target.SlotOptions.Count > input.Count) target.SlotOptions.RemoveRange(input.Count, target.SlotOptions.Count - input.Count);
            }
        }
        
        public bool GetOverride(BlendShapeTranslationSO.Categories category, bool color = false)
        {
            CategoryOverride entry = _overrides.Find(x => x.Category == category);
            if (entry == null)
                return true;

            return color ? entry.ColorOverride : entry.Override;
        }

        public void SetOverride(BlendShapeTranslationSO.Categories category, bool? baseOverride, bool? colorOverride = null)
        {
            CategoryOverride entry = _overrides.Find(x => x.Category == category);

            baseOverride ??= entry?.Override ?? true;
            bool color = colorOverride ?? baseOverride.Value;

            if (entry != null)
            {
                entry.Override = baseOverride.Value;
                entry.ColorOverride = color;
                return;
            }

            _overrides.Add(new CategoryOverride
            {
                Category = category,
                Override = baseOverride.Value,
                ColorOverride = color
            });
        }

        public int GetItemCountOfCategory(BlendShapeTranslationSO.Categories category)
        {
            if (GetOverride(category) == false)
                return 0;

            int value = 0;
            if (category == BlendShapeTranslationSO.Categories.Accesories || category == BlendShapeTranslationSO.Categories.Clothing)
            {
                foreach (var accessoryData in AccessoryData)
                    value += CountEquippedOptions(accessoryData.AvailableOptions.SlotOptions);

                value += GetOptionCountInSlot(Slots.Hands);

                if (category == BlendShapeTranslationSO.Categories.Accesories)
                    return value;
            }

            if (category == BlendShapeTranslationSO.Categories.Clothing)
            {
                value += GetOptionCountInSlot(Slots.Top);
                value += GetOptionCountInSlot(Slots.Bottom);
                value += GetOptionCountInSlot(Slots.Top_Bottom);
                value += GetOptionCountInSlot(Slots.Feet);
            }
            else
            {
                foreach (var slot in SlotData)
                {
                    if (slot.GetCategory() == category)
                        return GetOptionCountInSlot(slot.Slot);
                }
            }
            return value;

            int GetOptionCountInSlot(Slots slot)
            {
                var slotData = GetSlot(slot);
                return CountEquippedOptions(slotData.AvailableOptions.SlotOptions) + CountEquippedOptions(slotData.SupportingOptions.SlotOptions);
            }

            // An empty-slot placeholder (e.g. empty Top, empty Bottom) has no PrefabTemplate — same
            // convention DefinitionsManager.GetEmptyDefinitionOfCategory uses to find it — so it
            // shouldn't count as an equipped option.
            static int CountEquippedOptions(List<CharacterRecipeSlotData.Options.SlotOption> options)
            {
                int count = 0;
                foreach (var option in options)
                    if (option.Definition != null && option.Definition.HasPrefabTemplate)
                        count++;
                return count;
            }
        }

        public void Init(BlendShapeTranslationSO blendShapeTranslation, CharacterRecipeSO archetype) =>
            Init(blendShapeTranslation, new CapturedArchetype(archetype));

        // A seeded character must not depend on the generator UI's "different from current" toggle.
        internal void Init(BlendShapeTranslationSO blendShapeTranslation, CapturedArchetype archetype, int? seed = null, HatStyleMode hatStyle = HatStyleMode.Default,
            GlassesStyleMode glassesStyle = GlassesStyleMode.Default)
        {
            AdoptBaseArchetype(archetype);
            Init(blendShapeTranslation, archetype.Archetype.BodyDefinitionData, false);

            if (seed.HasValue) new Randomizer().RandomizeFromSource(this, archetype.SamplingSource, new RecipeRandom(seed.Value), hatStyle, glassesStyle);
            else Randomizer.Instance.RandomizeFromSource(this, archetype.SamplingSource, RecipeRandom.Fresh(), hatStyle, glassesStyle);
        }

        public void Init(BlendShapeTranslationSO blendShapeTranslation, BodyDefinitionSO so, bool isArchetype = false)
        {
            BodyDefinitionData = so;
            IsArchetype = isArchetype;
            //add the global placeholders
            foreach (var global in so.GlobalBlendShapes)
                GlobalBlendShapesData.Add(InitBlendShapesData(blendShapeTranslation, global));

            //add the slots placeholders
            foreach (var bodySlot in so.Slots)
            {
                var newRecipeSlotData = new CharacterRecipeBodySlotData()
                {
                    Slot = bodySlot.BodySlot
                };
                var defaultCategoryWide = DefinitionsManager.Instance.GetPaletteById(bodySlot.DefaultCategoryWideColorId);
                if (defaultCategoryWide != null)
                {
                    if (newRecipeSlotData.CategoryWideColorData == null) newRecipeSlotData.CategoryWideColorData = new();
                    newRecipeSlotData.CategoryWideColorData.SetColorPresets(new List<Palette>() { defaultCategoryWide.GetAsPalette() });
                }

                foreach (var bodySlotBS in bodySlot.SlotBlendShapes)
                    newRecipeSlotData.BlendShapeData.Add(InitBlendShapesData(blendShapeTranslation, bodySlotBS));

                // Get appearance option of baseArchetype, if thats not available, grab empty option
                var outfitForCategory = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(bodySlot.BodySlot);
                var slotOption = new CharacterRecipeSlotData.Options.SlotOption(newRecipeSlotData, outfitForCategory);
                var defaultSlotPalette = DefinitionsManager.Instance.GetPaletteById(outfitForCategory.ReferenceTintSlot?.DefaultColorPaletteId ?? -1);
                var color = new Palette(defaultSlotPalette?.InlineColors ?? new List<InlineColorData>() { new() { Color = Color.white } }, 1);
                slotOption.ColorPresetData.SetColorPresets(new List<Palette>() { color }, outfitForCategory.ReferenceTintSlot);
                newRecipeSlotData.AvailableOptions.SlotOptions.Add(slotOption);

                SlotData.Add(newRecipeSlotData);
            }

            //add the expression bs placeholders
            foreach (var expression in so.ExpressionBlendShapes)
                ExpressionBlendShapesData.Add(InitBlendShapesData(blendShapeTranslation, expression, false));

            var defaultSkin = DefinitionsManager.Instance.GetPaletteById(so.DefaultSkinColorId);
            if (defaultSkin != null) SkinColor.SetSkinColorsOfType(ColorCategory.Skin, defaultSkin.GetAsPalette());
            var defaultLips = DefinitionsManager.Instance.GetPaletteById(so.DefaultLipsColorId);
            if (defaultLips != null) SkinColor.SetSkinColorsOfType(ColorCategory.Lips, defaultLips.GetAsPalette());
            var defaultPupils = DefinitionsManager.Instance.GetPaletteById(so.DefaultPupilsColorId);
            if (defaultPupils != null) SkinColor.SetSkinColorsOfType(ColorCategory.Pupils, defaultPupils.GetAsPalette());
            var defaultEyebrow = DefinitionsManager.Instance.GetPaletteById(so.DefaultEyebrowColorId);
            if (defaultEyebrow != null) SkinColor.SetSkinColorsOfType(ColorCategory.Eyebrow, defaultEyebrow.GetAsPalette());

            // If its archetype, make default weight be from max to min
            if (isArchetype)
            {
                if (SkinDetailFeature.Enabled) SkinColor.Details = SkinColor.Details.WithDefaultRanges();
                foreach (HeightControlData.HeightControlSectionEnum height in System.Enum.GetValues(typeof(HeightControlData.HeightControlSectionEnum)))
                {
                    var translation = blendShapeTranslation.GetTranslation(height.ToString(), out _);
                    if (translation == null) continue;
                    HeightData.SetHeight(height, new RangedFloat(translation.LimitMin, translation.LimitMax), blendShapeTranslation);
                }
            }

            InitAccessories(blendShapeTranslation);
        }

        public void InitAccessories(BlendShapeTranslationSO blendShapeTranslation)
        {
            AccessoryData.Clear();
            // Create accessory types
            foreach (AccessoryTypeEnum type in Enum.GetValues(typeof(AccessoryTypeEnum)))
            {
                if (type == AccessoryTypeEnum.None) continue;

                // Get accessory option of baseArchetype, if thats not available, grab empty option
                var accessoryOfType = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(DefinitionModelType.Accessory, type);
                if (accessoryOfType == null) continue;

                var accessoryData = new CharacterRecipeAccessorySlotData(type, accessoryOfType);

                foreach (var slot in accessoryOfType.Slots)
                foreach (var accessorySlotBS in slot.SlotBlendShapes)
                    accessoryData.BlendShapeData.Add(InitBlendShapesData(blendShapeTranslation, accessorySlotBS));

                AccessoryData.Add(accessoryData);
            }
        }
        
        BlendShapesData InitBlendShapesData(BlendShapeTranslationSO blendShapeTranslation, SlotBlendShape slotBlendShape, bool maxOutOnArchetype = true)
        {
            RangedFloat weight = slotBlendShape.Value;

            // If its archetype, make default weight be from max to min
            if (IsArchetype && maxOutOnArchetype)
            {
                var translation = blendShapeTranslation.GetTranslation(slotBlendShape.BlendShapeName, out bool negative);

                if (translation != null)
                {
                    weight.Min = negative ? translation.NegativeLimitMin : translation.LimitMin;
                    weight.Max = negative ? translation.NegativeLimitMax : translation.LimitMax;
                }
            }

            return new BlendShapesData()
            {
                //there is no anchornames for the expressions
                BlendShapeName = slotBlendShape.BlendShapeName,
                BlendShapeWeight = weight
            };
        }

        public List<Palette> GetCategoryWideColorData(Slots slot)
        {
            var slotData = GetSlot(slot);
            return slotData?.CategoryWideColorData?.GetColorPresetsList() ?? new List<Palette>();
        }
        public void SetCategoryWideColorData(Slots slot, Palette palette, bool debug = false)
        {
            SetCategoryWideColorData(slot, new List<Palette>() { palette }, debug);
        }

        public void SetCategoryWideColorData(Slots slot, List<Palette> palettes, bool debug = false)
        {
            //eyebrow must be same color as hair
            if (slot == Slots.Head)
            {
                List<Palette> eyebrowPalettes = new List<Palette>();
                foreach (var palette in palettes)
                {
                    var darkenPalette = new Palette(palette);
                    foreach (var colorData in darkenPalette.Colors)
                    {
                        var temp = colorData.Color;
                        temp *= BodyDefinitionData.EyebrowColorOffset;
                        colorData.Color = temp;
                    }
                    eyebrowPalettes.Add(darkenPalette);
                }
                SkinColor.SetSkinColorsOfType(ColorCategory.Eyebrow, eyebrowPalettes);
            }

            var slotData = GetSlot(slot);
            if (slotData.CategoryWideColorData == null) slotData.CategoryWideColorData = new();
            slotData.CategoryWideColorData.SetColorPresets(palettes);

            if (debug)
            {
                var bodySlotData = GetSlot(slot);
                var randomColorPreset = bodySlotData.CategoryWideColorData.ColorPresets[UnityEngine.Random.Range(0, bodySlotData.CategoryWideColorData.ColorPresets.Count)];
                var baseColor = randomColorPreset.GetColor(PaintChannelEnum.Base);
                Debug.Log(string.Format("RecipeSO - <color=orange>CategoryColorChanged</color> | Category:{1}", ColorUtility.ToHtmlStringRGB(baseColor), slot));
                foreach (var col in bodySlotData.CategoryWideColorData.ColorPresets)
                {
                    Debug.Log(string.Format("RecipeSO - baseColor:<color=#{0}>██</color>", ColorUtility.ToHtmlStringRGB(col.GetColor(PaintChannelEnum.Base))));
                }
            }

        }

        #region Getters
        public CharacterRecipeAccessorySlotData GetAccessoryData(AccessoryTypeEnum accessoryType)
        {
            foreach (var data in AccessoryData)
                if (data.AccessoryType == accessoryType)
                    return data;
            return null;
        }

        public List<BlendShapesData> GetAllBlendShapes()
        {
            List<BlendShapesData> blendShapes = new();

            blendShapes.AddRange(GlobalBlendShapesData);
            blendShapes.AddRange(ExpressionBlendShapesData);

            foreach (var slot in SlotData)
            {
                blendShapes.AddRange(slot.BlendShapeData);
            }

            return blendShapes;
        }

        public CharacterRecipeBodySlotData GetSlot(Slots slotType)
        {
            foreach (var slotData in SlotData)
                if (slotData.Slot == slotType)
                {
                    return slotData;
                }

            return null;
        }

        public List<CharacterRecipeSlotData.Options.SlotOption> GetAppearanceOptionsOfType(DefinitionBaseSO definitionBaseSO)
        {
            if (definitionBaseSO is HairDefinitionSO hairSo)
            {
                if (!hairSo.IsHairBang)
                    return GetOptionsOnSlot(hairSo.ReferenceSlot.BodySlot);
                else
                    return GetSupportingOptionsOnSlot(hairSo.ReferenceSlot.BodySlot);
            }

            if (definitionBaseSO is FacialHairDefinitionSO)
                return GetSupportingOptionsOnSlot(definitionBaseSO.ReferenceSlot.BodySlot);

            if (definitionBaseSO is AccessoryDefinitionSO accessoryData)
                return GetAccessoriesOfType(accessoryData.AccessoryType);

            return GetOptionsOnSlot(definitionBaseSO.ReferenceSlot.BodySlot);
        }

        public List<CharacterRecipeSlotData.Options.SlotOption> GetOptionsOnSlot(Slots slot)
        {
            var currentSlotData = GetSlot(slot);
            return currentSlotData?.AvailableOptions?.SlotOptions;
        }

        public List<CharacterRecipeSlotData.Options.SlotOption> GetSupportingOptionsOnSlot(Slots slot)
        {
            var currentSlotData = GetSlot(slot);
            return currentSlotData?.SupportingOptions?.SlotOptions;
        }

        public List<CharacterRecipeSlotData.Options.SlotOption> GetAccessoriesOfType(AccessoryTypeEnum accessoryType)
        {
            var currentSlotData = GetAccessoryData(accessoryType);
            return currentSlotData?.AvailableOptions?.SlotOptions;
        }

        #region Appearance Options
        public bool IsAppearanceOptionEquipped(DefinitionBaseSO definition)
        {
            if (definition == null) return false;

            if (definition is AccessoryDefinitionSO accessory)
                return AccessoryData.FirstOrDefault(a => FindMatchingOption(a.AvailableOptions, accessory) != null) != null;

            var slotData = GetSlot(definition.ReferenceSlot.BodySlot);
            return FindMatchingOption(slotData.AvailableOptions, definition) != null
                || FindMatchingOption(slotData.SupportingOptions, definition) != null;
        }

        public List<DefinitionBaseSO> GetAllEquippedOptions()
        {
            var result = new List<DefinitionBaseSO>();

            foreach (var slot in SlotData)
            {
                foreach (var option in slot.AvailableOptions.SlotOptions)
                    if (option.Definition != null) result.Add(option.Definition);
                foreach (var option in slot.SupportingOptions.SlotOptions)
                    if (option.Definition != null) result.Add(option.Definition);
            }

            foreach (var accessory in AccessoryData)
                foreach (var option in accessory.AvailableOptions.SlotOptions)
                    if (option.Definition != null) result.Add(option.Definition);

            return result;
        }

        public List<DefinitionBaseSO> GetAllEquippedOptionsOfCategory(BlendShapeTranslationSO.Categories? category)
        {
            var result = new List<DefinitionBaseSO>();

            foreach (var slot in SlotData)
            {
                if (category != null && slot.GetCategory() != category) continue;

                foreach (var option in slot.AvailableOptions.SlotOptions)
                    if (option.Definition != null) result.Add(option.Definition);
                foreach (var option in slot.SupportingOptions.SlotOptions)
                    if (option.Definition != null) result.Add(option.Definition);
            }

            // Gloves (Slots.Hands) share the "Accesories" UI category with AccessoryData (see
            // CharacterRecipeBodySlotData.GetCategory and UICategoryBase.SortAppearanceOptions), so
            // that category also needs every accessory type folded in here.
            if (category == null || category == BlendShapeTranslationSO.Categories.Accesories)
            {
                foreach (var accessory in AccessoryData)
                    foreach (var option in accessory.AvailableOptions.SlotOptions)
                        if (option.Definition != null) result.Add(option.Definition);
            }

            return result;
        }

        // Every currently-equipped item that candidate can't be worn alongside (see
        // DefinitionBaseSO.IncompatibleWith).
        public List<DefinitionBaseSO> GetIncompatibleEquippedOptions(DefinitionBaseSO candidate)
        {
            var conflicts = new List<DefinitionBaseSO>();
            if (candidate == null) return conflicts;

            foreach (var equipped in GetAllEquippedOptions())
                if (equipped != candidate && candidate.IsIncompatibleWith(equipped))
                    conflicts.Add(equipped);

            return conflicts;
        }

        public bool IsCompatibleWithEquipped(DefinitionBaseSO candidate) => GetIncompatibleEquippedOptions(candidate).Count == 0;

        // Body slots (other than excludeSlot) whose ENTIRE current pool is incompatible with
        // candidate — i.e. no archetype combination between them could ever be randomized.
        public List<CharacterRecipeBodySlotData> GetSlotsFullyIncompatibleWith(DefinitionBaseSO candidate, CharacterRecipeBodySlotData excludeSlot = null)
        {
            var broken = new List<CharacterRecipeBodySlotData>();
            if (candidate == null) return broken;

            foreach (var slot in SlotData)
            {
                if (slot == excludeSlot) continue;
                var options = slot.AvailableOptions.SlotOptions;
                if (options.Count == 0) continue;

                bool anyCompatible = options.Any(o => o.Definition != null && !candidate.IsIncompatibleWith(o.Definition));
                if (!anyCompatible)
                    broken.Add(slot);
            }

            return broken;
        }

        // Currently-equipped items (in other body slots) that would lose every compatible option
        // in slot if removedOption were taken out of its pool.
        public List<DefinitionBaseSO> GetItemsStrandedByRemoving(CharacterRecipeBodySlotData slot, DefinitionBaseSO removedOption)
        {
            var stranded = new List<DefinitionBaseSO>();
            if (removedOption == null) return stranded;

            var remainingOptions = slot.AvailableOptions.SlotOptions
                .Where(o => o.Definition != null && o.Definition != removedOption)
                .Select(o => o.Definition)
                .ToList();

            foreach (var other in SlotData)
            {
                if (other == slot) continue;

                foreach (var option in other.AvailableOptions.SlotOptions)
                {
                    var item = option.Definition;
                    if (item == null || stranded.Contains(item)) continue;

                    bool stillCompatible = remainingOptions.Any(o => !item.IsIncompatibleWith(o));
                    if (!stillCompatible)
                        stranded.Add(item);
                }
            }

            return stranded;
        }

        // Adds the category's "Empty" placeholder to slot's pool (if not already present) so it
        // always has at least one option compatible with everything else.
        public void AddEmptyOptionToSlot(CharacterRecipeBodySlotData slot)
        {
            var emptyDefinition = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(slot.Slot);
            if (emptyDefinition == null || FindMatchingOption(slot.AvailableOptions, emptyDefinition) != null) return;

            var slotOption = new CharacterRecipeSlotData.Options.SlotOption(slot, emptyDefinition);
            var defaultPalette = DefinitionsManager.Instance.GetPaletteById(emptyDefinition.ReferenceTintSlot?.DefaultColorPaletteId ?? -1);
            var color = new Palette(defaultPalette?.InlineColors ?? new List<InlineColorData>() { new() { Color = Color.white } }, 1);
            slotOption.ColorPresetData.SetColorPresets(new List<Palette>() { color }, emptyDefinition.ReferenceTintSlot);
            slot.AvailableOptions.SlotOptions.Add(slotOption);
        }

        // treatAsArchetype: null uses this recipe's own IsArchetype; pass an explicit value to
        // override it (e.g. force non-archetype Top/Bottom-vs-Top_Bottom exclusivity regardless of
        // whether this recipe actually is one). replaceItemOnSameSlot: null defaults to
        // !treatAsArchetype — whether to also remove whatever was already equipped on the exact
        // same reference slot as newDefinitionBase.
        public void AddAppearanceOption(DefinitionBaseSO newDefinitionBase, bool? treatAsArchetype = null, bool? replaceItemOnSameSlot = null)
        {
            if (newDefinitionBase == null) return;
            if (IsAppearanceOptionEquipped(newDefinitionBase)) return;

            bool isArchetype = treatAsArchetype ?? IsArchetype;
            replaceItemOnSameSlot ??= !isArchetype;

            var slotOptions = GetAppearanceOptionsOfType(newDefinitionBase);
            var optionsOnSlot = slotOptions == null ? null : new List<CharacterRecipeSlotData.Options.SlotOption>(slotOptions);

            if (newDefinitionBase is AccessoryDefinitionSO newAccessory)
                AddAccessoryOption(newAccessory);
            else
                AddOutfitOption(newDefinitionBase, isArchetype);

            // we're equipping an item on a slot that's already filled so we must remove the old item first
            if (replaceItemOnSameSlot.Value && optionsOnSlot != null)
                for (int i = optionsOnSlot.Count - 1; i >= 0; i--)
                    RemoveAppearanceOption(optionsOnSlot[i].Definition);
        }

        public void RemoveAppearanceOption(DefinitionBaseSO removedDefinitionBase)
        {
            if (removedDefinitionBase == null) return;
            if (!IsAppearanceOptionEquipped(removedDefinitionBase)) return;

            if (removedDefinitionBase is AccessoryDefinitionSO removedAccessory)
                RemoveAccessoryOption(removedAccessory);
            else
                RemoveOutfitOption(removedDefinitionBase);
        }

        public void RemoveAppearanceOnSlot(Slots slot)
        {
            var options = GetOptionsOnSlot(slot);
            for (int i = options.Count - 1; i >= 0; i--)
                RemoveAppearanceOption(options[i]?.Definition);
        }

        // Equips newDefinitionBase onto its reference slot. Hair bangs and facial hair go into the
        // slot's SupportingOptions instead of AvailableOptions. For everything else, unless
        // isArchetype, equipping a Top_Bottom (full outfit) clears any separate Top/Bottom items and
        // vice versa, since they occupy overlapping body regions and can't both be worn at once.
        private void AddOutfitOption(DefinitionBaseSO newDefinitionBase, bool isArchetype)
        {
            if (newDefinitionBase.ReferenceSlot == null)
            {
                Debug.LogError("Incompatible slot count found in definition");
                return;
            }

            var newSlot = newDefinitionBase.ReferenceSlot;

            foreach (var slot in SlotData)
            {
                if (slot.Slot != newSlot.BodySlot) continue;

                var hairSo = newDefinitionBase as HairDefinitionSO;
                var beardSo = newDefinitionBase as FacialHairDefinitionSO;

                if (beardSo != null)
                {
                    slot.SupportingOptions.SelectedOption = new CharacterRecipeSlotData.Options.SlotOption(slot, newDefinitionBase);
                }
                else if (slot.Slot == Slots.Head && hairSo != null)
                {
                    if (hairSo.IsHairBang)
                    {
                        slot.SupportingOptions.SelectedOption = new CharacterRecipeSlotData.Options.SlotOption(slot, newDefinitionBase);
                    }
                    else
                    {
                        slot.AvailableOptions.SelectedOption = new CharacterRecipeSlotData.Options.SlotOption(slot, newDefinitionBase);
                        UpdateCompatibleBangs(slot);
                    }
                }
                else
                {
                    if (!isArchetype)
                    {
                        if (slot.Slot == Slots.Top_Bottom)
                        {
                            RemoveAppearanceOnSlot(Slots.Top);
                            RemoveAppearanceOnSlot(Slots.Bottom);
                        }
                        else if (slot.Slot == Slots.Top || slot.Slot == Slots.Bottom)
                            RemoveAppearanceOnSlot(Slots.Top_Bottom);
                    }
                    slot.AvailableOptions.SelectedOption = new CharacterRecipeSlotData.Options.SlotOption(slot, newDefinitionBase);
                }

                break;
            }
        }

        private void RemoveOutfitOption(DefinitionBaseSO definitionBase, bool updateBangs = true)
        {
            var slotData = GetSlot(definitionBase.ReferenceSlot.BodySlot);
            if (slotData == null) return;

            var availableOption = FindMatchingOption(slotData.AvailableOptions, definitionBase);
            if (availableOption != null)
                slotData.Remove(availableOption.Definition, false, BodyDefinitionData.UsesBangs);

            var supportingOption = FindMatchingOption(slotData.SupportingOptions, definitionBase);
            if (supportingOption != null)
                slotData.Remove(supportingOption.Definition, true, BodyDefinitionData.UsesBangs);

            if (updateBangs && definitionBase is HairDefinitionSO)
                UpdateCompatibleBangs(slotData);
        }

        private void AddAccessoryOption(AccessoryDefinitionSO newAccessory)
        {
            var accessoryData = GetAccessoryData(newAccessory.AccessoryType);
            accessoryData?.AvailableOptions.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(accessoryData, newAccessory));
        }

        private void RemoveAccessoryOption(AccessoryDefinitionSO accessorySO)
        {
            var accessorySlotData = AccessoryData.FirstOrDefault(a => a.AccessoryType == accessorySO.AccessoryType);
            accessorySlotData?.Remove(accessorySO);
        }

        public void UpdateCompatibleBangs(CharacterRecipeBodySlotData headSlot = null)
        {
            if (BodyDefinitionData.UsesBangs == false) return;

            headSlot ??= GetSlot(Slots.Head);
            var compatibleBangs = headSlot.GetCompatibleBangs();
            if (compatibleBangs == null) return;

            for (int i = headSlot.SupportingOptions.SlotOptions.Count - 1; i >= 0; i--)
            {
                if (compatibleBangs.Contains(headSlot.SupportingOptions.SlotOptions[i].Definition))
                    continue;
                headSlot.SupportingOptions.SlotOptions.RemoveAt(i);
            }

            // If there are possible bangs, but supporting options have no bangs selected, need to select the empty one
            if (compatibleBangs.Count > 0 && headSlot.SupportingOptions.SlotOptions.Count == 0)
            {
                headSlot.SupportingOptions.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(headSlot,
                    DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(headSlot.Slot, AccessoryTypeEnum.None, true)));
            }

            EnsureBangsCoverEveryHair(headSlot);
        }

        private void EnsureBangsCoverEveryHair(CharacterRecipeBodySlotData headSlot)
        {
            var emptyBangs = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(headSlot.Slot, AccessoryTypeEnum.None, true);

            bool everyHairCovered = headSlot.AvailableOptions.SlotOptions.All(option =>
                option.Definition is not HairDefinitionSO hair ||
                headSlot.SupportingOptions.SlotOptions.Any(b => b.Definition == emptyBangs || hair.CompatibleBangs.Contains(b.Definition as HairDefinitionSO)));

            if (everyHairCovered) return;
            if (headSlot.SupportingOptions.SlotOptions.Any(b => b.Definition == emptyBangs)) return;

            headSlot.SupportingOptions.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(headSlot, emptyBangs));
        }

        public CharacterRecipeSlotData.Options.SlotOption FindMatchingOption(CharacterRecipeSlotData.Options options, DefinitionBaseSO definition)
        {
            if (options == null || definition == null) return null;

            foreach (var option in options.SlotOptions)
                if (IsSameAppearanceOption(option.Definition, definition))
                    return option;

            return null;
        }

        public bool IsSameAppearanceOption(DefinitionBaseSO a, DefinitionBaseSO b)
        {
            if (a == b) return true;
            if (a is HairDefinitionSO hairA && b is HairDefinitionSO hairB)
                return DefinitionsManager.Instance.GetTopLevelHair(hairA) == DefinitionsManager.Instance.GetTopLevelHair(hairB);
            return false;
        }

        public CharacterRecipeSlotData.Options.SlotOption FindAppearanceOption(DefinitionBaseSO definition)
        {
            if (definition == null) return null;

            if (definition is AccessoryDefinitionSO accessory)
            {
                foreach (var slot in AccessoryData)
                {
                    if (slot.AccessoryType != accessory.AccessoryType) continue;
                    var match = FindMatchingOption(slot.AvailableOptions, definition);
                    if (match != null) return match;
                }
                return null;
            }

            var slotData = GetSlot(definition.ReferenceSlot.BodySlot);
            return FindMatchingOption(slotData.AvailableOptions, definition) ?? FindMatchingOption(slotData.SupportingOptions, definition);
        }

        // Hair colors are shared across the whole Head category (CategoryWideColorData) rather
        // than tied to the specific hairstyle's own SlotOption, so a hat/accessory tint stays
        // consistent no matter which hairstyle is equipped. Everything else colors its own
        // SlotOption directly.
        public void SetAppearanceOptionColors(DefinitionBaseSO definition, IReadOnlyList<Color> colors)
        {
            if (definition == null || colors == null || colors.Count == 0) return;

            var inlineColors = new List<InlineColorData>(colors.Count);
            foreach (var color in colors)
                inlineColors.Add(new InlineColorData { Color = color });
            var palette = new Palette(inlineColors, 1);

            if (definition is HairDefinitionSO)
            {
                SetCategoryWideColorData(Slots.Head, palette);
                return;
            }

            var option = FindAppearanceOption(definition);
            option?.ColorPresetData.SetColorPresets(new List<Palette> { palette }, definition.ReferenceTintSlot);
        }
        #endregion

        public HairDefinitionSO GetHatAdaptHair(HairDefinitionSO hairSO)
        {
            if (hairSO == null) return null;

            var hatSO = GetAccessoriesOfType(AccessoryTypeEnum.Hat)?.FirstOrDefault()?.Definition as AccessoryDefinitionSO;
            var hasHat = hatSO != null && !IsEmptySO(hatSO);

            var baseHair = DefinitionsManager.Instance.GetTopLevelHair(hairSO);

            if (!hasHat || hatSO.IgnoreHatAdaptions)
                return baseHair;

            var idx = baseHair.PerHatAdaptions?.FindIndex(a => a.Hat == hatSO) ?? -1;
            if (idx >= 0)
            {
                var entry = baseHair.PerHatAdaptions![idx];
                return ResolveAdaptionMesh(baseHair, entry.Mode, entry.ReplaceWith);
            }

            return ResolveAdaptionMesh(baseHair, baseHair.DefaultAdaptionMode, baseHair.HatAdaptionDefinition);
        }

        private static HairDefinitionSO ResolveAdaptionMesh(HairDefinitionSO baseHair, HairAdaptionMode mode, HairDefinitionSO replaceWith)
        {
            if (baseHair == null) return null;

            switch (mode)
            {
                case HairAdaptionMode.ReplaceMesh:
                    return replaceWith != null ? replaceWith : baseHair;
                case HairAdaptionMode.None:
                // case HairAdaptionMode.DisableSubObjects:
                default:
                    return baseHair;
            }
        }

        public bool IsEmptySO(DefinitionBaseSO so)
        {
            DefinitionBaseSO emptySo;
            if (so is AccessoryDefinitionSO accessorySo)
                emptySo = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(so.ReferenceSlot.BodySlot, accessorySo.AccessoryType);
            else if (so is HairDefinitionSO hairSo)
            {
                emptySo = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(so.ReferenceSlot.BodySlot, AccessoryTypeEnum.None, hairSo.IsHairBang);
            }
            else if (so is FacialHairDefinitionSO beardSo)
                emptySo = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(so.ReferenceSlot.BodySlot, AccessoryTypeEnum.None, false, true);
            else
                emptySo = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(so.ReferenceSlot.BodySlot);
            return so == emptySo;
        }

        public BlendShapesData GetBlendShape(string blendShapeName)
        {
            var blendShapes = GetAllBlendShapes();
            foreach (var blendShape in blendShapes)
            {
                if (blendShape.BlendShapeName == blendShapeName)
                    return blendShape;
            }

            return null;
        }

        public RangedFloat GetBlendShapeValue(BlendShapeTranslationSO translations, string blendShapeName)
        {
            var translation = translations.GetTranslation(blendShapeName, out _);

            var positiveBlendShapeData = GetBlendShape(translation.BlendShape);
            var negativeBlendShapeData = GetBlendShape(translation.NegativeBlendShape);

            return GetBlendShapeValue(positiveBlendShapeData, negativeBlendShapeData);
        }

        public RangedFloat GetBlendShapeValue(BlendShapesData positiveBlendShapeData, BlendShapesData negativeBlendShapeData)
        {
            if (negativeBlendShapeData == null)
            {
                return positiveBlendShapeData.BlendShapeWeight;
            }

            RangedFloat positiveWeight = positiveBlendShapeData.BlendShapeWeight;
            RangedFloat negativeWeight = negativeBlendShapeData.BlendShapeWeight;

            RangedFloat combinedWeight = new RangedFloat(-negativeWeight.Max, positiveWeight.Max);

            if (negativeWeight.Min != 0)
                combinedWeight.Max = -negativeWeight.Min;
            if (positiveWeight.Min != 0)
                combinedWeight.Min = positiveWeight.Min;

            return combinedWeight;
        }

        public void SetBlendShapeValue(BlendShapeTranslationSO translations, string blendShapeName, RangedFloat weight)
        {
            var translation = translations.GetTranslation(blendShapeName, out _);

            var positiveBlendShapeData = GetBlendShape(translation.BlendShape);
            var negativeBlendShapeData = GetBlendShape(translation.NegativeBlendShape);

            SetBlendShapeValue(positiveBlendShapeData, negativeBlendShapeData, weight);
        }

        public void SetBlendShapeValue(BlendShapesData positiveBlendShapeData, BlendShapesData negativeBlendShapeData, RangedFloat weight)
        {
            if (positiveBlendShapeData == null) return;

            if (negativeBlendShapeData == null)
            {
                positiveBlendShapeData.BlendShapeWeight = weight;
                return;
            }

            RangedFloat positiveWeight = new RangedFloat(0, 0);
            RangedFloat negativeWeight = new RangedFloat(0, 0);

            if (weight.Min < 0)
                negativeWeight.Max = Mathf.Abs(weight.Min);
            else
                positiveWeight.Min = Mathf.Abs(weight.Min);

            if (weight.Max < 0)
                negativeWeight.Min = Mathf.Abs(weight.Max);
            else
                positiveWeight.Max = Mathf.Abs(weight.Max);

            positiveBlendShapeData.BlendShapeWeight = positiveWeight;
            negativeBlendShapeData.BlendShapeWeight = negativeWeight;
        }

        public void SetRawBlendShapeValue(string blendShapeName, RangedFloat weight)
        {
            var blendShapeData = GetBlendShape(blendShapeName);
            blendShapeData.BlendShapeWeight = weight;
        }


        // Applies changedBlendShapeName's Translation.MaxSum/MaxSumWith constraint (if any), in BOTH
        // directions: forward, if changedBlendShapeName itself owns a MaxSum/MaxSumWith list, its
        // partners get adjusted; reverse, if some OTHER translation lists changedBlendShapeName as ITS
        // partner, that owner gets adjusted too — so the relationship works no matter which side of it
        // you actually change, even though it's only authored on one side. Non-recursive (only ever
        // adjusts the other side, never changedBlendShapeName itself), so it can't cascade or
        // oscillate. Returns every blend shape actually adjusted, so callers can fold them into
        // whatever change notification they raise.
        public List<BlendShapesData> EnforceMaxSum(BlendShapeTranslationSO translations, string changedBlendShapeName)
        {
            var adjusted = new List<BlendShapesData>();

            var changedTranslation = translations.GetTranslation(changedBlendShapeName, out _);
            if (changedTranslation == null) return adjusted;

            if (changedTranslation.MaxSum >= 0 && changedTranslation.MaxSumWith != null)
                foreach (var partner in changedTranslation.MaxSumWith)
                    if (partner != null)
                        TryAdjustOther(translations, changedBlendShapeName, partner.BlendShapeName, changedTranslation.MaxSum, partner.Invert, adjusted);

            foreach (var owner in translations.GetAllTranslations())
            {
                if (owner == changedTranslation || owner.MaxSum < 0 || owner.MaxSumWith == null) continue;

                var reversePartner = owner.MaxSumWith.Find(p => p != null && p.BlendShapeName == changedBlendShapeName);
                if (reversePartner == null) continue;

                TryAdjustOther(translations, changedBlendShapeName, owner.BlendShape, owner.MaxSum, reversePartner.Invert, adjusted);
            }

            return adjusted;
        }

        // Non-invert: the two may never add up to more than maxSum (a max-sum cap) — violated only by
        // both being high at once, resolved by lowering otherName. Invert: the two may never add up to
        // LESS than maxSum (a min-sum floor instead) — violated only by both being low at once,
        // resolved by RAISING otherName. Either way, only otherName ever moves, and the result is
        // clamped to its own [LimitMin, LimitMax].
        private void TryAdjustOther(BlendShapeTranslationSO translations, string changedName, string otherName, float maxSum, bool invert, List<BlendShapesData> adjusted)
        {
            if (string.IsNullOrEmpty(otherName) || otherName == changedName) return;

            var otherTranslation = translations.GetTranslation(otherName, out _);
            if (otherTranslation == null) return;

            var otherRanged = GetSafeBlendShapeValue(translations, otherName);
            if (otherRanged == null) return;

            float changedValue = GetSafeBlendShapeValue(translations, changedName)?.Max ?? 0f;
            float otherValue = otherRanged.Max;
            if (!RecipeConstraintMath.TryAdjust(changedValue, otherValue, maxSum, invert, otherTranslation.LimitMin, otherTranslation.LimitMax, out float newOtherValue)) return;
            SetBlendShapeValue(translations, otherName, new RangedFloat(newOtherValue, newOtherValue));

            var positive = GetBlendShape(otherTranslation.BlendShape);
            if (positive != null) adjusted.Add(positive);
            if (!string.IsNullOrEmpty(otherTranslation.NegativeBlendShape))
            {
                var negative = GetBlendShape(otherTranslation.NegativeBlendShape);
                if (negative != null) adjusted.Add(negative);
            }
        }

        public List<BlendShapesData> EnforceMaxSumForAllBlendShapes(BlendShapeTranslationSO translations)
        {
            var names = new List<string>();
            foreach (var bs in GetAllBlendShapes())
                names.Add(bs.BlendShapeName);
            foreach (var accessory in AccessoryData)
                foreach (var bs in accessory.BlendShapeData)
                    names.Add(bs.BlendShapeName);

            var adjusted = new List<BlendShapesData>();
            foreach (var name in names)
                adjusted.AddRange(EnforceMaxSum(translations, name));

            return adjusted;
        }

        // Same as GetBlendShapeValue(translations, name), but returns null instead of throwing when
        // this particular blend shape isn't present on this recipe/body (e.g. a MaxSumWith partner
        // that only exists on some bodies).
        private RangedFloat GetSafeBlendShapeValue(BlendShapeTranslationSO translations, string blendShapeName)
        {
            var translation = translations.GetTranslation(blendShapeName, out _);
            if (translation == null) return null;

            var positiveBlendShapeData = GetBlendShape(translation.BlendShape);
            if (positiveBlendShapeData == null) return null;

            var negativeBlendShapeData = GetBlendShape(translation.NegativeBlendShape);
            return GetBlendShapeValue(positiveBlendShapeData, negativeBlendShapeData);
        }

        public List<BlendShapesData> EnsureTieInto(BlendShapeTranslationSO translations, string changedBlendShapeName)
        {
            var adjusted = new List<BlendShapesData>();

            foreach (var owner in translations.GetAllTranslations())
            {
                if (owner.TieMovementTo == null) continue;
                if (!owner.TieMovementTo.Any(tie => tie != null && tie.BlendShapeName == changedBlendShapeName)) continue;

                ApplyTieMovement(translations, owner, adjusted);
            }

            return adjusted;
        }

        public List<BlendShapesData> EnsureTieIntoForAllBlendShapes(BlendShapeTranslationSO translations)
        {
            var names = new List<string>();
            foreach (var bs in GetAllBlendShapes())
                names.Add(bs.BlendShapeName);
            foreach (var accessory in AccessoryData)
                foreach (var bs in accessory.BlendShapeData)
                    names.Add(bs.BlendShapeName);

            var adjusted = new List<BlendShapesData>();
            foreach (var blendShapeName in names)
                adjusted.AddRange(EnsureTieInto(translations, blendShapeName));

            return adjusted;
        }

        private void ApplyTieMovement(BlendShapeTranslationSO translations, BlendShapeTranslationSO.Translation owner, List<BlendShapesData> adjusted)
        {
            float combined = 100f;
            bool anyTie = false;

            foreach (var tie in owner.TieMovementTo)
            {
                if (tie == null || string.IsNullOrEmpty(tie.BlendShapeName)) continue;
                if (tie.BlendShapeName == owner.BlendShape || tie.BlendShapeName == owner.NegativeBlendShape) continue;

                anyTie = true;
                float sourceValue = GetSafeBlendShapeValue(translations, tie.BlendShapeName)?.Max ?? 0f;
                float result = EvaluateTieCurve(tie.Values, sourceValue);
                combined = combined * result / 100f;
            }

            if (!anyTie) return;

            float clamped = Mathf.Clamp(combined, owner.LimitMin, owner.LimitMax);
            SetBlendShapeValue(translations, owner.BlendShape, new RangedFloat(clamped, clamped));

            var positive = GetBlendShape(owner.BlendShape);
            if (positive != null) adjusted.Add(positive);
            if (!string.IsNullOrEmpty(owner.NegativeBlendShape))
            {
                var negative = GetBlendShape(owner.NegativeBlendShape);
                if (negative != null) adjusted.Add(negative);
            }
        }

        private static float EvaluateTieCurve(List<BlendShapeTranslationSO.TieMovementPoint> points, float value)
        {
            var ordered = points == null ? new List<Vector2>() : points.OrderBy(point => point.Value).Select(point => new Vector2(point.Value, point.Result)).ToList();
            return RecipeConstraintMath.Evaluate(ordered, value);
        }
        #endregion

        #region Random Getters

        public float GetRandomBlendShapeValue(BlendShapeTranslationSO translations, string blendShapeName)
        {
            var translation = translations.GetTranslation(blendShapeName, out _);
            var positive = GetBlendShape(translation.BlendShape);
            var negative = GetBlendShape(translation.NegativeBlendShape);

            if (positive == null)
                return 0;

            float random = UnityEngine.Random.Range(positive.BlendShapeWeight.Min, positive.BlendShapeWeight.Max);
            if (negative != null)
            {
                if (negative.BlendShapeWeight.Max > 0 && positive.BlendShapeWeight.Max > 0)
                    random = UnityEngine.Random.Range(-negative.BlendShapeWeight.Max, positive.BlendShapeWeight.Max);
                else if (negative.BlendShapeWeight.Max > 0)
                    random = UnityEngine.Random.Range(-negative.BlendShapeWeight.Max, -negative.BlendShapeWeight.Min);
                else if (positive.BlendShapeWeight.Max > 0)
                    random = UnityEngine.Random.Range(positive.BlendShapeWeight.Min, positive.BlendShapeWeight.Max);
                else
                    random = 0;
            }

            return random;
        }

        public float GetRandomHeight(HeightControlData.HeightControlSectionEnum type)
        {
            RangedFloat height = HeightData.GetHeight(type);
            return UnityEngine.Random.Range(height.Min, height.Max);
        }

        public CharacterRecipeSlotData.Options.SlotOption GetRandomAccessoryOfType(AccessoryTypeEnum type, Func<DefinitionBaseSO, bool> filter = null)
        {
            var accessoriesPool = FilterOptions(GetAccessoriesOfType(type), filter);
            return GetWeightedRandomItem(accessoriesPool);
        }

        public CharacterRecipeSlotData.Options.SlotOption GetRandomAppearanceOnSlot(Slots slot, bool debug = false, Func<DefinitionBaseSO, bool> filter = null)
        {
            var optionsPool = FilterOptions(GetOptionsOnSlot(slot), filter);
            var selectedOption = GetWeightedRandomItem(optionsPool, debug);
            if (debug)
            {
                Debug.Log(string.Format("GetRandomAppearanceOnSlot | slot:{0}", slot.ToString()));
                foreach (var option in optionsPool)
                {
                    Debug.Log(string.Format("option:{0}", option?.Definition?.UIName ?? "NULL"));
                }
                Debug.Log(string.Format("selectedOption: {0}", selectedOption?.Definition?.UIName ?? "NULL"));
            }

            return selectedOption;
        }

        public CharacterRecipeSlotData.Options.SlotOption GetRandomSupportingAppearanceOnSlot(Slots slot, Func<DefinitionBaseSO, bool> filter = null)
        {
            var optionsPool = FilterOptions(GetSupportingOptionsOnSlot(slot), filter);
            return GetWeightedRandomItem(optionsPool);
        }

        // Narrows a candidate pool down to only the options filter accepts (e.g. "compatible with
        // whatever's already equipped") before a weighted pick — but falls back to the full pool if
        // filtering would leave nothing to pick from, rather than failing outright.
        private static List<CharacterRecipeSlotData.Options.SlotOption> FilterOptions(List<CharacterRecipeSlotData.Options.SlotOption> pool, Func<DefinitionBaseSO, bool> filter)
        {
            if (filter == null || pool == null) return pool;
            var filtered = pool.Where(o => filter(o.Definition)).ToList();
            return filtered.Count > 0 ? filtered : pool;
        }

        public int GetRandomUsedTexture()
        {
            var optionsPool = SkinColor.UsedTextures;
            if (optionsPool == null || optionsPool.Count == 0)
                return 0;

            return optionsPool[UnityEngine.Random.Range(0, optionsPool.Count)];
        }

        public Palette GetRandomSkinColorOfTypeAsPalette(ColorCategory category)
        {
            var optionsPool = SkinColor.GetSkinColorsOfTypeAsPalettes(category);
            return GetWeightedRandomColor(optionsPool);
        }

        public Palette GetRandomCategoryWideColorOfTypeAsPalette(Slots slot)
        {
            var optionsPool = GetSlot(slot)?.CategoryWideColorData?.GetColorPresetsList() ?? new List<Palette>() { new Palette(new InlineColorData() { Color = Color.white }, 1) };
            return GetWeightedRandomColor(optionsPool);
        }

        public Palette GetRandomSlotColorAsPalette(DefinitionBaseSO definitionBaseSO)
        {
            var slotOptions = GetAppearanceOptionsOfType(definitionBaseSO);
            if (slotOptions == null || slotOptions.Count == 0) return null;

            CharacterRecipeSlotData.Options.SlotOption slotOption = null;
            foreach (var option in slotOptions)
                if (option.Definition == definitionBaseSO)
                    slotOption = option;

            return slotOption == null ? null : GetWeightedRandomColor(slotOption.ColorPresetData.GetColorPresetsList());
        }
        #endregion

        #region Randomness Helpers
        public Palette GetWeightedRandomColor(List<Palette> colors)
        {
            if (colors == null || colors.Count == 0)
                return default;

            float totalWeight = colors.Sum(x => x.Weight);

            if (totalWeight <= 0f)
                return colors[UnityEngine.Random.Range(0, colors.Count)];

            float randomValue = UnityEngine.Random.Range(0f, totalWeight);

            float currentWeight = 0f;

            foreach (var skinColor in colors)
            {
                currentWeight += skinColor.Weight;

                if (randomValue <= currentWeight)
                    return skinColor;
            }

            // Fallback
            return colors[colors.Count - 1];
        }

        private CharacterRecipeSlotData.Options.SlotOption GetWeightedRandomItem(List<CharacterRecipeSlotData.Options.SlotOption> itemPool, bool debug = false)
        {
            if (itemPool == null || itemPool.Count == 0) return null;

            float maxRandomValue = 0;
            string msg = "";
            foreach (var accessoryOption in itemPool)
            {
                maxRandomValue += accessoryOption.Weight;
                msg += string.Format("{0} |", accessoryOption.Weight);
            }
            if (debug)
                Debug.Log("Reading each item's weight ... " + msg);
            var randomValue = UnityEngine.Random.Range(0, maxRandomValue);
            float currentTotalWeight = 0;
            var randomOption = itemPool[0];
            foreach (var accessoryOption in itemPool)
            {
                currentTotalWeight += accessoryOption.Weight;

                if (randomValue < currentTotalWeight)
                {
                    if (debug)
                        Debug.Log(string.Format("<color=#00ff00>{0} < {1}</color>", randomValue, currentTotalWeight));
                    randomOption = accessoryOption;
                    break;
                }
                else
                {
                    if (debug)
                        Debug.Log(string.Format("<color=red>{0} < {1}</color>", randomValue, currentTotalWeight));
                }
            }
            return randomOption;
        }
        #endregion
    }
}
