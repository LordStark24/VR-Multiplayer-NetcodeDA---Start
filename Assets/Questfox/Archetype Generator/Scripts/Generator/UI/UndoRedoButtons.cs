using UnityEngine;

namespace QFS
{
    public class UndoRedoButtons : LeftRightButtons
    {
        private RecipeHistory _history;
        protected override void OnLeftClicked() => RecipeHistory.Instance.Undo();
        protected override void OnRightClicked() => RecipeHistory.Instance.Redo();

        protected override void SubscribeToStateChanged()
        {
            _history = RecipeHistory.Instance;
            _history.OnUndoRedoChanged += UpdateButtonStates;
            UpdateButtonStates(_history.CanUndo(), _history.CanRedo());
        }

        protected override void UnsubscribeFromStateChanged()
        {
            if (!ReferenceEquals(_history, null))
                _history.OnUndoRedoChanged -= UpdateButtonStates;
        }

        // Ctrl+Z = undo, Ctrl+Shift+Z or Ctrl+Y = redo.
        protected override bool IsLeftHotkeyPressed()
        {
            ReadKeys(out bool ctrl, out bool shift, out bool z, out _);
            return ctrl && z && !shift;
        }

        protected override bool IsRightHotkeyPressed()
        {
            ReadKeys(out bool ctrl, out bool shift, out bool z, out bool y);
            return ctrl && ((z && shift) || (y && !z));
        }

        private static void ReadKeys(out bool ctrl, out bool shift, out bool z, out bool y)
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            z = Input.GetKeyDown(KeyCode.Z);
            y = Input.GetKeyDown(KeyCode.Y);
#elif QFS_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard == null)
            {
                ctrl = shift = z = y = false;
                return;
            }
            ctrl = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed || keyboard.leftCommandKey.isPressed || keyboard.rightCommandKey.isPressed;
            shift = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            z = keyboard.zKey.wasPressedThisFrame;
            y = keyboard.yKey.wasPressedThisFrame;
#else
            ctrl = shift = z = y = false;
#endif
        }
    }
}
