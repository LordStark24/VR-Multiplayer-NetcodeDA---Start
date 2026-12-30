using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace QFS
{
    internal class SliderDragGesture : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public Action OnDragBegin;
        public Action OnDragEnd;

        public void OnPointerDown(PointerEventData eventData) => OnDragBegin?.Invoke();
        public void OnPointerUp(PointerEventData eventData) => OnDragEnd?.Invoke();
    }
}
