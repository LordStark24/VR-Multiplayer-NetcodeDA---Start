using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    public class RecipeHistoryMovementButtons : LeftRightButtons
    {
        [SerializeField] private VersionHistoryPanel _versionHistoryPanel;

        protected override void OnLeftClicked() => _versionHistoryPanel.DecreaseIndex();
        protected override void OnRightClicked() => _versionHistoryPanel.IncreaseIndex();

        protected override void SubscribeToStateChanged() => _versionHistoryPanel.OnVersionHistorySizeChanged += UpdateButtonStates;
        protected override void UnsubscribeFromStateChanged() => _versionHistoryPanel.OnVersionHistorySizeChanged -= UpdateButtonStates;

        private void UpdateButtonStates(int selectedIdx, int count)
        {
            UpdateButtonStates(selectedIdx != 0, selectedIdx < count - 1);
        }

        protected override bool IsLeftHotkeyPressed()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Q);
#elif QFS_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null && keyboard.qKey.wasPressedThisFrame;
#else
            return false;
#endif
        }

        protected override bool IsRightHotkeyPressed()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.E);
#elif QFS_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null && keyboard.eKey.wasPressedThisFrame;
#else
            return false;
#endif
        }
    }
}
