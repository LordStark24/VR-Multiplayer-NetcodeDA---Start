using System;
using TMPro;
using UnityEngine;

namespace QFS
{
    internal class UIBlendshapeSearch : MonoBehaviour
    {
        [SerializeField] private TMP_InputField _searchField;

        public event Action<string> OnSearchChanged;

        private void OnEnable()
        {
            _searchField.onValueChanged.AddListener(OnTextChanged);
        }

        private void OnDisable()
        {
            _searchField.onValueChanged.RemoveListener(OnTextChanged);
        }

        private void OnTextChanged(string text) => OnSearchChanged?.Invoke(text);
    }
}
