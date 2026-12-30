using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    internal class UI_ExpressionBlendSpace2D : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [Header("References")]
        [SerializeField] private RectTransform _selectionCursor;
        [SerializeField] private RectTransform _rangeIndicator;
        [SerializeField] private Slider _radiusSlider;
        [SerializeField] private TMP_Text _radiusText;

        [Header("Mouth Open")]
        [SerializeField] private Slider _mouthOpenSlider;
        [SerializeField] private RectTransform _mouthOpenMarkerPrefab;

        private RectTransform MouthOpenMarkerContainer =>
            _mouthOpenSlider != null ? _mouthOpenSlider.handleRect?.parent as RectTransform : null;

        [Header("Per-Character Markers")]
        [SerializeField] private RectTransform _characterMarkerPrefab;

        private readonly List<RectTransform> _characterMarkers = new();
        private readonly List<RectTransform> _mouthOpenMarkers = new();

        private Vector2 _cursorPosition;
        public Vector2 CursorPosition => _cursorPosition;

        private RectTransform _rect;
        private bool _updatingUI;
        private float _currentRadius;
        private bool _pendingCircleUpdate;
        private bool _pendingMarkerRefresh;
        private CanvasGroup _mouthOpenGroup;
        private UITooltipTrigger _mouthOpenTooltip;
        private const float DimMouthOpen = 0.45f;

        private void Awake()
        {
            _rect = transform as RectTransform;
        }

        private void Start()
        {
            if (_radiusSlider != null)
            {
                _radiusSlider.maxValue = 1f;
                _radiusSlider.onValueChanged.AddListener(OnRadiusChanged);

                // Commit with randomization when the slider handle is released
                var trigger = _radiusSlider.GetComponent<EventTrigger>()
                              ?? _radiusSlider.gameObject.AddComponent<EventTrigger>();
                var entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
                entry.callback.AddListener(_ => { CommitExpression(); CommitMouthOpen(); });
                trigger.triggers.Add(entry);
            }

            if (_mouthOpenSlider != null)
            {
                _mouthOpenSlider.minValue = 0f;
                _mouthOpenSlider.maxValue = 1f;
                _mouthOpenSlider.onValueChanged.AddListener(OnMouthOpenSliderChanged);

                // Commit (re-randomize per character) when the slider handle is released
                var trigger = _mouthOpenSlider.GetComponent<EventTrigger>()
                              ?? _mouthOpenSlider.gameObject.AddComponent<EventTrigger>();
                var entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
                entry.callback.AddListener(_ => CommitMouthOpen());
                trigger.triggers.Add(entry);

                // Greyed out at the middle of the map (see RefreshMouthOpenState); the tooltip only shows then.
                _mouthOpenGroup = _mouthOpenSlider.GetComponent<CanvasGroup>();
                if (_mouthOpenGroup == null) _mouthOpenGroup = _mouthOpenSlider.gameObject.AddComponent<CanvasGroup>();
                _mouthOpenTooltip = _mouthOpenSlider.gameObject.AddComponent<UITooltipTrigger>();
                _mouthOpenTooltip.SetDynamicText(() => "Pick an expression first: the middle of the map is the neutral face, which has no emotion. Mouth Open picks the emotion's open- or closed-mouth version; it does not move the jaw.");
                RefreshMouthOpenState();
            }

            if (RecipeManager.Instance != null)
            {
                RecipeManager.Instance.OnExpressionChanged += OnRecipeExpressionChanged;
                RecipeManager.Instance.OnExpressionPreview += OnRecipeExpressionPreview;
                RecipeManager.Instance.OnMouthOpenChanged += OnRecipeMouthOpenChanged;
                RecipeManager.Instance.OnMouthOpenPreview += OnRecipeMouthOpenPreview;
                RecipeManager.Instance.OnRecipeLoadedFromPanel += OnRecipeLoadedFromPanel;
            }
        }

        private void LateUpdate()
        {
            if (_pendingCircleUpdate)
            {
                _pendingCircleUpdate = false;
                UpdateRadiusCircle();
            }

            if (_pendingMarkerRefresh)
            {
                _pendingMarkerRefresh = false;
                RefreshCharacterMarkers();
            }
        }

        private void OnDestroy()
        {
            if (_radiusSlider != null)
                _radiusSlider.onValueChanged.RemoveListener(OnRadiusChanged);

            if (_mouthOpenSlider != null)
                _mouthOpenSlider.onValueChanged.RemoveListener(OnMouthOpenSliderChanged);

            if (RecipeManager.Instance != null)
            {
                RecipeManager.Instance.OnExpressionChanged -= OnRecipeExpressionChanged;
                RecipeManager.Instance.OnExpressionPreview -= OnRecipeExpressionPreview;
                RecipeManager.Instance.OnMouthOpenChanged -= OnRecipeMouthOpenChanged;
                RecipeManager.Instance.OnMouthOpenPreview -= OnRecipeMouthOpenPreview;
                RecipeManager.Instance.OnRecipeLoadedFromPanel -= OnRecipeLoadedFromPanel;
            }
        }

        // Every other recipe swap only moves the red per-character dot; only RecipeSelectionPanel overrides the marker/radius.
        private void OnRecipeLoadedFromPanel(CharacterRecipeSO recipe)
        {
            if (recipe == null) return;
            Sync(recipe.ExpressionPosition, recipe.ExpressionRadius, recipe.MouthOpen);
        }

        private void OnRecipeExpressionChanged(CharacterRecipeSO recipe, Vector2 position, float radius) => _pendingMarkerRefresh = true;
        private void OnRecipeExpressionPreview(Vector2 position) => _pendingMarkerRefresh = true;
        private void OnRecipeMouthOpenChanged(CharacterRecipeSO recipe, float value, float radius) => _pendingMarkerRefresh = true;
        private void OnRecipeMouthOpenPreview(float value) => _pendingMarkerRefresh = true;

        // While dragging: update preview and snap every generated character to the exact value (no
        // randomization) — mirrors OnRadiusChanged.
        private void OnMouthOpenSliderChanged(float value)
        {
            if (_updatingUI) return;
            RecipeManager.Instance?.PreviewMouthOpen(value);
        }

        // While holding: preview exact position on the character (no randomization)
        public void OnPointerDown(PointerEventData eventData) => UpdateCursor(eventData);
        public void OnDrag(PointerEventData eventData) => UpdateCursor(eventData);

        // On release: commit to recipe and randomize within radius
        public void OnPointerUp(PointerEventData eventData) => CommitExpression();

        public void Sync(Vector2 position, float radius, float mouthOpen)
        {
            _updatingUI = true;
            _currentRadius = radius;
            SetValues(position.x, position.y);
            if (_radiusSlider != null) _radiusSlider.SetValueWithoutNotify(radius);
            UpdateRadiusText(radius);
            if (_mouthOpenSlider != null) _mouthOpenSlider.SetValueWithoutNotify(mouthOpen);
            _updatingUI = false;
        }

        public void SetValues(float x, float y)
        {
            if (_rect == null) _rect = transform as RectTransform;

            _cursorPosition = new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
            Rect rect = _rect.rect;
            _selectionCursor.anchoredPosition = new Vector2(
                Mathf.Lerp(rect.xMin, rect.xMax, (_cursorPosition.x + 1f) * 0.5f),
                Mathf.Lerp(rect.yMin, rect.yMax, (_cursorPosition.y + 1f) * 0.5f));
            UpdateRadiusCircle();
        }

        public void SetCursorToCenter()
        {
            if (_rect == null) _rect = transform as RectTransform;

            _cursorPosition = Vector2.zero;
            Rect rect = _rect.rect;
            _selectionCursor.anchoredPosition = new Vector2(
                Mathf.Lerp(rect.xMin, rect.xMax, 0.5f),
                Mathf.Lerp(rect.yMin, rect.yMax, 0.5f));
            RefreshMouthOpenState();
        }

        internal bool MouthOpenAvailable => _currentRadius > 0.001f || GetClampedCursorPosition().sqrMagnitude > 0.0001f;

        private void RefreshMouthOpenState()
        {
            if (_mouthOpenGroup == null) return;
            bool live = MouthOpenAvailable;
            _mouthOpenGroup.alpha = live ? 1f : DimMouthOpen;
            _mouthOpenGroup.interactable = live;
            _mouthOpenTooltip.enabled = !live;
        }

        public void SetPerCharacterMode(bool value)
        {
            RecipeManager.Instance.PerCharacterMode = value;
            if (value) RandomizeExpressions();
        }

        public void RandomizeExpressions()
        {
            if (RecipeManager.Instance?.CurrentRecipe == null) return;

            CommitExpression();
            CommitMouthOpen();

            if (!RecipeManager.Instance.PerCharacterMode) return;
            var history = FindAnyObjectByType<VersionHistoryPanel>();
            if (history != null) history.AssignRandomExpressions();
        }

        public void RefreshCharacterMarkers()
        {
            ClearCharacterMarkers();

            if (_characterMarkerPrefab != null && CharacterCreator.Instance != null)
            {
                if (_rect == null) _rect = transform as RectTransform;
                Rect rect = _rect.rect;

                foreach (var character in CharacterCreator.Instance.GeneratedCharacters)
                {
                    if (character == null) continue;

                    var point = character.CurrentExpressionPoint;
                    var marker = Instantiate(_characterMarkerPrefab, _rect);

                    marker.anchorMin = marker.anchorMax = marker.pivot = new Vector2(0.5f, 0.5f);
                    marker.anchoredPosition = new Vector2(
                        Mathf.Lerp(rect.xMin, rect.xMax, (Mathf.Clamp(point.x, -1f, 1f) + 1f) * 0.5f),
                        Mathf.Lerp(rect.yMin, rect.yMax, (Mathf.Clamp(point.y, -1f, 1f) + 1f) * 0.5f));

                    _characterMarkers.Add(marker);
                }
            }

            RefreshMouthOpenMarkers();
        }

        private void ClearCharacterMarkers()
        {
            foreach (var marker in _characterMarkers)
                if (marker != null)
                    Destroy(marker.gameObject);
            _characterMarkers.Clear();
        }

        private void RefreshMouthOpenMarkers()
        {
            ClearMouthOpenMarkers();

            var container = MouthOpenMarkerContainer;
            if (_mouthOpenMarkerPrefab == null || container == null || CharacterCreator.Instance == null)
                return;

            float min = _mouthOpenSlider.minValue;
            float max = _mouthOpenSlider.maxValue;

            foreach (var character in CharacterCreator.Instance.GeneratedCharacters)
            {
                if (character == null) continue;

                float normalized = Mathf.InverseLerp(min, max, character.CurrentMouthOpenValue);
                var marker = Instantiate(_mouthOpenMarkerPrefab, container);

                marker.anchorMin = marker.anchorMax = marker.pivot = new Vector2(normalized, 0.5f);
                marker.anchoredPosition = Vector2.zero;

                _mouthOpenMarkers.Add(marker);
            }
        }

        private void ClearMouthOpenMarkers()
        {
            foreach (var marker in _mouthOpenMarkers)
                if (marker != null)
                    Destroy(marker.gameObject);
            _mouthOpenMarkers.Clear();
        }

        public void ResetToNeutral()
        {
            if (RecipeManager.Instance?.CurrentRecipe == null) return;

            _updatingUI = true;
            _currentRadius = 0f;
            if (_radiusSlider != null) _radiusSlider.SetValueWithoutNotify(0f);
            UpdateRadiusText(0f);
            if (_mouthOpenSlider != null) _mouthOpenSlider.SetValueWithoutNotify(1f);
            _updatingUI = false;

            SetCursorToCenter();
            UpdateRadiusCircle();
            RecipeManager.Instance.SetExpression(Vector2.zero, 0f);
            RecipeManager.Instance.SetMouthOpen(1f, 0f);
        }

        // While dragging the radius slider: update visuals and preview exact center (no randomization)
        private void OnRadiusChanged(float value)
        {
            if (_updatingUI) return;
            _currentRadius = value;
            UpdateRadiusText(value);
            UpdateRadiusCircle();
            RecipeManager.Instance?.PreviewExpression(GetClampedCursorPosition());
        }

        // Called on pointer-up for both the blend space and the radius slider
        private void CommitExpression()
        {
            RecipeManager.Instance?.SetExpression(GetClampedCursorPosition(), _currentRadius);
        }

        // Called on pointer-up for the mouth-open slider — mirrors CommitExpression, re-randomizing
        // within _currentRadius (the same radius shown on the 2D map).
        private void CommitMouthOpen()
        {
            if (_mouthOpenSlider == null) return;
            RecipeManager.Instance?.SetMouthOpen(_mouthOpenSlider.value, _currentRadius);
        }

        private Vector2 GetClampedCursorPosition()
        {
            float maxOffset = Mathf.Max(0f, 1f - _currentRadius);
            return new Vector2(
                Mathf.Clamp(_cursorPosition.x, -maxOffset, maxOffset),
                Mathf.Clamp(_cursorPosition.y, -maxOffset, maxOffset));
        }

        private void UpdateRadiusText(float value)
        {
            if (_radiusText != null)
                _radiusText.text = value.ToString("F2");
        }

        private void UpdateRadiusCircle()
        {
            RefreshMouthOpenState();
            if (_rangeIndicator == null || _rect == null) return;

            Rect rect = _rect.rect;
            if (rect.width == 0f)
            {
                _pendingCircleUpdate = true;
                return;
            }

            var clamped = GetClampedCursorPosition();
            _rangeIndicator.anchoredPosition = new Vector2(
                Mathf.Lerp(rect.xMin, rect.xMax, (clamped.x + 1f) * 0.5f),
                Mathf.Lerp(rect.yMin, rect.yMax, (clamped.y + 1f) * 0.5f));

            float halfSize = _currentRadius * rect.width * 0.5f;
            _rangeIndicator.sizeDelta = new Vector2(halfSize * 2f, halfSize * 2f);
        }

        private void UpdateCursor(PointerEventData eventData)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _rect, eventData.position, eventData.pressEventCamera, out var localPoint))
                return;

            Rect rect = _rect.rect;
            localPoint.x = Mathf.Clamp(localPoint.x, rect.xMin, rect.xMax);
            localPoint.y = Mathf.Clamp(localPoint.y, rect.yMin, rect.yMax);
            _selectionCursor.anchoredPosition = localPoint;

            _cursorPosition = new Vector2(
                Mathf.InverseLerp(rect.xMin, rect.xMax, localPoint.x) * 2f - 1f,
                Mathf.InverseLerp(rect.yMin, rect.yMax, localPoint.y) * 2f - 1f);

            UpdateRadiusCircle();

            if (!_updatingUI)
                RecipeManager.Instance?.PreviewExpression(GetClampedCursorPosition());
        }
    }
}
