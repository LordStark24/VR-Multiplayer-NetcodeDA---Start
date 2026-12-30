using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using static QFS.CharacterRecipeSO;
using Random = System.Random;

namespace QFS
{
    internal class UICategoryBase : MonoBehaviour
    {
        // MT TODO dont like how this script handles both blend shapes and appearance otpion, should probably separate
        public BlendShapeTranslationSO.Categories Category;
        [SerializeField] protected UIPaintPanelAppearanceOption _paintPanel;
        [SerializeField] protected ScrollRect _scrollRect;
        [SerializeField] protected Button _randomizeButton;
        [Header("Select/Deselect all buttons")]
        [SerializeField] protected GameObject _extraOptions; 
        [SerializeField] private Button _selectAll; 
        [SerializeField] private Button _deselectAll; 
        [Header("Blend Shapes")]
        [SerializeField] protected Transform _blendShapeSliderParent;
        [SerializeField] private UIBlendShapeSlider _blendShapeSliderPrefab;
        private Dictionary<string, List<UIBlendShapeSlider>> _blendShapeSliderInstancesByName = new();
        [Header("Appearance Options")]
        [SerializeField] protected Transform _appearanceOptionsButtonParent;
        [SerializeField] protected UIAppearanceOptionButton _appearanceOptionsButtonPrefab;
        protected List<UIAppearanceOptionButton> _appearanceOptionsButtonInstances = new();

        [Header("Overrides")] 
        [SerializeField] protected bool _spawnAppearanceOptions = true;
        [SerializeField] protected bool _spawnBlendShapes = true;
        
        [Header("Graying Out")]
        [SerializeField] private CanvasGroup _canvasGroup;
        [SerializeField] private GraphicRaycaster _graphicRaycaster;

        private BodyDefinitionSO _populatedBody;

        // Read by the tabs, which keep each list's scroll while another is shown.
        internal ScrollRect ScrollView => _scrollRect;
        protected RecipeManager SubscribedManager { get; private set; }

        // The option buttons and blend shape sliders were built for a different body than the current recipe's.
        public bool IsStale => RecipeManager.Instance.CurrentRecipe.BodyDefinitionData != _populatedBody;

        protected virtual void Start()
        {
            PopulateBlendShapes();
            PopulateAppearanceOptions();
            _populatedBody = RecipeManager.Instance.CurrentRecipe.BodyDefinitionData;
            UpdateGrayedOut(RecipeManager.Instance.CurrentRecipe);
            
            _blendShapeSliderParent.gameObject.SetActive(_blendShapeSliderParent.childCount > 0);
            _appearanceOptionsButtonParent.gameObject.SetActive(_appearanceOptionsButtonParent.childCount > 0);

            SubscribedManager = RecipeManager.Instance;
            SubscribedManager.OnBodyDefinitionChanged += UpdateGrayedOut;
            SubscribedManager.OnBlendShapesUpdated += OnBlendShapesUpdated;
            
            SubscribedManager.OnAppearanceOptionsAdded += OnAppearanceOptionsChanged;
            SubscribedManager.OnAppearanceOptionsRemoved += OnAppearanceOptionsChanged;
            SubscribedManager.OnAccessoriesAdded += OnAppearanceOptionsChanged;
            SubscribedManager.OnAccessoriesRemoved += OnAppearanceOptionsChanged;
            SubscribedManager.OnAppearenceOptionWeightChanged += OnAppearenceOptionWeightChanged;

            SubscribedManager.OnSlotColorPresetSelected += OnSlotColorPresetSelected;
            SubscribedManager.OnAccessoryColorPresetSelected += OnSlotColorPresetSelected;
            
            _selectAll?.onClick.AddListener(() => LoadingOverlay.Instance.RunBlocking(() => RunBatched(SelectAllAppearanceOptions)));
            _deselectAll?.onClick.AddListener(() => LoadingOverlay.Instance.RunBlocking(() => RunBatched(DeselectAllAppearanceOptions)));
            _randomizeButton?.onClick.AddListener(Randomize);

            _scrollRect.normalizedPosition = Vector2.zero;
        }

        // Only the body determines which options and sliders exist, so a mode switch on the same body
        // just refreshes values, and a hidden panel defers its body rebuild until it is shown again.
        public void Refresh()
        {
            if (!IsStale)
                RefreshValues();
            else if (gameObject.activeInHierarchy)
                Rebuild();
        }

        protected virtual void Rebuild()
        {
            PopulateBlendShapes();
            PopulateAppearanceOptions();
            _populatedBody = RecipeManager.Instance.CurrentRecipe.BodyDefinitionData;
            _blendShapeSliderParent.gameObject.SetActive(_blendShapeSliderParent.childCount > 0);
            _appearanceOptionsButtonParent.gameObject.SetActive(_appearanceOptionsButtonParent.childCount > 0);
        }

        public virtual void RefreshValues()
        {
            UpdateGrayedOut(RecipeManager.Instance.CurrentRecipe);

            HashSet<UIBlendShapeSlider> sliders = new();
            foreach (var instances in _blendShapeSliderInstancesByName.Values)
                foreach (var instance in instances)
                    if (sliders.Add(instance))
                    {
                        instance.UpdateValue();
                        instance.SetSliderMode();
                    }

            foreach (var instance in _appearanceOptionsButtonInstances)
                instance.RefreshValues();

            _extraOptions.SetActive(_appearanceOptionsButtonInstances.Count > 0 && RecipeManager.Instance.CurrentRecipe.IsArchetype);
        }

        protected virtual void OnDestroy()
        {
            if (ReferenceEquals(SubscribedManager, null)) return;
            SubscribedManager.OnBodyDefinitionChanged -= UpdateGrayedOut;
            SubscribedManager.OnBlendShapesUpdated -= OnBlendShapesUpdated;
           
            SubscribedManager.OnAppearanceOptionsAdded -= OnAppearanceOptionsChanged;
            SubscribedManager.OnAppearanceOptionsRemoved -= OnAppearanceOptionsChanged;
            SubscribedManager.OnAccessoriesAdded -= OnAppearanceOptionsChanged;
            SubscribedManager.OnAccessoriesRemoved -= OnAppearanceOptionsChanged;
            SubscribedManager.OnAppearenceOptionWeightChanged -= OnAppearenceOptionWeightChanged;
            
            SubscribedManager.OnSlotColorPresetSelected -= OnSlotColorPresetSelected;
            SubscribedManager.OnAccessoryColorPresetSelected -= OnSlotColorPresetSelected;
        }

        private void UpdateGrayedOut(CharacterRecipeSO recipe)
        {
            bool value = RecipeManager.Instance.CurrentRecipe.GetOverride(Category);
            _canvasGroup.alpha = value ? 1 : 0.5f;
            _graphicRaycaster.enabled = value;
        }
        
        public virtual void Randomize()
        {
            // Randomize blend shapes
            var processedSliders = new HashSet<UIBlendShapeSlider>();
            var changedNames = new List<string>();
            var changedWeights = new List<RangedFloat>();

            foreach (var instances in _blendShapeSliderInstancesByName.Values)
            {
                foreach (var instance in instances)
                {
                    if (!processedSliders.Add(instance))
                        continue;

                    var (name, weight) = instance.RandomizeValueForBatch();
                    changedNames.Add(name);
                    changedWeights.Add(weight);
                }
            }

            if (changedNames.Count > 0)
                RecipeManager.Instance.SetBlendShapeWeight(changedNames, changedWeights);

            var recipe = RecipeManager.Instance.CurrentRecipe;
            var archetype = recipe?.BaseArchetype;

            // Randomize category wide colors
            foreach (var paintPanel in GetComponentsInChildren<UIPaintPanel>())
            {
                if (RecipeManager.Instance.CurrentRecipe.IsArchetype == false)
                {
                    switch (paintPanel.ColorCategory)
                    {
                        case ColorCategory.Hair: Randomizer.Instance.RandomizeHairColor(recipe, archetype); break;
                        case ColorCategory.Skin: Randomizer.Instance.RandomizeSkinColor(recipe, archetype); break;
                        case ColorCategory.Lips: Randomizer.Instance.RandomizeSkinColorCategory(recipe, ColorCategory.Lips, archetype); break;
                        case ColorCategory.Pupils: Randomizer.Instance.RandomizeSkinColorCategory(recipe, ColorCategory.Pupils, archetype); break;
                    }
                }
                else
                {
                    switch (paintPanel.ColorCategory)
                    {
                        case ColorCategory.Hair:
                            var hairColor = RecipeManager.Instance.CurrentRecipe.GetCategoryWideColorData(Slots.Head);
                            RecipeManager.Instance.SetCategoryWideColorPresetData(Slots.Head, hairColor);
                            break;
                        case ColorCategory.Skin:
                        case ColorCategory.Lips:
                        case ColorCategory.Pupils:
                            var colors = RecipeManager.Instance.CurrentRecipe.SkinColor.GetSkinColorsOfTypeAsPalettes(paintPanel.ColorCategory);
                            RecipeManager.Instance.SetSkinColorPresetData(colors, paintPanel.ColorCategory);
                            break;
                    }
                }
            }
            

            if (_appearanceOptionsButtonInstances.Count == 0)
            {
                if (RecipeManager.Instance.CurrentRecipe.IsArchetype == false)
                    RecipeManager.Instance.RefreshBody();
                return;
            }

            // Gather appearance option types
            HashSet<Slots> slots = new();
            HashSet<AccessoryTypeEnum> types = new();

            bool randomizeOptions = false;
            bool randomizeSupportingOptions = false;

            foreach (var appearanceOption in _appearanceOptionsButtonInstances)
            {
                if (appearanceOption.DefinitionBaseSO is AccessoryDefinitionSO accessoryDefinitionSO)
                {
                    types.Add(accessoryDefinitionSO.AccessoryType);
                    randomizeOptions = true;
                }
                else
                {
                    slots.Add(appearanceOption.DefinitionBaseSO.ReferenceSlot.BodySlot);
                    if (appearanceOption.DefinitionBaseSO is HairDefinitionSO hairDefinitionSo)
                    {
                        if (hairDefinitionSo.IsHairBang) randomizeSupportingOptions = true;
                        else randomizeOptions = true;
                    }
                    else if (appearanceOption.DefinitionBaseSO is FacialHairDefinitionSO)
                        randomizeSupportingOptions = true;
                    else
                        randomizeOptions = true;
                }
            }

            // Randomize appearance options and accessories
            if (RecipeManager.Instance.CurrentRecipe.IsArchetype)
            {
                foreach (var slot in slots)
                    RecipeManager.Instance.RandomizeAppearanceOptions(slot);
                foreach (var type in types)
                    RecipeManager.Instance.RandomizeAccessories(type);
            }
            else
            {
                var mode = Randomizer.RandomizeSlotMode.RandomizeAll;
                if (randomizeOptions == false)
                    mode = Randomizer.RandomizeSlotMode.RandomizeSupport;
                if (randomizeSupportingOptions == false)
                    mode = Randomizer.RandomizeSlotMode.RandomizeSlots;
                
                foreach (var slot in slots)
                    Randomizer.Instance.RandomizeOutfitOnSlot(recipe.BodyDefinitionData, slot, recipe, archetype, mode);
                foreach (var type in types)
                    Randomizer.Instance.RandomizeAccessoriesOfType(type, recipe, archetype);
                
                RecipeManager.Instance.RefreshBody();
            }
        }
        
        protected virtual void OnEnable()
        {
            if (_populatedBody != null && IsStale)
                Rebuild();
            SortAppearanceOptions();
        }

        protected void ClearPanel(Transform parent)
        {
            if (parent == null) return;

            for (int i = parent.childCount - 1; i >= 0; i--)
                Destroy(parent.GetChild(i).gameObject);
        }

        #region Blendshapes
        private void PopulateBlendShapes()
        {
            if (_spawnBlendShapes == false) return;
            
            ClearPanel(_blendShapeSliderParent);
            _blendShapeSliderInstancesByName.Clear();

            var currentRecipe = RecipeManager.Instance.CurrentRecipe;

            if (currentRecipe == null)
                return;

            var totalBlendShapes = currentRecipe.GetAllBlendShapes();
            var blendShapesTranslationsInCategory = RecipeManager.Instance.BlendShapeTranslationSO.GetTranslationCategoryBlock(Category);

            if (blendShapesTranslationsInCategory == null)
                return;
            
            // Follow BlendShapeTranslations' authored order (see BlendShapeTranslationSOEditor) rather than whichever order the recipe's own blend shape list happens to be in.
            foreach (var translation in blendShapesTranslationsInCategory.Translations)
            {
                BlendShapesData positiveBlendShape = GetBlendShapeData(translation.BlendShape);
                BlendShapesData negativeBlendShape = GetBlendShapeData(translation.NegativeBlendShape);

                if (positiveBlendShape == null && negativeBlendShape == null) continue;

                var blendShapeSliderInstance = Instantiate(_blendShapeSliderPrefab, _blendShapeSliderParent);
                blendShapeSliderInstance.Populate(this, positiveBlendShape, negativeBlendShape, translation.UIName);

                if (positiveBlendShape != null) AddToList(positiveBlendShape.BlendShapeName);
                if (negativeBlendShape != null) AddToList(negativeBlendShape.BlendShapeName);

                void AddToList(string key)
                {
                    if (!_blendShapeSliderInstancesByName.TryGetValue(key, out var list))
                        _blendShapeSliderInstancesByName[key] = list = new();
                    list.Add(blendShapeSliderInstance);
                }

                BlendShapesData GetBlendShapeData(string name)
                {
                    if (string.IsNullOrEmpty(name))
                        return null;

                    foreach(var blendShape in totalBlendShapes)
                        if (blendShape.BlendShapeName == name)
                            return blendShape;
                    return null;
                }
            }
        }

        public void OnBlendShapesUpdated(CharacterRecipeSO recipe, List<BlendShapesData> dataList)
        {
            if (IsStale) return;

            foreach (var data in dataList)
            {
                if (_blendShapeSliderInstancesByName.TryGetValue(data.BlendShapeName, out var blendShapeSliderInstance) == false)
                    continue;

                foreach (var instance in blendShapeSliderInstance)
                    instance.UpdateValue();
            }
        }
        #endregion

        #region Appearance Options

        // Folds every GeneratorManager.Apply() rebuild that `action` triggers (directly or via the
        // RecipeManager events it fires) into a single one at the end — see CharacterCreator.BeginBatch.
        private static void RunBatched(Action action)
        {
            CharacterCreator.Instance.BeginBatch();
            try { action(); }
            finally { CharacterCreator.Instance.EndBatch(); }
        }

        protected virtual void SelectAllAppearanceOptions()
        {
            RecipeManager.Instance.AddAppearanceOptions(_appearanceOptionsButtonInstances.ConvertAll(b => b.DefinitionBaseSO));
            
            foreach (var appearanceOption in _appearanceOptionsButtonInstances)
            {
                var tintSlot = appearanceOption?.DefinitionBaseSO?.ReferenceTintSlot;
                if (tintSlot == null)
                    continue;

                var definitionBaseSO = appearanceOption.DefinitionBaseSO;
                var palettes = DefinitionsManager.Instance.GetActivePalettesAsPalette(tintSlot.BaseCategory, definitionBaseSO, RecipeManager.Instance.CurrentRecipe.BodyDefinitionData);
                
                if (definitionBaseSO is AccessoryDefinitionSO accessorySo)
                    RecipeManager.Instance.SetAccessorySlotColorPresetData(accessorySo, palettes);
                else
                    RecipeManager.Instance.SetSlotColorPresetData(definitionBaseSO, palettes);
            }

            // Hair and facial hair don't color their own SlotOption — they follow the Head slot's
            // shared CategoryWideColorData instead (see CharacterRecipeSO.SetAppearanceOptionColors),
            // so the per-item loop above is a no-op for them; populate the category-wide data instead.
            if (Category == BlendShapeTranslationSO.Categories.Hair || Category == BlendShapeTranslationSO.Categories.FacialHair)
            {
                var hairPalettes = DefinitionsManager.Instance.GetActivePalettesAsPalette(ColorCategory.Hair, null, RecipeManager.Instance.CurrentRecipe.BodyDefinitionData);
                if (hairPalettes.Count > 0)
                    RecipeManager.Instance.SetCategoryWideColorPresetData(Slots.Head, hairPalettes);
            }
        }

        protected virtual void DeselectAllAppearanceOptions()
        {
            RecipeManager.Instance.RemoveAppearanceOptions(_appearanceOptionsButtonInstances.ConvertAll(b => b.DefinitionBaseSO));

            // Mirrors SelectAllAppearanceOptions: hair/facial hair color lives on the Head slot's
            // shared CategoryWideColorData rather than on the individual items being removed above,
            // so it doesn't get cleared on its own — reset it explicitly here.
            if (Category == BlendShapeTranslationSO.Categories.Hair || Category == BlendShapeTranslationSO.Categories.FacialHair)
                RecipeManager.Instance.SetCategoryWideColorPresetData(Slots.Head, new List<Palette>());
        }
        
        protected virtual void PopulateAppearanceOptions()
        {
            if (_spawnAppearanceOptions == false) return;
            
            if (RecipeManager.Instance.CurrentRecipe == null) return;
            
            ClearPanel(_appearanceOptionsButtonParent);
            _appearanceOptionsButtonInstances.Clear();
            List<DefinitionBaseSO> definitionSOs = DefinitionsManager.Instance.GetAllDefinitionsByCategory(RecipeManager.Instance.CurrentRecipe.BodyDefinitionData, Category);
            List<DefinitionBaseSO> equippedSOs = RecipeManager.Instance.CurrentRecipe.GetAllEquippedOptionsOfCategory(Category);

            if (definitionSOs != null)
            {
                foreach (var so in definitionSOs)
                {
                    var appearanceOptionButtonInstance = Instantiate(_appearanceOptionsButtonPrefab, _appearanceOptionsButtonParent);
                    appearanceOptionButtonInstance.Populate(so, _paintPanel, equippedSOs.Contains(so));
                    _appearanceOptionsButtonInstances.Add(appearanceOptionButtonInstance);
                }
            }

            _extraOptions.SetActive(_appearanceOptionsButtonInstances.Count > 0 && RecipeManager.Instance.CurrentRecipe.IsArchetype);
            
            SortAppearanceOptions();
        }

        public virtual void OnAppearanceOptionsChanged(CharacterRecipeSO recipe, DefinitionBaseSO newData)
        {
            List<DefinitionBaseSO> equippedSOs = RecipeManager.Instance.CurrentRecipe.GetAllEquippedOptionsOfCategory(Category);
            
            foreach (var instance in _appearanceOptionsButtonInstances)
                instance.UpdateAppearanceOptionSelected(equippedSOs.Contains(instance.DefinitionBaseSO), newData == instance.DefinitionBaseSO);
        }

        public virtual void OnAppearenceOptionWeightChanged(CharacterRecipeSO recipe, CharacterRecipeSlotData.Options.SlotOption slotOption)
        {
            foreach (var instance in _appearanceOptionsButtonInstances)
                instance.UpdateWeightField(slotOption);
        }

        public void SortAppearanceOptions()
        {
            if (Category == BlendShapeTranslationSO.Categories.Accesories)
            {
                _appearanceOptionsButtonInstances = _appearanceOptionsButtonInstances
                    .OrderByDescending(x => x.DefinitionBaseSO is AccessoryDefinitionSO accessory ? accessory.AccessoryType : 0) // Sort by Accessory type first
                    .ThenByDescending(x => !x.DefinitionBaseSO.HasPrefabTemplate) // Sort empty slot first
                    .ThenByDescending(x => x.Selected) // Order selected slots first
                    .ToList();
            }
            else
            {
                _appearanceOptionsButtonInstances = _appearanceOptionsButtonInstances
                    .OrderByDescending(x => !x.DefinitionBaseSO.HasPrefabTemplate) // Sort empty slot first
                    .ThenByDescending(x => x.Selected) // Order selected slots first
                    .ToList();
            }

            for (int i = 0; i < _appearanceOptionsButtonInstances.Count; i++)
            {
                _appearanceOptionsButtonInstances[i].transform.SetSiblingIndex(i);
            }
        }
        #endregion

        #region Coloring
        public virtual void OnSlotColorPresetSelected(CharacterRecipeSO recipe, CharacterRecipeSlotData.Options.SlotOption slotOption, List<Palette> oldPalettes)
        {
            foreach (var instance in _appearanceOptionsButtonInstances)
                instance.UpdateSlotColors(slotOption, oldPalettes);
        }
        #endregion
    }
}
