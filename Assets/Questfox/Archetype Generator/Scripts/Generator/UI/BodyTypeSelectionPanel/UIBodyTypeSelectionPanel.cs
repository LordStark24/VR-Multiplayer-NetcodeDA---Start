using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal class UIBodyTypeSelectionPanel : MonoBehaviour
    {
        [SerializeField] private UIBodyTypeSelectionButton _buttonPrefab;
        [SerializeField] private Transform _parent;

        private List<UIBodyTypeSelectionButton> _buttonInstances = new();
        private RecipeSelectionPanel _recipeSelectionPanel;

        private void OnEnable() => RecipeManager.Instance.OnBodyDefinitionChanged += OnBodyDefinitionChanged;
        private void OnDisable() => RecipeManager.Instance.OnBodyDefinitionChanged -= OnBodyDefinitionChanged;

        private void Start()
        {
            _recipeSelectionPanel = FindAnyObjectByType<RecipeSelectionPanel>();
            _recipeSelectionPanel.OnEnterArchetypeDesigner.AddListener(OnEnterArchetypeDesigner);
            _recipeSelectionPanel.OnExitArchetypeDesigner.AddListener(OnExitArchetypeDesigner);
            CreateButtonInstances();
        }

        private void OnDestroy()
        {
            _recipeSelectionPanel.OnEnterArchetypeDesigner.RemoveListener(OnEnterArchetypeDesigner);
            _recipeSelectionPanel.OnExitArchetypeDesigner.RemoveListener(OnExitArchetypeDesigner);
        }

        private void OnEnterArchetypeDesigner(string recipeName)
        {
            CreateButtonInstances();
            var body = _recipeSelectionPanel.LastRecipeOnArchetypeDesigner != null
                ? _recipeSelectionPanel.LastRecipeOnArchetypeDesigner.BodyDefinitionData
                : RecipeManager.Instance.CurrentRecipe.BodyDefinitionData;
            UpdateButtonInstances(body);
        }

        private void OnExitArchetypeDesigner(string recipeName)
        {
            CreateButtonInstances();
            UpdateButtonInstances(_recipeSelectionPanel.LastRecipeOnCharacterDesigner.BodyDefinitionData);
        }

        private void OnBodyDefinitionChanged(CharacterRecipeSO recipe)
        {
            CreateButtonInstances();
            UpdateButtonInstances(RecipeManager.Instance.CurrentRecipe.BodyDefinitionData);
        }

        private void CreateButtonInstances()
        {
            if (RecipeManager.Instance.CurrentRecipe == null) return;

            for (int i = _parent.childCount - 1; i >= 0; i--)
                Destroy(_parent.GetChild(i).gameObject);
            _buttonInstances.Clear();

            var bodySOs = DefinitionsManager.Instance.GetAllBodySO();

            foreach (var bodySO in bodySOs)
            {
                var buttonInstance = Instantiate(_buttonPrefab, _parent);
                buttonInstance.Populate(bodySO);
                _buttonInstances.Add(buttonInstance);
            }
        }

        private void UpdateButtonInstances(BodyDefinitionSO selectedBodySO)
        {
            foreach (var buttonInstance in _buttonInstances)
                buttonInstance.UpdateValues(selectedBodySO);
        }
    }
}
