using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    [AddComponentMenu("UI/Multi Graphics Toggle")]
    internal class MultiGraphicsToggle : MonoBehaviour
    {
        [SerializeField] private Toggle _toggle;
        [SerializeField] private List<Graphic> _graphics = new();

        private bool _lastKnownState;

        private void OnEnable()
        {
            if (_toggle == null) return;
            _toggle.onValueChanged.AddListener(OnToggleChanged);
            _lastKnownState = _toggle.isOn;
            SyncGraphics(_lastKnownState, instant: true);
        }

        private void OnDisable()
        {
            if (_toggle != null)
                _toggle.onValueChanged.RemoveListener(OnToggleChanged);
        }

        // Catches SetIsOnWithoutNotify, which skips onValueChanged.
        private void LateUpdate()
        {
            if (_toggle == null) return;
            bool current = _toggle.isOn;
            if (current == _lastKnownState) return;
            _lastKnownState = current;
            SyncGraphics(current, instant: false);
        }

        private void OnToggleChanged(bool value)
        {
            _lastKnownState = value;
            SyncGraphics(value, _toggle.toggleTransition == Toggle.ToggleTransition.None);
        }

        private void SyncGraphics(bool isOn, bool instant)
        {
            float target = isOn ? 1f : 0f;
            foreach (var g in _graphics)
            {
                if (g == null) continue;
                g.CrossFadeAlpha(target, instant ? 0f : 0.1f, ignoreTimeScale: true);
            }
        }
    }
}
