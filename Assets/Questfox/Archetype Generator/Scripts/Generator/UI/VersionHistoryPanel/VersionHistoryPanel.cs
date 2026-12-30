using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class VersionHistoryPanel : MonoBehaviour
    {
        [SerializeField] private RectTransform container;
        [SerializeField] private ScrollRect scrollView;
        [SerializeField] private RectTransform selectionMarker;
        [SerializeField] private UIVersionHistoryItem entryPrefab;

        [SerializeField] private int maxNumberOfItems = 250;
        // How many of the newest entries are kept for the next session (FilmstripStore); 0 keeps none.
        [SerializeField] private int maxKeptItems = 50;

        [SerializeField] private int thumbnailWidth;
        [SerializeField] private int thumbnailHeight;

        private List<CharacterRecipeSO> historyQueue = new();
        private List<UIVersionHistoryItem> historyQueueInstances = new();
        // Normalized JSON per history entry, computed once: duplicate detection otherwise clones
        // and serializes every entry on every randomize.
        private List<string> historyQueueJson = new();
        // The kept copy of each entry, or null for entries only held for this session.
        private List<FilmstripStore.Entry> historyQueueKept = new();
        private RecipeHistory recipeHistory;
        private bool _ready;

        public Action<int, int> OnVersionHistorySizeChanged;

        // True when last session's strip comes back at start (RecipeSelectionPanel then opens on its newest entry).
        public bool KeepsFilmstrip => maxKeptItems > 0 && FilmstripStore.Enabled;

        private int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                _selectedIndex = value;
                
                selectionMarker.gameObject.SetActive(value >= 0);
                if (historyQueueInstances.Count > value && value >= 0)
                    selectionMarker.transform.position = historyQueueInstances[value].transform.position;
            }
        }
        private int _selectedIndex = -1;

        private void Awake()
        {
            historyQueue = new List<CharacterRecipeSO>();
        }

        // Start is called before the first frame update
        void Start()
        {
            RecipeManager.Instance.OnRecipeRandomized += OnRandomized;
            RecipeManager.Instance.OnCurrentCharacterReplaced += OnCurrentCharacterReplaced;

            recipeHistory = RecipeHistory.Instance;
            recipeHistory.OnHistoryNavigatedTo += OnHistoryNavigatedTo;

            if (scrollView != null)
                scrollView.onValueChanged.AddListener(OnScrolled);

            Clear();
            StartCoroutine(AddInitialRecipe());
        }

        private IEnumerator AddInitialRecipe()
        {
            yield return null;

            RestoreKeptEntries();

            var recipe = RecipeManager.Instance.CurrentRecipe;
            if (recipe != null)
                AddToQueue(recipe, false, true);
            _ready = true;
        }

        // Last session's strip comes back as items whose thumbnails load only once they scroll near
        // the view (RefreshVisibleThumbnails), so a long strip costs nothing at start.
        private void RestoreKeptEntries()
        {
            if (maxKeptItems <= 0)
            {
                FilmstripStore.Clear();
                return;
            }

            var kept = FilmstripStore.LoadIndex();
            if (kept.Count == 0) return;

            int skipped = 0;
            var restored = new List<FilmstripStore.Entry>();
            using var batch = new RecipeLoadBatch();
            foreach (var entry in kept)
            {
                var recipe = FilmstripStore.LoadRecipe(entry);
                if (recipe == null || recipe.IsArchetype)
                {
                    if (recipe != null) RuntimeObjects.Destroy(recipe);
                    FilmstripStore.Delete(entry);
                    skipped++;
                    continue;
                }

                var json = NormalizedJson(recipe);
                if (historyQueueJson.Contains(json))
                {
                    RuntimeObjects.Destroy(recipe);
                    FilmstripStore.Delete(entry);
                    continue;
                }

                var item = Instantiate(entryPrefab, container);
                item.Populate(recipe, this, entry.FaceCloseup, thumbnailWidth, thumbnailHeight, entry, renderNow: false);
                historyQueue.Add(recipe);
                historyQueueJson.Add(json);
                historyQueueInstances.Add(item);
                historyQueueKept.Add(entry);
                restored.Add(entry);
            }

            if (skipped > 0)
                Debug.LogWarning($"[VersionHistoryPanel] {skipped} filmstrip entr{(skipped == 1 ? "y" : "ies")} from an earlier session no longer load{(skipped == 1 ? "s" : "")} and {(skipped == 1 ? "was" : "were")} dropped.");
            if (restored.Count != kept.Count)
                FilmstripStore.SaveIndex(restored);

            LayoutRebuilder.ForceRebuildLayoutImmediate(container);
            LayoutRebuilder.ForceRebuildLayoutImmediate(scrollView.content);
            scrollView.horizontalNormalizedPosition = 1;
            RefreshVisibleThumbnails();
        }

        private void OnScrolled(Vector2 _) => RefreshVisibleThumbnails();

        // Asks every item within about one view-width of the visible part of the strip for its
        // thumbnail; items further away wait until they're scrolled closer. An item that already has
        // one (or has asked) ignores the call.
        private void RefreshVisibleThumbnails()
        {
            if (scrollView == null || historyQueueInstances.Count == 0) return;
            var viewport = scrollView.viewport != null ? scrollView.viewport : scrollView.GetComponent<RectTransform>();
            if (viewport == null) return;

            Rect viewRect = viewport.rect;
            float margin = viewRect.width;
            var corners = new Vector3[4];
            foreach (var item in historyQueueInstances)
            {
                if (item == null || item.HasRequestedThumbnail) continue;
                ((RectTransform)item.transform).GetWorldCorners(corners);
                float itemLeft = viewport.InverseTransformPoint(corners[0]).x;
                float itemRight = viewport.InverseTransformPoint(corners[2]).x;
                if (itemRight >= viewRect.xMin - margin && itemLeft <= viewRect.xMax + margin)
                    item.EnsureThumbnail();
            }
        }

        private void OnDestroy()
        {
            if (scrollView != null)
                scrollView.onValueChanged.RemoveListener(OnScrolled);
            RecipeManager.Instance.OnRecipeRandomized -= OnRandomized;
            RecipeManager.Instance.OnCurrentCharacterReplaced -= OnCurrentCharacterReplaced;
            if (recipeHistory != null)
            {
                recipeHistory.OnHistoryNavigatedTo -= OnHistoryNavigatedTo;
            }
        }

        // Stopping Play or closing the game: changes made by hand since the last roll or switch have no entry yet.
        private void OnApplicationQuit()
        {
            var recipe = RecipeManager.Instance != null ? RecipeManager.Instance.CurrentRecipe : null;
            if (!_ready || !KeepsFilmstrip || recipe == null || recipe.IsArchetype || FindRecipeIndex(recipe) >= 0) return;

            var kept = FilmstripStore.SaveRecipe(recipe, faceCloseup: false);
            if (kept != null)
                FilmstripStore.SaveIndex(new List<FilmstripStore.Entry>(historyQueueKept) { kept });
        }

        private void OnCurrentCharacterReplaced(CharacterRecipeSO previousRecipe, CharacterRecipeSO currentRecipe)
        {
            if (!_ready) return;

            if (previousRecipe != null && !previousRecipe.IsArchetype
                && !SameRecipe(previousRecipe, currentRecipe)
                && FindRecipeIndex(previousRecipe) < 0)
                AddToQueue(previousRecipe, false);

            if (currentRecipe != null && !currentRecipe.IsArchetype)
                AddToQueue(currentRecipe, false, true);
        }

        private static bool SameRecipe(CharacterRecipeSO a, CharacterRecipeSO b)
        {
            if (a == null || b == null) return ReferenceEquals(a, b);
            return NormalizedJson(a) == NormalizedJson(b);
        }

        private static string NormalizedJson(CharacterRecipeSO r)
        {
            var clone = r.CloneRuntime();
            if (clone.SkinColor != null && clone.SkinColor.SkinColors != null)
                clone.SkinColor.SkinColors.Sort((x, y) => x.Type.CompareTo(y.Type));
            if (clone.HeightData != null)
                clone.HeightData.HeadSizeValue = null;
            // Loading fills in a default date where a live character has none (RecipeSerializer.FromDto);
            // without this, an entry kept from an earlier session never matches the same character made now.
            clone.CreatedDate = 0;
            var json = JsonUtility.ToJson(clone);
            Destroy(clone);
            return json;
        }

        private void OnRandomized(CharacterRecipeSO randomizedRecipe, CharacterRecipeSO previousRecipe, RandomizerPanel.RandomizerMask randomizeMask)
        {
            if (randomizedRecipe != null && randomizedRecipe.IsArchetype) return;
            AddToQueue(previousRecipe, false);
            AddToQueue(randomizedRecipe, IsThumbnailFaceCloseup(randomizeMask), true);
        }

        private void OnHistoryNavigatedTo(CharacterRecipeSO restored)
        {
            int found = -1;
            string candidate = restored != null ? NormalizedJson(restored) : null;
            for (int i = 0; i < historyQueue.Count; i++)
                if (historyQueueJson[i] == candidate) { found = i; break; }
            SelectedIndex = found;
        }

        public void IncreaseIndex()
        {
            if (SelectedIndex < 0)
                return;
                
            SelectedIndex++;
            UpdateSelection();
        }

        public void DecreaseIndex()
        {
            if (SelectedIndex < 0)
                SelectedIndex = historyQueue.Count;
                
            SelectedIndex--;
            UpdateSelection();
        }
            
        private void UpdateSelection()
        {
            SelectedIndex = Mathf.Clamp(SelectedIndex, 0, historyQueueInstances.Count - 1);
            historyQueueInstances[SelectedIndex].SelectRecipe();
            ScrollToShowSelected();

            OnVersionHistorySizeChanged?.Invoke(SelectedIndex, historyQueue.Count);
        }

        // Nudges the scroll rect just far enough to bring the selected entry fully into the
        // viewport — does nothing if it's already visible, so it never fights a mid-drag scroll.
        private void ScrollToShowSelected()
        {
            if (scrollView == null || scrollView.content == null) return;
            if (SelectedIndex < 0 || SelectedIndex >= historyQueueInstances.Count) return;

            var item = historyQueueInstances[SelectedIndex].transform as RectTransform;
            var viewport = scrollView.viewport != null ? scrollView.viewport : scrollView.GetComponent<RectTransform>();
            if (item == null || viewport == null) return;

            var corners = new Vector3[4];
            item.GetWorldCorners(corners);
            float itemLeft = viewport.InverseTransformPoint(corners[0]).x;
            float itemRight = viewport.InverseTransformPoint(corners[2]).x;

            Rect viewRect = viewport.rect;

            float delta = 0f;
            if (itemLeft < viewRect.xMin)
                delta = itemLeft - viewRect.xMin;
            else if (itemRight > viewRect.xMax)
                delta = itemRight - viewRect.xMax;

            if (Mathf.Approximately(delta, 0f)) return;

            var contentPos = scrollView.content.anchoredPosition;
            contentPos.x -= delta;

            float minX = Mathf.Min(0f, viewRect.width - scrollView.content.rect.width);
            contentPos.x = Mathf.Clamp(contentPos.x, minX, 0f);

            scrollView.content.anchoredPosition = contentPos;
        }

        private void AddToQueue(CharacterRecipeSO recipe, bool isFaceCloseup, bool selectEntry = false)
        {
            int duplicateIndex = FindRecipeIndex(recipe);
            if (duplicateIndex >= 0) { SelectedIndex = selectEntry ? duplicateIndex : -1; return; }

            int selectedIndex = historyQueue.Count;
            CreateNewEntry(isFaceCloseup, recipe);
            if (historyQueue.Count > maxNumberOfItems)
            {
                Destroy(historyQueueInstances[0]?.gameObject);
                FilmstripStore.Delete(historyQueueKept[0]);
                historyQueue.RemoveAt(0);
                historyQueueJson.RemoveAt(0);
                historyQueueInstances.RemoveAt(0);
                historyQueueKept.RemoveAt(0);
                selectedIndex--;
            }
            TrimKeptEntries();

            // Must happen before SelectedIndex below (it reads each item's transform.position to
            // place the marker) — otherwise it picks up stale positions from before the new/evicted
            // entry shifted the rest of the layout group.
            LayoutRebuilder.ForceRebuildLayoutImmediate(container);
            LayoutRebuilder.ForceRebuildLayoutImmediate(scrollView.content);
            scrollView.horizontalNormalizedPosition = 1;

            SelectedIndex = selectEntry ? selectedIndex : -1;
            OnVersionHistorySizeChanged?.Invoke(SelectedIndex, historyQueue.Count);
            
            void CreateNewEntry(bool isFaceCloseup, CharacterRecipeSO recipe)
            {
                var versionEntry = Instantiate(entryPrefab, container);
                var newEntryRecipe = recipe.CloneRuntime();
                newEntryRecipe.name = recipe.name;
                // Written right away, not on quit, so a crash or a killed editor doesn't lose the strip.
                var kept = maxKeptItems > 0 ? FilmstripStore.SaveRecipe(newEntryRecipe, isFaceCloseup) : null;

                versionEntry.Populate(newEntryRecipe, this, isFaceCloseup, thumbnailWidth, thumbnailHeight, kept);

                historyQueue.Add(newEntryRecipe);
                historyQueueJson.Add(NormalizedJson(newEntryRecipe));
                historyQueueInstances.Add(versionEntry);
                historyQueueKept.Add(kept);
            }
        }

        // Only the newest maxKeptItems entries are kept for the next session; older ones stay in the
        // strip for this session but their files go.
        private void TrimKeptEntries()
        {
            int keptCount = 0;
            for (int i = historyQueueKept.Count - 1; i >= 0; i--)
            {
                if (historyQueueKept[i] == null) continue;
                if (++keptCount <= maxKeptItems) continue;
                FilmstripStore.Delete(historyQueueKept[i]);
                historyQueueInstances[i]?.ForgetKept();
                historyQueueKept[i] = null;
            }
            FilmstripStore.SaveIndex(historyQueueKept);
        }

        // Clears the strip here and on disk, keeping only the character on screen.
        public void ClearKept()
        {
            FilmstripStore.Clear();
            Clear();
            var recipe = RecipeManager.Instance != null ? RecipeManager.Instance.CurrentRecipe : null;
            if (recipe != null && !recipe.IsArchetype)
                AddToQueue(recipe, false, true);
            else
                OnVersionHistorySizeChanged?.Invoke(SelectedIndex, historyQueue.Count);
        }

        private int FindRecipeIndex(CharacterRecipeSO recipe)
        {
            string candidate = NormalizedJson(recipe);
            for (int i = 0; i < historyQueue.Count; i++)
                if (historyQueueJson[i] == candidate) return i;
            return -1;
        }

        private bool IsThumbnailFaceCloseup(RandomizerPanel.RandomizerMask randomizeMask, bool forceFullbody = false)
        {
            if (forceFullbody)
                return false;

            bool applyFaceCloseup = (!randomizeMask.HasFlag(RandomizerPanel.RandomizerMask.Body) &&
                                    !randomizeMask.HasFlag(RandomizerPanel.RandomizerMask.Clothing) &&
                                    !randomizeMask.HasFlag(RandomizerPanel.RandomizerMask.ClothingColors));
            return applyFaceCloseup;
        }

        public void AssignRandomExpressions()
        {
            foreach (var item in historyQueueInstances)
                item.RollStoredExpression();
            for (int i = 0; i < historyQueue.Count; i++)
            {
                historyQueueJson[i] = NormalizedJson(historyQueue[i]);
                FilmstripStore.UpdateRecipe(historyQueueKept[i], historyQueue[i]);
            }
        }

        public void Clear()
        {
            foreach (Transform child in container)
            {
                if (child != transform)
                {
                    // Hidden first: Destroy only happens at the end of the frame, and ClearKept lays out
                    // and places the selection marker on the new strip in this same frame.
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
            }
            historyQueue.Clear();
            historyQueueJson.Clear();
            historyQueueInstances.Clear();
            historyQueueKept.Clear();

            selectionMarker.gameObject.SetActive(false);
        }
    }
}
