using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace QFS
{
    internal class RecipeSelectionPanel : PopupPanel
    {
        public static RecipeSelectionPanel Instance { get; private set; }

        public enum RecipeSelectionMode
        {
            LoadCharacter,
            ApplyArchetypeOnCharacter,
            LoadArchetypeOnDesigner
        }

        private enum RecipeSortMode
        {
            Alphabetical,
            ByDate
        }

        [SerializeField] private RecipeSelectionItem _itemPrefab;
        [SerializeField] private Transform _contentParent;
        [SerializeField] private BodyDefinitionSO _defaultBodyData;

        [SerializeField] private TMP_InputField inputField;
        [SerializeField] private TMP_InputField _searchField;

        [SerializeField] private GameObject newRecipeBtn;
        [SerializeField] private GameObject newArchetypeBtn;
        [SerializeField] private Button _importButton;
        [SerializeField] private Button _sortButton;
        [SerializeField] private TMP_Text _sortButtonLabel;

        private RecipeSortMode _sortMode = RecipeSortMode.ByDate;

        [SerializeField] private RecipeSelectionMode selectionMode;
        public RecipeSelectionMode SelectionMode { get { return selectionMode; } }
        [FormerlySerializedAs("OnSelectedArchetype")] public UnityEvent<string> OnEnterArchetypeDesigner;
        [FormerlySerializedAs("OnSelectedRecipe")] public UnityEvent<string> OnExitArchetypeDesigner;
        [FormerlySerializedAs("OnSelectedRecipeBasedOnArchetype")] public UnityEvent<CharacterRecipeSO> OnAppliedArchetypeToCharacter;

        public bool IsInArchetypeDesigner { get; private set; }

        public UnityAction<CharacterRecipeSO, CharacterRecipeSO> OnLoadedCharacter;
        public UnityAction<CharacterRecipeSO, CharacterRecipeSO> OnLoadedArchetype;
        public UnityAction<CharacterRecipeSO, CharacterRecipeSO> OnCreatedNewCharacter;
        public UnityAction<CharacterRecipeSO, CharacterRecipeSO> OnCreatedNewArchetype;

        public CharacterRecipeSO LastRecipeOnArchetypeDesigner { get; private set; }
        public CharacterRecipeSO LastRecipeOnCharacterDesigner { get; private set; }

        private RandomizerPanel _randomizerPanel;

        // Archetype cards are as much wider as their three-people picture; one column fewer keeps the row about as wide.
        private const float ArchetypeCardScale = (float)RuntimeRecipeStore.ArchetypeThumbnailWidth / RuntimeRecipeStore.ThumbnailWidth;
        private GridLayoutGroup _grid;
        private Vector2 _cellSize;
        private int _columns;
        private float _pictureScale = 1f;

        private void Awake()
        {
            Instance = this;
            _grid = _contentParent.GetComponent<GridLayoutGroup>();
            _cellSize = _grid.cellSize;
            _columns = _grid.constraintCount;
            LastRecipeOnCharacterDesigner = RecipeManager.Instance.DefaultCharacters.First();
            LastRecipeOnArchetypeDesigner = DefinitionsManager.Instance.GetFirstDefaultArchetypesForBodyType(_defaultBodyData)
                ?? RecipeManager.Instance.DefaultArchetypes.FirstOrDefault();
            _randomizerPanel = FindAnyObjectByType<RandomizerPanel>();
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
            if (_searchField != null)
                _searchField.onValueChanged.RemoveListener(FilterRecipes);
        }

        private void ResetRandomizerFilters() => _randomizerPanel?.SelectAll();

        protected override void Start()
        {
            base.Start();
            if (_importButton != null)
                _importButton.onClick.AddListener(ImportFromFile);
            if (_sortButton != null)
                _sortButton.onClick.AddListener(ToggleSortMode);
            if (_searchField != null)
                _searchField.onValueChanged.AddListener(FilterRecipes);
            UpdateSortButtonLabel();
            foreach (var defaultCharacter in RecipeManager.Instance.DefaultCharacters)
            {
                RecipeManager.Instance.ChangeBodyType(defaultCharacter.BodyDefinitionData, false);
                Randomizer.Instance.Randomize(RecipeManager.Instance.CurrentRecipe,
                                     RecipeManager.Instance.GetArchetypeToRandomize(RecipeManager.Instance.CurrentRecipe),
                                     RecipeManager.Instance.BlendShapeTranslationSO, freckleChance: CreatorFreckles.Chance);
            }

            // With a filmstrip kept from the last session, start on its newest character instead of a
            // new random one; the strip selects it when it restores.
            var filmstrip = FindAnyObjectByType<VersionHistoryPanel>();
            var latest = filmstrip != null && filmstrip.KeepsFilmstrip ? FilmstripStore.LoadNewest() : null;
            if (latest != null)
                RecipeManager.Instance.SetNewRecipe(latest);
            else
                RecipeManager.Instance.ChangeBodyType(_defaultBodyData, false);
            RecipeManager.Instance.RefreshBody();

            IsInArchetypeDesigner = false;
        }

        public void OpenInNPCMode()
        {
            newRecipeBtn.SetActive(true);
            newArchetypeBtn.SetActive(false);
            selectionMode = RecipeSelectionMode.LoadCharacter;
            Open();
        }

        public void OpenInApplyArchetypeMode()
        {
            newRecipeBtn.SetActive(false);
            newArchetypeBtn.SetActive(true);
            selectionMode = RecipeSelectionMode.ApplyArchetypeOnCharacter;
            Open();
        }

        public void OpenInArchetypeMode()
        {
            newRecipeBtn.SetActive(false);
            newArchetypeBtn.SetActive(true);
            selectionMode = RecipeSelectionMode.LoadArchetypeOnDesigner;
            Open();
        }

        private class RecipeListEntry
        {
            public string Name;
            public long CreatedDate;
            public System.Action Spawn;
        }

        public void ToggleSortMode()
        {
            _sortMode = _sortMode == RecipeSortMode.Alphabetical ? RecipeSortMode.ByDate : RecipeSortMode.Alphabetical;
            UpdateSortButtonLabel();
            Populate();
        }

        private void UpdateSortButtonLabel()
        {
            if (_sortButtonLabel == null) return;
            _sortButtonLabel.text = _sortMode == RecipeSortMode.Alphabetical ? "Sort by: Abc" : "Sort by: Date";
        }

        protected override void Populate()
        {
            var rootSo = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            var defaultRecipeEntries = rootSo.GetCharacterRecipeEntries(generateMissingThumbnails: true);

            // Clear out all but the first child (first child is the new recipe button)
            for (int i = _contentParent.childCount - 1; i >= 1; i--)
                Destroy(_contentParent.GetChild(i).gameObject);

            bool showArchetypes = selectionMode != RecipeSelectionMode.LoadCharacter;
            _pictureScale = showArchetypes ? ArchetypeCardScale : 1f;
            _grid.cellSize = new Vector2(_cellSize.x * _pictureScale, _cellSize.y);
            _grid.constraintCount = showArchetypes ? _columns - 1 : _columns;
            var entries = new List<RecipeListEntry>();

            // Respawn recipes — lazily: GetCharacterRecipeEntries only reads each recipe's cheap
            // header, so the (possibly multi-MB, for an archetype) full JSON only gets parsed via
            // Load() below if this row is actually opened.
            foreach (var recipe in defaultRecipeEntries)
            {
                if (showArchetypes != recipe.IsArchetype)
                    continue;

                var capturedRecipe = recipe;
                entries.Add(new RecipeListEntry
                {
                    Name = capturedRecipe.Name,
                    CreatedDate = capturedRecipe.CreatedDate,
                    Spawn = () => NewItem()
                        .Populate(capturedRecipe.Name, capturedRecipe.Texture, capturedRecipe.FaceTexture, capturedRecipe.Load, this)
                });
            }

#if UNITY_EDITOR
            if (RecipeManager.Instance.DevMode)
                CollectDefaultRecipesFolder(showArchetypes, entries);
#endif

            foreach (var entry in RuntimeRecipeStore.GetEntries(showArchetypes))
            {
                var capturedEntry = entry;
                entries.Add(new RecipeListEntry
                {
                    Name = capturedEntry.Name,
                    CreatedDate = capturedEntry.CreatedDate,
                    Spawn = () => NewItem().Populate(capturedEntry, this)
                });
            }

            SortEntries(entries);

            foreach (var entry in entries)
                entry.Spawn();

            if (_searchField != null)
                FilterRecipes(_searchField.text);
        }

        private RecipeSelectionItem NewItem()
        {
            var item = Instantiate(_itemPrefab, _contentParent);
            item.WidenPicture(_pictureScale);
            return item;
        }

        private void FilterRecipes(string query)
        {
            // Snapshot the items before reordering any of them — SetFaded() moves non-matches to
            // the end of the sibling list, and mutating _contentParent's child order while also
            // indexing into it by position would skip or reprocess items mid-loop.
            var items = new List<RecipeSelectionItem>(_contentParent.childCount - 1);
            for (int i = 1; i < _contentParent.childCount; i++)
            {
                var item = _contentParent.GetChild(i).GetComponent<RecipeSelectionItem>();
                if (item != null)
                    items.Add(item);
            }

            foreach (var item in items)
                item.SetFaded(!item.MatchesSearch(query));
        }

        private void SortEntries(List<RecipeListEntry> entries)
        {
            switch (_sortMode)
            {
                case RecipeSortMode.Alphabetical:
                    entries.Sort((a, b) => string.Compare(a.Name, b.Name, System.StringComparison.OrdinalIgnoreCase));
                    break;
                case RecipeSortMode.ByDate:
                    entries.Sort((a, b) => b.CreatedDate.CompareTo(a.CreatedDate));
                    break;
            }
        }

#if UNITY_EDITOR
        // Dev-only: Data/Default Recipes holds the raw recipe JSON that seeds
        // _defaultCharacters/_defaultArchetypes/_baseCharacterForScreenshots/_baseFaceArchetypes
        // on ArchetypeGeneratorRoot. Those are normally excluded above since they're just
        // randomizer/screenshot seeds, not user-facing recipes — but in DevMode we want to be
        // able to open and tweak them directly, so surface every recipe JSON in that folder here.
        private void CollectDefaultRecipesFolder(bool showArchetypes, List<RecipeListEntry> entries)
        {
            string folder = PackagePaths.Root + "/Data/Default Recipes";
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:TextAsset", new[] { folder }))
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                var textAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                if (textAsset == null) continue;

                // Cheap header read only — no JSON parse tree, no RecipeSerializer. Some of these
                // files (the base archetypes) hold their entire randomization option-pool and run
                // into the megabytes; fully parsing them just to list them is the freeze this
                // guards against. Not every JSON in this folder is a recipe either (e.g.
                // "Default face.json" is a face blend shape preset) — IsRecipe filters those out.
                var header = RecipeJsonHeader.Read(textAsset.text);
                if (!header.IsRecipe || header.IsArchetype != showArchetypes) continue;

                var thumbnailPath = path[..^".json".Length] + "_Texture.png";
                var thumbnail = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(thumbnailPath);
                var faceThumbnailPath = path[..^".json".Length] + "_FaceTexture.png";
                var faceThumbnail = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(faceThumbnailPath);
                var jsonText = textAsset.text;
                // Always the file's own name — never the (deprecated) "Name" field inside the JSON.
                var displayName = textAsset.name;

                entries.Add(new RecipeListEntry
                {
                    Name = displayName,
                    CreatedDate = header.CreatedDate,
                    Spawn = () => NewItem()
                        .Populate(displayName, thumbnail, faceThumbnail, () =>
                        {
                            var recipe = RecipeSerializer.FromJson(jsonText);
                            if (recipe != null) recipe.name = displayName;
                            return recipe;
                        }, this)
                });
            }
        }
#endif

        public void SelectRecipe(CharacterRecipeSO recipe)
        {
            var recipeClone = recipe.CloneRuntime();
            var previousRecipe = RecipeManager.Instance.CurrentRecipe.CloneRuntime();
            RecipeManager.Instance.SetNewRecipe(recipeClone, fromRecipePanel: true);
            Close();
            RecipeLoadNote.Report(recipe, RecipeManager.Instance.BlendShapeTranslationSO, recipe.NameWithoutSuffix, null);

            if (recipe != null)
                inputField.text = recipe.NameWithoutSuffix;
            else
                inputField.text = "";

            if (recipe.IsArchetype)
            {
                ResetRandomizerFilters();
                Telemetry.Track("load_archetype", "body", recipe.BodyDefinitionData?.Id);
                OnLoadedArchetype?.Invoke(previousRecipe, recipe);
            }
            else
            {
                Telemetry.Track("load_character", "body", recipe.BodyDefinitionData?.Id);
                OnLoadedCharacter?.Invoke(previousRecipe, recipe);
            }
        }

        private void ImportFromFile()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            WebGLFilePicker.Open(gameObject.name, nameof(ReceiveJson));
#elif UNITY_EDITOR
            var path = UnityEditor.EditorUtility.OpenFilePanel("Import Character From JSON", Application.persistentDataPath, "json");
            if (!string.IsNullOrEmpty(path))
            {
                var previous = RecipeManager.Instance.CurrentRecipe.CloneRuntime();
                ShowImportResult(previous, RecipeImportService.ApplyFileToCurrentRecipe(path));
            }
#else
            RuntimeFileBrowser.Show("Import Character From JSON", path =>
            {
                var previous = RecipeManager.Instance.CurrentRecipe.CloneRuntime();
                ShowImportResult(previous, RecipeImportService.ApplyFileToCurrentRecipe(path));
            });
#endif
        }

        public void ReceiveJson(string json)
        {
            var previous = RecipeManager.Instance.CurrentRecipe.CloneRuntime();
            ShowImportResult(previous, RecipeImportService.ApplyJsonToCurrentRecipe(json));
        }

        private void ShowImportResult(CharacterRecipeSO previousRecipe, CharacterRecipeSO recipe)
        {
            if (recipe == null)
            {
                ModalWindow.Instance.Show("That file could not be read as a character.", "", "OK");
                return;
            }

            Close();
            inputField.text = recipe.NameWithoutSuffix;
            OnLoadedCharacter?.Invoke(previousRecipe, recipe);
            ModalWindow.Instance.Show("Character imported!", "", "OK");
        }

        public void CreateNewCharacter()
        {
            CreateNewRecipeWithPrompt(false, null, RecipeManager.Instance.CurrentRecipe.BodyDefinitionData,
                () =>
                {
                    if (IsInArchetypeDesigner)
                        ExitArchetypeDesigner();
                });
        }

        public void CreateNewArchetype()
        {
            CreateNewRecipeWithPrompt(true, null, RecipeManager.Instance.CurrentRecipe.BodyDefinitionData,
                () =>
                {
                    if (!IsInArchetypeDesigner)
                        EnterArchetypeDesigner();
                });
        }

        public void CreateNewRecipeWithPrompt(bool isArchetype, CharacterRecipeSO recipe, BodyDefinitionSO bodySo = null, UnityAction OnExitPrompt = null)
        {
            BodyDefinitionSO bodyDefinition = bodySo ?? GetDefaultBodyDefinition();
            if (bodyDefinition == null)
                return;

            AskToSaveCurrent(inputField.text, () => LoadingOverlay.Instance.RunBlocking(() =>
            {
                CreateNewRecipeWithBody(isArchetype, recipe, bodyDefinition);
                OnExitPrompt?.Invoke();
            }));
        }

        // "No" to replacing goes back to the name: type another one, or go on without saving.
        private void AskToSaveCurrent(string name, System.Action goOn)
        {
            string kind = RecipeManager.Instance.CurrentRecipe.IsArchetype ? "archetype" : "character";
            ModalWindow.Instance.ShowWithInputField($"Do you want to save your current {kind}?", name, "Yes", "No",
                (string typed) =>
                {
                    var sanitizedName = RuntimeRecipeStore.SanitizeRecipeName(typed);
                    if (RuntimeRecipeStore.Exists(sanitizedName, RecipeManager.Instance.CurrentRecipe.IsArchetype))
                        ModalWindow.Instance.Show($"'{sanitizedName}' already exists. Do you want to replace this {kind}?", "", "Yes", "No",
                            () => SaveThenGoOn(sanitizedName),
                            () => AskToSaveCurrent(typed, goOn));
                    else
                        SaveThenGoOn(sanitizedName);
                },
                (string _) => goOn());

            void SaveThenGoOn(string sanitizedName)
            {
                if (CreatorSave.Try(kind, () => RuntimeRecipeStore.Save(RecipeManager.Instance.CurrentRecipe, sanitizedName)))
                    goOn();
            }
        }

        public void CreateNewRecipeWithNoPrompt(bool isArchetype) => CreateNewRecipeWithNoPrompt(isArchetype, null);

        public void CreateNewRecipeWithNoPrompt(bool isArchetype, CharacterRecipeSO recipe)
        {
            var bodyDefinition = recipe?.BodyDefinitionData ?? GetDefaultBodyDefinition();
            if (bodyDefinition == null)
                return;

            CreateNewRecipeWithBody(isArchetype, recipe, bodyDefinition);
        }

        void CreateNewRecipeWithBody(bool isArchetype, CharacterRecipeSO archetype, BodyDefinitionSO bodyDefinition)
        {
            var previousRecipe = RecipeManager.Instance.CurrentRecipe.CloneRuntime();

            // Picking a base archetype for a new NPC: match the session-wide expression square to
            // that archetype's own range, so the Expressions category reflects it immediately instead
            // of whatever was left over from a previously-edited, unrelated archetype.
            if (archetype != null && isArchetype == false)
            {
                RecipeManager.Instance.SetSessionExpressionRange(archetype.ExpressionPosition, archetype.ExpressionRadius);
                RecipeManager.Instance.SetSessionMouthOpenValue(archetype.MouthOpen);
            }

            RecipeManager.Instance.ChangeBodyType(bodyDefinition, isArchetype, archetype, true);
            Close();
            inputField.text = "";

            if (archetype != null)
            {
                ResetRandomizerFilters();
                Telemetry.Track("apply_archetype", "body", bodyDefinition?.Id);
                OnAppliedArchetypeToCharacter?.Invoke(RecipeManager.Instance.CurrentRecipe);
            }
            else
            {
                if (isArchetype)
                {
                    ResetRandomizerFilters();
                    Telemetry.Track("new_archetype", "body", bodyDefinition?.Id);
                    OnCreatedNewArchetype?.Invoke(previousRecipe, RecipeManager.Instance.CurrentRecipe);
                }
                else
                {
                    Telemetry.Track("new_character", "body", bodyDefinition?.Id);
                    OnCreatedNewCharacter?.Invoke(previousRecipe, RecipeManager.Instance.CurrentRecipe);
                }
            }
        }

        public void EnterArchetypeDesigner()
        {
            LoadingOverlay.Instance.RunBlocking(() =>
            {
                RecipeHistory.Instance.BeginModeSwitch();
                LastRecipeOnCharacterDesigner = RecipeManager.Instance.CurrentRecipe;

                var archetypeDesignerBody = LastRecipeOnArchetypeDesigner != null
                    ? LastRecipeOnArchetypeDesigner.BodyDefinitionData
                    : RecipeManager.Instance.CurrentRecipe.BodyDefinitionData;
                RecipeManager.Instance.ChangeBodyType(archetypeDesignerBody, true, null);
                Close();
                inputField.text = "";
                IsInArchetypeDesigner = true;
                Telemetry.Track("enter_archetype_designer");
                OnEnterArchetypeDesigner?.Invoke(RecipeManager.Instance.CurrentRecipe?.NameWithoutSuffix ?? "");
                RecipeHistory.Instance.EndModeSwitch(true);
            });
        }

        public void ExitArchetypeDesigner()
        {
            LoadingOverlay.Instance.RunBlocking(() =>
            {
                RecipeHistory.Instance.BeginModeSwitch();
                LastRecipeOnArchetypeDesigner = RecipeManager.Instance.CurrentRecipe;

                RecipeManager.Instance.ChangeBodyType(LastRecipeOnCharacterDesigner.BodyDefinitionData, false, null);
                Close();
                inputField.text = "";
                IsInArchetypeDesigner = false;
                Telemetry.Track("exit_archetype_designer");
                OnExitArchetypeDesigner?.Invoke(RecipeManager.Instance.CurrentRecipe?.NameWithoutSuffix ?? "");
                RecipeHistory.Instance.EndModeSwitch(false);
            });
        }

        private BodyDefinitionSO GetDefaultBodyDefinition()
        {
            var bodyDefinition = _defaultBodyData;
            if (_defaultBodyData == null)
            {
                var rootSo = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
                var bodyDefinitions = rootSo.GetBodyDefinitions();

                if (bodyDefinitions.Count > 0)
                    bodyDefinition = bodyDefinitions[0];
            }

            return bodyDefinition;
        }

    }
}
