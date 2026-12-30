using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using static QFS.ColorPresetInfo;
using static QFS.BlendShapeTranslationSO;
using System.Linq;

namespace QFS
{
    [AddComponentMenu("")]
    internal class GeneratorManager : MonoBehaviour
    {
        internal const string FATNESS_BLENDSHAPE = "BC_Fatness";
        internal const float FATNESS_SHOULDERWIDTH_MULTIPLIER = 0.0015f;

        [SerializeField] private bool _idleExpressionVariationActive = false;
        public bool IdleExpressionVariationActive => _idleExpressionVariationActive;

        public static readonly HashSet<string> MagicaLockedBlendShapes = new()
        {
            "BC_Fatness", "BC_Waist_Wide", "BC_Hips_Wide", "BC_Butt_Big"
        };

        public static bool IsMagicaAffectedBlendShape(string blendShapeName) => MagicaLockedBlendShapes.Contains(blendShapeName);

        [SerializeField] private BlendShapeTranslationSO _blendShapeTranslations;
        public BlendShapeTranslationSO BlendShapeTranslations => _blendShapeTranslations;
        [SerializeField] public bool debugClothingAndAccessories;
        [SerializeField, HideInInspector] private bool _magicaActive = false;
        public bool MagicaActive => _magicaActive;

        public CameraRig Camera;
        [Tooltip("Play Mode, with a Camera rig (the creator's preview): the character follows the cursor with its eyes, blinks, reacts a little to the item the cursor rests on, nods at a pick and now and then winks.")]
        [SerializeField] private bool _previewIdleFace = true;
        [Tooltip("Play Mode, with a Camera rig (the creator's preview): the idle plays in varied pieces, mirrored and calmer or livelier per character, and the character looks around now and then.")]
        [SerializeField] private bool _previewIdleVariety = true;
        [HideInInspector] public Action<bool> OnLoading;

        public bool Loading
        {
            get => _loading;
            set
            {
                _loading = value;
                OnLoading?.Invoke(value);
            }
        }
        private bool _loading = true;

        public Transform RootBone => Assembly?.Rig.FindBone(Assembly.Body != null ? Assembly.Body.HipsIndex : -1)?.parent;
        private CharacterRecipeSO _activeRecipe;
        private CharacterRecipeSO _recipeAwaitingExpressionSync;
        private CharacterRecipeSO _publishedRecipe;
        public CharacterPhysicsMode PhysicsMode { get; set; } = CharacterPhysicsMode.Authored;
        // How rolled characters get their hat style: the base archetype follows it, Off is a master switch (RollHatStyle).
        internal HatStyleMode HatStyleMode { get; set; } = HatStyleMode.Default;
        // The same for the glasses style.
        internal GlassesStyleMode GlassesStyleMode { get; set; } = GlassesStyleMode.Default;
        // This character's hat fit and glasses style (its spawner's settings); read at every build. The creator's
        // characters keep them on.
        internal bool HatFitEnabled { get; set; } = true;
        internal bool GlassesStyleEnabled { get; set; } = true;
        internal bool EditableHatStyle { get; set; }
        internal bool SeparatePartMeshes { get; set; }

        internal void ApplyHatStyle(CharacterRecipeSO recipe)
        {
            if (HatStyleRuntime.Enabled && _batchDepth == 0 && Assembly.IsBuilding && Assembly.Current != null)
                Assembly.SubmitHatStyle(recipe.HatStyle.Style, deferred: false);
            else
                Apply(recipe, preserveLiveState: true);
        }

        internal void ApplyGlassesStyle(CharacterRecipeSO recipe)
        {
            bool settled = _pendingBatchRecipe == null && Assembly != null && Assembly.RestylesLive;
            if (HatStyleRuntime.Enabled && settled && ReferenceEquals(recipe, ActiveRecipe))
                Assembly.SubmitGlassesDown(recipe.GlassesStyle.Down);
            else
                Apply(recipe, preserveLiveState: true);
        }

        public CharacterRecipeSO ActiveRecipe
        {
            get => _activeRecipe;
            private set { _activeRecipe = value; _recipeAwaitingExpressionSync = null; }
        }

        [HideInInspector] public Animator Animator;
        public Transform ActiveTarget;
        public GameObject ActiveBody;
        public GameObject Eyes;

        public CharacterAssembly Assembly { get; private set; }
        [SerializeField, HideInInspector] internal CharacterLodState LodState = new CharacterLodState();
        [SerializeField, HideInInspector] internal List<CharacterClothDistanceOverride> ClothDistanceOverrides = new List<CharacterClothDistanceOverride>();
        internal bool ClothDistanceCulling { get; set; } = true;

        [SerializeField, HideInInspector] private int _lodLevelLimit;
        internal int LodLevelLimit => _lodLevelLimit;

        // 0 keeps every level of the layout.
        internal void SetLodLevelLimit(int limit)
        {
            if (limit < 0) throw new ArgumentOutOfRangeException(nameof(limit), "LOD level count cannot be negative; 0 keeps every level.");
            if (_lodLevelLimit == limit) return;
            _lodLevelLimit = limit;
            Assembly?.ApplyLodLevelCount();
        }

        [ContextMenu("Reset LOD settings to current defaults")]
        private void ResetLodSettings()
        {
            var layout = CharacterContent.LoadCatalog().LodLayout;
            LodState.Reset(this, layout, CharacterAssembly.LodLevelCount(layout, _lodLevelLimit));
        }

        [ContextMenu("Reset cloth distance overrides")]
        private void ResetClothDistanceOverrides()
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.Undo.RecordObject(this, "Reset cloth distance overrides");
#endif
            Assembly?.Physics.ResetDistanceOverrides();
            ClothDistanceOverrides.Clear();
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        public event Action<DefinitionBaseSO, GameObject> OnPartAttached;
        public event Action<DefinitionBaseSO> OnPartDetached;
        public event Action<GameObject> OnCharacterSpawned;

        private bool _destroyed;
        private ulong _spawnGeneration;
        private int _asyncSpawnsAwaiting;

        // An async spawn whose build is done or still running but whose result is not handed back yet (its last step
        // runs on a later editor update). The editor's catalog compile waits for it (CharacterRuntimeHost.HasWorkInFlight).
        internal bool AsyncSpawnPending => _asyncSpawnsAwaiting > 0;
        private readonly List<CharacterRecipeSO> _ownedRecipes = new List<CharacterRecipeSO>();
        private int _batchDepth;
        private CharacterRecipeSO _pendingBatchRecipe;
        private bool _pendingBatchPreservesLiveState;

        public Vector2 CurrentExpressionPoint { get; private set; }
        public float CurrentMouthOpenValue { get; private set; } = 1f;

        private void Awake()
        {
            ActiveTarget = transform;
            if (Application.isPlaying) DiscardAuthoringBodyPreviews();
            EnsureAssembly();
            if (Application.isPlaying && Camera != null && _previewIdleFace) PreviewIdleFace.Attach(this);
            if (Application.isPlaying && Camera != null && _previewIdleVariety) IdleVariety.Attach(this);
        }

        // Prefabs may carry a body template under the generator as an edit-time preview (the demo
        // CharacterSpawner does). The assembly builds its own rig, so the preview would otherwise
        // render next to it and be found by GetComponentInChildren<Animator>() lookups.
        private void DiscardAuthoringBodyPreviews()
        {
            for (int index = transform.childCount - 1; index >= 0; index--)
            {
                var child = transform.GetChild(index);
                if (child.GetComponent<Animator>() == null) continue;
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }
        }

        // Outside Play Mode the preview can't be destroyed (it's part of the buyer's scene or prefab),
        // so it's hidden while a spawned character is shown and comes back when that character is
        // deleted, as v1.0 showed it. Edit-mode rigs are DontSave (CharacterRigPool.Rent); the preview isn't.
        private void SetAuthoringBodyPreviewsActive(bool active)
        {
            if (Application.isPlaying) return;
            var rigRoot = Assembly?.Rig?.Root;
            for (int index = 0; index < transform.childCount; index++)
            {
                var child = transform.GetChild(index);
                if (child == rigRoot || (child.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                if (child.GetComponent<Animator>() == null) continue;
                if (child.gameObject.activeSelf != active) child.gameObject.SetActive(active);
            }
        }

        private void OnEnable()
        {
            EnsureAssembly();
            Assembly.Resume();
        }

        private void OnDisable()
        {
            Assembly?.Suspend();
        }

        private void EnsureAssembly()
        {
            if (Assembly != null) return;
            if (_blendShapeTranslations == null && CharacterRuntimeHost.Instance.Content.TryLoad(out string loadError))
                _blendShapeTranslations = CharacterRuntimeHost.Instance.Content.Catalog.BlendShapeTranslations;
            Assembly = new CharacterAssembly(this, transform);
            Assembly.GeometryPublished += SyncExposedState;
            Assembly.BuildFailed += RestorePublishedRecipe;
            Assembly.Selection.PartAttached += entry => NotifyPartAttached(entry.DefinitionId, entry.ShellInstance);
            Assembly.Selection.PartDetached += entry => NotifyPartDetached(entry.DefinitionId);
        }



        private void OnDestroy()
        {
            if (_destroyed)
                return;
            _destroyed = true;
            if (Assembly != null) Assembly.Release();
            foreach (var recipe in _ownedRecipes) RuntimeObjects.Destroy(recipe);
            _ownedRecipes.Clear();
        }

        // A hat style change made while its pad or slider is held, waiting for the Apply that builds it.
        private bool _hatStyleHeld;

        public void BeginBatch()
        {
            if (_batchDepth++ == 0) _pendingBatchPreservesLiveState = true;
        }

        public void EndBatch()
        {
            var recipe = EndBatchDeferred(out bool preserveLiveState);
            if (recipe != null)
                Apply(recipe, preserveLiveState: preserveLiveState);
        }

        // Ends the batch without building: returns the recipe the outermost EndBatch would apply, if any.
        internal CharacterRecipeSO EndBatchDeferred(out bool preserveLiveState)
        {
            if (_batchDepth == 0) throw new InvalidOperationException("EndBatch has no matching BeginBatch");
            preserveLiveState = _pendingBatchPreservesLiveState;
            if (--_batchDepth > 0)
                return null;
            var recipe = _pendingBatchRecipe;
            _pendingBatchRecipe = null;
            return recipe;
        }

        public void Apply(CharacterRecipeSO recipe, bool applyMagica = true, bool preserveLiveState = false)
        {
            if (recipe == null || _destroyed)
                return;
            if (_batchDepth > 0)
            {
                _pendingBatchRecipe = recipe;
                _pendingBatchPreservesLiveState &= preserveLiveState;
                return;
            }

            ActiveRecipe = recipe;
            NormalizeSkin(recipe);
            Loading = true;
            try
            {
                EnsureAssembly();
                var snapshot = RecipeSampler.CaptureConcrete(recipe);
                snapshot.PhysicsMode = (int)PhysicsMode;
                snapshot.ClothingPhysicsEnabled = applyMagica ? _magicaActive : Assembly.Current?.ClothingPhysicsEnabled ?? _magicaActive;
                snapshot.WanderEnabled = _idleExpressionVariationActive;
                Assembly.HatStyleHeld = _hatStyleHeld;
                _hatStyleHeld = false;
                bool built;
                string error;
                try { built = Assembly.TryReconcile(snapshot, recipe, immediate: true, out error, preserveLiveState); }
                finally { Assembly.HatStyleHeld = false; }
                if (!built)
                {
                    RestorePublishedRecipe();
                    Debug.LogError("[GeneratorManager] apply failed: " + error);
                    return;
                }
                SyncExposedState();
            }
            catch
            {
                RestorePublishedRecipe();
                throw;
            }
            finally
            {
                Loading = false;
            }
        }

        private void SyncExposedState()
        {
            if (Assembly?.Rig == null || !Assembly.Rig.IsBound)
                return;
            if (_recipeAwaitingExpressionSync != null)
            {
                foreach (var expression in _recipeAwaitingExpressionSync.ExpressionBlendShapesData)
                {
                    int morph = CharacterRuntimeHost.Instance.Content.Catalog.FindMorphIndex(expression.BlendShapeName);
                    if (morph >= 0)
                    {
                        float value = Assembly.Morphs.GetValue(new MorphId(morph));
                        expression.BlendShapeWeight = new RangedFloat(value, value);
                    }
                }
                _recipeAwaitingExpressionSync = null;
            }
            _publishedRecipe = _activeRecipe;
            CurrentExpressionPoint = Assembly.ExpressionPoint;
            CurrentMouthOpenValue = Assembly.MouthOpen;
            var shellAnimator = Assembly.Rig.Animator;
            if (shellAnimator != null)
                Animator = shellAnimator;
            if (Assembly.Rig.Root != null)
            {
                ActiveBody = Assembly.Rig.Root.gameObject;
                SetAuthoringBodyPreviewsActive(false);
            }
            Eyes = FindEyeRendererRoot();
            if (Camera != null && Assembly.Body != null)
                foreach (var target in Camera.Targets)
                {
                    int bone = Assembly.Body.FindBone(target.FocusName);
                    if (bone >= 0) target.Focus = Assembly.Rig.FindBone(bone);
                }
        }

        private void RestorePublishedRecipe()
        {
            ActiveRecipe = _publishedRecipe;
            ReleaseObsoleteRecipes();
            Loading = false;
        }

        private void ReleaseObsoleteRecipes()
        {
            for (int index = _ownedRecipes.Count - 1; index >= 0; index--)
                if (_ownedRecipes[index] != _activeRecipe)
                {
                    RuntimeObjects.Destroy(_ownedRecipes[index]);
                    _ownedRecipes.RemoveAt(index);
                }
        }

        private static void NormalizeSkin(CharacterRecipeSO recipe)
        {
            var skin = recipe.SkinColor?.GetFirstSkinColorOfType(ColorCategory.Skin);
            if (skin?.Color != null && recipe.BodyDefinitionData != null)
                skin.Color = DefinitionsManager.Instance.SnapColorToBodyCompatiblePalette(ColorCategory.Skin, skin.Color, recipe.BodyDefinitionData);
        }

        private GameObject FindEyeRendererRoot()
        {
            if (Assembly?.RenderSet == null)
                return null;
            // The most detailed built level: a character spawned far away builds its reduced levels first.
            RenderGroupInstance eyes = null;
            foreach (var group in Assembly.RenderSet.Groups)
            {
                if ((eyes == null || group.Plan.LevelIndex < eyes.Plan.LevelIndex) && group.RendererRoot != null
                    && group.Plan.Sources.Any(source => CharacterRuntimeHost.Instance.Content.Catalog.Materials[source.DescriptorIndex].ProgramKind == MaterialProgram.Eye))
                    eyes = group;
            }
            return eyes?.RendererRoot;
        }

        // seed only applies to archetype recipes: it fixes which character is sampled from them.
        public GameObject SpawnFromRecipe(CharacterRecipeSO recipe, int? seed = null) =>
            (recipe.IsArchetype ? CreateNewRuntimeCharacter(recipe, seed: seed) : RenderConcreteRecipe(recipe)).GetAwaiter().GetResult();

        public Task<GameObject> SpawnFromRecipeAsync(CharacterRecipeSO recipe, bool yieldFrame = false, int? seed = null) =>
            recipe.IsArchetype ? CreateNewRuntimeCharacter(recipe, yieldFrame: true, seed: seed) : RenderConcreteRecipe(recipe, yieldFrame: true);

        // Builds through the scheduler like a preview spawn. The current character keeps showing until
        // the rebuilt one replaces it, so this is not a loading state.
        internal Task RebuildScheduled(CharacterRecipeSO recipe, bool preserveLiveState) =>
            SpawnFromRecipeInternal(recipe, immediate: false, preserveLiveState: preserveLiveState, showLoading: false);

        private async Task<GameObject> SpawnFromRecipeInternal(CharacterRecipeSO recipe, bool immediate, bool yieldFrame = false,
            bool preserveLiveState = false, bool showLoading = true)
        {
            if (recipe == null || _destroyed)
                return null;

            ActiveRecipe = recipe;
            if (showLoading) Loading = true;
            ulong spawnGeneration = ++_spawnGeneration;
            try
            {
                NormalizeSkin(recipe);
                EnsureAssembly();
                var snapshot = RecipeSampler.CaptureConcrete(recipe);
                snapshot.PhysicsMode = (int)PhysicsMode;
                snapshot.ClothingPhysicsEnabled = _magicaActive;
                snapshot.WanderEnabled = _idleExpressionVariationActive;
                if (!Assembly.TryReconcile(snapshot, recipe, immediate, out string error, preserveLiveState))
                {
                    RestorePublishedRecipe();
                    Debug.LogError("[GeneratorManager] spawn failed: " + error);
                    return null;
                }
                var assembly = Assembly;
                ulong generation = assembly.Generation;
                if (!immediate)
                {
                    _asyncSpawnsAwaiting++;
                    try
                    {
                        while (assembly.IsBuilding && !_destroyed)
                            await Task.Yield();
                    }
                    finally { _asyncSpawnsAwaiting--; }
                }
                if (_destroyed || spawnGeneration != _spawnGeneration || assembly.IsReleased || generation != assembly.Generation)
                    throw new OperationCanceledException("Character generation was released or superseded");
                if (assembly.LastBuildFailure != null) throw new InvalidOperationException("Character build failed", assembly.LastBuildFailure);
                SyncExposedState();
                ReleaseObsoleteRecipes();
                OnCharacterSpawned?.Invoke(gameObject);
                return gameObject;
            }
            catch
            {
                if (spawnGeneration == _spawnGeneration) RestorePublishedRecipe();
                throw;
            }
            finally
            {
                if (spawnGeneration == _spawnGeneration) Loading = false;
            }
        }

        public async Task<GameObject> RenderConcreteRecipe(CharacterRecipeSO recipe, bool yieldFrame = false)
        {
            var concrete = recipe.CloneRuntime();
            _ownedRecipes.Add(concrete);
            return await SpawnFromRecipeInternal(concrete, immediate: !yieldFrame, yieldFrame);
        }

        public async Task<GameObject> CreateNewRuntimeCharacter(CharacterRecipeSO newArchetype, bool yieldFrame = false, int? seed = null)
        {
            if (newArchetype == null)
                return null;
            return await CreateNewRuntimeCharacter(new CharacterRecipeSO.CapturedArchetype(newArchetype), yieldFrame, seed);
        }

        internal async Task<GameObject> CreateNewRuntimeCharacter(CharacterRecipeSO.CapturedArchetype archetype, bool yieldFrame, int? seed = null)
        {
            var recipe = ScriptableObject.CreateInstance<CharacterRecipeSO>();
            _ownedRecipes.Add(recipe);
            recipe.Init(BlendShapeTranslations, archetype, seed, HatStyleMode, GlassesStyleMode);
            // A character (not an archetype) built again from herself, as after a body switch, keeps how far
            // down the nose she wears her glasses; sampling does not carry it (archetypes hold none).
            if (archetype.Archetype != null && !archetype.Archetype.IsArchetype) recipe.GlassesStyle = archetype.Archetype.GlassesStyle.Copy();
            // The same for how her hat sits (sampling rolls or resets it by the Random hats mode), while she wears
            // the hat that style was set for; a different hat keeps the style sampling gave it.
            if (archetype.Archetype != null && !archetype.Archetype.IsArchetype && WornHatId(recipe) == WornHatId(archetype.Archetype))
                recipe.HatStyle = archetype.Archetype.HatStyle.Copy();
            // And her skin details exactly (freckles, their painting and erasing, freckles on or off, age): sampling
            // reads them as an archetype's ranges and rolls them anew (a new pattern, new amounts, a freckle look by
            // chance), so the creator's start and a body switch showed other freckles than hers until her first edit.
            if (archetype.Archetype != null && !archetype.Archetype.IsArchetype)
            {
                var skin = archetype.Archetype.SkinColor;
                recipe.SkinColor.Details = skin.Details;
                recipe.SkinColor.SetUsedTextures(skin.UsedTextures != null ? new List<int>(skin.UsedTextures) : null);
            }
            var spawned = await SpawnFromRecipeInternal(recipe, immediate: !yieldFrame, yieldFrame);
            return spawned;
        }

        static string WornHatId(CharacterRecipeSO recipe) =>
            recipe.AccessoryData?.Find(slot => slot.AccessoryType == AccessoryTypeEnum.Hat)?.AvailableOptions?.SelectedOption?.Definition?.Id;

        public void DeleteActiveCharacter() => DeleteActiveCharacter(keepRecipes: false);

        // keepRecipes: the catalog publish takes the character down and builds it again from the same recipe, so the
        // recipes this generator owns stay alive until then (the rebuild makes the kept one active again).
        internal void DeleteActiveCharacter(bool keepRecipes)
        {
            _spawnGeneration++;
            if (Assembly != null)
                Assembly.Release();
            Assembly = null;
            ActiveRecipe = null;
            _publishedRecipe = null;
            if (!keepRecipes) ReleaseObsoleteRecipes();
            ActiveBody = null;
            Eyes = null;
            Animator = null;
            Loading = false;
            SetAuthoringBodyPreviewsActive(true);
        }

        public void SaveActiveRecipeWithPrompt()
        {
            if (ActiveRecipe == null || ModalWindow.Instance == null)
                return;

            string kind = ActiveRecipe.IsArchetype ? "archetype" : "character";
            ModalWindow.Instance.ShowWithInputField(
                $"Save this {kind} as...",
                ActiveRecipe.NameWithoutSuffix,
                "Save", "Cancel",
                onClickConfirm: (string name) =>
                {
                    var sanitizedName = RuntimeRecipeStore.SanitizeRecipeName(name);

                    if (RuntimeRecipeStore.Exists(sanitizedName, ActiveRecipe.IsArchetype))
                    {
                        ModalWindow.Instance.Show(
                            $"'{sanitizedName}' already exists. Do you want to replace this {kind}?", "",
                            "Yes", "No",
                            onClickConfirm: () => SaveActiveRecipe(sanitizedName));
                    }
                    else
                    {
                        SaveActiveRecipe(sanitizedName);
                    }
                });
        }

        public void SaveActiveRecipeAsArchetypeWithPrompt()
        {
            if (ActiveRecipe == null || ModalWindow.Instance == null)
                return;

            ModalWindow.Instance.ShowWithInputField(
                "Save this character as an archetype...",
                ActiveRecipe.NameWithoutSuffix,
                "Save", "Cancel",
                onClickConfirm: (string name) =>
                {
                    var sanitizedName = RuntimeRecipeStore.SanitizeRecipeName(name);

                    if (RuntimeRecipeStore.Exists(sanitizedName, isArchetype: true))
                    {
                        ModalWindow.Instance.Show(
                            $"'{sanitizedName}' already exists. Do you want to replace this archetype?", "",
                            "Yes", "No",
                            onClickConfirm: () => SaveActiveRecipeAsArchetype(sanitizedName));
                    }
                    else
                    {
                        SaveActiveRecipeAsArchetype(sanitizedName);
                    }
                });
        }

        public void ApplyEyeColorPreset(EyeColorPreset preset)
        {
            if (preset == null || Assembly?.Current == null)
                return;
            if (ActiveRecipe != null) EyeColorDtoMapping.ApplyTo(EyeColorDtoMapping.ToDto(preset), ActiveRecipe.EyeColor);
            var eyes = Assembly.Current.Eyes;
            eyes.IrisRadius = preset.IrisRadius.Min;
            eyes.IrisSoftness = preset.IrisSoftness.Min;
            eyes.IrisDepth = preset.IrisDepth.Min;
            eyes.IrisDetail = preset.IrisDetail.Min;
            eyes.IrisDetailDensity = preset.IrisDetailDensity.Min;
            eyes.PupilRadius = preset.PupilRadius.Min;
            eyes.PupilSoftness = preset.PupilSoftness.Min;
            eyes.SpecRadius = preset.SpecRadius.Min;
            eyes.SpecSoftness = preset.SpecSoftness.Min;
            eyes.ShadowRadius = preset.ShadowRadius.Min;
            eyes.ShadowOffset = preset.ShadowOffset.Min;
            eyes.ShadowSoftness = preset.ShadowSoftness.Min;
            eyes.ShadowLightness = preset.ShadowLightness.Min;
            Assembly.SetEyeState(eyes);
        }

        public void ApplyBlendshapeValue(string blendShapeName, float value)
        {
            WriteBlendshapeValue(blendShapeName, value);
            Assembly?.ApplyMorph(blendShapeName, value);
        }

        // Several shapes, one rebuild.
        internal void ApplyBlendshapeValues(IReadOnlyList<(string Name, float Value)> values, bool held = false)
        {
            if (values.Count == 0) return;
            foreach (var (name, value) in values) WriteBlendshapeValue(name, value);
            Assembly?.ApplyMorphs(values, held);
        }

        private void WriteBlendshapeValue(string blendShapeName, float value)
        {
            if (ActiveRecipe != null)
            {
                var expression = ActiveRecipe.ExpressionBlendShapesData.Find(shape => shape.BlendShapeName == blendShapeName);
                if (expression != null)
                {
                    expression.BlendShapeWeight = new RangedFloat(value, value);
                    var saved = ActiveRecipe.GlobalBlendShapesData.Find(shape => shape.BlendShapeName == blendShapeName);
                    if (saved == null) ActiveRecipe.GlobalBlendShapesData.Add(new BlendShapesData { BlendShapeName = blendShapeName, BlendShapeWeight = new RangedFloat(value, value) });
                    else saved.BlendShapeWeight = new RangedFloat(value, value);
                }
                else ActiveRecipe.SetBlendShapeValue(BlendShapeTranslations, blendShapeName, new RangedFloat(value, value));
            }
        }

        public void SetMagicaActive(bool value)
        {
            _magicaActive = value;
            Assembly?.SetMagicaActive(value);
        }

        public void SuppressMagicaClothForPreview()
        {
            Assembly?.SetMagicaActive(false);
        }

        public void SetIdleExpressionVariationActive(bool value)
        {
            _idleExpressionVariationActive = value;
            if (Assembly != null) Assembly.WanderActive = value;
        }

        internal void SetExpression(Vector2 point, float mouthOpen)
        {
            if (!float.IsFinite(point.x) || !float.IsFinite(point.y)) throw new ArgumentOutOfRangeException(nameof(point));
            if (!float.IsFinite(mouthOpen)) throw new ArgumentOutOfRangeException(nameof(mouthOpen));
            point = Vector2.Max(-Vector2.one, Vector2.Min(Vector2.one, point));
            mouthOpen = Mathf.Clamp01(mouthOpen);
            CurrentExpressionPoint = point;
            CurrentMouthOpenValue = mouthOpen;
            if (ActiveRecipe != null)
            {
                ActiveRecipe.ExpressionPosition = point;
                ActiveRecipe.ExpressionRadius = 0f;
                ActiveRecipe.MouthOpen = mouthOpen;
            }
            Assembly?.SetExpression(point, mouthOpen);
        }

        internal void ApplyExpressionWeights(IReadOnlyDictionary<string, float> weights)
        {
            if (weights.Count == 0) return;
            foreach (var pair in weights)
                if (!float.IsFinite(pair.Value)) throw new ArgumentOutOfRangeException(nameof(weights), pair.Key + ": morph weights must be finite");
            Assembly?.ApplyExpressionShapes(weights);
            foreach (var pair in weights) WriteBlendshapeValue(pair.Key, pair.Value);
        }

        public void SnapExpressionToCurrentPoint() => Assembly?.SetExpression(CurrentExpressionPoint, Assembly.MouthOpen);

        public void PollOperation() => Assembly?.PollOperation();

        public void CharacterCreator_OnBodyDefinitionChanged(CharacterRecipeSO recipe)
        {
            Apply(recipe);
        }

        public void CharacterCreator_OnAppearanceOptionsAdded(CharacterRecipeSO archetype, DefinitionBaseSO so)
        {
            var slot = so.ReferenceSlot.BodySlot;
            if (debugClothingAndAccessories)
                Debug.Log(string.Format("Generator - <color=#00ff00>added</color> <color=yellow>{0}</color>:{1}", slot.ToString(), so?.UIName ?? "NULL"));

            if (!archetype.IsArchetype)
            {
                ActiveRecipe.AddAppearanceOption(so, treatAsArchetype: false, replaceItemOnSameSlot: true);
                Apply(ActiveRecipe, preserveLiveState: true);
                return;
            }

            RandomizeApperanceOptionOrHair(archetype, slot, so);
        }
        public void CharacterCreator_OnAppearanceOptionsRemoved(CharacterRecipeSO archetype, DefinitionBaseSO so)
        {
            var slot = so.ReferenceSlot.BodySlot;
            if (debugClothingAndAccessories)
                Debug.Log(string.Format("Generator - <color=red>removed</color> <color=yellow>{0}</color>:{1}", so.ReferenceSlot.BodySlot.ToString(), so?.UIName ?? "NULL"));

            if (!archetype.IsArchetype)
            {
                ActiveRecipe.RemoveAppearanceOption(so);
                Apply(ActiveRecipe, preserveLiveState: true);
                return;
            }

            RandomizeApperanceOptionOrHair(archetype, slot, so);
        }

        public void RandomizeApperanceOptionOrHair(CharacterRecipeSO archetype, Slots slot, DefinitionBaseSO so)
        {
            if (slot != Slots.Head)
            {
                RandomizeAppearanceOptions(archetype, slot);
                return;
            }

            bool randomizeBeard = so is FacialHairDefinitionSO;
            bool randomizeHair = !randomizeBeard;

            if (archetype.BodyDefinitionData.UsesBangs)
                randomizeBeard = randomizeHair = true;

            RandomizeHair(archetype, randomizeHair, randomizeBeard);
        }

        public void RandomizeHair(CharacterRecipeSO archetype, bool randomizeHair = true, bool randomizeBeard = true)
        {
            bool wasBald = !ActiveRecipe.GetSlot(Slots.Head).AvailableOptions.SelectedOption.Definition.HasPrefabTemplate;

            Randomizer.Instance.RandomizeHair(ActiveRecipe, archetype, randomizeHair, randomizeBeard);
            if (wasBald)
                Randomizer.Instance.RandomizeHairColor(ActiveRecipe, archetype);

            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void RandomizeAppearanceOptions(CharacterRecipeSO archetype, Slots slot)
        {
            Randomizer.Instance.RandomizeOutfitOnSlot(ActiveRecipe.BodyDefinitionData, slot, ActiveRecipe, archetype);

            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnAccessoriesAdded(CharacterRecipeSO archetype, DefinitionBaseSO so)
        {
            AccessoryDefinitionSO accessorySo = (AccessoryDefinitionSO)so;
            if (accessorySo == null)
                return;

            if (!archetype.IsArchetype)
            {
                ActiveRecipe.AddAppearanceOption(so, treatAsArchetype: false, replaceItemOnSameSlot: true);
                if (accessorySo.AccessoryType == AccessoryTypeEnum.Hat) ActiveRecipe.HatStyle = archetype.HatStyle.Copy();
                Apply(ActiveRecipe, preserveLiveState: true);
                return;
            }

            RandomizeAccessories(archetype, accessorySo.AccessoryType);
        }
        public void CharacterCreator_OnAccessoriesRemoved(CharacterRecipeSO archetype, DefinitionBaseSO so)
        {
            AccessoryDefinitionSO accessorySo = (AccessoryDefinitionSO)so;
            if (accessorySo == null)
                return;

            if (!archetype.IsArchetype)
            {
                ActiveRecipe.RemoveAppearanceOption(so);
                Apply(ActiveRecipe, preserveLiveState: true);
                return;
            }

            RandomizeAccessories(archetype, accessorySo.AccessoryType);
        }

        public void RandomizeAccessories(CharacterRecipeSO archetype, AccessoryTypeEnum accessoryType)
        {
            Randomizer.Instance.RandomizeAccessoriesOfType(accessoryType, ActiveRecipe, archetype);

            Apply(ActiveRecipe, preserveLiveState: true);
        }

        // The creator's hat style changed: a character takes the new look; an archetype's previews each roll a new style
        // under its new rule.
        public void CharacterCreator_OnHatStyleChanged(CharacterRecipeSO recipe)
        {
            if (ActiveRecipe == null || recipe == null) return;
            if (!recipe.IsArchetype)
            {
                ActiveRecipe.HatStyle.Style = recipe.HatStyle.Style;
                ActiveRecipe.HatStyle.Personality = recipe.HatStyle.Personality;
            }
            else Randomizer.Instance.RandomizeHatStyle(ActiveRecipe, recipe, mode: CreatorHatStyle.ForArchetypePreviews(recipe));
            if (HatStyleRuntime.Enabled)
            {
                // A preview with no character on show and none being built (its build failed or was cancelled) has no hat
                // to style: its recipe holds the style for its next build, and the other previews still get theirs.
                if (Assembly != null && !Assembly.IsReleased && (Assembly.Current != null || Assembly.IsBuilding))
                    Assembly.SubmitHatStyle(ActiveRecipe.HatStyle.Style, deferred: true);
                return;
            }
            // While the pad or a hat style slider is held (its gesture is open), even the first change is a drag step. The
            // creator batches the change, so it is built by the Apply that ends the batch: the mark waits for that one.
            _hatStyleHeld = !recipe.IsArchetype && RecipeHistory.Instance != null && RecipeHistory.Instance.InGesture;
            Apply(ActiveRecipe, preserveLiveState: true);
        }

        // The glasses were moved down or up the nose: only the glasses are built again. An archetype's glasses rule
        // changed: each preview rolls its glasses style again under the new rule.
        public void CharacterCreator_OnGlassesStyleChanged(CharacterRecipeSO recipe)
        {
            if (ActiveRecipe == null || recipe == null) return;
            if (recipe.IsArchetype)
            {
                Randomizer.Instance.RandomizeGlassesStyle(ActiveRecipe, recipe);
                Apply(ActiveRecipe, preserveLiveState: true);
                return;
            }
            ActiveRecipe.GlassesStyle.Down = recipe.GlassesStyle.Down;
            ApplyGlassesStyle(ActiveRecipe);
        }

        public void CharacterCreator_OnSkinColorSelected(CharacterRecipeSO archetype, SkinColorPreset newSkinColorPreset, ColorCategory type)
        {
            Randomizer.Instance.RandomizeSkinColorCategory(ActiveRecipe, type, archetype);

            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnSkinDetailsChanged(CharacterRecipeSO recipe)
        {
            if (ActiveRecipe == null) return;
            var details = recipe.SkinColor.Details;
            if (recipe.IsArchetype)
            {
                int seed = ActiveRecipe.SkinSamplingSeed ?? throw new InvalidOperationException(
                    "This archetype preview has no skin sampling provenance. Regenerate its concrete preview before editing skin details.");
                var program = CharacterRuntimeHost.Instance.Content.SamplingProgram(ActiveRecipe.BodyDefinitionData.Id);
                details = program.SampleSkinDetails(details, recipe.GetOverride(Categories.Body, color: true), new RecipeRandom(seed));
            }
            ApplySkinDetails(details);
        }

        public void CharacterCreator_OnSkinDetailsPreview(Func<SkinDetailSettings, SkinDetailSettings> preview)
        {
            if (ActiveRecipe == null) return;
            ApplySkinDetails(preview(ActiveRecipe.SkinColor.Details.Normalized()));
        }

        private void ApplySkinDetails(SkinDetailSettings details)
        {
            bool upgrade = ActiveRecipe.SkinColor.Details.FreckleMode == FreckleMode.Legacy && details.FreckleMode == FreckleMode.Procedural;
            ActiveRecipe.SkinColor.Details = details;
            if (upgrade) ActiveRecipe.SkinColor.UsedTextures = new List<int> { 0 };
            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnCategoryWideColorPresetSelected(CharacterRecipeSO archetype, CharacterRecipeBodySlotData bodySlotData, List<Palette> oldPalettes)
        {
            var slot = bodySlotData.Slot;
            var currentPalettes = bodySlotData.CategoryWideColorData?.GetColorPresetsList() ?? new List<Palette>();
            oldPalettes ??= new List<Palette>();

            if (currentPalettes.Count != oldPalettes.Count)
            {
                if (currentPalettes.Count == 0)
                    ActiveRecipe.SetCategoryWideColorData(slot, new List<Palette>());
                else
                    Randomizer.Instance.RandomizeCategoryWideColor(ActiveRecipe, archetype, slot);

                Apply(ActiveRecipe, preserveLiveState: true);
                return;
            }

            var slotPalette = ActiveRecipe.GetCategoryWideColorData(slot)?.FirstOrDefault();

            bool matched = false;
            if (slotPalette != null)
            {
                for (int i = 0; i < oldPalettes.Count && i < currentPalettes.Count; i++)
                {
                    if (slotPalette.IsEqual(oldPalettes[i]))
                    {
                        ActiveRecipe.SetCategoryWideColorData(slot, new List<Palette>() { currentPalettes[i] });
                        matched = true;
                        break;
                    }
                }
            }

            if (!matched)
                ActiveRecipe.SetCategoryWideColorData(slot, currentPalettes);

            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnSlotColorPresetChanged(CharacterRecipeSO archetype, CharacterRecipeSlotData.Options.SlotOption slotOption, List<Palette> oldPalettes)
        {
            var bodySlotData = (slotOption.Slot as CharacterRecipeBodySlotData);
            if (bodySlotData == null) return;

            var recipeSlot = ActiveRecipe.FindAppearanceOption(slotOption.Definition);
            if (recipeSlot == null) return;

            var currentPalettes = slotOption?.ColorPresetData?.GetColorPresetsList() ?? new List<Palette>();

            if (currentPalettes.Count != oldPalettes.Count)
            {
                if (currentPalettes.Count == 0)
                    recipeSlot.ColorPresetData.SetColorPresets(new List<Palette>());
                else
                    Randomizer.Instance.RandomizeSlotOptionsColor(ActiveRecipe.BodyDefinitionData, recipeSlot, bodySlotData.GetCategory(), archetype);

                Apply(ActiveRecipe, preserveLiveState: true);
                return;
            }

            var slotPalette = recipeSlot.ColorPresetData?.GetColorPresetsList()?.FirstOrDefault();

            bool matched = false;
            if (slotPalette != null)
            {
                for (int i = 0; i < oldPalettes.Count; i++)
                {
                    if (slotPalette.IsEqual(oldPalettes[i]))
                    {
                        recipeSlot.ColorPresetData.SetColorPresets(new List<Palette>() { currentPalettes[i] }, recipeSlot.Definition?.ReferenceTintSlot);
                        matched = true;
                        break;
                    }
                }
            }

            if (!matched)
                recipeSlot.ColorPresetData.SetColorPresets(currentPalettes, recipeSlot.Definition?.ReferenceTintSlot);

            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnAccessoryColorPresetSelected(CharacterRecipeSO archetype, CharacterRecipeSlotData.Options.SlotOption slotOption, List<Palette> oldPalettes)
        {
            var accessorySlotData = (slotOption.Slot as CharacterRecipeAccessorySlotData);
            if (accessorySlotData == null) return;

            var currentPalettes = slotOption?.ColorPresetData?.GetColorPresetsList() ?? new List<Palette>();

            var recipeSlot = ActiveRecipe.FindAppearanceOption(slotOption.Definition);

            if (currentPalettes.Count != oldPalettes.Count)
            {
                if (recipeSlot == null) return;

                if (currentPalettes.Count == 0)
                    recipeSlot.ColorPresetData.SetColorPresets(new List<Palette>());
                else
                    Randomizer.Instance.RandomizeSlotOptionsColor(ActiveRecipe.BodyDefinitionData, recipeSlot, Categories.Accesories, archetype);

                Apply(ActiveRecipe, preserveLiveState: true);
                return;
            }

            if (recipeSlot == null)
                return;

            var slotPalette = recipeSlot.ColorPresetData?.GetColorPresetsList()?.FirstOrDefault();

            bool matched = false;
            if (slotPalette != null)
            {
                for (int i = 0; i < oldPalettes.Count; i++)
                {
                    if (slotPalette.IsEqual(oldPalettes[i]))
                    {
                        recipeSlot.ColorPresetData.SetColorPresets(new List<Palette>() { currentPalettes[i] }, recipeSlot.Definition?.ReferenceTintSlot);
                        matched = true;
                        break;
                    }
                }
            }

            if (!matched)
                recipeSlot.ColorPresetData.SetColorPresets(currentPalettes, recipeSlot.Definition?.ReferenceTintSlot);

            Apply(ActiveRecipe, preserveLiveState: true);
        }

        // Puts the item on this preview in the given color combination (see CharacterCreator.EditedItemColor).
        public void WearItemColor(DefinitionBaseSO item, Palette palette)
        {
            if (ActiveRecipe == null) return;
            var option = ActiveRecipe.FindAppearanceOption(item);
            if (option == null)
            {
                ActiveRecipe.AddAppearanceOption(item, treatAsArchetype: false, replaceItemOnSameSlot: true);
                option = ActiveRecipe.FindAppearanceOption(item);
                if (option == null) return;
            }
            else
            {
                var worn = option.ColorPresetData.GetColorPresetsList();
                if (worn.Count == 1 && worn[0].IsEqual(palette)) return;
            }

            // A copy: the picker keeps changing the palette it edits in place.
            option.ColorPresetData.SetColorPresets(new List<Palette> { new Palette(palette) }, item.ReferenceTintSlot);
            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void RandomizePreviewSlotColor(DefinitionBaseSO definition, CharacterRecipeSO archetype)
        {
            var recipeSlot = ActiveRecipe.FindAppearanceOption(definition);
            if (recipeSlot == null) return;

            var category = recipeSlot.Slot is CharacterRecipeBodySlotData bodySlot
                ? bodySlot.GetCategory()
                : Categories.Accesories;

            Randomizer.Instance.RandomizeSlotOptionsColor(ActiveRecipe.BodyDefinitionData, recipeSlot, category, archetype);
            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void RandomizePreviewAccessoryColor(AccessoryDefinitionSO definition, CharacterRecipeSO archetype)
        {
            var recipeSlot = ActiveRecipe.FindAppearanceOption(definition);
            if (recipeSlot == null) return;

            Randomizer.Instance.RandomizeSlotOptionsColor(ActiveRecipe.BodyDefinitionData, recipeSlot, Categories.Accesories, archetype);
            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void RandomizePreviewCategoryWideColor(Slots bodySlot, CharacterRecipeSO archetype)
        {
            Randomizer.Instance.RandomizeCategoryWideColor(ActiveRecipe, archetype, bodySlot);
            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnBlendShapesUpdated(CharacterRecipeSO archetype, List<BlendShapesData> blendShapeDataList)
        {
            Randomizer.Instance.RandomizeBlendShapes(blendShapeDataList, ActiveRecipe, archetype, _blendShapeTranslations);

            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnBlendShapePreview(BlendShapesData blendShapeData, float signedValue)
        {
            if (ActiveTarget == null) return;

            ActiveRecipe.SetBlendShapeValue(_blendShapeTranslations, blendShapeData.BlendShapeName, new RangedFloat(signedValue, signedValue));

            var translation = _blendShapeTranslations.GetTranslation(blendShapeData.BlendShapeName, out _);

            // The slider's two shapes are written together and the character is rebuilt once for both (one rebuild per
            // drag step, not two). The creator sends this only while the slider is held, so from its first step on it is
            // a drag; letting go applies the recipe in full.
            var values = new List<(string, float)>(2);
            var positive = ActiveRecipe.GetBlendShape(translation.BlendShape);
            if (positive != null)
                values.Add((positive.BlendShapeName, positive.BlendShapeWeight.Min));

            var negative = ActiveRecipe.GetBlendShape(translation.NegativeBlendShape);
            if (negative != null)
                values.Add((negative.BlendShapeName, negative.BlendShapeWeight.Min));
            ApplyBlendshapeValues(values, held: true);
        }

        public void CharacterCreator_OnHeightUpdated(CharacterRecipeSO archetype, HeightControlData heightControlData, HeightControlData.HeightControlSectionEnum section)
        {
            if (ActiveTarget == null) return;

            Randomizer.Instance.RandomizeHeight(section, ActiveRecipe, archetype, _blendShapeTranslations);
            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnHeightPreview(HeightControlData.HeightControlSectionEnum section, float value)
        {
            if (ActiveTarget == null) return;

            ActiveRecipe.HeightData.SetHeight(section, new RangedFloat(value, value), _blendShapeTranslations);
            Apply(ActiveRecipe, preserveLiveState: true);
        }

        public void CharacterCreator_OnEyeColorPresetChanged(CharacterRecipeSO archetype, EyeColorPreset preset, string fieldName)
        {
            if (fieldName != null)
                Randomizer.Instance.RandomizeEyeField(ActiveRecipe, archetype, _blendShapeTranslations, fieldName);
            else
                Randomizer.Instance.RandomizeEye(ActiveRecipe, archetype, _blendShapeTranslations);

            ApplyEyeColorPreset(ActiveRecipe.EyeColor);
        }

        public void CharacterCreator_OnEyeColorPreview(string fieldName, float value)
        {
            if (Assembly?.Current == null)
                return;
            var eyes = Assembly.Current.Eyes;
            switch (fieldName)
            {
                case nameof(EyeColorPreset.IrisRadius): eyes.IrisRadius = value; break;
                case nameof(EyeColorPreset.IrisSoftness): eyes.IrisSoftness = value; break;
                case nameof(EyeColorPreset.IrisDepth): eyes.IrisDepth = value; break;
                case nameof(EyeColorPreset.IrisDetail): eyes.IrisDetail = value; break;
                case nameof(EyeColorPreset.IrisDetailDensity): eyes.IrisDetailDensity = value; break;
                case nameof(EyeColorPreset.PupilRadius): eyes.PupilRadius = value; break;
                case nameof(EyeColorPreset.PupilSoftness): eyes.PupilSoftness = value; break;
                case nameof(EyeColorPreset.SpecRadius): eyes.SpecRadius = value; break;
                case nameof(EyeColorPreset.SpecSoftness): eyes.SpecSoftness = value; break;
                case nameof(EyeColorPreset.ShadowRadius): eyes.ShadowRadius = value; break;
                case nameof(EyeColorPreset.ShadowOffset): eyes.ShadowOffset = value; break;
                case nameof(EyeColorPreset.ShadowSoftness): eyes.ShadowSoftness = value; break;
                case nameof(EyeColorPreset.ShadowLightness): eyes.ShadowLightness = value; break;
            }
            Assembly.SetEyeState(eyes);
        }

        public void CharacterCreator_OnExpressionChanged(Vector2 position, float radius, bool isPreview = false)
        {
            position = Randomizer.GetRandomExpressionPoint(position, radius);
            CurrentExpressionPoint = position;
            if (Assembly == null)
                return;
            if (isPreview)
                Assembly.SetExpression(position, Assembly.MouthOpen);
            else if (ActiveRecipe != null)
            {
                ActiveRecipe.ExpressionPosition = position;
                ActiveRecipe.ExpressionRadius = 0f;
                Assembly.ExpressionPoint = position;
            }
        }

        public void CharacterCreator_OnMouthOpenChanged(float value, float radius, bool isPreview = false)
        {
            value = Randomizer.GetRandomMouthOpenValue(value, isPreview ? 0f : radius);
            CurrentMouthOpenValue = value;
            if (Assembly == null)
                return;
            if (isPreview)
                Assembly.SetExpression(Assembly.ExpressionPoint, value);
            else if (ActiveRecipe != null)
            {
                ActiveRecipe.MouthOpen = value;
                Assembly.MouthOpen = value;
            }
        }

        public void ApplySpawnRequest(RecipeSnapshot snapshot, CharacterRecipeSO sourceRecipe, CharacterPhysicsMode physicsMode, bool immediate)
        {
            EnsureAssembly();
            snapshot = snapshot.Clone();
            snapshot.PhysicsMode = (int)physicsMode;
            PhysicsMode = physicsMode;
            _magicaActive = snapshot.ClothingPhysicsEnabled;
            _idleExpressionVariationActive = snapshot.WanderEnabled;
            Assembly.Physics.SetMode(physicsMode);
            Loading = true;
            try
            {
                ActiveRecipe = sourceRecipe;
                if (sourceRecipe == null || sourceRecipe.IsArchetype)
                {
                    ActiveRecipe = null;
                    if (!string.IsNullOrEmpty(snapshot.SourceRecipeJson))
                    {
                        var data = Json.Deserialize<RecipeDto>(snapshot.SourceRecipeJson);
                        var recipe = RecipeSerializer.FromDto(data);
                        if (recipe == null) throw new InvalidOperationException("Character spawn request recipe could not be loaded");
                        _ownedRecipes.Add(recipe);
                        recipe.CreatedDate = data.CreatedDate;
                        recipe.SkinSamplingSeed = snapshot.SkinSamplingSeed;
                        recipe.name = snapshot.SourceRecipeName;
                        ActiveRecipe = recipe;
                        _recipeAwaitingExpressionSync = recipe;
                    }
                }
                if (!Assembly.TryReconcile(snapshot, sourceRecipe, immediate, out string error))
                    throw new InvalidOperationException("Character spawn request failed: " + error);
                if (immediate) { SyncExposedState(); Loading = false; }
            }
            catch { RestorePublishedRecipe(); Loading = false; throw; }
        }

        internal void CompleteSpawnRequest()
        {
            try { SyncExposedState(); ReleaseObsoleteRecipes(); OnCharacterSpawned?.Invoke(gameObject); }
            finally { Loading = false; }
        }

        public bool TryReconcileSnapshot(RecipeSnapshot snapshot, bool immediate, out string error)
        {
            EnsureAssembly();
            return Assembly.TryReconcile(snapshot, null, immediate, out error);
        }

        internal void NotifyPartAttached(string definitionId, GameObject instance)
        {
            var definition = ArchetypeGenerator.GetItem(definitionId);
            if (definition != null)
            {
                OnPartAttached?.Invoke(definition, instance);
                GetComponentInParent<CharacterSpawner>()?.NotifyPartAttached(definition, instance);
            }
        }
        private void SaveActiveRecipe(string recipeName)
        {
            string kind = ActiveRecipe.IsArchetype ? "archetype" : "character";
            if (!CreatorSave.Try(kind, () => RuntimeRecipeStore.Save(ActiveRecipe, recipeName, clearBaseArchetype: true)))
                return;

            Telemetry.Track("save", new Dictionary<string, object>
            {
                ["body"] = ActiveRecipe.BodyDefinitionData?.Id,
                ["archetype"] = ActiveRecipe.IsArchetype
            });

            ModalWindow.Instance.Show(ActiveRecipe.IsArchetype ? "Archetype saved!" : "Character saved!", "", "OK");
        }

        private void SaveActiveRecipeAsArchetype(string archetypeName)
        {
            if (!CreatorSave.Try("archetype", () => RuntimeRecipeStore.SaveAsArchetype(ActiveRecipe, archetypeName, clearBaseArchetype: true)))
                return;

            Telemetry.Track("save_as_archetype", new Dictionary<string, object>
            {
                ["body"] = ActiveRecipe.BodyDefinitionData?.Id
            });

            ModalWindow.Instance.Show("Archetype saved!", "", "OK");
        }

        private void NotifyPartDetached(string definitionId)
        {
            var definition = ArchetypeGenerator.GetItem(definitionId);
            OnPartDetached?.Invoke(definition);
            GetComponentInParent<CharacterSpawner>()?.NotifyPartDetached(definition);
        }

        internal void CompleteBuildImmediately() => Assembly.CompleteBuildImmediately();
    }
}
