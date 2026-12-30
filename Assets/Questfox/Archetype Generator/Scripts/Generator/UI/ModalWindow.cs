using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace QFS
{
    internal class ModalWindow : MonoBehaviour
    {
        public static ModalWindow Instance;

        [SerializeField] private GameObject container;
        [SerializeField] private TMP_Text messageLabel;
        [SerializeField] private TMP_Text messageDescription;
        [SerializeField] private Button confirmButton;
        [SerializeField] private TMP_Text confirmButtonText;
        [SerializeField] private Button cancelButton;
        [SerializeField] private TMP_Text cancelButtonText;
        [SerializeField] private Button thirdButton;
        [SerializeField] private TMP_Text thirdButtonText;
        [SerializeField] private TMP_InputField inputField;

        // A question or message is up; keyboard shortcuts for the view behind it wait until it's answered.
        internal static bool IsShowing => Instance != null && Instance.container != null && Instance.container.activeInHierarchy;

        private UnityAction OnConfirmButtonClicked;
        private UnityAction OnCancelButtonClicked;
        private UnityAction OnThirdButtonClicked;

        private UnityAction<string> OnConfirmButtonWithInputFieldClicked;
        private UnityAction<string> OnCancelButtonWithInputFieldClicked;
        private UnityAction<string> OnThirdButtonWithInputFieldClicked;

        private void Awake()
        {
            #region Singleton Setup
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
            }
            else
            {
                Instance = this;
            }
            #endregion

            confirmButton.onClick.AddListener(ConfirmClicked);
            cancelButton.onClick.AddListener(CancelClicked);
            thirdButton.onClick.AddListener(ThirdClicked);
            inputField.onValueChanged.AddListener(OnInputFieldTextChanged);
        }

        private void OnDestroy()
        {
            confirmButton.onClick.RemoveListener(ConfirmClicked);
            cancelButton.onClick.RemoveListener(CancelClicked);
            thirdButton.onClick.RemoveListener(ThirdClicked);
            inputField.onValueChanged.RemoveListener(OnInputFieldTextChanged);
        }

        private void ConfirmClicked()
        {
            Answer(OnConfirmButtonClicked, OnConfirmButtonWithInputFieldClicked);
        }

        private void CancelClicked()
        {
            Answer(OnCancelButtonClicked, OnCancelButtonWithInputFieldClicked);
        }

        private void ThirdClicked()
        {
            Answer(OnThirdButtonClicked, OnThirdButtonWithInputFieldClicked);
        }

        // Both are passed in, not read here one after the other: the first may open the next question, whose answers
        // must not be called with this click.
        private void Answer(UnityAction onClicked, UnityAction<string> onClickedWithInputField)
        {
            container.SetActive(false);
            var text = inputField.text;
            onClicked?.Invoke();
            onClickedWithInputField?.Invoke(text);
        }

        private void OnInputFieldTextChanged(string text)
        {
            confirmButton.interactable = text.Length > 0;
        }

        public void Show(string message, string description, string confirmBtnText = null, string cancelBtnText = null, UnityAction onClickConfirm = null, UnityAction onClickCancel = null, string thirdBtnText = null, UnityAction onClickThird = null)
        {
            SetupWindowWithDescription(message, description, confirmBtnText, cancelBtnText, thirdBtnText);
            inputField.gameObject.SetActive(false);
            confirmButton.interactable = true;

            OnConfirmButtonClicked = onClickConfirm;
            OnConfirmButtonWithInputFieldClicked = null;
            OnCancelButtonClicked = onClickCancel;
            OnCancelButtonWithInputFieldClicked = null;
            OnThirdButtonClicked = onClickThird;
            OnThirdButtonWithInputFieldClicked = null;
        }

        public void ShowWithInputField(string message, string inputFieldText = null, string confirmBtnText = null, string cancelBtnText = null, UnityAction<string> onClickConfirm = null, UnityAction<string> onClickCancel = null, string thirdBtnText = null, UnityAction<string> onClickThird = null)
        {
            SetupWindow(message, confirmBtnText, cancelBtnText, thirdBtnText);
            inputField.gameObject.SetActive(true);
            if (inputFieldText != null)
                inputField.text = inputFieldText;

            confirmButton.interactable = inputField.text.Length > 0;

            OnConfirmButtonClicked = null;
            OnConfirmButtonWithInputFieldClicked = onClickConfirm;

            OnCancelButtonClicked = null;
            OnCancelButtonWithInputFieldClicked = onClickCancel;

            OnThirdButtonClicked = null;
            OnThirdButtonWithInputFieldClicked = onClickThird;
        }

        private void SetupWindow(string message, string confirmBtnText = null, string cancelBtnText = null, string thirdBtnText = null)
        {
            SetupWindowWithDescription(message, "", confirmBtnText, cancelBtnText, thirdBtnText);
        }

        private void SetupWindowWithDescription(string message, string description = null, string confirmBtnText = null, string cancelBtnText = null, string thirdBtnText = null)
        {
            messageLabel.text = message;
            messageDescription.text = description ?? "";
            container.SetActive(true);

            // Without a button nothing could close the window.
            if (string.IsNullOrEmpty(confirmBtnText) && string.IsNullOrEmpty(cancelBtnText) && string.IsNullOrEmpty(thirdBtnText))
                confirmBtnText = "OK";

            confirmButton.gameObject.SetActive(confirmBtnText != null && confirmBtnText.Length > 0);
            if (confirmBtnText != null && confirmBtnText.Length > 0)
                confirmButtonText.text = confirmBtnText;

            cancelButton.gameObject.SetActive(cancelBtnText != null && cancelBtnText.Length > 0);
            if (cancelBtnText != null && cancelBtnText.Length > 0)
                cancelButtonText.text = cancelBtnText;

            thirdButton.gameObject.SetActive(thirdBtnText != null && thirdBtnText.Length > 0);
            if (thirdBtnText != null && thirdBtnText.Length > 0)
                thirdButtonText.text = thirdBtnText;
        }
    }
}
