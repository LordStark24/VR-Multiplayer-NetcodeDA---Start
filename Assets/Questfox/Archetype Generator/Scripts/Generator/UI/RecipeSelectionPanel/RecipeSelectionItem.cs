using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class RecipeSelectionItem : MonoBehaviour
    {
        [SerializeField] private TMP_Text _title;
        [SerializeField] private RawImage _thumbnail;
        [SerializeField] private RawImage _faceThumbnail;
        [SerializeField] private Button _openButton;
        [SerializeField] private Button _deleteBtn;
        [SerializeField] private Button _exportButton;
        [SerializeField] private Vector2 _thumbnailSize = new Vector2(270, 335);
        private CharacterRecipeSO _recipe;
        private RuntimeRecipeEntry _runtimeEntry;
        private Func<CharacterRecipeSO> _lazyLoad;
        private RecipeSelectionPanel _panel;
        private Texture2D _generatedThumbnail;
        private Texture2D _generatedFaceThumbnail;
        private CanvasGroup _canvasGroup;

        private const float FilteredOutAlpha = 0.25f;

        private void Start()
        {
            _openButton.onClick.AddListener(OpenButton);
            _deleteBtn.onClick.AddListener(Delete);
            _exportButton.onClick.AddListener(ExportRecipe);
        }

        private void OnDestroy()
        {
            _openButton.onClick.RemoveListener(OpenButton);
            _deleteBtn.onClick.RemoveListener(Delete);
            _exportButton.onClick.RemoveListener(ExportRecipe);
            DestroyRuntimeObjects();
        }

        // Archetype cards are wider (their picture shows three people); the picture widens with the card so it
        // keeps its shape instead of being stretched.
        public void WidenPicture(float scale)
        {
            var box = _thumbnail.rectTransform;
            box.sizeDelta = new Vector2(box.sizeDelta.x * scale, box.sizeDelta.y);
        }

        public bool MatchesSearch(string query) =>
            string.IsNullOrWhiteSpace(query) || _title.text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

        // Non-matches are pushed to the end of the sibling list and faded rather than deactivated,
        // so the grid re-flows around the still-visible matches without the item losing its state.
        public void SetFaded(bool faded)
        {
            _canvasGroup ??= GetComponent<CanvasGroup>();
            if (_canvasGroup != null)
            {
                _canvasGroup.alpha = faded ? FilteredOutAlpha : 1f;
                _canvasGroup.interactable = !faded;
                _canvasGroup.blocksRaycasts = !faded;
            }

            if (faded)
                transform.SetAsLastSibling();
        }

        public void Populate(CharacterRecipeSO recipe, RecipeSelectionPanel panel, bool canDelete = false)
        {
            DestroyRuntimeObjects();
            _recipe = recipe;
            _runtimeEntry = null;
            _panel = panel;
            _deleteBtn.gameObject.SetActive(canDelete);
            _openButton.interactable = true;
            
            _thumbnail.texture = recipe.Texture;
            _faceThumbnail.texture = recipe.FaceTexture;

            _title.text = recipe.NameWithoutSuffix;
        }

        // Deliberately does NOT fully deserialize the recipe (RuntimeRecipeStore.Load) here —
        // only the thumbnail + name are needed to populate a list row, and doing a full
        // RecipeSerializer.FromJson for every visible entry every time the panel opens is
        // expensive (archetypes especially, whose JSON holds the full randomization option-pool
        // rather than a single equipped item, and can run into the megabytes). The full recipe is
        // only loaded lazily, on demand, the moment it's actually needed (open/export).
        public void Populate(RuntimeRecipeEntry entry, RecipeSelectionPanel panel)
        {
            DestroyRuntimeObjects();
            _runtimeEntry = entry;
            _panel = panel;
            _recipe = null;
            _deleteBtn.gameObject.SetActive(!entry.FromResources);
            _openButton.interactable = true;

            _generatedThumbnail = RuntimeRecipeStore.LoadOrGenerateThumbnail(entry, out _generatedFaceThumbnail);
            _thumbnail.texture = _generatedThumbnail;
            _faceThumbnail.texture = _generatedFaceThumbnail;
            _title.text = entry.Name;
        }

        // Populates from a lazily-loaded recipe — e.g. a bundled default character/archetype, or
        // a dev-only recipe surfaced from Data/Default Recipes. Shows the already-known name and
        // thumbnail immediately without touching RecipeSerializer at all, and only calls
        // loadRecipe (a full parse, which can be expensive for the reason noted above) the moment
        // the recipe is actually opened or exported.
        public void Populate(string title, Texture2D thumbnail, Texture2D faceThumbnail, Func<CharacterRecipeSO> loadRecipe, RecipeSelectionPanel panel)
        {
            DestroyRuntimeObjects();
            _lazyLoad = loadRecipe;
            _panel = panel;
            _deleteBtn.gameObject.SetActive(false);
            _openButton.interactable = true;

            _thumbnail.texture = thumbnail;
            _faceThumbnail.texture = faceThumbnail;
            _title.text = title;
        }

        // Loads the full recipe on first use and caches it — cheap on repeat clicks, and keeps
        // the Populate() overloads above free of the expensive deserialize.
        private CharacterRecipeSO EnsureRecipeLoaded()
        {
            if (_recipe != null) return _recipe;
            if (_runtimeEntry != null) _recipe = RuntimeRecipeStore.Load(_runtimeEntry);
            else if (_lazyLoad != null) _recipe = _lazyLoad();
            return _recipe;
        }

        private void OpenButton()
        {
            // EnsureRecipeLoaded() now belongs inside the overlay too — for a lazy entry (a default
            // archetype, or a dev-folder recipe) it's the full RecipeSerializer.FromJson parse, which
            // for an archetype's multi-MB randomization option-pool is genuinely slow. Running it
            // before RunBlocking meant that parse froze the frame with no spinner up yet — a raw,
            // unmasked stutter instead of the loading feedback every other heavy action here gets.
            LoadingOverlay.Instance.RunBlocking(() =>
            {
                var recipe = EnsureRecipeLoaded();
                if (recipe == null)
                {
                    ModalWindow.Instance.Show("This file could not be opened.", "It may be damaged, or use something that is no longer in the package.", "OK");
                    return;
                }

                switch (_panel.SelectionMode)
                {
                    case RecipeSelectionPanel.RecipeSelectionMode.LoadCharacter:
                    case RecipeSelectionPanel.RecipeSelectionMode.LoadArchetypeOnDesigner:
                        _panel.SelectRecipe(recipe);
                        break;
                    case RecipeSelectionPanel.RecipeSelectionMode.ApplyArchetypeOnCharacter:
                        _panel.CreateNewRecipeWithNoPrompt(false, recipe.CloneRuntime());
                        break;
                    default:
                        break;
                }
            });
        }

        private void Delete()
        {
            if (_runtimeEntry == null) return;
            ModalWindow.Instance.Show($"Are you sure you want to delete this {(_runtimeEntry.IsArchetype ? "Archetype" : "Recipe")}?", "", "Yes", "No", () =>
            {
                RuntimeRecipeStore.Delete(_runtimeEntry);
                RuntimeObjects.Destroy(gameObject);
            });
        }

        private void ExportRecipe()
        {
            var recipe = EnsureRecipeLoaded();
            if (recipe != null)
                RecipeExportService.Export(recipe);
        }


        private void DestroyRuntimeObjects()
        {
            // Only destroy _recipe when we own it (loaded ourselves via _runtimeEntry/_lazyLoad)
            // — the plain CharacterRecipeSO overload is handed a recipe owned by its caller.
            if (_recipe != null && (_runtimeEntry != null || _lazyLoad != null))
                RuntimeObjects.Destroy(_recipe);

            bool ownsGeneratedTextures = _runtimeEntry == null || !_runtimeEntry.FromResources;
            if (ownsGeneratedTextures)
            {
                if (_generatedThumbnail != null)
                    RuntimeObjects.Destroy(_generatedThumbnail);
                if (_generatedFaceThumbnail != null)
                    RuntimeObjects.Destroy(_generatedFaceThumbnail);
            }

            _recipe = null;
            _runtimeEntry = null;
            _lazyLoad = null;
            _generatedThumbnail = null;
            _generatedFaceThumbnail = null;
        }
    }
}
