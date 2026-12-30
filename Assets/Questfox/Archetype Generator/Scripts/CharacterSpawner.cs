using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace QFS
{
    public class CharacterSpawner : CharacterSpawnerBase, ISerializationCallbackReceiver
    {
        [SerializeField] private ArchetypeGeneratorRecipe _recipeJson;
        [Tooltip("Archetype recipes only: the same seed always builds the same character. Off builds a new random character every spawn.")]
        [SerializeField] private bool _useSeed;
        [SerializeField] private int _seed;
        // The sampler version the seed was chosen under; a different version builds a different character.
        [SerializeField, HideInInspector] private int _samplerVersion;
        [Tooltip("Play Mode only: Spawn Character and auto-spawn spread the build across frames instead of finishing it in the spawn call. Edit Mode spawns are always immediate.")]
        [SerializeField] private bool _async;
        [Tooltip("Physics Mode Authored only. Off stops cloth on skirts and dresses and on the hair bone chains of the body rig (ponytail, pigtail, braid, dreadlock and Greek long hair bones). Separately equipped hair keeps its physics.")]
        [SerializeField] private bool _magicaActive;
        [Tooltip("Authored: physics as authored; Magica Active decides whether skirts, dresses and the body's hair chains simulate. Disabled: no physics. All: all physics, regardless of Magica Active.")]
        [SerializeField] private CharacterPhysicsMode _physicsMode = CharacterPhysicsMode.Authored;
        [Tooltip("How many LOD levels the character builds and keeps, from full detail down. 1 keeps only full detail; 0 keeps every level. Fewer levels use less memory.")]
        [SerializeField, Min(0)] private int _lodLevelCount;
        [SerializeField] private RuntimeAnimatorController _animatorController;
        [SerializeField] private bool _autoSpawnInEditMode;
        [SerializeField] private float _lookAtStrength;
        [SerializeField] private Vector3 _lookAtPosition;
        [SerializeField] private ArchetypeGeneratorAppearanceOption _appearanceOption;
        [SerializeField] private ArchetypeGeneratorExpressionMap _expressionMap;
        [Tooltip("Play Mode: gives the character a Character Look, for blinks, small looks around and noticing the player (the main camera). Its settings are on that component once spawned; add one yourself to set them before. Off: the face and head do only what the animation and the expression map do.")]
        [SerializeField] private bool _faceAndGaze = true;
        [Tooltip("Play Mode: gives the character a Character Idle, the generator's lively idle (rests, sways and small head poses, different for each character) instead of the same idle loop. It steps aside by itself for your own animation states and while the character moves. Its settings are on that component once spawned; add one yourself to set them before. Off: the plain idle loop.")]
        [SerializeField] private bool _characterIdle = true;
        [Tooltip("How each rolled character wears its hat. \nPersonalities: pick between the pre-existing hat wear styles. \nPure Random: complete random hat wear. \nOff: every hat sits normally, whatever the archetype says. \nYour own archetype uses its own choice instead. Same seed, same style.")]
        [SerializeField] private HatStyleMode _hatStyle = HatStyleMode.Default;
        [Tooltip("Archetype recipes: glasses position on the nose. \nDefault and Random: some glasses wearers wear them lower down the nose; how many and how low, the archetype says. \nOff: glasses sit normally. \nArchetype with its own glasses style uses its own choice instead. Same seed, same value.")]
        [SerializeField] private GlassesStyleMode _glassesStyle = GlassesStyleMode.Default;
        [Tooltip("Adjusts styled hats on the head and moves hair out of the hat's way. \nOff: hats sit where version 1.3.0 put them and hair is not moved (a few hairstyles keep their newer look under hats). The hat style still moves the hat; set Hat Style to Off to stop that.")]
        [SerializeField] private bool _hatFitEnabled = true;
        [Tooltip("Glasses worn down the nose (from the recipe, a roll or SetGlassesDown). \nLower slightly tilts head down. \nOff: glasses sit normally and no head tilt, whatever the recipe says; the value stays in the recipe.")]
        [SerializeField] private bool _glassesStyleEnabled = true;
        [SerializeField] private CharacterExportOptions _exportOptions = new CharacterExportOptions();
        [SerializeField, HideInInspector] private bool _exportSettingsInitialized;

        private GeneratorManager _generator;
        private CharacterRecipeSO _ownedJsonRecipe;
        private int _spawnRequest;
        // The recipe file's name for the load note, from LoadRecipe to the spawn that builds it.
        [NonSerialized] private string _loadNoteName;
        // Set by SpawnCharacterFromJson: used instead of the recipe field until SetRecipe or the next call replaces it.
        // Not a serialized field, so it never ends up in the scene and the field keeps the buyer's own recipe.
        private string _runtimeRecipeJson;
        // Empty counts as none: a script reload in the editor turns a null text into an empty one.
        private bool HasRuntimeRecipe => !string.IsNullOrEmpty(_runtimeRecipeJson);

        public event Action<DefinitionBaseSO, GameObject> OnPartAttached;
        public event Action<DefinitionBaseSO> OnPartDetached;

        internal GeneratorManager Generator
        {
            get
            {
                if (_generator == null)
                    _generator = GetComponent<GeneratorManager>();
                if (_generator == null)
                    _generator = GetComponentInChildren<GeneratorManager>(true);
                if (_generator == null)
                    _generator = gameObject.AddComponent<GeneratorManager>();
                return _generator;
            }
        }

        public bool MagicaActiveNow => _magicaActive;

        // Blinks, looks around, notices the player: see CharacterLook. Turning it off disables the component.
        public bool FaceAndGaze { get => _faceAndGaze; set { _faceAndGaze = value; ApplyFaceAndGaze(); } }

        // A character saved before export settings existed keeps the previous per-level layout until the user opts into
        // the new one; a new character starts with it.
        public CharacterExportOptions ExportOptions
        {
            get => _exportOptions;
            set => _exportOptions = value ?? throw new System.ArgumentNullException(nameof(value));
        }

        void ISerializationCallbackReceiver.OnBeforeSerialize() => _exportSettingsInitialized = true;

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            if (_exportSettingsInitialized) return;
            _exportOptions = CharacterExportOptions.Legacy();
            _exportSettingsInitialized = true;
        }

        private void Reset()
        {
            _exportOptions = new CharacterExportOptions();
            _exportSettingsInitialized = true;
        }
        // The character's eyes, lids and head; null before the first spawn in Play mode, or with Face And Gaze off and none added.
        public CharacterLook Look => TryGetComponent(out CharacterLook look) ? look : null;
        // The lively idle (Character Idle). Turning it off disables the component: the plain idle loop.
        public bool UseCharacterIdle { get => _characterIdle; set { _characterIdle = value; ApplyCharacterIdle(); } }
        // The character's Character Idle; null before the first spawn in Play mode, or with Use Character Idle off and none added.
        public CharacterIdle Idle => TryGetComponent(out CharacterIdle idle) ? idle : null;

        protected override bool AutoSpawnInEditMode => _autoSpawnInEditMode;

        public RuntimeAnimatorController ControllerSetting
        {
            get => _animatorController;
            set { _animatorController = value; if (_generator?.Assembly != null) ApplyControllerSetting(); }
        }
        public bool AsyncSpawn { get => _async; set => _async = value; }
        // Kept so buyers' code written against 1.1.1 still compiles; the pipeline never read these options.
        [Obsolete("Has no effect and always returns false.")]
        public bool CombineMeshes => false;
        [Obsolete("Has no effect and always returns false.")]
        public bool OptimizeCharacter => false;
        public CharacterPhysicsMode PhysicsMode { get => _physicsMode; set => _physicsMode = value; }
        /// <summary>LOD levels built and kept, from full detail down; 0 keeps every level. Changing it rebuilds a spawned character.</summary>
        public int LodLevelCount
        {
            get => _lodLevelCount;
            set { Generator.SetLodLevelLimit(value); _lodLevelCount = value; }
        }
        public bool UseSeed { get => _useSeed; set => _useSeed = value; }

        /// <summary>
        /// How rolled characters wear their hats: rules the built-in base archetype's characters (an archetype of your own
        /// uses its own choice); Off keeps every hat as made, whatever the archetype says.
        /// Takes effect on the next spawn.
        /// </summary>
        public HatStyleMode HatStyleRandomization { get => _hatStyle; set => _hatStyle = value; }

        /// <summary>
        /// How characters rolled from an archetype wear their glasses, when the archetype leaves it open (Off: as made).
        /// Takes effect on the next spawn. To switch the glasses style off for every character, whatever recipes say,
        /// use ArchetypeGenerator.GlassesStyleEnabled.
        /// </summary>
        public GlassesStyleMode GlassesStyleRandomization { get => _glassesStyle; set => _glassesStyle = value; }

        /// <summary>
        /// Hat fit for this spawner's character: a hat that its hat style turns, tips, raises or sizes is seated on the
        /// head, and hair the hat would cut through moves out of its way. On by default. Off: the hat sits where version
        /// 1.3.0 put it and hair under it is not moved (a few hairstyles keep their newer look under hats; the hat style
        /// still moves the hat). Setting it builds a spawned character's hat and hair again.
        /// ArchetypeGenerator.HatFitEnabled switches it for the whole project; a character has hat fit only when both are on.
        /// </summary>
        public bool HatFitEnabled
        {
            get => _hatFitEnabled;
            set { if (_hatFitEnabled == value) return; _hatFitEnabled = value; ApplyFeatureSwitches(); }
        }

        /// <summary>
        /// The glasses style for this spawner's character: glasses down the nose (recipe, roll or SetGlassesDown) and the
        /// chin-down with them. On by default. Off: glasses as made and no chin, whatever the recipe says (GlassesDown still
        /// reads the recipe's value). Setting it builds a spawned character's glasses again. ArchetypeGenerator.GlassesStyleEnabled
        /// switches it for the whole project.
        /// </summary>
        public bool GlassesStyleEnabled
        {
            get => _glassesStyleEnabled;
            set { if (_glassesStyleEnabled == value) return; _glassesStyleEnabled = value; ApplyFeatureSwitches(); }
        }

        // Hands the two switches to the character's manager and, when they change a spawned character, builds it again.
        private void ApplyFeatureSwitches()
        {
            var generator = _generator != null ? _generator : GetComponentInChildren<GeneratorManager>(true);
            if (generator == null) return;
            bool changed = generator.HatFitEnabled != _hatFitEnabled || generator.GlassesStyleEnabled != _glassesStyleEnabled;
            generator.HatFitEnabled = _hatFitEnabled;
            generator.GlassesStyleEnabled = _glassesStyleEnabled;
            if (changed && generator.ActiveRecipe != null && generator.Assembly != null) generator.Apply(generator.ActiveRecipe, preserveLiveState: true);
        }

        /// <summary>
        /// How the spawned character's hat sits: the style last set or rolled, as SetHatStyle took it (before it is held
        /// to the worn hat's limits). Kept without a hat, for the next one. Default when no character is spawned.
        /// </summary>
        public HatStyle HatStyle => ActiveRecipe != null ? ActiveRecipe.HatStyle.Style : default;

        /// <summary>
        /// Sets how the spawned character's hat sits and builds her hat again (and the hair under it). The values are
        /// held to the worn hat's limits (see HatStyle) and kept with the character when she wears no hat or changes it.
        /// Throws InvalidOperationException before the first spawn.
        /// </summary>
        public void SetHatStyle(HatStyle style)
        {
            var recipe = ActiveRecipe;
            if (recipe == null) throw new InvalidOperationException("Spawn a character before setting its hat style");
            if (!style.IsFinite) throw new ArgumentException("Hat style must be finite", nameof(style));
            recipe.HatStyle.Style = style;
            recipe.HatStyle.Personality = "";
            Generator.ApplyHatStyle(recipe);
        }

        /// <summary>
        /// How far down the nose the spawned character's glasses sit: 0 as made, 1 as low as they go on her face (she
        /// then looks over the rims, unless the frame meets the nose tip or the cheeks first). 0 when nothing is spawned.
        /// Kept without glasses, for the next pair.
        /// </summary>
        public float GlassesDown => ActiveRecipe != null ? ActiveRecipe.GlassesStyle.Down : 0f;

        /// <summary>
        /// Sets how far down the nose the spawned character's glasses sit: 0 to 1, clamped and kept in hundredths. Only
        /// her glasses are built again; with a Character Look her chin follows (up to about 10 to 12 degrees down at 1).
        /// Throws InvalidOperationException before the first spawn.
        /// </summary>
        public void SetGlassesDown(float down)
        {
            var recipe = ActiveRecipe;
            if (recipe == null) throw new InvalidOperationException("Spawn a character before setting her glasses style");
            recipe.GlassesStyle.Down = GlassesStyleSettings.Clean(down);
            Generator.ApplyGlassesStyle(recipe);
        }
        public int Seed => _seed;
        internal bool SeedFromOtherSamplerVersion => _useSeed && _samplerVersion != RecipeRandom.SamplerVersion;

        public void SetSeed(int seed)
        {
            _seed = seed;
            _useSeed = true;
            _samplerVersion = RecipeRandom.SamplerVersion;
        }

        private int? SpawnSeed
        {
            get
            {
                if (!_useSeed) return null;
                if (SeedFromOtherSamplerVersion)
                    Debug.LogWarning($"[CharacterSpawner] '{name}' seed {_seed} was chosen with character sampler version {_samplerVersion}; version {RecipeRandom.SamplerVersion} builds a different character from it.", this);
                return _seed;
            }
        }

        public CharacterRecipeSO ActiveRecipe => Generator != null ? Generator.ActiveRecipe : null;
        public CharacterPhysicsStatus PhysicsStatus => Assembly != null ? Assembly.Physics.Status : CharacterPhysicsStatus.None;
        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// The skin details (freckles, age, expression lines) of the spawned character.
        /// </summary>
        public SkinDetailSettings SkinDetails => Assembly != null ? Assembly.SkinDetails : default;

        /// <summary>
        /// Experimental: may change or be removed in a future update.
        /// Sets the skin details (freckles, age, expression lines) of the spawned character.
        /// </summary>
        public void SetSkinDetails(SkinDetailSettings details)
        {
            if (Assembly == null) throw new InvalidOperationException("Spawn a character before editing its skin details");
            Assembly.SetSkinDetails(details);
            if (ActiveRecipe != null) ActiveRecipe.SkinColor.Details = details.Normalized();
        }

        public Transform GetPartAnchor(DefinitionBaseSO part) => Assembly?.Selection.GetPartAnchor(part.Id);

        public bool TryGetPartInstance(DefinitionBaseSO part, out GameObject instance)
        {
            instance = Assembly?.Selection.TryGetPartInstance(part.Id);
            return instance != null;
        }
        internal CharacterAssembly Assembly => Generator != null ? Generator.Assembly : null;

#if UNITY_EDITOR
        internal override bool HasRecipe => HasRuntimeRecipe || (TextAsset)_recipeJson != null;
#endif

        private void Start()
        {
            if (!Application.isPlaying && !_autoSpawnInEditMode)
                return;
            TextAsset recipeAsset = _recipeJson;
            // A JSON spawn started before Start (say an async one from Awake) is the buyer's choice; don't spawn over it.
            if (recipeAsset == null || HasRuntimeRecipe || Generator.ActiveBody != null) return;
            if (_async && Application.isPlaying) SpawnInTurn(); else SpawnCharacter();
        }

        // Many async spawners starting in one frame (a level's crowd) read and pick their characters over the next
        // frames, within the same per-frame budget the builds use, instead of all in that one frame. A lone spawner
        // begins at once. Anything else asked of this spawner while it waits its turn replaces this spawn.
        private async void SpawnInTurn()
        {
            int request = _spawnRequest;
            try
            {
                var scheduler = CharacterRuntimeHost.Instance.Scheduler;
                while (scheduler.RemainingFrameBudgetMs < 6)
                {
                    await Task.Yield();
                    if (this == null || !Application.isPlaying || request != _spawnRequest) return;
                }
                Task<GameObject> spawn;
                using (scheduler.MeasureWork(atomic: true))
                {
                    var recipe = LoadRecipe();
                    if (recipe == null) return;
                    OwnJsonRecipe(recipe);
                    spawn = SpawnCharacterAsync(recipe);
                }
                await spawn;
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (this != null) Debug.LogException(error, this); }
        }

        private System.Collections.IEnumerator SpawnConfiguredAsync()
        {
            var recipe = LoadRecipe();
            if (recipe == null) yield break;
            OwnJsonRecipe(recipe);
            var task = SpawnCharacterAsync(recipe);
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) Debug.LogException(task.Exception.GetBaseException());
        }

        public override void SpawnCharacter()
        {
            if (_async && Application.isPlaying) StartCoroutine(SpawnConfiguredAsync()); else SpawnConfigured();
        }

        private GameObject SpawnConfigured()
        {
            var recipe = LoadRecipe();
            if (recipe == null) return null;
            OwnJsonRecipe(recipe);
            return SpawnCharacter(recipe);
        }

        // The spawner owns the recipes it parses: the previous one goes when a new one replaces it, the last in OnDestroy.
        private void OwnJsonRecipe(CharacterRecipeSO recipe)
        {
            if (_ownedJsonRecipe != null) RuntimeObjects.Destroy(_ownedJsonRecipe);
            _ownedJsonRecipe = recipe;
        }

        private CharacterRecipeSO LoadRecipe()
        {
            if (HasRuntimeRecipe) return ParseRecipeJson(_runtimeRecipeJson);
            TextAsset asset = _recipeJson;
            if (asset == null)
            {
                Debug.LogError("[CharacterSpawner] no recipe file assigned");
                return null;
            }
            var recipe = RecipeJsonCache.FromAsset(asset);
            if (recipe == null)
                Debug.LogError("[CharacterSpawner] failed to parse recipe json");
            else
                _loadNoteName = asset.name;
            return recipe;
        }

        // Lets buyer code choose the recipe at runtime (e.g. one of several ArchetypeGeneratorRecipe fields)
        // without access to RecipeSerializer, which is internal. Replaces the recipe set in the inspector,
        // and any recipe JSON given to SpawnCharacterFromJson.
        public void SetRecipe(ArchetypeGeneratorRecipe recipe)
        {
            _recipeJson = recipe;
            _runtimeRecipeJson = null;
        }

        public GameObject SpawnCharacter(ArchetypeGeneratorRecipe recipe)
        {
            SetRecipe(recipe);
            return SpawnConfigured();
        }

        /// <summary>
        /// Spawns a character from recipe JSON text: a character or an archetype, as the generator saves it or as
        /// GetRecipeJson returns it. Archetypes follow Use Seed and SetSeed, as with the recipe field.
        /// The JSON becomes this spawner's recipe while the scene runs, so a later SpawnCharacter() builds from it again,
        /// until SetRecipe or another SpawnCharacterFromJson call replaces it. It is never saved into the scene.
        /// Returns null if the text is empty or not a recipe: one error goes to the Console and the current character stays.
        /// </summary>
        public GameObject SpawnCharacterFromJson(string recipeJson)
        {
            var recipe = ParseRecipeJson(recipeJson);
            if (recipe == null) return null;
            _runtimeRecipeJson = recipeJson;
            OwnJsonRecipe(recipe);
            return SpawnCharacter(recipe);
        }

        /// <summary>
        /// SpawnCharacterFromJson, with the build spread across frames as SpawnCharacterAsync does.
        /// Empty or wrong text gives null at once (one error in the Console, the current character stays), never an exception.
        /// </summary>
        public Task<GameObject> SpawnCharacterFromJsonAsync(string recipeJson)
        {
            var recipe = ParseRecipeJson(recipeJson);
            if (recipe == null) return Task.FromResult<GameObject>(null);
            _runtimeRecipeJson = recipeJson;
            OwnJsonRecipe(recipe);
            return SpawnCharacterAsync(recipe);
        }

        /// <summary>
        /// The spawned character as recipe JSON, in the format the generator saves, so the generator's Import,
        /// a spawner's recipe field and SpawnCharacterFromJson all take it. After an archetype spawn it holds the
        /// character picked from the archetype, not the archetype, so spawning it again gives the same person.
        /// Changes made through this spawner since the spawn, for example with SetAppearanceOption or SetBlendShapeValue,
        /// are included. Null when no character is spawned.
        /// </summary>
        public string GetRecipeJson()
        {
            // Looks the generator up without adding one, so asking before the first spawn leaves the scene as it was.
            var generator = _generator != null ? _generator : GetComponentInChildren<GeneratorManager>(true);
            var recipe = generator != null ? generator.ActiveRecipe : null;
            return recipe != null ? RecipeSerializer.ToJson(recipe) : null;
        }

        // Text from buyer code may be anything: wrong input logs one error naming this spawner and gives null, never an
        // exception, and nothing about the current character changes.
        private CharacterRecipeSO ParseRecipeJson(string recipeJson)
        {
            string problem;
            var header = RecipeJsonHeader.Read(recipeJson);
            if (string.IsNullOrWhiteSpace(recipeJson)) problem = "the text is empty";
            else if (!header.IsRecipe) problem = "the text is not a character or archetype recipe";
            else if (!DefinitionResolver.TryResolveDefinition(header.BodyDefinitionId, out var body) || !(body is BodyDefinitionSO))
                problem = $"its body '{header.BodyDefinitionId}' is not in this project";
            else
            {
                try
                {
                    var recipe = RecipeJsonCache.FromJson(recipeJson);
                    if (recipe != null) return recipe;
                    problem = "the recipe could not be loaded (see the error above)";
                }
                catch (JsonException e) { problem = "the JSON could not be read: " + e.Message.TrimEnd('.'); }
                catch (Exception e) { problem = "the recipe could not be read: " + e.Message.TrimEnd('.'); }
            }
            Debug.LogError($"[CharacterSpawner] '{name}' could not spawn from the recipe JSON: {problem}. Nothing was changed.", this);
            return null;
        }

        public GameObject SpawnCharacter(CharacterRecipeSO newRecipe)
        {
            _spawnRequest++;
            Generator.PhysicsMode = _physicsMode;
            Generator.SetLodLevelLimit(_lodLevelCount);
            Generator.SetMagicaActive(MagicaActiveNow);
            Generator.HatStyleMode = _hatStyle;
            Generator.GlassesStyleMode = _glassesStyle;
            Generator.HatFitEnabled = _hatFitEnabled;
            Generator.GlassesStyleEnabled = _glassesStyleEnabled;
            AttachFaceCapture();
            string noteName = TakeLoadNoteName();
            var spawned = Generator.SpawnFromRecipe(newRecipe, SpawnSeed);
            if (spawned != null) CompleteSpawnSettings();
            NoteLoad(newRecipe, spawned, noteName);
            return spawned;
        }

        // A saved character (not an archetype, whose characters the generator rolls) that is off the generator's own
        // proportions gets one calm line in the Console, once per file per session; it is built exactly as saved.
        // Named after the recipe file when the spawner loaded one from its recipe field, else after the recipe.
        private void NoteLoad(CharacterRecipeSO recipe, GameObject spawned, string fileName)
        {
            if (spawned == null || recipe == null || recipe.IsArchetype) return;
            RecipeLoadNote.Report(recipe, Generator.BlendShapeTranslations, fileName ?? recipe.name, this);
        }

        private string TakeLoadNoteName()
        {
            string fileName = _loadNoteName;
            _loadNoteName = null;
            return fileName;
        }

        public async Task<GameObject> SpawnCharacterAsync(CharacterRecipeSO newRecipe)
        {
            _spawnRequest++;
            Generator.PhysicsMode = _physicsMode;
            Generator.SetLodLevelLimit(_lodLevelCount);
            Generator.SetMagicaActive(MagicaActiveNow);
            Generator.HatStyleMode = _hatStyle;
            Generator.GlassesStyleMode = _glassesStyle;
            Generator.HatFitEnabled = _hatFitEnabled;
            Generator.GlassesStyleEnabled = _glassesStyleEnabled;
            AttachFaceCapture();
            string noteName = TakeLoadNoteName();
            var spawned = await Generator.SpawnFromRecipeAsync(newRecipe, yieldFrame: true, SpawnSeed);
            if (spawned != null) CompleteSpawnSettings();
            NoteLoad(newRecipe, spawned, noteName);
            return spawned;
        }

        public void SetAppearanceOption(ArchetypeGeneratorAppearanceOption option)
        {
            _appearanceOption = option;
            ApplyAppearanceOption();
        }

        public void ApplyAppearanceOption()
        {
            DefinitionBaseSO definition = _appearanceOption;
            if (Generator == null || definition == null) return;

            var recipe = ActiveRecipe;
            if (recipe == null) return;

            if (!definition.IsCompatibleWithBody(recipe.BodyDefinitionData))
            {
                Debug.LogError($"[CharacterSpawner] '{definition.name}' is incompatible with the current body ({recipe.BodyDefinitionData?.name}) — appearance option not applied.");
                return;
            }

            recipe.AddAppearanceOption(definition, treatAsArchetype: false, replaceItemOnSameSlot: true);
            recipe.SetAppearanceOptionColors(definition, _appearanceOption.Colors);

            Generator.Apply(recipe, preserveLiveState: true);
            ApplyLookAtStrengthOnSpawn();
        }

        public void ApplyExpressionMap()
        {
            if (_expressionMap != null) SetExpression(_expressionMap.Position, _expressionMap.MouthOpen);
        }

        public void SetExpression(Vector2 position, float mouthOpen) => Generator.SetExpression(position, mouthOpen);

        public void SetExpression(Dictionary<string, float> expressionWeights) => Generator.ApplyExpressionWeights(expressionWeights);

        public void SetBlendShapeValue(string blendShapeName, float value)
        {
            Generator.ApplyBlendshapeValue(blendShapeName, value);
        }

        public void SetEyeColor(EyeColorPreset preset)
        {
            if (Generator == null) return;
            Generator.ApplyEyeColorPreset(preset);
        }

        public void SetMagicaActive(bool value)
        {
            _magicaActive = value;
            Generator.SetMagicaActive(MagicaActiveNow);
        }

        [Obsolete("Has no effect.")]
        public void SetOptimizeCharacter(bool value) { }

        [Obsolete("Has no effect.")]
        public void SetCombineMeshes(bool value) { }

        // The older head look-at. With Face And Gaze on (the default), Character Look drives the head and eyes and the
        // older look-at is switched off, so these go to Character Look: the strength becomes its Head Weight, the point
        // a LookAt until StopLooking.
        [Obsolete("Use Look (Character Look): Look.HeadWeight. Still works.")]
        public void SetLookAtStrength(float strength)
        {
            _lookAtStrength = strength;
            var look = Look;
            if (look != null && look.enabled) look.HeadWeight = Mathf.Clamp01(strength);
            ApplyLookAtSettings();
        }

        [Obsolete("Use Look (Character Look): Look.LookAt(point). Still works.")]
        public void SetLookAtPoint(Vector3 point)
        {
            _lookAtPosition = point;
            var look = Look;
            if (look != null && look.enabled) look.LookAt(point);
            ApplyLookAtSettings();
        }

        // The Inspector's Update Look At button: sends the strength and point in the Inspector the same way
        // SetLookAtStrength and SetLookAtPoint do, so it also moves Character Look (Face And Gaze) in Play Mode,
        // not only the older look-at that Face And Gaze switches off.
        public void UpdateLookAt()
        {
            var look = Look;
            if (look != null && look.enabled)
            {
                look.HeadWeight = Mathf.Clamp01(_lookAtStrength);
                look.LookAt(_lookAtPosition);
            }
            ApplyLookAtSettings();
        }

        public void ApplyLookAtSettings()
        {
            var lookAt = GetComponentInChildren<CharacterLookAt>();
            if (lookAt == null)
                return;
            if (Assembly == null || !Assembly.Rig.IsBound) return;
            lookAt.Bind(Assembly.Rig);
            lookAt.Strength = _lookAtStrength;
            lookAt.LookTarget = _lookAtPosition;
        }

        private void ApplyLookAtStrengthOnSpawn()
        {
            var lookAt = GetComponentInChildren<CharacterLookAt>();
            if (lookAt != null)
                lookAt.Strength = _lookAtStrength;
        }

        private void AttachFaceCapture()
        {
            var capture = GetComponentInParent<CharacterFaceCapture>();
            if (capture != null && capture.isActiveAndEnabled) capture.Attach(Generator);
        }

        internal void CompleteSpawnSettings()
        {
            ApplyControllerSetting();
            AttachFaceCapture();
            ApplyLookAtSettings();
            ApplyFaceAndGaze();
            ApplyCharacterIdle();
        }

        // Only while playing, so a spawn in Edit Mode doesn't save a component into the scene.
        private void ApplyFaceAndGaze()
        {
            if (!Application.isPlaying) return;
            if (TryGetComponent(out CharacterLook look)) look.enabled = _faceAndGaze;
            // One put above the spawner already drives this character: a second would turn the head twice.
            else if (_faceAndGaze && GetComponentInParent<CharacterLook>() == null) gameObject.AddComponent<CharacterLook>();
        }

        // Only while playing, like Face And Gaze. One put above the spawner already drives this character.
        private void ApplyCharacterIdle()
        {
            if (!Application.isPlaying) return;
            if (TryGetComponent(out CharacterIdle idle)) idle.enabled = _characterIdle;
            else if (_characterIdle && GetComponentInParent<CharacterIdle>() == null) gameObject.AddComponent<CharacterIdle>();
        }

        private void ApplyControllerSetting()
        {
            var rig = Assembly.Rig;
            rig.Animator.runtimeAnimatorController = _animatorController != null ? _animatorController : rig.Body.BodyController;
        }

        public Task WaitForPhysicsReadyAsync()
        {
            var assembly = Assembly;
            if (assembly == null || assembly.Physics.Status == CharacterPhysicsStatus.Ready
                || assembly.Physics.Status == CharacterPhysicsStatus.None
                || assembly.Physics.Status == CharacterPhysicsStatus.Unavailable)
                return Task.CompletedTask;
            if (assembly.Physics.Status == CharacterPhysicsStatus.Failed)
                return Task.FromException(new InvalidOperationException("Character physics attachment failed"));
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            assembly.Physics.StatusChanged += OnStatusSettled;
            return completion.Task;

            void OnStatusSettled(CharacterPhysicsStatus status)
            {
                if (status == CharacterPhysicsStatus.Ready || status == CharacterPhysicsStatus.Failed
                    || status == CharacterPhysicsStatus.Unavailable || status == CharacterPhysicsStatus.None)
                {
                    assembly.Physics.StatusChanged -= OnStatusSettled;
                    if (status == CharacterPhysicsStatus.Failed) completion.TrySetException(new InvalidOperationException("Character physics attachment failed"));
                    else completion.TrySetResult(true);
                }
            }
        }

        public void DeleteCharacter()
        {
            _spawnRequest++;
            if (_generator != null)
                _generator.DeleteActiveCharacter();
        }

        [Obsolete("The argument has no effect; use DeleteCharacter().")]
        public void DeleteCharacter(bool immediate) => DeleteCharacter();

        private void OnDestroy()
        {
            RuntimeObjects.Destroy(_ownedJsonRecipe);
        }

        internal void NotifyPartAttached(DefinitionBaseSO definition, GameObject instance) => OnPartAttached?.Invoke(definition, instance);
        internal void NotifyPartDetached(DefinitionBaseSO definition) => OnPartDetached?.Invoke(definition);

        private void OnValidate()
        {
            if (_useSeed && _samplerVersion == 0)
                _samplerVersion = RecipeRandom.SamplerVersion;
            if (Application.isPlaying && MagicaActiveNow && _generator != null)
                SetMagicaActive(_magicaActive);
            // The Inspector's Hat Fit Enabled and Glasses Style Enabled, changed in Play: the character follows.
            if (Application.isPlaying && _generator != null) ApplyFeatureSwitches();
        }
    }
}
