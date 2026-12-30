using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UIBodyTypeSelectionButton : MonoBehaviour
    {
        [SerializeField] private Button _button;
        [SerializeField] private CanvasGroup _canvasGroup;
        [SerializeField] private Image _bodyTypeIcon;
        [SerializeField] private Image _selectedTypeIcon;
        [SerializeField] private GameObject _lockIcon;
        [SerializeField] private UITooltipTrigger _tooltipTrigger;
        [SerializeField] private TMP_Text _bodyTypeName;
        [SerializeField] private TMP_Text _selectedTypeName;
        [SerializeField] private GameObject _selectedMarker;
        
        [SerializeField] private GameObject _counterIcon;
        [SerializeField] private TMP_Text _counterText;
        
        private BodyDefinitionSO _bodySO;
        private bool Selected => RecipeManager.Instance.CurrentRecipe.BodyDefinitionData.UIName == _bodySO.UIName;
        private bool Locked => Selected == false
            && !RecipeManager.Instance.CurrentRecipe.IsArchetype
            && RecipeManager.Instance.CurrentRecipe.HasLoadedArchetype;
        
        private void OnEnable() => _button.onClick.AddListener(OnClick);
        private void OnDisable() => _button.onClick.RemoveListener(OnClick);
        
        public void Populate(BodyDefinitionSO bodySO)
        {
            _bodySO = bodySO;
            _bodyTypeName.text = bodySO.UIName;
            _selectedTypeName.text = bodySO.UIName;

            _bodyTypeIcon.sprite = bodySO.bodyIcon;
            _selectedTypeIcon.sprite = bodySO.bodyIcon;
        }

        public void UpdateValues(BodyDefinitionSO bodySO)
        {
            _selectedMarker.gameObject.SetActive(Selected);
            _canvasGroup.alpha = Locked ? 0.5f : 1f;
            _lockIcon.SetActive(Locked);
            _tooltipTrigger.enabled = Locked;
        }

        public void OnClick()
        {
            if (Selected)
                return;
            
            if (Locked)
                ModalWindow.Instance.Show(
                    $"This archetype is {RecipeManager.Instance.CurrentRecipe.BodyDefinitionData.UIName}-only",
                    $"Archetypes are created for a specific gender. Unload archetype and switch to {_bodySO.UIName}?", "Yes", "No",
                    () =>
                {
                    LoadingOverlay.Instance.RunBlocking(() =>
                    {
                        RecipeManager.Instance.DeselectArchetype();
                        RecipeManager.Instance.ChangeBodyType(_bodySO);
                    });
                });
            else
                LoadingOverlay.Instance.RunBlocking(() => RecipeManager.Instance.ChangeBodyType(_bodySO));
        }
    }
}
