/*
using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UIDefinitionCategoryButtonHandler : MonoBehaviour
    {
        [SerializeField] private DefinitionModelType _contextDefinitionModelType;

        private Button _button;

        #region Unity Events

        private void Awake()
        {
            _button = GetComponent<Button>();   
        }

        private void OnEnable()
        {
            _button.onClick.AddListener(OnButtonClicked);
        }

        private void OnDisable()
        {
            if (_button != null)
                _button.onClick.RemoveListener(OnButtonClicked);
        }

        #endregion

        #region Event Handlers

        private void OnButtonClicked()
        {
            UIManager.Instance.OnCategoryClicked(_contextDefinitionModelType);
        }

        #endregion
    }
}
*/
