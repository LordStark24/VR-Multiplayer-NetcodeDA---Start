using UnityEngine;
using UnityEngine.EventSystems;

namespace QFS
{
    // Smoothly fades a CanvasGroup's alpha towards _hoverAlpha while the mouse is over it, and
    // back towards _idleAlpha once it isn't, both at _fadeSpeed (alpha units per second).
    internal class UICanvasGroupHoverFade : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private CanvasGroup _canvasGroup;
        [SerializeField] private float _idleAlpha = 0.5f;
        [SerializeField] private float _hoverAlpha = 1f;
        [SerializeField] private float _fadeSpeed = 5f;

        private bool _hovering;

        public void OnPointerEnter(PointerEventData eventData) => _hovering = true;
        public void OnPointerExit(PointerEventData eventData) => _hovering = false;

        private void OnDisable() => _hovering = false;

        private void Update()
        {
            if (_canvasGroup == null) return;

            float target = _hovering ? _hoverAlpha : _idleAlpha;
            _canvasGroup.alpha = Mathf.MoveTowards(_canvasGroup.alpha, target, _fadeSpeed * Time.unscaledDeltaTime);
        }
    }
}
