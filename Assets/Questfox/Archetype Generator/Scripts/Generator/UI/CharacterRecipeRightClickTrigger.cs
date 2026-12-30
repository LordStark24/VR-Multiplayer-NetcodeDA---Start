using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class CharacterRecipeRightClickTrigger : RightClickTrigger
    {
        [SerializeField] private GeneratorManager _generator;

        // True for a cell in the archetype designer's multi-candidate preview grid — each cell there
        // holds a concrete rolled NPC (ActiveRecipe.IsArchetype is always false), not the archetype
        // itself, so IsArchetype can't tell these two modes apart. Set by CharacterRenderTextureInstance.
        private bool _isArchetypeCandidateGrid;

        // The image showing this generator's camera, to tell whether a click landed on the character's head.
        private RawImage _view;

        public void SetGenerator(GeneratorManager generator) => _generator = generator;
        public void SetIsArchetypeCandidateGrid(bool value) => _isArchetypeCandidateGrid = value;
        public void SetView(RawImage view) => _view = view;

        // The creator's single character view (not a cell of the archetype designer's grid), for opening the hat
        // panel without a right-click.
        internal static bool TryCharacterView(out GeneratorManager generator, out RawImage view)
        {
            foreach (var trigger in UnityFind.All<CharacterRecipeRightClickTrigger>())
            {
                if (trigger._isArchetypeCandidateGrid || trigger._generator == null || trigger._view == null || !trigger._view.isActiveAndEnabled) continue;
                generator = trigger._generator;
                view = trigger._view;
                return true;
            }
            generator = null;
            view = null;
            return false;
        }

        protected override List<MenuOption> GetMenuOptions()
        {
            var options = new List<MenuOption>();
            if (_generator == null || _generator.ActiveRecipe == null)
                return options;

            // A right-click on the head (or the hat) in the character view: the floating hat panel. Greyed out without
            // a hat, so the option is still found.
            var recipe = RecipeManager.Instance != null ? RecipeManager.Instance.CurrentRecipe : null;
            if (!_isArchetypeCandidateGrid && recipe != null && !recipe.IsArchetype && HatStyleFloatingPanel.IsOnHead(_generator, _view, MenuScreenPosition))
            {
                bool hasHat = HatStyleFloatingPanel.WearsHat(recipe);
                var generator = _generator;
                var view = _view;
                options.Add(new MenuOption(hasHat ? "Adjust hat" : "Adjust hat (wear a hat first)", () => HatStyleFloatingPanel.Open(generator, view), hasHat));
            }

            if (_isArchetypeCandidateGrid)
                options.Add(new MenuOption("Save As...", _generator.SaveActiveRecipeWithPrompt));
            else
                options.Add(new MenuOption("Save as Archetype", _generator.SaveActiveRecipeAsArchetypeWithPrompt));

            return options;
        }
    }
}
