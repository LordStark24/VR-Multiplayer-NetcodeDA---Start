using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace QFS
{
    internal class UIFacePresets : MonoBehaviour
    {
        [SerializeField] private UIFacePresetButton _prefab;
        [SerializeField] private Transform _parent;
        [SerializeField] private Slots _slot;

        [Header("Buttons and Input Fields")]
        [SerializeField] private GameObject _saveArea;
        [SerializeField] private Button _saveButton;
        [SerializeField] private TMP_InputField _nameField;

        private List<UIFacePresetButton> _buttonInstances = new();
        private bool _thumbnailsDirty;
        private bool _listDirty = true;

        // Transient, UI-only entry: reflects the live, unsaved face state while it doesn't match
        // any saved preset. Never persisted — only actually saved via the existing Save button or
        // the save-before-switch prompt in SelectList.
        private UIFacePresetButton _inProgressButton;
        private BlendShapeListSO _inProgressList;
        private const string InProgressName = "Currently in Design";

        // Name of the preset the live face is currently tracked against (set whenever a preset is
        // actually applied). Compared strictly (BlendShapeListSO.MatchesLiveBlendShapesExactly) so any
        // edit away from it — including to a blend shape that preset doesn't itself define — is caught.
        // Tracked by name rather than by BlendShapeListSO reference because every rebuild
        // (SlotBlendShapeSavesUpdated) creates fresh preset instances.
        private string _selectedPresetName;

        // Bottom/Hands/Feet are never spawned for face-closeup thumbnails (see ThumbnailStudio.Render),
        // and accessories are always cleared for them too, so changes confined to those slots can never
        // alter how a preset thumbnail looks — safe to skip the expensive rerender for them.
        private static readonly HashSet<Slots> HiddenInFaceCloseup = new() { Slots.Bottom, Slots.Hands, Slots.Feet };

        private void Start()
        {
            _saveButton.onClick.AddListener(Save);
            _buttonInstances.Clear();
            SlotBlendShapeSavesUpdated();

            var rm = RecipeManager.Instance;
            rm.OnSlotBlendShapeSavesUpdated += SlotBlendShapeSavesUpdated;
            rm.OnBlendShapesUpdated += OnBlendShapesUpdated;
            rm.OnEditorModeChanged += OnEditorModeChanged;
            rm.OnBodyDefinitionChanged += OnAnyBodyChange;
            rm.OnRecipeChanged += OnAnyRecipeChanged;
            rm.OnSkinColorSelected += OnAnySkinColorChange;
            // Eye color intentionally not subscribed: RerenderThumbnail always overwrites a preset's
            // eye color with its own stored value, so a live eye color change can never be reflected
            // in any thumbnail — subscribing here would only trigger pointless rerenders.
            rm.OnCategoryWideColorPresetSelected += OnAnyCategoryColorChange;
            rm.OnSlotColorPresetSelected += OnAnySlotColorChange;
            rm.OnExpressionChanged += OnAnyExpressionChange;
            rm.OnMouthOpenChanged += OnAnyMouthOpenChange;
            rm.OnAppearanceOptionsAdded += OnAnyApeparanceOptionChanged;
            rm.OnAppearanceOptionsRemoved += OnAnyApeparanceOptionChanged;
            rm.OnAccessoriesAdded += OnAnyApeparanceOptionChanged;
            rm.OnAccessoriesRemoved += OnAnyApeparanceOptionChanged;
            rm.OnRecipeRandomized += OnAnyRecipeRandomized;
        }

        private void OnEnable()
        {
            _thumbnailsDirty = true;
        }

        private void LateUpdate()
        {
            if (_listDirty)
            {
                _listDirty = false;
                RebuildList(DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(_slot));
            }
            if (!_thumbnailsDirty) return;
            UpdateValues();
            _thumbnailsDirty = false;
            var recipe = RecipeManager.Instance.CurrentRecipe;
            var baseRecipe = ResolveBaseRecipeForScreenshots(recipe);
            foreach (var button in _buttonInstances)
                button.RerenderThumbnail(baseRecipe);
        }

        private void OnDestroy()
        {
            if (_inProgressList != null)
                Destroy(_inProgressList);

            var rm = RecipeManager.Instance;
            if (rm == null) return;
            rm.OnSlotBlendShapeSavesUpdated -= SlotBlendShapeSavesUpdated;
            rm.OnBlendShapesUpdated -= OnBlendShapesUpdated;
            rm.OnEditorModeChanged -= OnEditorModeChanged;
            rm.OnBodyDefinitionChanged -= OnAnyBodyChange;
            rm.OnRecipeChanged -= OnAnyRecipeChanged;
            rm.OnSkinColorSelected -= OnAnySkinColorChange;
            rm.OnCategoryWideColorPresetSelected -= OnAnyCategoryColorChange;
            rm.OnSlotColorPresetSelected -= OnAnySlotColorChange;
            rm.OnExpressionChanged -= OnAnyExpressionChange;
            rm.OnMouthOpenChanged -= OnAnyMouthOpenChange;
            rm.OnAppearanceOptionsAdded -= OnAnyApeparanceOptionChanged;
            rm.OnAppearanceOptionsRemoved -= OnAnyApeparanceOptionChanged;
            rm.OnAccessoriesAdded -= OnAnyApeparanceOptionChanged;
            rm.OnAccessoriesRemoved -= OnAnyApeparanceOptionChanged;
            rm.OnRecipeRandomized -= OnAnyRecipeRandomized;
        }

        private void OnEditorModeChanged(bool isArchetype) => SlotBlendShapeSavesUpdated();

        // OnBodyDefinitionChanged only fires for an actual body change; OnRecipeRandomized already
        // covers randomization directly. This catches the remaining case — the whole recipe object
        // was swapped for a same-body one (e.g. a version-history/recipe-load selection or undo/redo)
        // — where the available presets are unchanged but the default-face button (derived from the
        // new recipe's own base archetype) and every thumbnail's underlying skin/hair/clothing can
        // still differ, so this needs the full rebuild rather than just a thumbnail rerender.
        private void OnAnyRecipeChanged(RecipeChange change)
        {
            if (change.Reason != RecipeChangeReason.UndoRedo && change.Reason != RecipeChangeReason.RecipeReplaced) return;
            UpdateValues();
        }

        private void OnBlendShapesUpdated(CharacterRecipeSO recipe, List<BlendShapesData> blendShapeDatas)
        {
            if (gameObject.activeInHierarchy)
            {
                foreach (var buttonInstance in _buttonInstances)
                    buttonInstance.UpdateValues();

                RefreshInProgressEntry();
            }

            var ownSlotBlendShapes = recipe?.GetSlot(_slot)?.BlendShapeData;
            if (ownSlotBlendShapes == null || ContainsBlendShapeOutsideSlot(blendShapeDatas, ownSlotBlendShapes))
                UpdateValues();
        }

        private static bool ContainsBlendShapeOutsideSlot(List<BlendShapesData> changed, List<BlendShapesData> slotBlendShapes)
        {
            foreach (var change in changed)
                if (!slotBlendShapes.Any(b => b.BlendShapeName == change.BlendShapeName))
                    return true;
            return false;
        }

        private void OnAnyBodyChange(CharacterRecipeSO _) => SlotBlendShapeSavesUpdated();
        private void OnAnySkinColorChange(CharacterRecipeSO _, SkinColorPreset __, ColorCategory ___, List<Palette> ____) => UpdateValues();
        private void OnAnyCategoryColorChange(CharacterRecipeSO _, CharacterRecipeBodySlotData slotData, List<Palette> __)
        {
            if (!HiddenInFaceCloseup.Contains(slotData.Slot))
                UpdateValues();
        }
        private void OnAnySlotColorChange(CharacterRecipeSO _, CharacterRecipeSlotData.Options.SlotOption option, List<Palette> __)
        {
            if (!IsHiddenInFaceCloseup(option.Slot))
                UpdateValues();
        }
        private void OnAnyExpressionChange(CharacterRecipeSO _, Vector2 __, float ___) => UpdateValues();
        private void OnAnyMouthOpenChange(CharacterRecipeSO _, float __, float ___) => UpdateValues();
        private void OnAnyApeparanceOptionChanged(CharacterRecipeSO _, DefinitionBaseSO so)
        {
            if (!IsHiddenInFaceCloseup(so))
                UpdateValues();
        }
        private void OnAnyRecipeRandomized(CharacterRecipeSO _, CharacterRecipeSO __, RandomizerPanel.RandomizerMask ___) => UpdateValues();

        private static bool IsHiddenInFaceCloseup(CharacterRecipeSlotData slotData) =>
            slotData is CharacterRecipeBodySlotData bodySlot && HiddenInFaceCloseup.Contains(bodySlot.Slot);

        private static bool IsHiddenInFaceCloseup(DefinitionBaseSO so)
        {
            if (so is AccessoryDefinitionSO) return true;
            var slot = so?.ReferenceSlot?.BodySlot;
            return slot.HasValue && HiddenInFaceCloseup.Contains(slot.Value);
        }

        private void UpdateValues()
        {
            _thumbnailsDirty = true;
            foreach (var button in _buttonInstances)
                button.CancelThumbnail();
            if (!gameObject.activeInHierarchy || _listDirty) return;

            var recipe = RecipeManager.Instance?.CurrentRecipe;
            if (recipe == null) return;

            _saveArea.SetActive(recipe.IsArchetype);
            foreach (var button in _buttonInstances)
                button.UpdateValues();
            RefreshInProgressEntry();
        }

        // All buttons render against the same body/clothing/skin, so this only needs resolving once
        // per batch rather than once per preset (as the old per-button respawn implicitly did).
        private static CharacterRecipeSO ResolveBaseRecipeForScreenshots(CharacterRecipeSO currentRecipe)
        {
            if (!currentRecipe.IsArchetype) return currentRecipe;

            return RecipeManager.Instance.BaseCharacterForScreenshots
                .FirstOrDefault(c => c.BodyDefinitionData == currentRecipe.BodyDefinitionData) ?? currentRecipe;
        }

        private void SlotBlendShapeSavesUpdated()
        {
            _listDirty = true;
            foreach (var button in _buttonInstances)
                button.CancelThumbnail();
        }
        private void SlotBlendShapeSavesUpdated(List<BlendShapeListSO> blendShapeLists) => SlotBlendShapeSavesUpdated();

        private void RebuildList(List<BlendShapeListSO> blendShapeLists)
        {
            for (int i = _parent.childCount - 1; i >= 0; i--)
                Destroy(_parent.GetChild(i).gameObject);
            _buttonInstances.Clear();

            // The destroy loop above already tore down the in-progress button's GameObject (it's a
            // child of _parent like every other button) — drop the stale reference and let
            // RefreshInProgressEntry (called at the end of this method) recreate it if still needed.
            _inProgressButton = null;
            if (_inProgressList != null)
            {
                Destroy(_inProgressList);
                _inProgressList = null;
            }

            // The buttons about to be rebuilt below are freshly created instances (GetAllBlendShapeListsOfSlot
            // creates new BlendShapeListSO objects every call), so any previously tracked selection is
            // stale — RefreshInProgressEntry (called at the end of this method) re-derives it by content.
            _selectedPresetName = null;

            var currentRecipe = RecipeManager.Instance.CurrentRecipe;
            BlendShapeListSO defaultFace = null;
            if (currentRecipe.IsArchetype == false)
            {
                defaultFace = ScriptableObject.CreateInstance<BlendShapeListSO>();
                defaultFace.Populate(currentRecipe.BaseArchetype.GetSlot(Slots.Head), true, currentRecipe.BaseArchetype.EyeColor);
                defaultFace.name =  currentRecipe.BaseArchetype.name + " Face Preset";
                defaultFace.IsCustom = false;
            }

            // BlendShapesMatchByName (not Compare) so a preset saved before later blend shapes were added still dedupes correctly.
            var displayLists = new List<BlendShapeListSO>(blendShapeLists);
            if (defaultFace != null && !blendShapeLists.Any(list => defaultFace.BlendShapesMatchByName(list)))
                displayLists.Add(defaultFace);

            var orderedBlendShapeLists = displayLists.OrderBy(list => SortRank(list, defaultFace));

            foreach (var blendShapeList in orderedBlendShapeLists)
                CreateButton(blendShapeList);

            UpdateValues();
        }

        private static int SortRank(BlendShapeListSO list, BlendShapeListSO defaultFace)
        {
            if (list.name == "Unrestricted Face") return 0;
            if (list == defaultFace) return 1;
            return 2;
        }

        private void CreateButton(BlendShapeListSO blendShapeList)
        {
            var instance = Instantiate(_prefab, _parent);
            instance.Populate(blendShapeList, this, blendShapeList.name == "Unrestricted Face");
            _buttonInstances.Add(instance);
        }

        public void SelectList(BlendShapeListSO list)
        {
            if (list == _inProgressList) return;

            if (RecipeManager.Instance.CurrentRecipe.IsArchetype && _inProgressButton != null)
            {
                PromptSaveBeforeSwitch(list);
                return;
            }

            ApplyPreset(list);
        }

        private void ApplyPreset(BlendShapeListSO list)
        {
            RecipeManager.Instance.LoadSlotBlendShapes(_slot, list);
            _selectedPresetName = list.name;
        }

        private void PromptSaveBeforeSwitch(BlendShapeListSO targetList)
        {
            ModalWindow.Instance.ShowWithInputField("Save current face archetype?", GenerateUniqueFaceArchetypeName(), "Save", "Discard",
                (string text) => TrySaveThenSwitch(text, targetList),
                (string _) => ApplyPreset(targetList),
                "Cancel",
                (string _) => { });
        }

        private void TrySaveThenSwitch(string text, BlendShapeListSO targetList) =>
            SaveAskingBeforeReplacing(text, () => ApplyPreset(targetList), () => ApplyPreset(targetList));

        private void SaveAskingBeforeReplacing(string text, System.Action onSaved = null, UnityAction onKeptOld = null)
        {
            var sanitized = RuntimeRecipeStore.SanitizeRecipeName(text);
            var existing = DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(_slot)
                .FirstOrDefault(p => string.Equals(p.name, sanitized, System.StringComparison.OrdinalIgnoreCase));

            // Colliding with a non-custom (built-in) preset is handled entirely inside
            // SaveSlotBlendShapes (silent auto-rename, or a Dev Mode overwrite prompt) — only ask
            // here when saving would overwrite a *custom* preset.
            if (existing != null && existing.IsCustom)
            {
                var msg = $"'{sanitized}' already exists. Do you want to replace this face archetype?";
                ModalWindow.Instance.Show(msg, "", "Yes", "No",
                    () => RecipeManager.Instance.SaveSlotBlendShapes(_slot, sanitized, onSaved),
                    onKeptOld);
                return;
            }

            RecipeManager.Instance.SaveSlotBlendShapes(_slot, sanitized, onSaved);
        }

        private string GenerateUniqueFaceArchetypeName()
        {
            var existingNames = new HashSet<string>(
                DefinitionsManager.Instance.GetAllBlendShapeListsOfSlot(_slot).Select(p => p.name),
                System.StringComparer.OrdinalIgnoreCase);

            int i = 1;
            string candidate;
            do { candidate = $"Untitled Face Archetype {i++}"; }
            while (existingNames.Contains(candidate));
            return candidate;
        }

        private void RefreshInProgressEntry()
        {
            var recipe = RecipeManager.Instance?.CurrentRecipe;
            var slot = recipe?.GetSlot(_slot);
            if (recipe == null || !recipe.IsArchetype || slot == null)
            {
                DestroyInProgressEntry();
                return;
            }

            bool stillMatchesTracked = _selectedPresetName != null &&
                _buttonInstances.Any(b => b != _inProgressButton && b.List.name == _selectedPresetName && b.List.MatchesLiveBlendShapes(slot.BlendShapeData));

            if (!stillMatchesTracked)
            {
                var match = _buttonInstances.FirstOrDefault(b => b != _inProgressButton && b.List.MatchesLiveBlendShapes(slot.BlendShapeData));
                _selectedPresetName = match?.List.name;
                stillMatchesTracked = match != null;
            }

            if (stillMatchesTracked)
            {
                DestroyInProgressEntry();
                return;
            }

            if (_inProgressButton == null)
            {
                _inProgressList = ScriptableObject.CreateInstance<BlendShapeListSO>();
                _inProgressList.IsCustom = false;
                _inProgressButton = Instantiate(_prefab, _parent);
                _buttonInstances.Add(_inProgressButton);
            }

            _inProgressList.Populate(slot, true, recipe.EyeColor);
            _inProgressList.name = InProgressName;
            _inProgressButton.Populate(_inProgressList, this, isUnrestricted: false, isInProgress: true);
        }

        private void DestroyInProgressEntry()
        {
            if (_inProgressButton != null)
            {
                _buttonInstances.Remove(_inProgressButton);
                Destroy(_inProgressButton.gameObject);
                _inProgressButton = null;
            }

            if (_inProgressList != null)
            {
                Destroy(_inProgressList);
                _inProgressList = null;
            }
        }

        private void Save() => SaveAskingBeforeReplacing(_nameField.text);
    }
}
