using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace QFS
{
    internal class UITooltipTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private string _tooltipText;
        [SerializeField] private float HoverDelay = 0.5f;

        private Func<string> _dynamicText;
        private float _hoverTimer;
        private bool _hovering;
        private bool _showing;

        // > 0: a wider tooltip box for longer explanations. Solid: an opaque box (over rows of sliders).
        internal float MaxWidth;
        internal bool Solid;

        public void SetDynamicText(Func<string> provider) => _dynamicText = provider;
        internal string Text => _dynamicText != null ? _dynamicText() : _tooltipText;
        internal bool Showing => _showing;

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovering = true;
            _hoverTimer = 0f;
            _showing = false;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovering = false;
            _hoverTimer = 0f;
            if (_showing)
            {
                UITooltip.Instance?.Hide();
                _showing = false;
            }
        }

        private void Update()
        {
            if (!_hovering || _showing) return;
            _hoverTimer += Time.unscaledDeltaTime;
            if (_hoverTimer < HoverDelay) return;
            _showing = true;
            UITooltip.Instance?.Show(Text, MaxWidth, Solid);
        }

        private void OnDisable()
        {
            if (_showing)
            {
                UITooltip.Instance?.Hide();
                _showing = false;
            }
            _hovering = false;
        }
    }
}
