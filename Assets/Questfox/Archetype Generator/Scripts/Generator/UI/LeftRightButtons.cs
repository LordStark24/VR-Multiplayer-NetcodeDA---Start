using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace QFS
{
    // Generic left/right button pair with an enabled/disabled visual state for each side (e.g.
    public abstract class LeftRightButtons : MonoBehaviour
    {
        // FormerlySerializedAs preserves existing Inspector wiring on UndoRedoButtons, whose fields
        // (originally _undoBtn/_undoCanvas/_redoBtn/_redoCanvas) moved here.
        [SerializeField, FormerlySerializedAs("_undoBtn")] private Button _leftButton;
        [SerializeField, FormerlySerializedAs("_undoCanvas")] private CanvasGroup _leftCanvas;
        [SerializeField, FormerlySerializedAs("_redoBtn")] private Button _rightButton;
        [SerializeField, FormerlySerializedAs("_redoCanvas")] private CanvasGroup _rightCanvas;

        protected virtual void Start()
        {
            _leftButton.onClick.AddListener(OnLeftClicked);
            _rightButton.onClick.AddListener(OnRightClicked);
            SubscribeToStateChanged();
        }

        protected virtual void OnDestroy() => UnsubscribeFromStateChanged();

        protected virtual void Update()
        {
            if (IsInputFieldFocused()) return;

            if (IsLeftHotkeyPressed()) OnLeftClicked();
            if (IsRightHotkeyPressed()) OnRightClicked();
        }

        protected abstract void OnLeftClicked();
        protected abstract void OnRightClicked();

        // Wire whatever event drives this pair's enabled state, and push its current value through
        // UpdateButtonStates once immediately.
        protected abstract void SubscribeToStateChanged();
        protected abstract void UnsubscribeFromStateChanged();

        // No hotkey by default - override either/both to give this pair a keyboard shortcut.
        protected virtual bool IsLeftHotkeyPressed() => false;
        protected virtual bool IsRightHotkeyPressed() => false;

        protected void UpdateButtonStates(bool canLeft, bool canRight)
        {
            _leftCanvas.alpha = canLeft ? 1 : 0.5f;
            _rightCanvas.alpha = canRight ? 1 : 0.5f;
        }

        protected static bool IsInputFieldFocused()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.GetComponent<TMP_InputField>() != null;
        }
    }
}
