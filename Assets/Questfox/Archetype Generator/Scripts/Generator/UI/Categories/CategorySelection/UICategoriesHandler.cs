using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using JetBrains.Annotations;
using UnityEngine;
using static QFS.BlendShapeTranslationSO;

namespace QFS
{
    internal class UICategoriesHandler : MonoBehaviour
    {
        [SerializeField] private CategorySO[] _categories;

        [SerializeField] private UICategoryButton _categoryPrefab;
        [SerializeField] private Transform _categoryParent;
        [SerializeField] private UICategoryButton _subcategoryPrefab;
        [SerializeField] private Transform _subcategoryParent;

        [Space(10)]
        [SerializeField] private Transform _contentPanelParent;

        private List<UICategoryButton> _categoryButtonInstances = new ();
        private List<UICategoryButton> _subcategoryButtonInstances = new ();
        private Dictionary<Categories, UICategoryBase> _categoryInstances = new ();

        [CanBeNull] private CategorySO _selectedCategory = null;
        [CanBeNull] private SubcategorySO _selectedSubcategory = null;
        private BodyDefinitionSO _lastBody;

        // Where the person was, for this session only: the last sub-tab per main tab, and the scroll per sub-tab (a main
        // tab without sub-tabs has one), so coming back to a tab opens it as it was left.
        private readonly Dictionary<CategorySO, SubcategorySO> _lastSubcategory = new ();
        private readonly Dictionary<Categories, Vector2> _scrollPositions = new ();
        private Coroutine _restoreScroll;

        // Read by the preview's idle (edit focus): which tab and sub-tab are open, and where the tab's controls sit.
        internal CategorySO SelectedCategory => _selectedCategory;
        internal SubcategorySO SelectedSubcategory => _selectedSubcategory;
        internal Transform ContentPanel => _contentPanelParent;

        private void OnEnable()
        {
            RecipeManager.Instance.OnBodyDefinitionChanged += RecipeManager_OnBodyDefinitionChanged;
            RecipeManager.Instance.OnRecipeChanged += RecipeManager_OnRecipeChanged;
            RecipeManager.Instance.OnAppearanceOptionsAdded += UpdateButtons;
            RecipeManager.Instance.OnAppearanceOptionsRemoved += UpdateButtons;
            RecipeManager.Instance.OnAccessoriesAdded += UpdateButtons;
            RecipeManager.Instance.OnAccessoriesRemoved += UpdateButtons;
        }

        private void OnDisable()
        {
            RecipeManager.Instance.OnBodyDefinitionChanged -= RecipeManager_OnBodyDefinitionChanged;
            RecipeManager.Instance.OnRecipeChanged -= RecipeManager_OnRecipeChanged;
            RecipeManager.Instance.OnAppearanceOptionsAdded -= UpdateButtons;
            RecipeManager.Instance.OnAppearanceOptionsRemoved -= UpdateButtons;
            RecipeManager.Instance.OnAccessoriesAdded -= UpdateButtons;
            RecipeManager.Instance.OnAccessoriesRemoved -= UpdateButtons;
        }

        private void Start()
        {
            if (CharacterCreator.Instance != null)
                CharacterCreator.Instance.SetCamerasPosition(CameraPosition.Body);
        }

        void ClearSubCategories()
        {
            for (int i = _subcategoryParent.childCount - 1; i >= 0; i--)
                Destroy(_subcategoryParent.GetChild(i).gameObject);
        }

        void SelectCategory(CategorySO category, bool updateCamera = true)
        {
            if (updateCamera)
                Telemetry.Track("tab_open", "tab", category.CategoryName);
            RememberScroll();
            _subcategoryButtonInstances.Clear();
            ClearSubCategories();

            _selectedCategory = category;
            _selectedSubcategory = null;

            if (CharacterCreator.Instance != null && updateCamera)
                CharacterCreator.Instance.SetCamerasPosition(category.CameraPosition);

            var subcategories = new List<SubcategorySO>();
            foreach (var subcategory in category.SubCategories)
                if (subcategory.ExcludeFromBody.Contains(RecipeManager.Instance.CurrentRecipe.BodyDefinitionData) == false)
                    subcategories.Add(subcategory);

            if (subcategories.Count == 0)
            {
                ClearContent();
                UpdateButtons();
                return;
            }

            if (subcategories.Count == 1)
            {
                SelectSubcategory(subcategories[0], updateCamera);
                return;
            }

            // The sub-tab last open in this tab, if this body still has it.
            var open = _lastSubcategory.TryGetValue(category, out var last) && subcategories.Contains(last) ? last : subcategories[0];

            foreach (var subcategory in subcategories)
            {
                var subcategoryInstance = Instantiate(_subcategoryPrefab, _subcategoryParent);
                subcategoryInstance.Populate(_selectedCategory, subcategory, subcategory.Name, subcategory.Icon, () => { SelectSubcategory(subcategory); });
                _subcategoryButtonInstances.Add(subcategoryInstance);
            }
            SelectSubcategory(open, updateCamera);
            UpdateButtons();
        }

        void SelectSubcategory(Categories categoryEnum, bool updateCamera = true)
        {
            var body = RecipeManager.Instance.CurrentRecipe.BodyDefinitionData;

            foreach (var category in _categories)
            {
                if (category.ExcludeFromBody.Contains(body)) continue;

                foreach (var subCategory in category.SubCategories)
                {
                    if (subCategory.ExcludeFromBody.Contains(body)) continue;
                    if (subCategory.Category != categoryEnum) continue;

                    SelectCategory(category, updateCamera);
                    SelectSubcategory(subCategory, updateCamera);
                    return;
                }
            }

            foreach (var category in _categories)
            {
                if (category.ExcludeFromBody.Contains(body)) continue;
                SelectCategory(category, updateCamera);
                return;
            }
        }

        void SelectSubcategory(SubcategorySO subcategory, bool updateCamera = true)
        {
            // Accessories: head and shoulders, where most of them are worn (hats, glasses, earrings, scarves, necklaces);
            // its Body position went out to the whole figure. Picking an item then frames where that one is worn.
            if (CharacterCreator.Instance != null && updateCamera && subcategory.Category == BlendShapeTranslationSO.Categories.Accesories && CameraManager.Instance != null)
                CameraManager.Instance.ShowHeadAndShoulders();
            else if (CharacterCreator.Instance != null && updateCamera)
                CharacterCreator.Instance.SetCamerasPosition(subcategory.CameraPosition);

            RememberScroll();
            _selectedSubcategory = subcategory;
            if (_selectedCategory != null)
                _lastSubcategory[_selectedCategory] = subcategory;
            UpdateButtons();

            ShowContent(subcategory);
            RestoreScroll(subcategory.Category);
        }

        // The open sub-tab's scroll, kept before another tab or sub-tab is shown.
        void RememberScroll()
        {
            // Not while the list is still being put in place: it isn't where the person left it.
            if (_selectedSubcategory == null || _restoreScroll != null) return;
            if (!_categoryInstances.TryGetValue(_selectedSubcategory.Category, out var content) || content == null) return;
            var scroll = content.ScrollView;
            if (scroll == null || scroll.content == null || !content.gameObject.activeInHierarchy) return;
            _scrollPositions[_selectedSubcategory.Category] = scroll.content.anchoredPosition;
        }

        // Put back where the list was, or at the top the first time. Shown again, a list rebuilds its layout (sorting, a body rebuild, the Hat style
        // box) over the next frames, which would move it from where it was put, so it is put back again after those.
        void RestoreScroll(Categories categoryEnum)
        {
            if (_restoreScroll != null)
            {
                StopCoroutine(_restoreScroll);
                _restoreScroll = null;
            }
            Vector2? position = _scrollPositions.TryGetValue(categoryEnum, out var left) ? left : null;
            if (!_categoryInstances.TryGetValue(categoryEnum, out var content) || content == null || content.ScrollView == null) return;
            ApplyScroll(content.ScrollView, position);
            if (isActiveAndEnabled)
                _restoreScroll = StartCoroutine(RestoreScrollLater(content.ScrollView, position));
        }

        IEnumerator RestoreScrollLater(UnityEngine.UI.ScrollRect scroll, Vector2? position)
        {
            for (int frame = 0; frame < 2; frame++)
            {
                yield return null;
                if (scroll == null || !scroll.isActiveAndEnabled) break;
                // The person has started scrolling: leave it to them.
                if (scroll.velocity.sqrMagnitude > 1f) break;
                ApplyScroll(scroll, position);
            }
            _restoreScroll = null;
        }

        static void ApplyScroll(UnityEngine.UI.ScrollRect scroll, Vector2? position)
        {
            if (scroll.content == null) return;
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            scroll.StopMovement();
            if (position.HasValue)
                scroll.content.anchoredPosition = position.Value;
            else
                scroll.verticalNormalizedPosition = 1f;
        }

        void ShowContent(SubcategorySO subcategory)
        {
            var categoryEnum = subcategory.Category;
            if (_categoryInstances.TryGetValue(categoryEnum, out var content))
            {
                ClearContent(content.transform);
                content.gameObject.SetActive(true);
            }
            else
            {
                ClearContent();
                content = Instantiate(subcategory.Prefab, _contentPanelParent);
                content.name = categoryEnum.ToString() + " Content";
                content.Category = categoryEnum;

                _categoryInstances.Add(categoryEnum, content);
            }
        }

        void UpdateButtons(CharacterRecipeSO c, DefinitionBaseSO d) => UpdateButtons();

        void UpdateButtons()
        {
            _categoryParent.gameObject.SetActive(_categoryButtonInstances.Count > 0);
            foreach(var categoryButton in _categoryButtonInstances)
                categoryButton.UpdateValues(_selectedCategory, _selectedSubcategory);

            _subcategoryParent.gameObject.SetActive(_subcategoryButtonInstances.Count > 0);
            foreach(var subcategoryButton in _subcategoryButtonInstances)
                subcategoryButton.UpdateValues(_selectedCategory, _selectedSubcategory);
        }

        // Keeping the shown panel active avoids an OnDisable/OnEnable cycle, which repopulates its paint panels.
        void ClearContent(Transform keep = null)
        {
            for (int i = _contentPanelParent.childCount - 1; i >= 0; i--)
            {
                var child = _contentPanelParent.GetChild(i);
                if (child != keep)
                    child.gameObject.SetActive(false);
            }
        }

        void RecipeManager_OnBodyDefinitionChanged(CharacterRecipeSO recipe)
        {
            var body = recipe.BodyDefinitionData;
            bool bodyChanged = body != _lastBody;
            _lastBody = body;

            foreach (var kvp in _categoryInstances)
                kvp.Value.Refresh();

            if (!bodyChanged)
            {
                UpdateButtons();
                return;
            }

            for (int i = _categoryParent.childCount - 1; i >= 0; i--)
                Destroy(_categoryParent.GetChild(i).gameObject);
            _categoryButtonInstances.Clear();
            foreach (var category in _categories)
            {
                if (category.ExcludeFromBody.Contains(body)) continue;
                var categoryInstance = Instantiate(_categoryPrefab, _categoryParent);
                categoryInstance.Populate(category, null, category.CategoryName, () => { SelectCategory(category); });
                _categoryButtonInstances.Add(categoryInstance);
            }

            UpdateButtons();

            if (_selectedSubcategory != null && _selectedSubcategory.ExcludeFromBody.Contains(body) == false)
                SelectSubcategory(_selectedSubcategory.Category, false);
            else if (_selectedCategory != null && _selectedCategory.ExcludeFromBody.Contains(body) == false)
                SelectCategory(_selectedCategory, false);
            else
                SelectSubcategory(Categories.Body, false);
        }

        private void RecipeManager_OnRecipeChanged(RecipeChange change)
        {
            if (change.Reason == RecipeChangeReason.BodyChanged)
                return;

            foreach (var kvp in _categoryInstances)
                if (!kvp.Value.IsStale)
                    kvp.Value.RefreshValues();
            UpdateButtons();
        }
    }
}
