using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UINameModal : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI _titleLabel;
        [SerializeField] private TMP_InputField _nameInput;
        [SerializeField] private TextMeshProUGUI _warningLabel;
        [SerializeField] private Button _confirmButton;
        [SerializeField] private Button _overwriteButton;
        [SerializeField] private Button _cancelButton;
        [SerializeField] private GameObject _blocker;

        private Action<string> _onConfirm;
        private Action<string> _onOverwrite;
        private Func<string, bool> _nameConflictCheck;

        private bool _listenersRegistered;

        private void EnsureListeners()
        {
            if (_listenersRegistered) return;
            _listenersRegistered = true;
            _confirmButton.onClick.AddListener(OnConfirmClicked);
            _overwriteButton.onClick.AddListener(OnOverwriteClicked);
            _cancelButton.onClick.AddListener(Close);
            _nameInput.onValueChanged.AddListener(OnNameChanged);
        }

        private void OnDestroy()
        {
            if (!_listenersRegistered) return;
            _confirmButton.onClick.RemoveListener(OnConfirmClicked);
            _overwriteButton.onClick.RemoveListener(OnOverwriteClicked);
            _cancelButton.onClick.RemoveListener(Close);
            _nameInput.onValueChanged.RemoveListener(OnNameChanged);
        }

        public void Show(string title, string initialName, Func<string, bool> nameConflictCheck, Action<string> onConfirm, Action<string> onOverwrite)
        {
            EnsureListeners();
            _titleLabel.text = title;
            _nameInput.SetTextWithoutNotify(initialName);
            _nameConflictCheck = nameConflictCheck;
            _onConfirm = onConfirm;
            _onOverwrite = onOverwrite;

            _warningLabel.enabled = false;
            _overwriteButton.gameObject.SetActive(false);
            _confirmButton.interactable = !string.IsNullOrWhiteSpace(initialName);

            gameObject.SetActive(true);
            _blocker.SetActive(true);
            _nameInput.Select();
            _nameInput.ActivateInputField();
        }

        public void Close()
        {
            _onConfirm = null;
            _onOverwrite = null;
            _nameConflictCheck = null;
            gameObject.SetActive(false);
            _blocker.SetActive(false);
        }

        private void OnNameChanged(string text)
        {
            var trimmed = text.Trim();
            var isEmpty = string.IsNullOrWhiteSpace(trimmed);
            var hasConflict = !isEmpty && _nameConflictCheck != null && _nameConflictCheck(trimmed);

            _warningLabel.enabled = hasConflict;
            _overwriteButton.gameObject.SetActive(hasConflict);
            _confirmButton.interactable = !isEmpty && !hasConflict;
        }

        private void OnConfirmClicked()
        {
            var trimmed = _nameInput.text.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) return;
            var callback = _onConfirm;
            Close();
            callback?.Invoke(trimmed);
        }

        private void OnOverwriteClicked()
        {
            var trimmed = _nameInput.text.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) return;
            var callback = _onOverwrite;
            Close();
            callback?.Invoke(trimmed);
        }

        private void Update()
        {
            if (!gameObject.activeSelf) return;

            bool enterPressed = false;
            bool escapePressed = false;

#if ENABLE_LEGACY_INPUT_MANAGER
            enterPressed =
                Input.GetKeyDown(KeyCode.Return) ||
                Input.GetKeyDown(KeyCode.KeypadEnter);

            escapePressed = Input.GetKeyDown(KeyCode.Escape);
#elif QFS_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;

            if (keyboard == null)
                return;

            enterPressed =
                keyboard.enterKey.wasPressedThisFrame ||
                keyboard.numpadEnterKey.wasPressedThisFrame;

            escapePressed = keyboard.escapeKey.wasPressedThisFrame;
#endif

            if (enterPressed)
            {
                if (_confirmButton.interactable)
                    OnConfirmClicked();
                else if (_overwriteButton.gameObject.activeSelf)
                    OnOverwriteClicked();
            }

            if (escapePressed)
                Close();
        }
    }
}
