using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    internal class UIVersionHistoryItem : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IRightClickMenuSource
    {
        [SerializeField] private RawImage thumbnail;
        [SerializeField] private Button button;

        private CharacterRecipeSO recipe;
        private VersionHistoryPanel panel;

        private bool isFaceCloseup;
        private int thumbnailWidth;
        private int thumbnailHeight;
        private Texture2D _runtimeThumbnail;
        private int _thumbnailRequestId;
        // This entry's copy kept for the next session (FilmstripStore), or null.
        private FilmstripStore.Entry _kept;
        private bool _thumbnailRequested;

        public bool HasRequestedThumbnail => _thumbnailRequested;

        // Start is called before the first frame update
        void Start()
        {
            button.onClick.AddListener(SelectRecipe);
        }

        private void OnDestroy()
        {
            button.onClick.RemoveAllListeners();
            _thumbnailRequestId++;
            if (_runtimeThumbnail != null)
                RuntimeObjects.Destroy(_runtimeThumbnail);
            if (recipe != null)
                RuntimeObjects.Destroy(recipe);
        }


        public void SelectRecipe()
        {
            var currentRecipe = RecipeManager.Instance.CurrentRecipe;
            bool switchingBody = currentRecipe != null && currentRecipe.BodyDefinitionData != recipe.BodyDefinitionData;

            if (switchingBody && currentRecipe.HasLoadedArchetype)
            {
                ModalWindow.Instance.Show(
                    $"This archetype is {currentRecipe.BodyDefinitionData.UIName}-only",
                    $"Archetypes are created for a specific gender. Unload archetype and switch to {recipe.BodyDefinitionData.UIName}?", "Yes", "No",
                    () => DoSelectRecipe(switchingBody));
                return;
            }

            DoSelectRecipe(switchingBody);
        }

        private void DoSelectRecipe(bool switchingBody)
        {
            Telemetry.Track("version_restore");
            CharacterPreviewController.Instance?.CancelHover();

            var recipeCopy = recipe.CloneRuntime();
            recipeCopy.name = recipe.name;
            if (switchingBody)
                recipeCopy.BaseArchetype = null;

            RecipeManager.Instance.SetNewRecipe(recipeCopy, preserveArchetype: true);
        }

        public void Save()
        {
            string kind = recipe.IsArchetype ? "archetype" : "character";
            ModalWindow.Instance.ShowWithInputField(
                $"Save this {kind} as...",
                recipe.NameWithoutSuffix,
                "Save", "Cancel",
                onClickConfirm: (string name) =>
                {
                    var sanitizedName = RuntimeRecipeStore.SanitizeRecipeName(name);

                    if (RuntimeRecipeStore.Exists(sanitizedName, recipe.IsArchetype))
                    {
                        ModalWindow.Instance.Show(
                            $"'{sanitizedName}' already exists. Do you want to replace this {kind}?", "",
                            "Yes", "No",
                            onClickConfirm: () => DoSave(sanitizedName));
                    }
                    else
                    {
                        DoSave(sanitizedName);
                    }
                });

            void DoSave(string name)
            {
                if (!CreatorSave.Try(kind, () => RuntimeRecipeStore.Save(recipe, name))) return;
                ModalWindow.Instance.Show(recipe.IsArchetype ? "Archetype saved!" : "Character saved!", "", "OK");
            }
        }

        // Saves a copy of this entry as a brand-new archetype, regardless of what recipe itself is
        // (see RuntimeRecipeStore.SaveAsArchetype) — recipe is left untouched either way.
        public void SaveAsArchetype()
        {
            ModalWindow.Instance.ShowWithInputField(
                "Save this character as an archetype...",
                recipe.NameWithoutSuffix,
                "Save", "Cancel",
                onClickConfirm: (string name) =>
                {
                    var sanitizedName = RuntimeRecipeStore.SanitizeRecipeName(name);

                    if (RuntimeRecipeStore.Exists(sanitizedName, isArchetype: true))
                    {
                        ModalWindow.Instance.Show(
                            $"'{sanitizedName}' already exists. Do you want to replace this archetype?", "",
                            "Yes", "No",
                            onClickConfirm: () => DoSaveAsArchetype(sanitizedName));
                    }
                    else
                    {
                        DoSaveAsArchetype(sanitizedName);
                    }
                });

            void DoSaveAsArchetype(string name)
            {
                if (!CreatorSave.Try("archetype", () => RuntimeRecipeStore.SaveAsArchetype(recipe, name))) return;
                ModalWindow.Instance.Show("Archetype saved!", "", "OK");
            }
        }

        public void Populate(CharacterRecipeSO newRecipe, VersionHistoryPanel panel, bool isThumbnailFaceCloseUp, int thumbnailWidth, int thumbnailHeight,
            FilmstripStore.Entry kept = null, bool renderNow = true)
        {
            recipe = newRecipe;
            recipe.name = newRecipe.name;
            this.panel = panel;
            isFaceCloseup = isThumbnailFaceCloseUp;
            this.thumbnailWidth = thumbnailWidth;
            this.thumbnailHeight = thumbnailHeight;
            _kept = kept;
            thumbnail.gameObject.SetActive(true);
            thumbnail.enabled = false;
            if (renderNow)
                EnsureThumbnail();
        }

        // Entries restored from an earlier session wait for this until they scroll near the view
        // (VersionHistoryPanel.RefreshVisibleThumbnails); the cached picture is used when there is one.
        public void EnsureThumbnail()
        {
            if (_thumbnailRequested) return;
            _thumbnailRequested = true;

            var cached = FilmstripStore.LoadThumbnail(_kept);
            if (cached != null)
            {
                _runtimeThumbnail = cached;
                thumbnail.texture = cached;
                thumbnail.enabled = true;
                return;
            }
            RenderThumbnail();
        }

        public void ForgetKept() => _kept = null;

        public List<RightClickTrigger.MenuOption> GetRightClickOptions() => new()
        {
            new RightClickTrigger.MenuOption("Clear Filmstrip", () =>
                ModalWindow.Instance.Show(
                    "Clear the filmstrip?",
                    "Removes every character from the strip, also for your next session. Saved characters are not affected.",
                    "Clear", "Cancel",
                    onClickConfirm: () => { if (panel != null) panel.ClearKept(); })),
        };

        public void RollStoredExpression()
        {
            if (recipe == null)
                return;
            Randomizer.RollExpressionInto(recipe, RecipeManager.Instance.SessionExpressionPosition, RecipeManager.Instance.SessionExpressionRadius);
            Randomizer.RollMouthOpenInto(recipe, RecipeManager.Instance.SessionMouthOpenValue, RecipeManager.Instance.SessionExpressionRadius);
        }

        private void RenderThumbnail()
        {
            int requestId = ++_thumbnailRequestId;
            if (_runtimeThumbnail == null)
            {
                thumbnail.enabled = false;
                thumbnail.texture = null;
            }

            ThumbnailRenderQueue.Instance.Enqueue(recipe, thumbnailWidth, thumbnailHeight, isFaceCloseup, texture =>
            {
                if (this == null || requestId != _thumbnailRequestId)
                {
                    RuntimeObjects.Destroy(texture);
                    return;
                }

                if (_runtimeThumbnail != null)
                    RuntimeObjects.Destroy(_runtimeThumbnail);

                _runtimeThumbnail = texture;
                thumbnail.texture = _runtimeThumbnail;
                thumbnail.enabled = true;
                FilmstripStore.SaveThumbnail(_kept, texture);
            });
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            CharacterPreviewController.Instance?.HoverPreview(recipe);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            CharacterPreviewController.Instance?.HoverExit();
        }
    }
}
