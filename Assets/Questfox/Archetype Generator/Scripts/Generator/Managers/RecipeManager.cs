using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using System.Collections.ObjectModel;

namespace QFS
{
    internal class RecipeManager : MonoBehaviour
    {
        public static RecipeManager Instance { get; private set; }

        [NonSerialized] public Dictionary<BodyDefinitionSO, CharacterRecipeSO> CurrentCharactersByBodyType;
        [NonSerialized] public Dictionary<BodyDefinitionSO, CharacterRecipeSO> CurrentArchetypesByBodyType;

        public bool PerCharacterMode { get; set; }

        // Session-wide expression "square" for NPC (non-archetype) editing — starts at (0,0)/0 every
        // session and is independent of whichever NPC is currently loaded. Only archetype recipes store
        // their square directly on the recipe itself (see SetExpression).
        public Vector2 SessionExpressionPosition { get; private set; } = Vector2.zero;
        public float SessionExpressionRadius { get; private set; } = 0f;

        public void SetSessionExpressionRange(Vector2 position, float radius)
        {
            SessionExpressionPosition = position;
            SessionExpressionRadius = radius;
        }

        // Same session-wide concept as above, but for the mouth-open slider. Randomization spread
        // around this value reuses SessionExpressionRadius rather than its own field.
        public float SessionMouthOpenValue { get; private set; } = 1f;

        public void SetSessionMouthOpenValue(float value)
        {
            SessionMouthOpenValue = value;
        }

        public CharacterRecipeSO CurrentRecipe
        {
            get => _currentRecipe;
            set
            {
                _currentRecipe = value;
                DefinitionsManager.Instance.RegisterMissingRecipeColors(_currentRecipe);
                OnExpressionChanged?.Invoke(value, value.ExpressionPosition, value.ExpressionRadius);
                OnMouthOpenChanged?.Invoke(value, value.MouthOpen, value.ExpressionRadius);
            }
        }
        [SerializeField] private bool debugClothingAndAccessories;
        [SerializeField] private bool debugColoring;
        [SerializeField] private BodyDefinitionSO _defaultBodyDefinitionSO;
        [SerializeField] public BlendShapeTranslationSO _blendShapeTranslationSO;
        [SerializeField] private Vector2 _thumbnailSize;
        List<CharacterRecipeSO> _baseCharacterForScreenshots => DefinitionsManager.Instance.GetBaseCharacterForScreenshots();
        List<CharacterRecipeSO> _defaultCharacters => DefinitionsManager.Instance.GetDefaultCharacters();
        List<CharacterRecipeSO> _defaultArchetypes => DefinitionsManager.Instance.GetDefaultArchetypes();
        List<BlendShapeListSO> _baseFaceArchetypes => DefinitionsManager.Instance.GetBaseFaceArchetypes();

        public ReadOnlyCollection<CharacterRecipeSO> BaseCharacterForScreenshots { get { return _baseCharacterForScreenshots.AsReadOnly(); } }
        public ReadOnlyCollection<CharacterRecipeSO> DefaultCharacters { get { return _defaultCharacters.AsReadOnly(); } }
        public ReadOnlyCollection<CharacterRecipeSO> DefaultArchetypes { get { return _defaultArchetypes.AsReadOnly(); } }
        public ReadOnlyCollection<BlendShapeListSO> BaseFaceArchetypes { get { return _baseFaceArchetypes.AsReadOnly(); } }

        public BlendShapeTranslationSO BlendShapeTranslationSO { get { return _blendShapeTranslationSO; } }

        public bool DevMode;
        public bool RandomizeDifferentlyFromCurrent;

        private CharacterRecipeSO _currentRecipe;
        private bool _lastIsArchetype;

        public event Action<CharacterRecipeSO> OnBodyDefinitionChanged;
        public event Action<RecipeChange> OnRecipeChanged;
        public event Action<CharacterRecipeSO, CharacterRecipeSO, RandomizerPanel.RandomizerMask> OnRecipeRandomized;
        public event Action<CharacterRecipeSO, CharacterRecipeSO> OnCurrentCharacterReplaced;
        public event Action<bool> OnEditorModeChanged;
        public event Action<CharacterRecipeSO, List<BlendShapesData>> OnBlendShapesUpdated;
        public event Action<CharacterRecipeSO, BlendShapesData, float> OnBlendShapePreview;
        public event Action<CharacterRecipeSO, HeightControlData, HeightControlData.HeightControlSectionEnum> OnHeightUpdated;
        public event Action<CharacterRecipeSO, HeightControlData.HeightControlSectionEnum, float> OnHeightPreview;
        public event Action<CharacterRecipeSO, DefinitionBaseSO> OnAppearanceOptionsAdded;
        public event Action<CharacterRecipeSO, DefinitionBaseSO> OnAppearanceOptionsRemoved;
        public event Action<CharacterRecipeSO, Slots> OnRandomizeAppearanceOptions;
        public event Action<CharacterRecipeSO, DefinitionBaseSO> OnAccessoriesAdded;
        public event Action<CharacterRecipeSO, DefinitionBaseSO> OnAccessoriesRemoved;
        public event Action<CharacterRecipeSO, AccessoryTypeEnum> OnRandomizeAccessories;
        public event Action<CharacterRecipeSO, CharacterRecipeSlotData.Options.SlotOption> OnAppearenceOptionWeightChanged;
        public event Action<CharacterRecipeSO, CharacterRecipeBodySlotData, List<Palette>> OnCategoryWideColorPresetSelected;
        public event Action<CharacterRecipeSO, CharacterRecipeSlotData.Options.SlotOption, List<Palette>> OnSlotColorPresetSelected;
        public event Action<CharacterRecipeSO, SkinColorPreset, ColorCategory, List<Palette>> OnSkinColorSelected;
        public event Action<CharacterRecipeSO> OnSkinDetailsChanged;
        public event Action<Func<SkinDetailSettings, SkinDetailSettings>> OnSkinDetailsPreview;
        public event Action<CharacterRecipeSO, CharacterRecipeSlotData.Options.SlotOption, List<Palette>> OnAccessoryColorPresetSelected;
        public event Action<List<BlendShapeListSO>> OnSlotBlendShapeSavesUpdated;
        // fieldName is the single EyeColorPreset property that changed (e.g. nameof(EyeColorPreset.IrisRadius)),
        // or null when the whole preset was replaced at once — listeners use it to re-randomize only
        // the touched field on preview NPCs instead of every eye shader value.
        public event Action<CharacterRecipeSO, EyeColorPreset, string> OnEyeColorPresetChanged;
        public event Action<CharacterRecipeSO, string, float> OnEyeColorPreview;
        public event Action<CharacterRecipeSO, Vector2, float> OnExpressionChanged;
        public event Action<Vector2> OnExpressionPreview;
        public event Action<CharacterRecipeSO, float, float> OnMouthOpenChanged;
        public event Action<float> OnMouthOpenPreview;
        public event Action<CharacterRecipeSO> OnRecipeLoadedFromPanel;
        // The hat style changed: a character's look, or an archetype's rule for its characters.
        public event Action<CharacterRecipeSO> OnHatStyleChanged;
        // How far down the nose the character's glasses sit changed.
        public event Action<CharacterRecipeSO> OnGlassesStyleChanged;

        #region Unity Members
        private void Awake()
        {
            #region Singleton Setup
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
            }
            else
            {
                Instance = this;
            }
            #endregion

            CurrentCharactersByBodyType = new Dictionary<BodyDefinitionSO, CharacterRecipeSO>();
            CurrentArchetypesByBodyType = new Dictionary<BodyDefinitionSO, CharacterRecipeSO>();

            RecipeHistory.Ensure();
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }
        #endregion

        #region Create new recipe

        public void DeselectArchetype() 
        {
            CurrentRecipe.BaseArchetype = null;
            RefreshBody();
        }

        public void SetNewRecipe(CharacterRecipeSO recipe, bool preserveArchetype = false, bool fromRecipePanel = false)
        {
            var previous = CurrentRecipe;
            bool bodyChanged = previous == null || previous.BodyDefinitionData != recipe.BodyDefinitionData;

            if (preserveArchetype && !bodyChanged && !recipe.IsArchetype)
                recipe.BaseArchetype = previous.BaseArchetype;

            SaveRecipeToCache(previous);
            SetCurrentRecipe(recipe);

            if (bodyChanged)
            {
                RefreshBody();
            }
            else
            {
                OnRecipeChanged?.Invoke(new RecipeChange
                {
                    PreviousRecipe = previous,
                    CurrentRecipe = CurrentRecipe,
                    Reason = RecipeChangeReason.RecipeReplaced
                });
                RefreshEditorMode();
            }

            // Only RecipeSelectionPanel passes this — version history / file import replace the
            // recipe the same way but must leave the expression selection marker/radius alone.
            if (fromRecipePanel)
                OnRecipeLoadedFromPanel?.Invoke(CurrentRecipe);

            OnCurrentCharacterReplaced?.Invoke(previous, CurrentRecipe);
        }

        public void ChangeBodyType(BodyDefinitionSO so) => ChangeBodyType(so, CurrentRecipe.IsArchetype);

        public void ChangeBodyType(BodyDefinitionSO so, bool isArchetype = false, CharacterRecipeSO baseArchetype = null, bool forceNewRecipe = false)
        {
            var previous = CurrentRecipe;

            if (CurrentRecipe != null)
            {
                SaveRecipeToCache(CurrentRecipe);

                if (isArchetype)
                {
                    if (CurrentArchetypesByBodyType.ContainsKey(so) && !forceNewRecipe)
                        SetCurrentRecipe(CurrentArchetypesByBodyType[so].CloneRuntime());
                    else
                        InitNewRecipe(so, isArchetype, baseArchetype);
                }
                else
                {
                    if (CurrentCharactersByBodyType.ContainsKey(so) && !forceNewRecipe)
                        SetCurrentRecipe(CurrentCharactersByBodyType[so].CloneRuntime());
                    else
                        InitNewRecipe(so, isArchetype, baseArchetype);
                }
            }
            else
                InitNewRecipe(so, isArchetype, baseArchetype);

            RefreshBody();
            OnCurrentCharacterReplaced?.Invoke(previous, CurrentRecipe);


            void InitNewRecipe(BodyDefinitionSO so, bool isArchetype, CharacterRecipeSO baseArchetype)
            {
                CharacterRecipeSO recipe;
                var startingArchetype = baseArchetype == null && isArchetype
                    ? DefinitionsManager.Instance.GetFirstStartingArchetypeForBodyType(so)
                    : null;

                if (startingArchetype != null)
                {
                    recipe = startingArchetype.CloneRuntime();
                }
                else if (baseArchetype == null)
                {
                    recipe = ScriptableObject.CreateInstance<CharacterRecipeSO>();
                    recipe.BodyDefinitionData = so;
                    recipe.Init(_blendShapeTranslationSO, so, isArchetype);
                    if (isArchetype == false)
                        Randomizer.Instance.Randomize(recipe, GetCharacterToRandomize(so), _blendShapeTranslationSO, freckleChance: CreatorFreckles.Chance);
                }
                else
                {
                    recipe = ScriptableObject.CreateInstance<CharacterRecipeSO>();
                    recipe.Init(_blendShapeTranslationSO, baseArchetype);
                }

                recipe.name = recipe.BodyDefinitionData.name + UnityEngine.Random.Range(0, 999);

                SetCurrentRecipe(recipe);
            }
        }

        private void SetCurrentRecipe(CharacterRecipeSO r)
        {
            if (SkinDetailFeature.Enabled && r.IsArchetype) r.SkinColor.Details = SkinDetailSettings.WithArchetypeRanges(r.SkinColor.Details, r.SkinColor.UsedTextures);
            CurrentRecipe = r;
            OnExpressionChanged?.Invoke(r, r.ExpressionPosition, r.ExpressionRadius);
            OnMouthOpenChanged?.Invoke(r, r.MouthOpen, r.ExpressionRadius);
        }

        private void SaveRecipeToCache(CharacterRecipeSO recipe)
        {
            if (recipe == null) return;
            var key = CurrentRecipe.BodyDefinitionData;
            if (recipe.IsArchetype)
            {
                if (CurrentArchetypesByBodyType.TryGetValue(key, out var prior))
                    RuntimeObjects.Destroy(prior);
                CurrentArchetypesByBodyType[key] = recipe;
            }
            else
            {
                if (CurrentCharactersByBodyType.TryGetValue(key, out var prior))
                    RuntimeObjects.Destroy(prior);
                CurrentCharactersByBodyType[key] = recipe;
            }
        }
        #endregion

        public void RefreshBody()
        {
            OnBodyDefinitionChanged?.Invoke(CurrentRecipe);
            OnRecipeChanged?.Invoke(new RecipeChange
            {
                CurrentRecipe = CurrentRecipe,
                Reason = RecipeChangeReason.BodyChanged
            });

            RefreshEditorMode();
        }

        public void NotifyRandomized(CharacterRecipeSO previousRecipe, RandomizerPanel.RandomizerMask randomizerMask)
        {
            OnRecipeRandomized?.Invoke(CurrentRecipe, previousRecipe, randomizerMask);
            OnRecipeChanged?.Invoke(new RecipeChange
            {
                PreviousRecipe = previousRecipe,
                CurrentRecipe = CurrentRecipe,
                Reason = RecipeChangeReason.Randomized,
                RandomizerMask = randomizerMask
            });

            RefreshEditorMode();
        }

        public void RestoreSnapshot(CharacterRecipeSO snapshot)
        {
            if (snapshot == null) return;

            bool bodyChanged = CurrentRecipe == null || CurrentRecipe.BodyDefinitionData != snapshot.BodyDefinitionData;
            var previousArchetype = !bodyChanged ? CurrentRecipe.BaseArchetype : null;
            SaveRecipeToCache(CurrentRecipe);
            SetCurrentRecipe(snapshot);

            if (bodyChanged)
            {
                RefreshBody();
                return;
            }

            if (!snapshot.IsArchetype)
                snapshot.BaseArchetype = previousArchetype;

            OnRecipeChanged?.Invoke(new RecipeChange
            {
                CurrentRecipe = CurrentRecipe,
                Reason = RecipeChangeReason.UndoRedo
            });

            RefreshEditorMode();
        }

        private void RefreshEditorMode()
        {
            bool isArchetype = CurrentRecipe != null && CurrentRecipe.IsArchetype;
            if (isArchetype == _lastIsArchetype) return;

            _lastIsArchetype = isArchetype;
            OnEditorModeChanged?.Invoke(isArchetype);
        }

        #region Overrides
        public void SetOverrides(BlendShapeTranslationSO.Categories category, bool? baseOverride, bool? colorOverride = null)
        {
            CurrentRecipe.SetOverride(category, baseOverride, colorOverride);
            OnRecipeChanged?.Invoke(new RecipeChange
            {
                CurrentRecipe = CurrentRecipe,
                Reason = RecipeChangeReason.OverridesChanged
            });
        }
        #endregion

        public CharacterRecipeSO GetCharacterToRandomize(BodyDefinitionSO so = null)
        {
            var recipes = new List<CharacterRecipeSO>();
            foreach (var recipe in _defaultCharacters)
                if (recipe.BodyDefinitionData == so || so == null)
                    recipes.Add(recipe);

            if (recipes.Count > 0)
                return recipes[UnityEngine.Random.Range(0, recipes.Count)];
            else
                return null;
        }

        public CharacterRecipeSO GetArchetypeToRandomize(CharacterRecipeSO recipe = null)
        {
            if (recipe?.BaseArchetype != null)
                return recipe.BaseArchetype;

            var recipes = new List<CharacterRecipeSO>();
            foreach (var defaultRecipe in _defaultArchetypes)
                if (defaultRecipe.BodyDefinitionData == recipe || recipe == null)
                    recipes.Add(defaultRecipe);

            if (recipes.Count > 0)
                return recipes[UnityEngine.Random.Range(0, recipes.Count)];
            else
                return null;
        }

        #region Coloring
        public void SetSkinDetails(SkinDetailSettings details)
        {
            if (!details.Validate(out string error)) throw new ArgumentException(error, nameof(details));
            if (CurrentRecipe.SkinColor.Details.Equals(details)) return;
            CurrentRecipe.SkinColor.Details = details;
            NotifySkinDetailsChanged();
        }

        public void UpgradeLegacyFreckles()
        {
            if (CurrentRecipe.SkinColor.Details.FreckleMode != FreckleMode.Legacy) return;
            CurrentRecipe.UpgradeLegacyFreckles();
            NotifySkinDetailsChanged();
        }

        public void PreviewSkinDetails(Func<SkinDetailSettings, SkinDetailSettings> preview) => OnSkinDetailsPreview?.Invoke(preview);

        private void NotifySkinDetailsChanged()
        {
            OnSkinDetailsChanged?.Invoke(CurrentRecipe);
            OnRecipeChanged?.Invoke(new RecipeChange { CurrentRecipe = CurrentRecipe, Reason = RecipeChangeReason.SkinDetailsChanged });
        }

        public void SetUsedTextures(List<int> usedTextures)
        {
            var oldPalettes = CurrentRecipe.SkinColor.GetSkinColorsOfTypeAsPalettes(ColorCategory.Skin);
            CurrentRecipe.SkinColor.SetUsedTextures(usedTextures);
            OnSkinColorSelected?.Invoke(_currentRecipe, _currentRecipe.SkinColor, ColorCategory.Skin, oldPalettes);
        }

        public void SetSkinColorPresetData(List<Palette> palettes, ColorCategory type = ColorCategory.Skin)
        {
            var oldPalettes = CurrentRecipe.SkinColor.GetSkinColorsOfTypeAsPalettes(type);
            FreckleLooks.Colouring before = default;
            bool follow = type == ColorCategory.Skin && FrecklesFollowSkin(out before);
            CurrentRecipe.SkinColor.SetSkinColorsOfType(type, palettes);
            bool toneMoved = follow && MoveFreckleTone(before);
            if (debugColoring)
            {
                var color = palettes[0].Colors[0].Color;
                Debug.Log(string.Format("RecipeManager - <color=white>Set {0} skin to color</color> <color=#{1}>██</color>:{2}", type.ToString(), ColorUtility.ToHtmlStringRGB(color), color.ToString()));
            }

            OnSkinColorSelected?.Invoke(CurrentRecipe, CurrentRecipe.SkinColor, type, oldPalettes);
            // Same frame, so the history keeps the colour and the tone as one undo step.
            if (toneMoved) NotifySkinDetailsChanged();
        }

        // Freckle tone follows the skin colour: the stored tone is absolute (a colour from light ginger to dark brown), and
        // a look picks it for the skin and hair (FreckleLooks.Tone). When the user picks another skin colour for a
        // character with freckles, the tone moves by the difference between the suggested tone for the new and the old
        // colouring, so the freckles look as fitting as a fresh look click would make them and the user's own tone
        // adjustment stays as an offset. Archetypes (tone ranges) and characters without freckles are left alone.
        private bool FrecklesFollowSkin(out FreckleLooks.Colouring before)
        {
            before = default;
            if (CurrentRecipe == null || CurrentRecipe.IsArchetype) return false;
            var details = CurrentRecipe.SkinColor.Details;
            if (details.FreckleMode != FreckleMode.Procedural || details.Freckles <= 0f && string.IsNullOrEmpty(details.FrecklePaint)) return false;
            before = FreckleLooks.Colouring.Of(RecipeSerializer.ToDto(CurrentRecipe));
            return true;
        }

        private bool MoveFreckleTone(FreckleLooks.Colouring before)
        {
            // A padlocked tone stays (CreatorLocks).
            if (CreatorLocks.IsLocked(CreatorLocks.Tone)) return false;
            var after = FreckleLooks.Colouring.Of(RecipeSerializer.ToDto(CurrentRecipe));
            float shift = FreckleLooks.SuggestedTone(after) - FreckleLooks.SuggestedTone(before);
            if (Mathf.Abs(shift) < 1e-4f) return false;
            var details = CurrentRecipe.SkinColor.Details;
            details.Tone = Mathf.Clamp01(details.Tone + shift);
            if (details.Equals(CurrentRecipe.SkinColor.Details)) return false;
            CurrentRecipe.SkinColor.Details = details;
            return true;
        }

        public void SetCategoryWideColorPresetData(Slots bodySlot, Palette colorPalettes) =>
            SetCategoryWideColorPresetData(bodySlot, new List<Palette>() { colorPalettes });
        public void SetCategoryWideColorPresetData(Slots bodySlot, List<Palette> colorPalettes)
        {
            var oldPalette = CurrentRecipe.GetCategoryWideColorData(bodySlot);
            CurrentRecipe.SetCategoryWideColorData(bodySlot, colorPalettes);
            OnCategoryWideColorPresetSelected?.Invoke(CurrentRecipe, CurrentRecipe.GetSlot(bodySlot), oldPalette);
        }

        public ColorPresetInfo GetSlotColorPresetData(DefinitionBaseSO definition) => GetSlotOptionPresetData(definition)?.ColorPresetData;
        public CharacterRecipeSlotData.Options.SlotOption GetSlotOptionPresetData(DefinitionBaseSO definition) => CurrentRecipe.FindAppearanceOption(definition);

        public void SetSlotColorPresetData(DefinitionBaseSO definition, Palette colorPalettes) =>
            SetSlotColorPresetData(definition, new List<Palette>() { colorPalettes });
        public void SetSlotColorPresetData(DefinitionBaseSO definition, List<Palette> colorPalettes)
        {
            if (debugColoring)
            {
                var color = colorPalettes[0].Colors[0].Color;
                Debug.Log(string.Format("RecipeManager - <color=white>Set slot {1} to color</color> <color=#{0}>██</color>:{2}", ColorUtility.ToHtmlStringRGB(color), definition.ReferenceSlot.BodySlot.ToString(), color.ToString()));
            }

            var referenceSlot = definition.ReferenceSlot;
            foreach (var slot in CurrentRecipe.SlotData)
            {
                if (slot.Slot != referenceSlot.BodySlot) continue;

                foreach (var option in slot.AvailableOptions.SlotOptions)
                    if (CurrentRecipe.IsSameAppearanceOption(option.Definition, definition))
                    {
                        SetColor(option);
                        break;
                    }
                foreach (var option in slot.SupportingOptions.SlotOptions)
                    if (CurrentRecipe.IsSameAppearanceOption(option.Definition, definition))
                    {
                        SetColor(option);
                        break;
                    }

                void SetColor(CharacterRecipeSlotData.Options.SlotOption option)
                {
                    var oldPalette = option.ColorPresetData.GetColorPresetsList();
                    option.ColorPresetData.SetColorPresets(colorPalettes, option.Definition?.ReferenceTintSlot);
                    OnSlotColorPresetSelected?.Invoke(CurrentRecipe, option, oldPalette);
                }
            }
        }

        public void SetEyeColorPreset(
            RangedFloat irisRadius = null,
            RangedFloat irisSoftness = null,
            RangedFloat irisDepth = null,
            RangedFloat irisDetail = null,
            RangedFloat irisDetailDensity = null,
            RangedFloat pupilRadius = null,
            RangedFloat pupilSoftness = null,
            RangedFloat specRadius = null,
            RangedFloat specSoftness = null,
            RangedFloat shadowRadius = null,
            RangedFloat shadowOffset = null,
            RangedFloat shadowSoftness = null,
            RangedFloat shadowLightness = null)
        {
            var preset = _currentRecipe.EyeColor;
            string changedField = null;
            if (irisRadius        != null) { preset.IrisRadius        = irisRadius;        changedField = nameof(EyeColorPreset.IrisRadius); }
            if (irisSoftness      != null) { preset.IrisSoftness      = irisSoftness;      changedField = nameof(EyeColorPreset.IrisSoftness); }
            if (irisDepth         != null) { preset.IrisDepth         = irisDepth;         changedField = nameof(EyeColorPreset.IrisDepth); }
            if (irisDetail        != null) { preset.IrisDetail        = irisDetail;        changedField = nameof(EyeColorPreset.IrisDetail); }
            if (irisDetailDensity != null) { preset.IrisDetailDensity = irisDetailDensity; changedField = nameof(EyeColorPreset.IrisDetailDensity); }
            if (pupilRadius       != null) { preset.PupilRadius       = pupilRadius;       changedField = nameof(EyeColorPreset.PupilRadius); }
            if (pupilSoftness     != null) { preset.PupilSoftness     = pupilSoftness;     changedField = nameof(EyeColorPreset.PupilSoftness); }
            if (specRadius        != null) { preset.SpecRadius        = specRadius;        changedField = nameof(EyeColorPreset.SpecRadius); }
            if (specSoftness      != null) { preset.SpecSoftness      = specSoftness;      changedField = nameof(EyeColorPreset.SpecSoftness); }
            if (shadowRadius      != null) { preset.ShadowRadius      = shadowRadius;      changedField = nameof(EyeColorPreset.ShadowRadius); }
            if (shadowOffset      != null) { preset.ShadowOffset      = shadowOffset;      changedField = nameof(EyeColorPreset.ShadowOffset); }
            if (shadowSoftness    != null) { preset.ShadowSoftness    = shadowSoftness;    changedField = nameof(EyeColorPreset.ShadowSoftness); }
            if (shadowLightness   != null) { preset.ShadowLightness   = shadowLightness;   changedField = nameof(EyeColorPreset.ShadowLightness); }
            OnEyeColorPresetChanged?.Invoke(_currentRecipe, preset, changedField);
        }

        public void PreviewEyeColorField(string fieldName, float value) =>
            OnEyeColorPreview?.Invoke(_currentRecipe, fieldName, value);

        public void SetExpression(Vector2 position, float radius)
        {
            if (_currentRecipe.IsArchetype)
            {
                _currentRecipe.ExpressionPosition = position;
                _currentRecipe.ExpressionRadius = radius;
                OnExpressionChanged?.Invoke(_currentRecipe, position, radius);
                return;
            }

            // NPCs never persist a range: (position, radius) is the session-wide square being moved,
            // so roll one fixed dot from it and store only that (radius 0) on the recipe.
            SessionExpressionPosition = position;
            SessionExpressionRadius = radius;

            var dot = Randomizer.GetRandomExpressionPoint(position, radius);
            _currentRecipe.ExpressionPosition = dot;
            _currentRecipe.ExpressionRadius = 0f;
            OnExpressionChanged?.Invoke(_currentRecipe, dot, 0f);
        }

        public void PreviewExpression(Vector2 position)
        {
            OnExpressionPreview?.Invoke(position);
        }

        // radius is the randomization spread around value — always the same ExpressionRadius already
        // shown on the 2D map's radius slider, not a value of its own.
        public void SetMouthOpen(float value, float radius)
        {
            if (_currentRecipe.IsArchetype)
            {
                _currentRecipe.MouthOpen = value;
                OnMouthOpenChanged?.Invoke(_currentRecipe, value, radius);
                return;
            }

            SessionMouthOpenValue = value;

            float dot = Randomizer.GetRandomMouthOpenValue(value, radius);
            _currentRecipe.MouthOpen = dot;
            OnMouthOpenChanged?.Invoke(_currentRecipe, dot, 0f);
        }

        public void PreviewMouthOpen(float value)
        {
            OnMouthOpenPreview?.Invoke(value);
        }

        public void SetAccessorySlotColorPresetData(AccessoryDefinitionSO definition, Palette colorPalettes) =>
            SetAccessorySlotColorPresetData(definition, new List<Palette>() { colorPalettes });
        public void SetAccessorySlotColorPresetData(AccessoryDefinitionSO definition, List<Palette> colorPalettes)
        {
            if (debugColoring)
            {
                var color = colorPalettes[0].Colors[0].Color;
                Debug.Log(string.Format("RecipeManager - <color=white>Set accessory {1} to color</color> <color=#{0}>██</color>:{2}", ColorUtility.ToHtmlStringRGB(color), definition.AccessoryType.ToString(), color.ToString()));
            }

            foreach (var accessory in _currentRecipe.AccessoryData)
            {
                if (accessory.AccessoryType != definition.AccessoryType) continue;

                foreach (var option in accessory.AvailableOptions.SlotOptions)
                    if (option.Definition == definition)
                    {
                        SetColor(option);
                        break;
                    }

                void SetColor(CharacterRecipeSlotData.Options.SlotOption option)
                {
                    var oldPalettes = option.ColorPresetData.GetColorPresetsList();
                    option.ColorPresetData.SetColorPresets(colorPalettes, option.Definition?.ReferenceTintSlot);
                    OnAccessoryColorPresetSelected?.Invoke(_currentRecipe, option, oldPalettes);
                }
            }
        }
        #endregion

        #region Clothing/Accessories

        public void SetAppearenceOptionWeight(DefinitionBaseSO definition, float weight)
        {
            if (definition == null) return;

            var slotOption = GetSlotOptionPresetData(definition);
            if (slotOption == null) return;

            slotOption.Weight = weight;
            OnAppearenceOptionWeightChanged?.Invoke(_currentRecipe, slotOption);
        }

        public void AddAppearanceOption(DefinitionBaseSO newDefinitionBase, bool? replaceItemOnSameSlot = null)
        {
            if (newDefinitionBase == null) return;
            if (IsAppearanceOptionEquipped(newDefinitionBase)) return;
            var creator = CharacterCreator.Instance;
            creator.BeginBatch();
            try { AddAppearanceOptionBatched(newDefinitionBase, replaceItemOnSameSlot); }
            finally { creator.EndBatch(); }
        }

        private void AddAppearanceOptionBatched(DefinitionBaseSO newDefinitionBase, bool? replaceItemOnSameSlot)
        {
            // Archetypes define the pool of items that CAN be randomly picked, so incompatible
            // items are allowed to coexist there — Randomizer is the one that has to keep the
            // final, concrete pick mutually compatible (see Randomizer.PickCompatible). A real
            // character can't actually wear both at once, so bump the conflicting one automatically
            // and let the MessageBoard tell the user what happened instead of asking first.
            if (!_currentRecipe.IsArchetype)
            {
                var conflicts = _currentRecipe.GetIncompatibleEquippedOptions(newDefinitionBase);
                if (conflicts.Count > 0)
                {
                    string conflictNames = string.Join(", ", conflicts.Select(c => c.UIName));
                    string message = conflicts.Count == 1
                        ? $"{conflictNames} was removed because it conflicts with {newDefinitionBase.UIName}."
                        : $"{conflictNames} were removed because they conflict with {newDefinitionBase.UIName}.";

                    foreach (var conflict in conflicts)
                        RemoveAppearanceOption(conflict);
                    MessageBoard.Instance.Show(message);
                }
            }
            // In archetype mode any item can be added to the pool, but if it's incompatible with
            // EVERY option already in another slot's pool, that pairing could never be randomized
            // into a valid character — add an Empty option to the broken slot(s) as a guaranteed
            // fallback instead of silently leaving the archetype unrandomizable.
            else if (newDefinitionBase is not AccessoryDefinitionSO)
            {
                var newSlot = _currentRecipe.GetSlot(newDefinitionBase.ReferenceSlot.BodySlot);
                var brokenSlots = _currentRecipe.GetSlotsFullyIncompatibleWith(newDefinitionBase, newSlot);
                if (brokenSlots.Count > 0)
                {
                    string slotNames = string.Join(", ", brokenSlots.Select(s => s.Slot.ToString()));

                    foreach (var slot in brokenSlots)
                        _currentRecipe.AddEmptyOptionToSlot(slot);
                    MessageBoard.Instance.Show($"No {slotNames} option was compatible with {newDefinitionBase.UIName}, so an Empty {slotNames} option was added to keep this archetype randomizable.");
                }
            }

            AddAppearanceOptionInternal(newDefinitionBase, replaceItemOnSameSlot);
        }

        private void AddAppearanceOptionInternal(DefinitionBaseSO newDefinitionBase, bool? replaceItemOnSameSlot)
        {
            CharacterCreator.Instance.SetCamerasPosition(newDefinitionBase);

            replaceItemOnSameSlot ??= _currentRecipe.IsArchetype == false;

            var slotOptions = _currentRecipe.GetAppearanceOptionsOfType(newDefinitionBase);
            var optionsOnSlot = slotOptions == null ? null : new List<CharacterRecipeSlotData.Options.SlotOption>(slotOptions);

            if (newDefinitionBase is AccessoryDefinitionSO newAccessory)
                AddAccessory(newAccessory);
            else
                AddOutfit(newDefinitionBase);

            //we're equipping an item on a slot that's already filled so we must remove the old item first
            if (replaceItemOnSameSlot.Value)
            {
                if (optionsOnSlot != null)
                {
                    for (int i = optionsOnSlot.Count - 1; i >= 0; i--)
                        RemoveAppearanceOption(optionsOnSlot[i].Definition);
                }
            }
        }

        public bool IsAppearanceOptionEquipped(DefinitionBaseSO newDefinitionBase) => _currentRecipe.IsAppearanceOptionEquipped(newDefinitionBase);

        public void RemoveAppearanceOption(DefinitionBaseSO removedDefinitionBase)
        {
            if (removedDefinitionBase == null) return;
            if (IsAppearanceOptionEquipped(removedDefinitionBase) == false) return;

            // Same reasoning as the archetype branch in AddAppearanceOption: removing the last
            // option compatible with something else already equipped would make that pairing
            // unrandomizable, so add the Empty-option fallback automatically instead of leaving it
            // unrandomizable, and let the MessageBoard explain the side effect afterward.
            if (_currentRecipe.IsArchetype && removedDefinitionBase is not AccessoryDefinitionSO)
            {
                var slot = _currentRecipe.GetSlot(removedDefinitionBase.ReferenceSlot.BodySlot);
                bool isEmptyPlaceholder = removedDefinitionBase == DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(slot.Slot);

                // Disabling the very last real option in a category can't leave anything worse off
                // than "no option equipped" — that's just the Empty option, so apply it directly and
                // silently (no message needed, nothing surprising happened).
                bool isLastOption = slot.AvailableOptions.SlotOptions.All(o => o.Definition == null || o.Definition == removedDefinitionBase);
                if (isLastOption)
                {
                    // Empty is already the fallback there's nothing left to fall back to, so
                    // unequipping the last remaining option (Empty itself) is a no-op.
                    if (isEmptyPlaceholder) return;

                    RemoveAppearanceOptionInternal(removedDefinitionBase);
                    _currentRecipe.AddEmptyOptionToSlot(slot);
                    return;
                }

                var stranded = _currentRecipe.GetItemsStrandedByRemoving(slot, removedDefinitionBase);
                if (stranded.Count > 0)
                {
                    string strandedNames = string.Join(", ", stranded.Select(s => s.UIName));

                    RemoveAppearanceOptionInternal(removedDefinitionBase);

                    if (isEmptyPlaceholder)
                    {
                        MessageBoard.Instance.Show($"Removed {removedDefinitionBase.UIName}. This leaves no {slot.Slot} option compatible with {strandedNames}.");
                    }
                    else
                    {
                        _currentRecipe.AddEmptyOptionToSlot(slot);
                        MessageBoard.Instance.Show($"Removed {removedDefinitionBase.UIName}. An Empty {slot.Slot} option was added to keep {strandedNames} compatible so this archetype can still be randomized — you may want to activate another compatible {slot.Slot} option instead.");
                    }
                    return;
                }
            }

            RemoveAppearanceOptionInternal(removedDefinitionBase);
        }

        private void RemoveAppearanceOptionInternal(DefinitionBaseSO removedDefinitionBase)
        {
            if (removedDefinitionBase is AccessoryDefinitionSO removedAccessory)
            {
                RemoveAccessory(removedAccessory);
                OnAccessoriesRemoved?.Invoke(_currentRecipe, removedAccessory);
            }
            else
            {
                RemoveOutfit(removedDefinitionBase);
                OnAppearanceOptionsRemoved?.Invoke(_currentRecipe, removedDefinitionBase);
            }
        }

        public void RandomizeAppearanceOptions(Slots slot)
        {
            OnRandomizeAppearanceOptions?.Invoke(_currentRecipe, slot);
        }
        
        public void RemoveAppearanceOnSlot(Slots slot)
        {
            var options = _currentRecipe.GetOptionsOnSlot(slot);
            var creator = CharacterCreator.Instance;
            creator.BeginBatch();
            try
            {
                for (int i = options.Count - 1; i >= 0; i--)
                    RemoveAppearanceOption(options[i]?.Definition);
            }
            finally { creator.EndBatch(); }
        }

        public void AddAppearanceOptions(List<DefinitionBaseSO> definitions)
        {
            if (definitions == null || definitions.Count == 0) return;

            var slotToDefinition = new Dictionary<Slots, DefinitionBaseSO>();
            var typeToAccessory = new Dictionary<AccessoryTypeEnum, AccessoryDefinitionSO>();

            foreach (var definition in definitions)
            {
                if (definition == null || IsAppearanceOptionEquipped(definition))
                    continue;

                if (definition is AccessoryDefinitionSO accessory)
                {
                    AddAccessoryNoEvent(accessory);
                    typeToAccessory[accessory.AccessoryType] = accessory;
                }
                else
                {
                    var slot = AddOutfitNoEvent(definition);
                    if (slot != Slots.None)
                        slotToDefinition[slot] = definition;
                }
            }

            foreach (var kvp in slotToDefinition)
                OnAppearanceOptionsAdded?.Invoke(_currentRecipe, kvp.Value);

            foreach (var kvp in typeToAccessory)
                OnAccessoriesAdded?.Invoke(_currentRecipe, kvp.Value);
        }

        private Slots AddOutfitNoEvent(DefinitionBaseSO newDefinitionBase)
        {
            if (newDefinitionBase.ReferenceSlot == null)
            {
                Debug.LogError("Incompatible slot count found in definition");
                return Slots.None;
            }

            var newSlot = newDefinitionBase.ReferenceSlot;
            var slot = _currentRecipe.SlotData.FirstOrDefault(s => s.Slot == newSlot.BodySlot);
            if (slot == null) return Slots.None;

            var hairSo = newDefinitionBase as HairDefinitionSO;
            var beardSo = newDefinitionBase as FacialHairDefinitionSO;

            if (beardSo != null)
                slot.SupportingOptions.SelectedOption = new CharacterRecipeSlotData.Options.SlotOption(slot, newDefinitionBase);
            else if (slot.Slot == Slots.Head && hairSo != null)
            {
                if (hairSo.IsHairBang)
                    slot.SupportingOptions.SelectedOption = new CharacterRecipeSlotData.Options.SlotOption(slot, newDefinitionBase);
                else
                {
                    slot.AvailableOptions.SelectedOption = new CharacterRecipeSlotData.Options.SlotOption(slot, newDefinitionBase);
                    _currentRecipe.UpdateCompatibleBangs(slot);
                }
            }
            else
                slot.AvailableOptions.SelectedOption = new CharacterRecipeSlotData.Options.SlotOption(slot, newDefinitionBase);

            return slot.Slot;
        }

        private void AddAccessoryNoEvent(AccessoryDefinitionSO newAccessory)
        {
            var accessoryData = _currentRecipe.GetAccessoryData(newAccessory.AccessoryType);
            if (accessoryData != null)
                accessoryData.AvailableOptions.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(accessoryData, newAccessory));
        }

        public void RemoveAppearanceOptions(List<DefinitionBaseSO> definitions)
        {
            if (definitions == null || definitions.Count == 0) return;

            var slotToDefinition = new Dictionary<Slots, DefinitionBaseSO>();
            var typeToAccessory = new Dictionary<AccessoryTypeEnum, AccessoryDefinitionSO>();

            foreach (var definition in definitions)
            {
                if (definition == null || IsAppearanceOptionEquipped(definition) == false)
                    continue;

                if (definition is AccessoryDefinitionSO accessory)
                {
                    RemoveAccessory(accessory);
                    typeToAccessory[accessory.AccessoryType] = accessory;
                }
                else
                {
                    RemoveOutfit(definition);
                    slotToDefinition[definition.ReferenceSlot.BodySlot] = definition;
                }
            }

            foreach (var kvp in slotToDefinition)
                OnAppearanceOptionsRemoved?.Invoke(_currentRecipe, kvp.Value);

            foreach (var kvp in typeToAccessory)
                OnAccessoriesRemoved?.Invoke(_currentRecipe, kvp.Value);
        }



        #region Outfits
        // Archetype-aware Top/Bottom-vs-Top_Bottom exclusivity and the hair/beard slot special
        // casing now live on CharacterRecipeSO.AddAppearanceOption/RemoveAppearanceOption, so
        // they're reusable outside RecipeManager. These stay as thin wrappers so debug logging and
        // event firing (handled by the callers below) don't change.
        private void RemoveOutfit(DefinitionBaseSO newDefinitionBase)
        {
            if (debugClothingAndAccessories)
            {
                if (newDefinitionBase != null && newDefinitionBase.HasPrefabTemplate)
                    Debug.Log(string.Format("RecipeManager - <color=red>removed outfit</color> <color=yellow>{0}</color>:{1}", newDefinitionBase.ReferenceSlot.BodySlot.ToString(), newDefinitionBase.name));
                else
                    Debug.Log(string.Format("RecipeManager - <color=red>removed outfit</color> <color=yellow>{0}</color>:{1}", newDefinitionBase.ReferenceSlot.BodySlot.ToString(), newDefinitionBase?.UIName ?? "NULL"));
            }

            _currentRecipe.RemoveAppearanceOption(newDefinitionBase);
        }

        private void AddOutfit(DefinitionBaseSO newDefinitionBase)
        {
            if (debugClothingAndAccessories)
            {
                if (newDefinitionBase != null && newDefinitionBase.HasPrefabTemplate)
                    Debug.Log(string.Format("RecipeManager - <color=#00ff00>added outfit</color> <color=yellow>{0}</color>:{1}", newDefinitionBase.ReferenceSlot.BodySlot.ToString(), newDefinitionBase.name));
                else
                    Debug.Log(string.Format("RecipeManager - <color=#00ff00>added outfit</color> <color=yellow>{0}</color>:{1}", newDefinitionBase.ReferenceSlot.BodySlot.ToString(), newDefinitionBase?.UIName ?? "NULL"));
            }

            _currentRecipe.AddAppearanceOption(newDefinitionBase, replaceItemOnSameSlot: false);
            OnAppearanceOptionsAdded?.Invoke(_currentRecipe, newDefinitionBase);
        }
        #endregion

        #region Hat style
        public void SetHatStyle(HatStyle style, string personality)
        {
            if (_currentRecipe == null) return;
            _currentRecipe.HatStyle.Style = style;
            _currentRecipe.HatStyle.Personality = personality ?? "";
            OnHatStyleChanged?.Invoke(_currentRecipe);
        }

        // How far down the nose the glasses sit (0 as made, 1 as low as they go on this face).
        public void SetGlassesDown(float down)
        {
            if (_currentRecipe == null || _currentRecipe.IsArchetype) return;
            down = GlassesStyleSettings.Clean(down);
            if (_currentRecipe.GlassesStyle.Down == down) return;
            _currentRecipe.GlassesStyle.Down = down;
            OnGlassesStyleChanged?.Invoke(_currentRecipe);
        }

        public void SetArchetypeHatStyle(HatStyleMode mode, List<HatPersonalityChoice> personalities)
        {
            if (_currentRecipe == null) return;
            _currentRecipe.HatStyle.Mode = mode;
            _currentRecipe.HatStyle.Personalities = personalities != null ? personalities.ConvertAll(choice => choice.Copy()) : new List<HatPersonalityChoice>();
            OnHatStyleChanged?.Invoke(_currentRecipe);
        }

        // An archetype's glasses rule (the archetype panel's Glasses style box): how many of its glasses wearers wear them
        // low, and how low. The archetype's previews each roll their glasses again under it.
        internal void SetArchetypeGlassesRule(GlassesStyleSettings rule)
        {
            if (_currentRecipe == null || !_currentRecipe.IsArchetype || rule == null) return;
            var current = _currentRecipe.GlassesStyle;
            if (current.Mode == rule.Mode && current.Chance == rule.Chance && current.Min == rule.Min && current.Max == rule.Max) return;
            current.Mode = rule.Mode;
            current.Chance = rule.Chance;
            current.Min = rule.Min;
            current.Max = rule.Max;
            OnGlassesStyleChanged?.Invoke(_currentRecipe);
        }

        // A new style for the character's hat: as the loaded archetype or the creator's Random hats switch says, or in
        // the given personality's way. Only the person's clicks come here, so it always gives a style (Off rolls personalities).
        public void RollHatStyle(string personality)
        {
            if (_currentRecipe == null || _currentRecipe.IsArchetype) return;
            Randomizer.Instance.RandomizeHatStyle(_currentRecipe, _currentRecipe.BaseArchetype, personality, clicked: true);
            OnHatStyleChanged?.Invoke(_currentRecipe);
        }

        // A different hat keeps the wearer's way of wearing it: the style moves to the new hat's own limits, or, when
        // the personality doesn't suit it (a backwards cap swapped for a fedora), a new one is rolled.
        private void RefitHatStyle(string previousHat, AccessoryDefinitionSO newHat)
        {
            var settings = _currentRecipe.HatStyle;
            if (_currentRecipe.IsArchetype || newHat == null || !newHat.HasPrefabTemplate || previousHat == newHat.Id) return;
            var to = HatProfiles.For(newHat.Id);
            var personality = HatPersonalities.Find(settings.Personality);
            if (personality != null && (personality.Suits & to.Kind) == 0)
            {
                Randomizer.Instance.RandomizeHatStyle(_currentRecipe, _currentRecipe.BaseArchetype);
                return;
            }
            if (settings.Style.IsDefault) return;
            var from = HatProfiles.For(previousHat);
            settings.Style = to.CarryFrom(from, settings.Style);
        }
        #endregion

        #region Accessories
        private void AddAccessory(AccessoryDefinitionSO newAccessory)
        {
            string previousHat = newAccessory != null && newAccessory.AccessoryType == AccessoryTypeEnum.Hat
                ? _currentRecipe.AccessoryData.Find(slot => slot.AccessoryType == AccessoryTypeEnum.Hat)?.AvailableOptions.SelectedOption?.Definition?.Id : null;
            if (debugClothingAndAccessories)
            {
                if (newAccessory != null && newAccessory.HasPrefabTemplate)
                    Debug.Log(string.Format("RecipeManager - <color=#00ff00>added accessory</color> <color=cyan>{0}</color>:{1}", newAccessory.AccessoryType.ToString(), newAccessory.name));
                else
                    Debug.Log(string.Format("RecipeManager - <color=#00ff00>added accessory</color> <color=cyan>{0}</color>:{1}", newAccessory.AccessoryType.ToString(), "NULL"));
            }

            _currentRecipe.AddAppearanceOption(newAccessory, replaceItemOnSameSlot: false);
            if (newAccessory != null && newAccessory.AccessoryType == AccessoryTypeEnum.Hat) RefitHatStyle(previousHat, newAccessory);
            OnAccessoriesAdded?.Invoke(_currentRecipe, newAccessory);
        }

        public void RemoveAllAccessories()
        {
            for (int i = _currentRecipe.AccessoryData.Count - 1; i >= 0; i--)
            {
                var accessory = _currentRecipe.AccessoryData[i];
                for (int j = accessory.AvailableOptions.SlotOptions.Count - 1; j >= 0; j--)
                {
                    var option = accessory.AvailableOptions.SlotOptions[j];
                    RemoveAccessory(option.Definition as AccessoryDefinitionSO);
                    OnAccessoriesRemoved?.Invoke(_currentRecipe, option.Definition);
                }
            }
        }

        public void RandomizeAccessories(AccessoryTypeEnum type)
        {
            OnRandomizeAccessories?.Invoke(_currentRecipe, type);
        }
        
        private void RemoveAccessory(AccessoryDefinitionSO accessorySO)
        {
            if (debugClothingAndAccessories)
            {
                if (accessorySO != null && accessorySO.HasPrefabTemplate)
                    Debug.Log(string.Format("RecipeManager - <color=red>removed accessory</color> <color=cyan>{0}</color>:{1}", accessorySO.AccessoryType.ToString(), accessorySO.name));
                else
                    Debug.Log(string.Format("RecipeManager - <color=red>removed accessory</color> <color=cyan>{0}</color>:{1}", accessorySO.AccessoryType.ToString(), "NULL"));
            }

            _currentRecipe.RemoveAppearanceOption(accessorySO);
        }
        #endregion
        #endregion

        #region Blend Shapes and Height

        public void SetBlendShapeWeight(BlendShapesData blendShapeData, RangedFloat weight) =>
            SetBlendShapeWeight(blendShapeData.BlendShapeName, weight);

        public void SetBlendShapeWeight(List<BlendShapesData> blendShapeDataList, List<RangedFloat> weightList) =>
            SetBlendShapeWeight(blendShapeDataList.Select(b => b.BlendShapeName).ToList(), weightList);

        public void SetBlendShapeWeight(string blendShapeName, RangedFloat weight) =>
            SetBlendShapeWeight(new List<string> { blendShapeName }, new List<RangedFloat> { weight });

        public void SetBlendShapeWeight(List<string> blendShapeNames, List<RangedFloat> weightList)
        {
            var totalList = new List<BlendShapesData>();

            for (int i = 0; i < blendShapeNames.Count && i < weightList.Count; i++)
            {
                _currentRecipe.SetBlendShapeValue(_blendShapeTranslationSO, blendShapeNames[i], weightList[i]);

                var translation = _blendShapeTranslationSO.GetTranslation(blendShapeNames[i], out _);

                var blendShape = _currentRecipe.GetBlendShape(translation.BlendShape);
                if (blendShape != null)
                    totalList.Add(blendShape);

                if (!string.IsNullOrEmpty(translation.NegativeBlendShape))
                {
                    blendShape = _currentRecipe.GetBlendShape(translation.NegativeBlendShape);
                    if (blendShape != null)
                        totalList.Add(blendShape);
                }
            }

            // Archetypes keep their full authored ranges — only a concrete recipe being live-edited
            // gets a partner blend shape pulled down automatically (see Translation.MaxSum). Applied
            // once, after every requested value above is already set, so — when this call is a batch
            // (e.g. the category "Randomize" button) — a later entry in the same batch can't undo an
            // adjustment made because of an earlier one.
            if (!_currentRecipe.IsArchetype)
                for (int i = 0; i < blendShapeNames.Count; i++)
                {
                    totalList.AddRange(_currentRecipe.EnforceMaxSum(_blendShapeTranslationSO, blendShapeNames[i]));
                    totalList.AddRange(_currentRecipe.EnsureTieInto(_blendShapeTranslationSO, blendShapeNames[i]));
                }

            OnBlendShapesUpdated?.Invoke(_currentRecipe, totalList);
        }

        public void PreviewBlendShapeValue(BlendShapesData blendShapeData, float value) =>
            OnBlendShapePreview?.Invoke(_currentRecipe, blendShapeData, value);

        public RangedFloat GetHeight(HeightControlData.HeightControlSectionEnum section)
        {
            if (_currentRecipe == null) return null;

            return _currentRecipe.HeightData.GetHeight(section);
        }

        public void SetHeight(HeightControlData.HeightControlSectionEnum section, RangedFloat value)
        {
            var heightdata = _currentRecipe.HeightData;
            heightdata.SetHeight(section, value, _blendShapeTranslationSO);
            OnHeightUpdated?.Invoke(_currentRecipe, heightdata, section);
        }

        public void PreviewHeightValue(HeightControlData.HeightControlSectionEnum section, float value) =>
            OnHeightPreview?.Invoke(_currentRecipe, section, value);
        #endregion

        #region Saving and Loading Slot Blend Shape

        public void DeleteSlotBlendShapes(BlendShapeListSO blendShapeList)
        {
            var slot = blendShapeList.Slot;
            if (RuntimeBlendShapePresetStore.Delete(blendShapeList))
            {
                OnSlotBlendShapeSavesUpdated?.Invoke(DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(slot));
                return;
            }

#if UNITY_EDITOR
            if (Application.isPlaying) return;
            AssetDatabase.RemoveObjectFromAsset(blendShapeList);
            UnityEngine.Object.DestroyImmediate(blendShapeList, true);
            AssetDatabase.SaveAssets();
#endif

            DefinitionsManager.Instance.CacheDefinitions();
            OnSlotBlendShapeSavesUpdated?.Invoke(DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(slot));
        }

        // Non-custom (bundled/built-in) presets are never silently overwritten: with Dev Mode off,
        // a name collision with one auto-renames the new save instead; with Dev Mode on, it prompts
        // to confirm before overwriting. Collisions with a custom (user-saved) preset are unaffected
        // — those still overwrite exactly as before. onSaved fires once the preset is actually
        // written, which callers that need to sequence work after the save (e.g. switching to a
        // different preset right after) should use instead of assuming this call is synchronous.
        public void SaveSlotBlendShapes(Slots slotType, string slotRecipeName, Action onSaved = null)
        {
            if (Application.isPlaying)
            {
                var sanitized = RuntimeRecipeStore.SanitizeRecipeName(slotRecipeName);
                var existing = DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(slotType)
                    .FirstOrDefault(p => string.Equals(p.name, sanitized, StringComparison.OrdinalIgnoreCase));

                if (existing != null && !existing.IsCustom)
                {
                    if (!DevMode)
                    {
                        SaveSlotBlendShapesRuntime(slotType, GenerateUniqueSlotPresetName(slotType, sanitized), onSaved);
                        return;
                    }

                    ModalWindow.Instance.Show(
                        $"'{sanitized}' is a built-in face preset and can't be overwritten by default.",
                        "Overwrite it anyway? This is only possible because Dev Mode is on.",
                        "Yes", "No",
                        () => SaveSlotBlendShapesRuntime(slotType, sanitized, onSaved));
                    return;
                }

                SaveSlotBlendShapesRuntime(slotType, sanitized, onSaved);
                return;
            }

#if UNITY_EDITOR
            var slot = _currentRecipe.GetSlot(slotType);
            if (slot == null) return;

            string path = $"{PackagePaths.Root}/Data/Recipes/Slots/{slot.Slot.ToString()}/{slotRecipeName}.asset";
            if (string.IsNullOrEmpty(slotRecipeName))
                path = $"{PackagePaths.Root}/Data/Recipes/Slots/{slot.Slot.ToString()}/Untitled.asset";

            var existingAsset = AssetDatabase.LoadAssetAtPath<BlendShapeListSO>(path);

            if (existingAsset != null)
            {
                bool overwrite = EditorUtility.DisplayDialog(
                    "Asset Already Exists",
                    $"An asset with the name '{slotRecipeName}' already exists. Do you want to overwrite it?",
                    "Yes",
                    "No");

                if (!overwrite) return;
            }

            var blendShapeListSO = existingAsset ?? ScriptableObject.CreateInstance<BlendShapeListSO>();
            blendShapeListSO.Populate(slot, _currentRecipe.IsArchetype, _currentRecipe.EyeColor);
            blendShapeListSO.name = slotRecipeName;

            if (existingAsset == null)
                AssetDatabase.CreateAsset(blendShapeListSO, path);

            var recipe = _currentRecipe.CloneRuntime();
            recipe.InitAccessories(_blendShapeTranslationSO);

            // Save texture as asset
            var texture = ThumbnailStudio.Instance.Render(recipe, (int)_thumbnailSize.x, (int)_thumbnailSize.y, true);
            string texturePath;
            if (recipe.IsArchetype)
                texturePath = string.Format("{0}{1} Thumbnail.asset", path, CharacterRecipeSO.ARCHETYPE_SUFFIX);
            else
                texturePath = string.Format("{0}{1} Thumbnail.asset", path, CharacterRecipeSO.RECIPE_SUFFIX);

            if (AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath) != null)
                AssetDatabase.DeleteAsset(texturePath);

            AssetDatabase.CreateAsset(texture, texturePath);
            blendShapeListSO.Thumbnail = texture;

            EditorUtility.SetDirty(blendShapeListSO);
            AssetDatabase.SaveAssets();
#endif
            DefinitionsManager.Instance.CacheDefinitions();
            OnSlotBlendShapeSavesUpdated?.Invoke(DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(slotType));
            onSaved?.Invoke();
        }

        private void SaveSlotBlendShapesRuntime(Slots slotType, string sanitizedSlotRecipeName, Action onSaved)
        {
            if (!CreatorSave.Try("face", () => RuntimeBlendShapePresetStore.Save(slotType, _currentRecipe, sanitizedSlotRecipeName)))
                return;
            OnSlotBlendShapeSavesUpdated?.Invoke(DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(slotType));
            onSaved?.Invoke();
        }

        private string GenerateUniqueSlotPresetName(Slots slotType, string baseName)
        {
            var existingNames = new HashSet<string>(
                DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(slotType).Select(p => p.name),
                StringComparer.OrdinalIgnoreCase);

            int i = 2;
            string candidate = $"{baseName} {i}";
            while (existingNames.Contains(candidate))
                candidate = $"{baseName} {++i}";
            return candidate;
        }

        public void LoadSlotBlendShapes(Slots slotType, BlendShapeListSO blendShapeListSO)
        {
            bool isArchetype = _currentRecipe.IsArchetype;
            var usedRecipe = isArchetype ? _currentRecipe : _currentRecipe.BaseArchetype;
            var slot = usedRecipe.GetSlot(slotType);
            if (slot == null) return;

            var slotBlendShapesByName = new Dictionary<string, BlendShapesData>(slot.BlendShapeData.Count);
            foreach (var b in slot.BlendShapeData)
                if (!slotBlendShapesByName.ContainsKey(b.BlendShapeName))
                    slotBlendShapesByName[b.BlendShapeName] = b;

            List<BlendShapesData> blendShapes = new();
            foreach (var saved in blendShapeListSO.BlendShapeData)
            {
                if (!slotBlendShapesByName.TryGetValue(saved.BlendShapeName, out var match)) continue;
                blendShapes.Add(match);

                match.BlendShapeWeight = saved.BlendShapeWeight;
            }

            // Eye color is only meaningful for the face/head preset, so leave other slots untouched.
            if (slotType == Slots.Head)
                usedRecipe.EyeColor = blendShapeListSO.EyeColor.Copy();

            if (isArchetype)
            {
                OnBlendShapesUpdated?.Invoke(_currentRecipe, blendShapes);
            }
            else
            {
                Randomizer.Instance.RandomizeBlendShapes(blendShapes, _currentRecipe, _currentRecipe.BaseArchetype, _blendShapeTranslationSO);
                if (slotType == Slots.Head)
                    Randomizer.Instance.RandomizeEye(_currentRecipe, _currentRecipe.BaseArchetype, _blendShapeTranslationSO);
                OnBlendShapesUpdated?.Invoke(_currentRecipe, blendShapes);
            }

            if (slotType == Slots.Head)
                OnEyeColorPresetChanged?.Invoke(_currentRecipe, _currentRecipe.EyeColor, null);
        }
        #endregion
    }
}
