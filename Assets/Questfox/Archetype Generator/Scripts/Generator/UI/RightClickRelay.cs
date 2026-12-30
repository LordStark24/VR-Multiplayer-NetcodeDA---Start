using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace QFS
{
    internal class RightClickRelay : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        private const float ClickMoveThreshold = 12f;

        public Action OnRightClick;

        private bool _rightButtonDown;
        private Vector2 _rightButtonDownPosition;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Right)
                return;

            _rightButtonDown = true;
            _rightButtonDownPosition = eventData.position;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Right || !_rightButtonDown)
                return;

            _rightButtonDown = false;

            if (Vector2.Distance(_rightButtonDownPosition, eventData.position) <= ClickMoveThreshold)
                OnRightClick?.Invoke();
        }

        private void OnDisable() => _rightButtonDown = false;
    }
}
