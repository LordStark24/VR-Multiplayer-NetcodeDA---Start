using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class ActiveArchetypePanel : MonoBehaviour
    {
        [SerializeField] private RawImage _thumbnail;
        [SerializeField] private TMP_Text _nameLabel;
        [SerializeField] private GameObject _closeButton;
        
        private RecipeSelectionPanel _recipeSelectionPanel;

        private void Start()
        {
            _recipeSelectionPanel = FindAnyObjectByType<RecipeSelectionPanel>();
            _recipeSelectionPanel.OnLoadedCharacter += OnLoadedCharacter;
            _recipeSelectionPanel.OnCreatedNewCharacter += OnLoadedCharacter;
            _recipeSelectionPanel.OnAppliedArchetypeToCharacter.AddListener(Refresh);
            RecipeManager.Instance.OnBodyDefinitionChanged += Refresh;
            RecipeManager.Instance.OnRecipeChanged += OnRecipeChanged;
            Refresh(null);
        }

        private void OnDestroy()
        {
            _recipeSelectionPanel.OnLoadedCharacter -= OnLoadedCharacter;
            _recipeSelectionPanel.OnCreatedNewCharacter -= OnLoadedCharacter;
            _recipeSelectionPanel.OnAppliedArchetypeToCharacter.RemoveListener(Refresh);
            RecipeManager.Instance.OnBodyDefinitionChanged -= Refresh;
            RecipeManager.Instance.OnRecipeChanged -= OnRecipeChanged;
        }

        // OnBodyDefinitionChanged only fires for an actual body change; a same-body recipe swap
        // (e.g. selecting a version-history entry) can still change which archetype it was loaded
        // from, so this needs its own refresh for the other reasons too.
        private void OnRecipeChanged(RecipeChange change)
        {
            if (change.Reason == RecipeChangeReason.BodyChanged) return;
            Refresh(change.CurrentRecipe);
        }

        private void OnLoadedCharacter(CharacterRecipeSO previousRecipe, CharacterRecipeSO recipe)
        {
            Refresh(recipe);
        }

        public void Refresh(CharacterRecipeSO recipe)
        {
            CharacterRecipeSO archetype;
            if (recipe == null || recipe.IsArchetype)
                archetype = recipe;
            else
                archetype = recipe.BaseArchetype;

            if 
            (
                archetype != null && 
                recipe.HasLoadedArchetype && 
                archetype.Id != DefinitionsManager.Instance.GetFirstDefaultArchetypesForBodyType(recipe.BodyDefinitionData).Id
            )
            {
                _thumbnail.texture = archetype.FaceTexture;
                _nameLabel.text = archetype.NameWithoutSuffix;
                Color color = _thumbnail.color;
                color.a = 1;
                _thumbnail.color = color;
                _closeButton.SetActive(true);
            }
            else 
            {
                Color color = _thumbnail.color;
                color.a = 0;
                _thumbnail.color = color;
                _nameLabel.text = "No archetype";
                _closeButton.SetActive(false);
            }
        }

        public void DeselectArchetype() 
        {
            RecipeManager.Instance.DeselectArchetype();
            Refresh(null);
        }
    }
}
