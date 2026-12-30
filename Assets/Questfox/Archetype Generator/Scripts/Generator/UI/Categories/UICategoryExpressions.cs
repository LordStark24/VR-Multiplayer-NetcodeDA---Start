using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UICategoryExpressions : UICategoryBase
    {
        [Header("Expressions")]
        [SerializeField] private UI_ExpressionBlendSpace2D _expressionBlendSpace2D;
        [SerializeField] private Toggle _idleVariationToggle;

        private bool _idleOverrideActiveInPanel;

        protected override void Start()
        {
            base.Start();
            RecipeManager.Instance.OnExpressionChanged += OnExpressionChanged;
            RecipeManager.Instance.OnExpressionPreview += OnManualExpressionInteraction;
            RecipeManager.Instance.OnMouthOpenChanged += OnMouthOpenChanged;
            SyncBlendSpace();

            if (_idleVariationToggle != null)
            {
                _idleVariationToggle.SetIsOnWithoutNotify(false);
                _idleVariationToggle.onValueChanged.AddListener(OnIdleVariationToggleChanged);
                CharacterCreator.Instance?.IdleExpressionVariationToggleActive(false);
            }
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (RecipeManager.Instance != null)
            {
                RecipeManager.Instance.OnExpressionChanged -= OnExpressionChanged;
                RecipeManager.Instance.OnExpressionPreview -= OnManualExpressionInteraction;
                RecipeManager.Instance.OnMouthOpenChanged -= OnMouthOpenChanged;
            }

            if (_idleVariationToggle != null)
                _idleVariationToggle.onValueChanged.RemoveListener(OnIdleVariationToggleChanged);
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            if (_idleVariationToggle != null)
            {
                _idleOverrideActiveInPanel = false;
                CharacterCreator.Instance?.IdleExpressionVariationToggleActive(false);
                // Undo whatever drift the wander left the face at, snapping back to the red dot.
                CharacterCreator.Instance?.SnapExpressionToCurrentPoint();
            }
        }

        private void OnDisable()
        {
            if (_idleVariationToggle != null)
                CharacterCreator.Instance?.IdleExpressionVariationToggleActive(_idleVariationToggle.isOn);
        }

        private void OnIdleVariationToggleChanged(bool active)
        {
            _idleOverrideActiveInPanel = active;
            CharacterCreator.Instance?.IdleExpressionVariationToggleActive(active);
        }

        private void OnManualExpressionInteraction(Vector2 position)
        {
            if (!_idleOverrideActiveInPanel) return;

            _idleOverrideActiveInPanel = false;
            CharacterCreator.Instance?.IdleExpressionVariationToggleActive(false);
        }

        // Ignores the event's own (position, radius): for a non-archetype recipe those are now just the
        // freshly-rolled dot + 0, not the square — re-deriving from IsArchetype is what's actually correct.
        private void OnExpressionChanged(CharacterRecipeSO recipe, Vector2 position, float radius)
        {
            SyncBlendSpace();
        }

        private void OnMouthOpenChanged(CharacterRecipeSO recipe, float value, float radius)
        {
            SyncBlendSpace();
        }

        public override void RefreshValues()
        {
            base.RefreshValues();
            SyncBlendSpace();
        }

        // Archetypes store the square directly on the recipe; NPCs show the session-wide square instead
        // (their own recipe only ever holds a fixed dot at radius 0 — see RecipeManager.SetExpression).
        private void SyncBlendSpace()
        {
            var recipe = RecipeManager.Instance?.CurrentRecipe;
            if (recipe == null) return;

            if (recipe.IsArchetype)
                _expressionBlendSpace2D?.Sync(recipe.ExpressionPosition, recipe.ExpressionRadius, recipe.MouthOpen);
            else
                _expressionBlendSpace2D?.Sync(RecipeManager.Instance.SessionExpressionPosition, RecipeManager.Instance.SessionExpressionRadius, RecipeManager.Instance.SessionMouthOpenValue);
        }

        public override void Randomize()
        {
            _expressionBlendSpace2D?.RandomizeExpressions();
        }
    }
}
