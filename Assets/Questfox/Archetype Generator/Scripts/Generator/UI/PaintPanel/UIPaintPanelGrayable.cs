using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal abstract class UIPaintPanelGrayable : UIPaintPanel
    {
        [SerializeField] private Vector2 _customColorPanelOffset;
        [SerializeField] private BlendShapeTranslationSO.Categories _category;

        [Header("Graying Out")]
        [SerializeField] private CanvasGroup _canvasGroup;
        [SerializeField] private GraphicRaycaster _graphicRaycaster;
        protected RecipeManager SubscribedManager { get; private set; }

        protected virtual void OnEnable()
        {
            SubscribedManager = RecipeManager.Instance;
            SubscribedManager.OnBodyDefinitionChanged += UpdateGrayedOut;
            SubscribedManager.OnRecipeChanged += OnRecipeValuesChanged;
            UpdateGrayedOut(SubscribedManager.CurrentRecipe);
        }

        protected virtual void OnDisable()
        {
            if (!ReferenceEquals(SubscribedManager, null))
            {
                SubscribedManager.OnBodyDefinitionChanged -= UpdateGrayedOut;
                SubscribedManager.OnRecipeChanged -= OnRecipeValuesChanged;
            }
            SubscribedManager = null;
        }

        protected override UIColorPalleteButton AddOption(Palette palette, ColorPaletteSO savedColorPalette)
        {
            return AddOptionInstance(palette, savedColorPalette, _customColorPanelOffset);
        }
        
        private void OnRecipeValuesChanged(RecipeChange change)
        {
            if (change.Reason == RecipeChangeReason.BodyChanged) return;
            UpdateGrayedOut(change.CurrentRecipe);
        }

        private void UpdateGrayedOut(CharacterRecipeSO recipe)
        {
            bool value = recipe.GetOverride(_category, true);
            _canvasGroup.alpha = value ? 1 : 0.5f;
            _graphicRaycaster.enabled = value;
        }
    }
}
