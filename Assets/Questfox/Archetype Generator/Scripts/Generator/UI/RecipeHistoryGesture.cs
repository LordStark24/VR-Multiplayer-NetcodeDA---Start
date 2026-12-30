using UnityEngine;
using UnityEngine.EventSystems;

namespace QFS
{
    internal class RecipeHistoryGesture : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public void OnPointerDown(PointerEventData eventData) => RecipeHistory.Instance.BeginGesture();
        public void OnPointerUp(PointerEventData eventData) => RecipeHistory.Instance.EndGesture();
    }
}
