/*
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal class UIBodyBSCategory : MonoBehaviour
    {
        [SerializeField] private UIHeightControlSliderHandler _heightControlItemPrefab;
        [SerializeField] private Transform _parent;
        
        private DefinitionBaseSO _bodyDefinition => RecipeManager.Instance.CurrentRecipe.BodyDefinitionData;
        
        public void ChangeSkinColorButton()
        {
            UIManager.Instance.OnPaintClicked(_bodyDefinition, null);
        }

        private void Start()
        {
            foreach (HeightControlSectionEnum value in Enum.GetValues(typeof(HeightControlSectionEnum)))
            {
                var heightControlInstance = Instantiate(_heightControlItemPrefab, _parent);
                heightControlInstance.Populate(value);
            }
        }
    }
}
*/
