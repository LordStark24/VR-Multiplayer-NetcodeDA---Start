using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class CharacterCreator : MonoBehaviour
    {
        private const int MAX_CHARACTER_COUNT = 20;
        private const double PREVIEW_FRAME_BUDGET_MS = 16;
        private const float CharacterSlotSpacing = 5f;

        [SerializeField] private CharacterRenderTextureManager _characterRenderTextureManager;
        [SerializeField] private bool debugClothingAndAccessories;
        [SerializeField] private int _characterCountArchetype = 8;
        [SerializeField] private TMP_InputField _amountPerArchetypeTxt;
        [SerializeField] private GeneratorManager characterPrefab;
        [SerializeField] private Toggle _magicaToggleActive;
        [SerializeField] private GameObject _loadAnimButton;

        private int _characterCount = 0;
        private RandomizerPanel randomizer;
        private Coroutine _coroutine;
        private bool _rebuildingEdits;
        private Coroutine _resumeAnimation;
        private int _generation;
        private CharacterRecipeSO.CapturedArchetype _previewArchetype;
        private string _previewArchetypeJson;

        private List<GeneratorManager> _generatedCharacters = new();
        private int _hatGestures;
        public static CharacterCreator Instance { get; private set; }

        public IReadOnlyList<GeneratorManager> GeneratedCharacters => _generatedCharacters;

        public GeneratorManager FirstCharacter
        {
            get
            {
                if (_generatedCharacters != null && _generatedCharacters.Count > 0)
                    return _generatedCharacters[0];
                else return null;
            }
        }

        public void RandomizePreviewSlotColor(DefinitionBaseSO definition)
        {
            var archetype = RecipeManager.Instance.CurrentRecipe;
            EditPreviews(character => character.RandomizePreviewSlotColor(definition, archetype));
        }

        public void RandomizePreviewAccessoryColor(AccessoryDefinitionSO definition)
        {
            var archetype = RecipeManager.Instance.CurrentRecipe;
            EditPreviews(character => character.RandomizePreviewAccessoryColor(definition, archetype));
        }

        public void RandomizePreviewCategoryWideColor(Slots bodySlot)
        {
            var archetype = RecipeManager.Instance.CurrentRecipe;
            EditPreviews(character => character.RandomizePreviewCategoryWideColor(bodySlot, archetype));
        }

        private void OnValidate()
        {
            if (_generatedCharacters == null) return;
            foreach (var generatedCharacter in _generatedCharacters)
            {
                generatedCharacter.debugClothingAndAccessories = debugClothingAndAccessories;
            }
        }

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
        }

        private void Start()
        {
            if (RecipeManager.Instance != null)
            {
                RecipeManager.Instance.OnBodyDefinitionChanged += OnBodyDefinitionChanged;
                RecipeManager.Instance.OnRecipeRandomized += OnRecipeRandomized;
                RecipeManager.Instance.OnRecipeChanged += OnRecipeChanged;

                RecipeManager.Instance.OnBlendShapesUpdated += OnBlendShapesUpdated;
                RecipeManager.Instance.OnBlendShapePreview += OnBlendShapePreview;
                RecipeManager.Instance.OnHeightUpdated += OnHeightUpdated;
                RecipeManager.Instance.OnHeightPreview += OnHeightPreview;
                RecipeManager.Instance.OnAppearanceOptionsAdded += OnAppearanceOptionsAdded;
                RecipeManager.Instance.OnAppearanceOptionsRemoved += OnAppearanceOptionsRemoved;
                RecipeManager.Instance.OnRandomizeAppearanceOptions += OnRandomizeAppearanceOptions;
                RecipeManager.Instance.OnAccessoriesAdded += OnAccessoriesAdded;
                RecipeManager.Instance.OnAccessoriesRemoved += OnAccessoriesRemoved;
                RecipeManager.Instance.OnRandomizeAccessories += OnRandomizeAccessories;
                RecipeManager.Instance.OnSkinColorSelected += OnSkinColorSelected;
                RecipeManager.Instance.OnSkinDetailsChanged += OnSkinDetailsChanged;
                RecipeManager.Instance.OnHatStyleChanged += OnHatStyleChanged;
                RecipeManager.Instance.OnGlassesStyleChanged += OnGlassesStyleChanged;
                RecipeManager.Instance.OnSkinDetailsPreview += OnSkinDetailsPreview;

                RecipeManager.Instance.OnCategoryWideColorPresetSelected += OnCategoryWideColorPresetSelected;
                RecipeManager.Instance.OnSlotColorPresetSelected += OnSlotColorPresetChanged;
                RecipeManager.Instance.OnAccessoryColorPresetSelected += OnAccessoryColorPresetSelected;
                RecipeManager.Instance.OnEyeColorPresetChanged += OnEyeColorPresetChanged;
                RecipeManager.Instance.OnEyeColorPreview += OnEyeColorPreview;
                RecipeManager.Instance.OnExpressionChanged += OnExpressionChanged;
                RecipeManager.Instance.OnExpressionPreview += OnExpressionPreview;
                RecipeManager.Instance.OnMouthOpenChanged += OnMouthOpenChanged;
                RecipeManager.Instance.OnMouthOpenPreview += OnMouthOpenPreview;
            }

            _amountPerArchetypeTxt.onEndEdit.AddListener(OnEndEdit);
            _amountPerArchetypeTxt.SetTextWithoutNotify(_characterCount.ToString());

            if (_magicaToggleActive != null)
            {
                _magicaToggleActive.onValueChanged.AddListener(MagicaToggleActive);
                MagicaToggleActive(_magicaToggleActive.isOn);
            }
        }

        private void Update()
        {
            CameraManager.Instance.Tick();

#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.F1))
            {
                WinkShownCharacters();
            }
            if (Input.GetKeyDown(KeyCode.F2))
            {
                ToggleDevTools();
            }
#elif QFS_INPUT_SYSTEM
            // Keyboard.current is null on devices without a keyboard (touch-only, gamepad-only).
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.f1Key.wasPressedThisFrame)
            {
                WinkShownCharacters();
            }
            if (keyboard != null && keyboard.f2Key.wasPressedThisFrame)
            {
                ToggleDevTools();
            }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER || QFS_INPUT_SYSTEM
            void ToggleDevTools()
            {
                if (_magicaToggleActive != null)
                    _magicaToggleActive.gameObject.SetActive(!_magicaToggleActive.gameObject.activeSelf);
                if (_loadAnimButton != null)
                    _loadAnimButton.SetActive(!_loadAnimButton.activeSelf);
            }
#endif
        }

        // F1: the characters on show wink (Character Look's wink, at the viewer). Characters without the wink's
        // eyelid shapes (male bodies) can't wink and stay as they are.
        private void WinkShownCharacters()
        {
            foreach (var character in _generatedCharacters)
            {
                if (character == null || !character.isActiveAndEnabled) continue;
                if (!character.TryGetComponent(out CharacterLook look) || !look.isActiveAndEnabled) continue;
                look.EndReaction(); // a hover reaction's smile would sit over the wink's own
                look.Wink();
            }
        }

        private void OnDestroy()
        {
            _generation++;
            if (_hatGestures > 0)
            {
                _hatGestures = 1;
                EndHatEdit();
            }
            if (Instance == this)
                Instance = null;

            if (RecipeManager.Instance != null)
            {
                RecipeManager.Instance.OnBodyDefinitionChanged -= OnBodyDefinitionChanged;
                RecipeManager.Instance.OnRecipeRandomized -= OnRecipeRandomized;
                RecipeManager.Instance.OnRecipeChanged -= OnRecipeChanged;

                RecipeManager.Instance.OnBlendShapesUpdated -= OnBlendShapesUpdated;
                RecipeManager.Instance.OnBlendShapePreview -= OnBlendShapePreview;
                RecipeManager.Instance.OnHeightUpdated -= OnHeightUpdated;
                RecipeManager.Instance.OnHeightPreview -= OnHeightPreview;
                RecipeManager.Instance.OnAppearanceOptionsAdded -= OnAppearanceOptionsAdded;
                RecipeManager.Instance.OnAppearanceOptionsRemoved -= OnAppearanceOptionsRemoved;
                RecipeManager.Instance.OnAccessoriesAdded -= OnAccessoriesAdded;
                RecipeManager.Instance.OnAccessoriesRemoved -= OnAccessoriesRemoved;
                RecipeManager.Instance.OnSkinColorSelected -= OnSkinColorSelected;
                RecipeManager.Instance.OnSkinDetailsChanged -= OnSkinDetailsChanged;
                RecipeManager.Instance.OnHatStyleChanged -= OnHatStyleChanged;
                RecipeManager.Instance.OnGlassesStyleChanged -= OnGlassesStyleChanged;
                RecipeManager.Instance.OnSkinDetailsPreview -= OnSkinDetailsPreview;

                RecipeManager.Instance.OnCategoryWideColorPresetSelected -= OnCategoryWideColorPresetSelected;
                RecipeManager.Instance.OnSlotColorPresetSelected -= OnSlotColorPresetChanged;
                RecipeManager.Instance.OnAccessoryColorPresetSelected -= OnAccessoryColorPresetSelected;
                RecipeManager.Instance.OnEyeColorPresetChanged -= OnEyeColorPresetChanged;
                RecipeManager.Instance.OnEyeColorPreview -= OnEyeColorPreview;
                RecipeManager.Instance.OnExpressionChanged -= OnExpressionChanged;
                RecipeManager.Instance.OnExpressionPreview -= OnExpressionPreview;
                RecipeManager.Instance.OnMouthOpenChanged -= OnMouthOpenChanged;
                RecipeManager.Instance.OnMouthOpenPreview -= OnMouthOpenPreview;
            }

            if (_magicaToggleActive != null)
                _magicaToggleActive.onValueChanged.RemoveListener(MagicaToggleActive);
        }

        public void Regenerate()
        {
            Telemetry.Track("regenerate", new Dictionary<string, object>
            {
                ["archetype"] = RecipeManager.Instance.CurrentRecipe?.IsArchetype ?? false,
                ["count"] = _characterCount
            });
            Regenerate(RecipeManager.Instance.CurrentRecipe);
        }

        void OnEndEdit(string value)
        {
            if (int.TryParse(value, out int intValue))
                UpdateCount(intValue);
        }

        public void IncreaseArchetypeCount(int amount)
        {
            UpdateCount(_characterCount + amount);
        }

        public void UpdateCount(int amount)
        {
            int previous = _generatedCharacters.Count;
            amount = Mathf.Clamp(amount, 0, MAX_CHARACTER_COUNT);
            ResizeCharacters(amount);
            if (amount > previous)
            {
                if (_coroutine != null) StopCoroutine(_coroutine);
                _coroutine = StartCoroutine(RegenerateCoroutine(amount, ++_generation, previous));
            }
        }

        public void Regenerate(CharacterRecipeSO recipe)
        {
            try
            {
                if (recipe.IsArchetype)
                    Regenerate(_characterCountArchetype);
                else
                    Regenerate(1);
            }
            catch (Exception ex)
            {
                Debug.LogError(ex);
            }
        }

        public void Regenerate(int amount)
        {
            CharacterPreviewController.Instance?.CancelHover();
            if (_coroutine != null) StopCoroutine(_coroutine);
            int generation = ++_generation;
            ResizeCharacters(Mathf.Clamp(amount, 0, MAX_CHARACTER_COUNT));
            _coroutine = StartCoroutine(RegenerateCoroutine(_characterCount, generation));
        }

        IEnumerator RegenerateCoroutine(int newAmount, int generation, int first = 0)
        {
            _rebuildingEdits = false;
            var archetype = CapturePreviewArchetype();
            var indices = new List<int>();
            for (int i = first; i < newAmount; i++) indices.Add(i);
            return BuildPreviewsCoroutine(indices, generation, index => GenerateCharacter(index, generation, archetype));
        }

        IEnumerator BuildPreviewsCoroutine(List<int> indices, int generation, Func<int, Task> start)
        {
            var tasks = new List<Task>();
            double frameStart = PreviewFrameStart();
            // Each frame spends its budget (at least one step) first on completing previews whose jobs
            // ran on worker threads during an earlier frame, then on starting further previews, whose
            // jobs then run while this frame renders. Previews appear as soon as each one completes.
            // The build scheduler also advances these previews from its own Update budget, so the
            // work it already did this frame counts against the preview budget.
            var scheduled = new Queue<(int Index, int Frame)>();
            int next = 0;
            bool frameUsed = false;
            while (next < indices.Count || scheduled.Count > 0)
            {
                bool completable = scheduled.Count > 0 && scheduled.Peek().Frame < Time.frameCount;
                bool overBudget = frameUsed && (Time.realtimeSinceStartupAsDouble - frameStart) * 1000.0 >= PREVIEW_FRAME_BUDGET_MS;
                if (overBudget || !completable && next == indices.Count)
                {
                    yield return null;
                    if (generation != _generation) yield break;
                    frameStart = PreviewFrameStart();
                    frameUsed = false;
                    continue;
                }
                frameUsed = true;
                if (completable)
                {
                    try { _generatedCharacters[scheduled.Dequeue().Index].CompleteBuildImmediately(); }
                    catch (InvalidOperationException) { } // the character's spawn task reports the failure
                }
                else
                {
                    int index = indices[next++];
                    tasks.Add(start(index));
                    _generatedCharacters[index].Assembly.ScheduleNativeWork();
                    scheduled.Enqueue((index, Time.frameCount));
                }
            }
            var completion = Task.WhenAll(tasks);
            while (!completion.IsCompleted && generation == _generation) yield return null;
            if (generation != _generation) yield break;
            if (completion.IsFaulted) Debug.LogException(completion.Exception);
            _coroutine = null;
        }

        private static double PreviewFrameStart()
        {
            var scheduler = CharacterRuntimeHost.Instance.Scheduler;
            double spentMs = scheduler.MainThreadBudgetMs - scheduler.RemainingFrameBudgetMs;
            return Time.realtimeSinceStartupAsDouble - spentMs / 1000.0;
        }

        // Previews keep sharing one archetype snapshot while the archetype is unchanged; its sampling
        // source is what the previews are sampled from, so it doubles as the change check.
        private CharacterRecipeSO.CapturedArchetype CapturePreviewArchetype()
        {
            var archetype = RecipeManager.Instance.CurrentRecipe;
            var source = RecipeSampler.CaptureSamplingSource(archetype);
            string sourceJson = PreviewSourceKey(source);
            if (_previewArchetype == null || _previewArchetype.Archetype != archetype || sourceJson != _previewArchetypeJson)
            {
                _previewArchetype = new CharacterRecipeSO.CapturedArchetype(archetype, source);
                _previewArchetypeJson = sourceJson;
            }
            return _previewArchetype;
        }

        // JsonUtility skips nullable fields, and the archetype's hat style and glasses style modes are nullable (left
        // out of the file at Default). Without them in the key, choosing Off / Random / Personalities for the archetype
        // kept the previews rolling with the mode it had when first captured, until some other edit changed the JSON.
        // The glasses rule's Chance, Min and Max are nullable too (the archetype panel's Glasses style box sets them).
        internal static string PreviewSourceKey(RecipeDto source) => JsonUtility.ToJson(source)
            + "|hat " + (source.HatStyle?.Mode.HasValue == true ? ((int)source.HatStyle.Mode.Value).ToString(CultureInfo.InvariantCulture) : "-")
            + "|glasses " + (source.GlassesStyle?.Mode.HasValue == true ? ((int)source.GlassesStyle.Mode.Value).ToString(CultureInfo.InvariantCulture) : "-")
            + " " + KeyPart(source.GlassesStyle?.Chance) + " " + KeyPart(source.GlassesStyle?.Min) + " " + KeyPart(source.GlassesStyle?.Max);

        static string KeyPart(float? value) => value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : "-";

        private static CharacterPhysicsMode PreviewPhysics(CharacterRecipeSO recipe)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return recipe.IsArchetype ? CharacterPhysicsMode.Disabled : CharacterPhysicsMode.Authored;
#else
            return CharacterPhysicsMode.Authored;
#endif
        }

        async Task GenerateCharacter(int idx, int generation, CharacterRecipeSO.CapturedArchetype archetype)
        {
            var character = _generatedCharacters[idx];
            character.PhysicsMode = PreviewPhysics(archetype.Archetype);
            // Archetype previews roll their hat style as the archetype panel says (the base archetype: the Random hats switch).
            character.HatStyleMode = CreatorHatStyle.ForArchetypePreviews(archetype.Archetype);
            // The spawn reveals the preview (Loading = false) before this await resumes, so the camera
            // must be framed on spawn; otherwise the first visible frame shows the rig's unaimed view.
            Action<GameObject> frameCamera = _ =>
            {
                if (generation != _generation) return;
                character.Camera.SetCameraPosition(CameraManager.Instance.CurrentCameraPosition, true);
                character.Camera.SnapToCharacter();
            };
            character.OnCharacterSpawned += frameCamera;
            try
            {
                await character.CreateNewRuntimeCharacter(archetype, yieldFrame: true);
            }
            catch (OperationCanceledException) when (generation != _generation || character == null) { }
            finally
            {
                if (character != null) character.OnCharacterSpawned -= frameCamera;
            }
        }

        private void ResizeCharacters(int amount)
        {
            _characterCount = amount;
            while (_generatedCharacters.Count > amount)
            {
                int index = _generatedCharacters.Count - 1;
                if (_hatGestures > 0) _generatedCharacters[index].Assembly?.EndHatEdit();
                Destroy(_generatedCharacters[index].gameObject);
                _generatedCharacters.RemoveAt(index);
            }
            while (_generatedCharacters.Count < amount)
            {
                int index = _generatedCharacters.Count;
                var character = Instantiate(characterPrefab, transform);
                character.EditableHatStyle = true;
                character.SeparatePartMeshes = true;
                character.ClothDistanceCulling = false;
                character.debugClothingAndAccessories = debugClothingAndAccessories;
                character.transform.localPosition = new Vector3(index * CharacterSlotSpacing, 0f, 0f);
                character.transform.name += " " + index;
                if (_magicaToggleActive != null) character.SetMagicaActive(_magicaToggleActive.isOn);
                _generatedCharacters.Add(character);
                if (_hatGestures > 0) character.Assembly?.BeginHatEdit();
            }
            _characterRenderTextureManager.RefreshCameras(_generatedCharacters, _characterCount);
            if (RecipeManager.Instance?.CurrentRecipe?.IsArchetype ?? false)
            {
                _characterCountArchetype = amount;
                _amountPerArchetypeTxt.SetTextWithoutNotify(amount.ToString());
            }
        }

        // The view for a picked item: an accessory by where it is worn (its slot only says Head, Top or Hands, and Top
        // went out to the whole figure for a scarf or a necklace), anything else by its slot.
        internal void SetCamerasPosition(DefinitionBaseSO definition)
        {
            if (definition is AccessoryDefinitionSO accessory)
            {
                switch (accessory.AccessoryType)
                {
                    case AccessoryTypeEnum.Hat:
                    case AccessoryTypeEnum.Glasses:
                    case AccessoryTypeEnum.Earring:
                        SetCamerasPosition(CameraPosition.Face);
                        return;
                    case AccessoryTypeEnum.Neck:
                        CameraManager.Instance.ShowHeadAndShoulders();
                        return;
                    case AccessoryTypeEnum.Wrist:
                        SetCamerasPosition(CameraPosition.Hands);
                        return;
                    case AccessoryTypeEnum.Backpack:
                        // Hangs from the shoulders down the back: the whole figure.
                        SetCamerasPosition(CameraPosition.Body);
                        return;
                }
            }
            if (definition != null && definition.ReferenceSlot != null)
                SetCamerasPosition(definition.ReferenceSlot.BodySlot);
        }

        public void SetCamerasPosition(Slots slot)
        {
            switch (slot)
            {
                case Slots.Bottom:
                    SetCamerasPosition(CameraPosition.Pants);
                    break;
                case Slots.Top:
                case Slots.Top_Bottom:
                    SetCamerasPosition(CameraPosition.Body);
                    break;
                case Slots.Feet:
                    SetCamerasPosition(CameraPosition.Feet);
                    break;
                case Slots.Hands:
                    SetCamerasPosition(CameraPosition.Hands);
                    break;
                case Slots.FacialHair:
                case Slots.Head:
                    SetCamerasPosition(CameraPosition.Face);
                    break;
            }
        }
        public void SetCamerasPosition(CameraPosition cameraPosition)
        {
            CameraManager.Instance.SetCamerasPosition(cameraPosition);
        }

        public void LockCameras()
        {
            CameraManager.Instance.LockCameras();
        }

        public void UnlockCameras()
        {
            CameraManager.Instance.UnlockCameras();
        }

        // Randomizing is heavy synchronous work. Unity bills that stall to the next frame's deltaTime,
        // so the idle animation would jump ahead by the stall's length. Freeze the animators until the
        // re-render has finished and the frame carrying the stall has been consumed while frozen.
        public void PauseAnimationUntilRendered()
        {
            SetAnimationSpeed(0f);
            if (_resumeAnimation != null) StopCoroutine(_resumeAnimation);
            _resumeAnimation = StartCoroutine(ResumeAnimationWhenRendered());
        }

        private IEnumerator ResumeAnimationWhenRendered()
        {
            yield return null;
            while (_generatedCharacters.Exists(c => c != null && c.Loading))
                yield return null;
            yield return null;
            SetAnimationSpeed(1f);
            _resumeAnimation = null;
        }

        private void SetAnimationSpeed(float speed)
        {
            foreach (var character in _generatedCharacters)
                if (character != null && character.Animator != null)
                    character.Animator.speed = speed;
        }

        public GeneratorManager ActiveGenerator => _generatedCharacters is {Count: > 0} ? _generatedCharacters[0] : null;

        // Wrap a burst of RecipeManager mutations (e.g. Select All/Deselect All, which otherwise
        // trigger one full GeneratorManager.Apply() rebuild per item) so every currently generated
        // character only rebuilds once, at EndBatch, instead of once per mutation.
        public void BeginBatch()
        {
            foreach (var character in _generatedCharacters)
                character.BeginBatch();
        }

        // Archetype previews rebuild through the same budgeted pipeline as Regenerate, so an edit to the
        // archetype costs the same per frame as regenerating the previews.
        public void EndBatch()
        {
            var pending = new Dictionary<int, (CharacterRecipeSO Recipe, bool PreserveLiveState)>();
            for (int i = 0; i < _generatedCharacters.Count; i++)
            {
                var recipe = _generatedCharacters[i].EndBatchDeferred(out bool preserveLiveState);
                if (recipe != null) pending[i] = (recipe, preserveLiveState);
            }
            if (pending.Count == 0) return;

            if (!(RecipeManager.Instance.CurrentRecipe?.IsArchetype ?? false))
            {
                foreach (var (index, build) in pending)
                    _generatedCharacters[index].Apply(build.Recipe, preserveLiveState: build.PreserveLiveState);
                return;
            }

            // Previews that a regeneration has not spawned yet have no recipe to edit; resample them all.
            if (_coroutine != null && !_rebuildingEdits)
            {
                Regenerate(_characterCount);
                return;
            }

            if (_coroutine != null) StopCoroutine(_coroutine);
            _rebuildingEdits = true;
            _coroutine = StartCoroutine(BuildPreviewsCoroutine(new List<int>(pending.Keys), ++_generation,
                index => RebuildPreview(_generatedCharacters[index], pending[index].Recipe, pending[index].PreserveLiveState)));
        }

        // The item color combination open in the color picker. Each archetype preview rolls one of the item's
        // combinations, so the one being edited may be on no preview at all; while it is open, the first preview
        // (top left, farthest from the color panels) wears the item in that combination. Set before the selection
        // reaches the previews, so the rebuild that selection starts already shows it.
        internal (DefinitionBaseSO Item, Palette Palette) EditedItemColor { get; set; }

        private void EditPreviews(Action<GeneratorManager> edit)
        {
            BeginBatch();
            try
            {
                foreach (var character in _generatedCharacters)
                    edit(character);
                ShowEditedItemColor();
            }
            finally { EndBatch(); }
        }

        private void ShowEditedItemColor()
        {
            var (item, palette) = EditedItemColor;
            if (item == null || palette == null || _generatedCharacters.Count == 0) return;
            var archetype = RecipeManager.Instance.CurrentRecipe;
            if (archetype == null || !archetype.IsArchetype) return;
            // A combination just taken out of the archetype is no longer one the previews can wear.
            var combinations = archetype.FindAppearanceOption(item)?.ColorPresetData?.GetColorPresetsList();
            if (combinations == null || !combinations.Exists(p => p.IsEqual(palette))) return;
            _generatedCharacters[0].WearItemColor(item, palette);
        }

        private static async Task RebuildPreview(GeneratorManager character, CharacterRecipeSO recipe, bool preserveLiveState)
        {
            try { await character.RebuildScheduled(recipe, preserveLiveState); }
            catch (OperationCanceledException) { } // superseded by a newer edit or regeneration
        }

        // Bindable directly to a UI Toggle's OnValueChanged — pushes the MagicaCloth active state to
        // every currently generated character. See GeneratorManager.SetMagicaActive for what it
        // actually affects (skirts/dresses only, never hair).
        public void MagicaToggleActive(bool active)
        {
            SetMagicaActiveSilently(active);
        }

        // Whether the currently active character has Magica switched on right now. Sliders that drive
        // a Magica-locked blend shape (see GeneratorManager.IsMagicaAffectedBlendShape) use this to
        // decide whether they need to suspend Magica for the duration of a drag.
        public bool IsMagicaActive => ActiveGenerator != null && ActiveGenerator.MagicaActive;

        // Pushes the MagicaCloth active state to every currently generated character without the
        // confirmation modal — used to suspend Magica for the duration of a slider drag (see
        // UIBlendShapeSlider) and restore it afterwards, rather than the user explicitly toggling it.
        public void SetMagicaActiveSilently(bool active)
        {
            foreach (var character in _generatedCharacters)
                character.SetMagicaActive(active);
        }

        // Bindable directly to a UI Toggle's OnValueChanged — pushes whether the idle expression
        // wander (see GeneratorManager.Update) runs to every currently generated character.
        public void IdleExpressionVariationToggleActive(bool active)
        {
            foreach (var character in _generatedCharacters)
                character.SetIdleExpressionVariationActive(active);
        }

        public void SnapExpressionToCurrentPoint()
        {
            foreach (var character in _generatedCharacters)
                character.SnapExpressionToCurrentPoint();
        }

        #region Event handlers
        private void OnBodyDefinitionChanged(CharacterRecipeSO recipe)
        {
            Telemetry.Track("body_change", "body", recipe?.BodyDefinitionData?.Id);
            Regenerate(recipe);
        }

        private void OnRecipeRandomized(CharacterRecipeSO currentRecipe, CharacterRecipeSO previousRecipe, RandomizerPanel.RandomizerMask randomizeMask)
        {
            if (currentRecipe == null) return;

            if (currentRecipe.IsArchetype || ActiveGenerator == null)
            {
                Regenerate(currentRecipe);
                return;
            }

            if (_characterCount != 1)
                UpdateCount(1);

            if (_coroutine != null) StopCoroutine(_coroutine);
            _coroutine = StartCoroutine(RenderCurrentRecipeCoroutine(currentRecipe, ++_generation));
        }

        private IEnumerator RenderCurrentRecipeCoroutine(CharacterRecipeSO recipe, int generation)
        {
            var character = ActiveGenerator;
            if (character == null)
                yield break;

            character.Loading = true;
            character.PhysicsMode = PreviewPhysics(recipe);
            var task = character.RenderConcreteRecipe(recipe);
            yield return new WaitUntil(() => task.IsCompleted);
            if (generation != _generation)
                yield break;
            if (task.IsFaulted) { Debug.LogException(task.Exception); yield break; }
            if (task.IsCanceled) yield break;
            character.Camera.SnapToDesiredPosition();
        }

        private void OnRecipeChanged(RecipeChange change)
        {
            // Both reasons mean "the current recipe object was swapped for a same-body one" — undo/
            // redo and a same-body version-history/recipe-load selection (RecipeManager.SetNewRecipe)
            // alike — so both reuse the lighter re-render below instead of the full character-pool
            // rebuild OnBodyDefinitionChanged triggers. An archetype swap still needs the full pool
            // rebuild though (mirrors OnRecipeRandomized) — the lighter path only re-renders a single
            // concrete character, so loading an archetype through it would leave the NPC pool stale.
            var recipe = change.CurrentRecipe;
            if (recipe == null) return;

            // Overrides only steer how an archetype is sampled, so only its previews depend on them.
            if (change.Reason == RecipeChangeReason.OverridesChanged)
            {
                if (recipe.IsArchetype)
                    Regenerate(recipe);
                return;
            }

            if (change.Reason != RecipeChangeReason.UndoRedo && change.Reason != RecipeChangeReason.RecipeReplaced) return;

            if (recipe.IsArchetype || ActiveGenerator == null)
            {
                Regenerate(recipe);
                return;
            }

            if (_characterCount != 1)
                UpdateCount(1);

            if (_coroutine != null) StopCoroutine(_coroutine);
            _coroutine = StartCoroutine(RenderCurrentRecipeCoroutine(recipe, ++_generation));
        }

        private void OnAccessoryColorPresetSelected(CharacterRecipeSO recipe, CharacterRecipeSlotData.Options.SlotOption accessoryColor, List<Palette> oldPalettes)
        {
            Telemetry.Track("customize", "category", "color");
            EditPreviews(character => character.CharacterCreator_OnAccessoryColorPresetSelected(recipe, accessoryColor, oldPalettes));
        }

        private void OnSlotColorPresetChanged(CharacterRecipeSO recipe, CharacterRecipeSlotData.Options.SlotOption slotData, List<Palette> oldPalettes)
        {
            Telemetry.Track("customize", "category", "color");
            EditPreviews(character => character.CharacterCreator_OnSlotColorPresetChanged(recipe, slotData, oldPalettes));
        }

        private void OnCategoryWideColorPresetSelected(CharacterRecipeSO recipe, CharacterRecipeBodySlotData data, List<Palette> oldPalette)
        {
            Telemetry.Track("customize", "category", "color");
            EditPreviews(character => character.CharacterCreator_OnCategoryWideColorPresetSelected(recipe, data, oldPalette));
        }

        private void OnSkinColorSelected(CharacterRecipeSO recipe, SkinColorPreset skinColor, ColorCategory type, List<Palette> oldPalette)
        {
            Telemetry.Track("customize", "category", "skin");
            EditPreviews(character => character.CharacterCreator_OnSkinColorSelected(recipe, skinColor, type));
        }

        private void OnSkinDetailsChanged(CharacterRecipeSO recipe)
        {
            EditPreviews(character => character.CharacterCreator_OnSkinDetailsChanged(recipe));
        }

        private void OnHatStyleChanged(CharacterRecipeSO recipe)
        {
            EditPreviews(character => character.CharacterCreator_OnHatStyleChanged(recipe));
            // Previews take a hat style in place, so the batch above has nothing to build and EndBatch does not get to
            // look at a regeneration under way. The previews it has not spawned yet would be sampled from the archetype
            // as it was when the regeneration began, the old hat rule: resample them all, as EndBatch does.
            if (HatStyleRuntime.Enabled && recipe != null && recipe.IsArchetype && _coroutine != null && !_rebuildingEdits) Regenerate(_characterCount);
        }

        internal void BeginHatEdit()
        {
            if (++_hatGestures != 1) return;
            foreach (var character in _generatedCharacters) if (character != null) character.Assembly?.BeginHatEdit();
        }

        internal void EndHatEdit()
        {
            if (_hatGestures == 0 || --_hatGestures != 0) return;
            foreach (var character in _generatedCharacters) if (character != null) character.Assembly?.EndHatEdit();
        }

        private void OnGlassesStyleChanged(CharacterRecipeSO recipe)
        {
            EditPreviews(character => character.CharacterCreator_OnGlassesStyleChanged(recipe));
        }

        private void OnSkinDetailsPreview(Func<SkinDetailSettings, SkinDetailSettings> preview)
        {
            EditPreviews(character => character.CharacterCreator_OnSkinDetailsPreview(preview));
        }

        private void OnAccessoriesRemoved(CharacterRecipeSO recipe, DefinitionBaseSO so)
        {
            Telemetry.Track("customize", "category", "accessory");
            EditPreviews(character => character.CharacterCreator_OnAccessoriesRemoved(recipe, so));
        }

        private void OnAccessoriesAdded(CharacterRecipeSO recipe, DefinitionBaseSO so)
        {
            Telemetry.Track("customize", "category", "accessory");
            EditPreviews(character => character.CharacterCreator_OnAccessoriesAdded(recipe, so));
        }
        
        private void OnRandomizeAccessories(CharacterRecipeSO recipe, AccessoryTypeEnum type)
        {
            EditPreviews(character => character.RandomizeAccessories(recipe, type));
        }

        private void OnAppearanceOptionsRemoved(CharacterRecipeSO recipe, DefinitionBaseSO so)
        {
            Telemetry.Track("customize", "category", "clothing");
            EditPreviews(character => character.CharacterCreator_OnAppearanceOptionsRemoved(recipe, so));
        }

        private void OnAppearanceOptionsAdded(CharacterRecipeSO recipe, DefinitionBaseSO so)
        {
            Telemetry.Track("customize", "category", "clothing");
            EditPreviews(character => character.CharacterCreator_OnAppearanceOptionsAdded(recipe, so));
        }
        
        private void OnRandomizeAppearanceOptions(CharacterRecipeSO recipe, Slots slot)
        {
            EditPreviews(character => character.RandomizeApperanceOptionOrHair(recipe, slot, null));
        }

        private void OnHeightUpdated(CharacterRecipeSO recipe, HeightControlData heightData, HeightControlData.HeightControlSectionEnum section)
        {
            Telemetry.Track("customize", "category", "height");
            EditPreviews(character => character.CharacterCreator_OnHeightUpdated(recipe, heightData, section));
        }

        private void OnHeightPreview(CharacterRecipeSO recipe, HeightControlData.HeightControlSectionEnum section, float value)
        {
            foreach (var character in _generatedCharacters)
            {
                character.CharacterCreator_OnHeightPreview(section, value);
            }
        }

        private void OnBlendShapesUpdated(CharacterRecipeSO recipe, List<BlendShapesData> blendshapes)
        {
            Telemetry.Track("customize", "category", "blendshape");
            EditPreviews(character => character.CharacterCreator_OnBlendShapesUpdated(recipe, blendshapes));
        }

        private void OnBlendShapePreview(CharacterRecipeSO recipe, BlendShapesData blendShapeData, float value)
        {
            foreach (var character in _generatedCharacters)
            {
                character.CharacterCreator_OnBlendShapePreview(blendShapeData, value);
            }
        }

        private void OnEyeColorPresetChanged(CharacterRecipeSO recipe, EyeColorPreset preset, string fieldName)
        {
            foreach (var character in _generatedCharacters)
                character.CharacterCreator_OnEyeColorPresetChanged(recipe, preset, fieldName);
        }

        private void OnEyeColorPreview(CharacterRecipeSO recipe, string fieldName, float value)
        {
            foreach (var character in _generatedCharacters)
                character.CharacterCreator_OnEyeColorPreview(fieldName, value);
        }

        private void OnExpressionChanged(CharacterRecipeSO recipe, Vector2 position, float radius)
        {
            foreach (var character in _generatedCharacters)
                character.CharacterCreator_OnExpressionChanged(position, radius);
        }

        private void OnExpressionPreview(Vector2 position)
        {
            foreach (var character in _generatedCharacters)
                character.CharacterCreator_OnExpressionChanged(position, 0f, isPreview: true);
        }

        private void OnMouthOpenChanged(CharacterRecipeSO recipe, float value, float radius)
        {
            foreach (var character in _generatedCharacters)
                character.CharacterCreator_OnMouthOpenChanged(value, radius);
        }

        private void OnMouthOpenPreview(float value)
        {
            foreach (var character in _generatedCharacters)
                character.CharacterCreator_OnMouthOpenChanged(value, 0f, isPreview: true);
        }
        #endregion

    }
}
