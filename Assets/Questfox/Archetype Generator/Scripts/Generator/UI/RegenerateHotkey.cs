using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    // Space presses the button this sits on (the archetype view's Re-generate button, the character view's Randomize
    // button), whatever was clicked last. Without it Space only worked through uGUI's Submit, which presses the
    // last-clicked Selectable: after a click on an item tile, Space re-pressed the tile and nothing visible happened.
    // On the button itself, it is live only while the button shows, and it does exactly what a click does. The two
    // views switch their roots on and off together, so only one of them is live at a time.
    // Space is also one of uGUI's Submit keys, and Submit presses whatever Selectable was clicked last (a count arrow,
    // a tab, a toggle), so on a Space this drops that selection first and the last-clicked control stays quiet. It has
    // to happen before the EventSystem sends Submit, and Unity runs the EventSystem very early (order -1000), so this
    // runs earlier still. A text field being typed in keeps its selection and gets the space. A modal window holds the
    // regenerate back; the control behind it stays quiet too.
    [DefaultExecutionOrder(-1100)]
    [RequireComponent(typeof(Button))]
    internal class RegenerateHotkey : MonoBehaviour
    {
        private Button _button;
        private GameObject _selectedByClick;

        private void Awake() => _button = GetComponent<Button>();

        private void OnDisable() => _selectedByClick = null;

        private void Update()
        {
            if (IsHotkeyPressed()) OnSpace();
        }

        // What a Space does. Kept apart from the key check so a scripted check can send one (batch mode has no keyboard).
        internal bool OnSpace()
        {
            if (IsTyping()) return false;
            var eventSystem = EventSystem.current;
            if (eventSystem != null) eventSystem.SetSelectedGameObject(null);
            return Press();
        }

        internal bool Press()
        {
            if (!_button.IsInteractable() || ModalWindow.IsShowing) return false;

            var eventSystem = EventSystem.current;
            _button.onClick.Invoke();

            // The click can select something itself (a randomize re-selects the open category's tab). Held back until
            // the EventSystem has run this frame, or its Submit would press that on the same Space.
            if (eventSystem != null && eventSystem.currentSelectedGameObject != null)
            {
                _selectedByClick = eventSystem.currentSelectedGameObject;
                eventSystem.SetSelectedGameObject(null);
            }
            return true;
        }

        private void LateUpdate()
        {
            if (_selectedByClick == null) return;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(_selectedByClick);
            _selectedByClick = null;
        }

        private static bool IsHotkeyPressed()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Space);
#elif QFS_INPUT_SYSTEM
            // Keyboard.current is null on devices without a keyboard (touch-only, gamepad-only).
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null && keyboard.spaceKey.wasPressedThisFrame;
#else
            return false;
#endif
        }

        // A space typed into a text field (a save name, the preview count) stays a space. A field that was only
        // clicked before, and is no longer being edited, doesn't hold Space back.
        private static bool IsTyping()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == null) return false;
            if (selected.TryGetComponent(out TMP_InputField tmpField) && tmpField.isFocused) return true;
            return selected.TryGetComponent(out InputField field) && field.isFocused;
        }
    }
}
