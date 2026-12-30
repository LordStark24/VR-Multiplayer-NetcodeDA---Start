using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class PopupPanel : MonoBehaviour
    {
        [SerializeField] private GameObject _activator;
        [SerializeField] private Button[] _closeButtons;

        public void Open()
        {
            _activator.SetActive(true);
            Populate();
        }

        public void Close() => _activator.SetActive(false);

        protected virtual void Start()
        {
            foreach(var button in _closeButtons)
                button.onClick.AddListener(Close);
        }

        protected virtual void Populate() { }
    }
}
