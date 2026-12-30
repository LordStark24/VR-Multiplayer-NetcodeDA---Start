using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    [Serializable]
    internal class RangedFloatEvent : UnityEvent<RangedFloat> { }

    [Serializable]
    internal class FloatEvent : UnityEvent<float> { }

    internal class RangedSlider : Selectable, IPointerDownHandler, IDragHandler
    {
        [Header("References")]
        public RectTransform HandleMin;
        public RectTransform HandleMax;
        public RectTransform Fill;
        public RectTransform Track;

        public TMP_Text MinTxt;
        public TMP_Text MaxTxt;

        [Header("Range")]
        public RangedFloat Limits = (0f, 1f);
        // When true, Limits.Max renders/drags on the left and Limits.Min on the right.
        public bool Invert;

        [Header("Current Values")]
        public RangedFloat Value = (0.25f, 0.75f);

        [Header("Events")]
        public RangedFloatEvent OnValueChanged;
        public FloatEvent OnDragValue;

        public float HeldValue { get; private set; }

        private enum DragTarget
        {
            None,
            Min,
            Max
        }

        private DragTarget _dragging;

        private Camera _uiCamera;

        protected override void Awake()
        {
            base.Awake();

            Canvas canvas = GetComponentInParent<Canvas>();

            if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                _uiCamera = canvas.worldCamera;

            RefreshVisuals();
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);

            float mouseNormalized = GetNormalizedMousePosition(eventData);

            float distToMin = Mathf.Abs(mouseNormalized - NormalizedMin);
            float distToMax = Mathf.Abs(mouseNormalized - NormalizedMax);

            _dragging = distToMin <= distToMax
                ? DragTarget.Min
                : DragTarget.Max;

            UpdateDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            UpdateDrag(eventData);
        }

        public override void OnPointerUp(PointerEventData eventData)
        {
            base.OnPointerUp(eventData);
            OnValueChanged?.Invoke(Value);
        }

        public void SetValue(RangedFloat value)
        {
            float min = Mathf.Clamp(value.Min, Limits.Min, Limits.Max);
            float max = Mathf.Clamp(value.Max, Limits.Min, Limits.Max);

            if (min > max)
                (min, max) = (max, min);

            Value.Min = min;
            Value.Max = max;

            RefreshVisuals();
        }

        private void UpdateDrag(PointerEventData eventData)
        {
            float normalized = Mathf.Clamp01(GetNormalizedMousePosition(eventData));
            float value = Mathf.Lerp(Limits.Min, Limits.Max, ApplyInvert(normalized));

            HeldValue = value;

            switch (_dragging)
            {
                case DragTarget.Min:
                    Value.Min = value;
                    if (Value.Min > Value.Max)
                    {
                        (Value.Min, Value.Max) = (Value.Max, Value.Min);
                        _dragging = DragTarget.Max;
                    }
                    break;

                case DragTarget.Max:
                    Value.Max = value;
                    if (Value.Max < Value.Min)
                    {
                        (Value.Min, Value.Max) = (Value.Max, Value.Min);
                        _dragging = DragTarget.Min;
                    }
                    break;
            }

            RefreshVisuals();
            OnDragValue?.Invoke(HeldValue);
        }

        private float GetNormalizedMousePosition(PointerEventData eventData)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                Track,
                eventData.position,
                _uiCamera,
                out Vector2 localPoint);

            float width = Track.rect.width;

            return Mathf.InverseLerp(
                -width * Track.pivot.x,
                width * (1f - Track.pivot.x),
                localPoint.x);
        }

        // Screen-space normalized position (0 = left edge of Track, 1 = right edge) for each handle.
        // When Invert is on, this is flipped so Limits.Max renders on the left.
        private float NormalizedMin =>
            ApplyInvert(Mathf.InverseLerp(Limits.Min, Limits.Max, Value.Min));

        private float NormalizedMax =>
            ApplyInvert(Mathf.InverseLerp(Limits.Min, Limits.Max, Value.Max));

        private float ApplyInvert(float normalized) => Invert ? 1f - normalized : normalized;

        private void RefreshVisuals()
        {
            float min = NormalizedMin;
            float max = NormalizedMax;

            float handleScaleX = Invert ? -1f : 1f;

            if (HandleMin != null)
            {
                HandleMin.anchorMin = new Vector2(min, 0.5f);
                HandleMin.anchorMax = new Vector2(min, 0.5f);
                HandleMin.anchoredPosition = Vector2.zero;
                HandleMin.localScale = new Vector3(handleScaleX, 1f, 1f);
            }

            if (HandleMax != null)
            {
                HandleMax.anchorMin = new Vector2(max, 0.5f);
                HandleMax.anchorMax = new Vector2(max, 0.5f);
                HandleMax.anchoredPosition = Vector2.zero;
                HandleMax.localScale = new Vector3(handleScaleX, 1f, 1f);
            }

            if (Fill != null)
            {
                // min/max are screen positions, not values — Invert can make min the larger of
                // the two on screen, so anchorMin/anchorMax need their own ordering here.
                Fill.anchorMin = new Vector2(Mathf.Min(min, max), 0f);
                Fill.anchorMax = new Vector2(Mathf.Max(min, max), 1f);
                Fill.offsetMin = Vector2.zero;
                Fill.offsetMax = Vector2.zero;
            }

            if (Value != null && MinTxt != null && MaxTxt != null)
            {
                MinTxt.gameObject.SetActive(RecipeManager.Instance?.DevMode ?? false);
                MaxTxt.gameObject.SetActive(RecipeManager.Instance?.DevMode ?? false);
                float range = Limits.Max - Limits.Min;
                MinTxt.text = FormatValue(Value.Min, range);
                MaxTxt.text = FormatValue(Value.Max, range);
            }
        }

        public static string FormatValue(float value, float rangeSize)
        {
            float range = Mathf.Abs(rangeSize);
            int decimals = range >= 20f ? 1 : range >= 2f ? 2 : 3;
            return value.ToString("F" + decimals);
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();

            if (Limits == null)
                Limits = (0f, 1f);

            if (Value == null)
                Value = (0.25f, 0.75f);

            Value.Min = Mathf.Clamp(Value.Min, Limits.Min, Limits.Max);
            Value.Max = Mathf.Clamp(Value.Max, Value.Min, Limits.Max);

            RefreshVisuals();
        }
#endif
    }
}
