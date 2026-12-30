/*
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class AnimationTestClipRow : MonoBehaviour
    {
        [SerializeField] private Toggle _checkbox;
        [SerializeField] private Button _nameButton;
        [SerializeField] private TextMeshProUGUI _nameText;
        [SerializeField] private Image _progressFill;

        private int _index;
        private AnimationTestPanel _panel;

        public void Setup(int index, string clipName, bool enabled, AnimationTestPanel panel)
        {
            _index = index;
            _panel = panel;
            _nameText.text = clipName;
            _checkbox.SetIsOnWithoutNotify(enabled);
            _progressFill.fillAmount = 0f;
            _progressFill.enabled = false;

            _checkbox.onValueChanged.AddListener(OnCheckboxChanged);
            _nameButton.onClick.AddListener(OnNameClicked);
        }

        public void SetCheckbox(bool value) => _checkbox.SetIsOnWithoutNotify(value);

        public void SetCheckboxVisible(bool visible) => _checkbox.gameObject.SetActive(visible);

        public void SetProgress(float normalized) => _progressFill.fillAmount = normalized;

        public void SetCurrent(bool isCurrent)
        {
            _progressFill.enabled = isCurrent;
            if (!isCurrent) _progressFill.fillAmount = 0f;
        }

        private void OnCheckboxChanged(bool value) => _panel.OnClipCheckboxChanged(_index, value);

        private void OnNameClicked() => _panel.OnClipNameClicked(_index);

        private void OnDestroy()
        {
            _checkbox.onValueChanged.RemoveListener(OnCheckboxChanged);
            _nameButton.onClick.RemoveListener(OnNameClicked);
        }
    }
}
*/
