using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace QFS
{
    // Lets the object a menu belongs to add options from code, so a new option doesn't need a
    // prefab edit (RightClickTrigger looks for one on itself or a parent).
    internal interface IRightClickMenuSource
    {
        List<RightClickTrigger.MenuOption> GetRightClickOptions();
    }

    internal class RightClickTrigger : MonoBehaviour
    {
        public readonly struct MenuOption
        {
            public readonly string Label;
            public readonly UnityAction OnSelected;
            // Shown greyed out and not clickable: an option that needs something first (a hat to adjust).
            public readonly bool Enabled;

            public MenuOption(string label, UnityAction onSelected, bool enabled = true)
            {
                Label = label;
                OnSelected = onSelected;
                Enabled = enabled;
            }
        }

        [System.Serializable]
        public class InspectorMenuOption
        {
            public string Label;
            public UnityEvent OnSelected;
        }

        [SerializeField] private Image _image;
        [SerializeField] private RectTransform _menuContainer;
        [SerializeField] private Button _menuItemTemplate;
        [SerializeField] private List<InspectorMenuOption> _inspectorOptions = new();
        [SerializeField] private Vector2 _menuOffset;
        [SerializeField] private float _clickMoveThreshold = 12f;

        // EventTrigger implements every pointer/drag/scroll interface at once (even with no
        // matching entries configured), so adding one here to catch PointerDown/PointerUp also makes
        // this GameObject the nearest IBeginDragHandler/IScrollHandler in the hierarchy — shadowing
        // the filmstrip's ScrollRect further up and silently swallowing drag-to-scroll and
        // wheel-scroll while the cursor is over a button. This relay implements only the two
        // interfaces actually needed, so drag/scroll keep bubbling up to the ScrollRect untouched.
        private class PointerDownUpRelay : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
        {
            public System.Action<PointerEventData> OnDown;
            public System.Action<PointerEventData> OnUp;

            public void OnPointerDown(PointerEventData eventData) => OnDown?.Invoke(eventData);
            public void OnPointerUp(PointerEventData eventData) => OnUp?.Invoke(eventData);
        }

        private readonly List<GameObject> _spawnedItems = new();
        private PointerDownUpRelay _pointerRelay;
        private int _openedOnFrame = -1;
        private bool _rightButtonDown;
        private Vector2 _rightButtonDownPosition;

        // Where the click that opened the menu landed (screen pixels), for options that depend on it.
        protected Vector2 MenuScreenPosition { get; private set; }

        private void Awake()
        {
            if (_menuItemTemplate != null)
                _menuItemTemplate.gameObject.SetActive(false);

            if (_menuContainer != null)
                _menuContainer.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            if (_image == null)
            {
                Debug.LogWarning($"[{nameof(RightClickTrigger)}] No Image assigned on '{name}'.", this);
                return;
            }

            _image.raycastTarget = true;

            _pointerRelay = _image.GetComponent<PointerDownUpRelay>();
            if (_pointerRelay == null)
                _pointerRelay = _image.gameObject.AddComponent<PointerDownUpRelay>();

            _pointerRelay.OnDown = OnImagePointerDown;
            _pointerRelay.OnUp = OnImagePointerUp;
        }

        private void OnDisable()
        {
            if (_pointerRelay != null)
            {
                _pointerRelay.OnDown = null;
                _pointerRelay.OnUp = null;
            }

            _pointerRelay = null;
            _rightButtonDown = false;

            CloseMenu();
        }

        private void OnImagePointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Right)
                return;

            _rightButtonDown = true;
            _rightButtonDownPosition = eventData.position;
        }

        private void OnImagePointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Right || !_rightButtonDown)
                return;

            _rightButtonDown = false;

            if (Vector2.Distance(_rightButtonDownPosition, eventData.position) <= _clickMoveThreshold)
                OpenMenu(eventData);
        }

        protected virtual List<MenuOption> GetMenuOptions() => new();

        private List<MenuOption> BuildMenuOptions()
        {
            var result = new List<MenuOption>();

            foreach (var option in _inspectorOptions)
            {
                if (option == null || string.IsNullOrEmpty(option.Label))
                    continue;

                var onSelected = option.OnSelected;
                result.Add(new MenuOption(option.Label, () => onSelected?.Invoke()));
            }

            var dynamicOptions = GetMenuOptions();
            if (dynamicOptions != null)
                result.AddRange(dynamicOptions);

            var source = GetComponentInParent<IRightClickMenuSource>();
            var sourceOptions = source?.GetRightClickOptions();
            if (sourceOptions != null)
                result.AddRange(sourceOptions);

            return result;
        }

        private void OpenMenu(PointerEventData eventData)
        {
            CloseMenu();

            MenuScreenPosition = eventData.position;
            var options = BuildMenuOptions();
            if (options == null || options.Count == 0)
                return;

            if (_menuContainer == null || _menuItemTemplate == null)
            {
                Debug.LogWarning($"[{nameof(RightClickTrigger)}] Menu container/template not assigned on '{name}'.", this);
                return;
            }

            foreach (var option in options)
            {
                var item = Instantiate(_menuItemTemplate, _menuContainer);
                item.gameObject.SetActive(true);

                var label = item.GetComponentInChildren<TMP_Text>();
                if (label != null)
                    label.text = option.Label;

                item.interactable = option.Enabled;
                if (!option.Enabled && label != null)
                    label.alpha = 0.5f;

                var capturedOption = option;
                item.onClick.AddListener(() =>
                {
                    CloseMenu();
                    capturedOption.OnSelected?.Invoke();
                });

                _spawnedItems.Add(item.gameObject);
            }

            PositionMenu(eventData);
            _menuContainer.gameObject.SetActive(true);
            KeepMenuOnScreen();
            _openedOnFrame = Time.frameCount;
        }

        private void PositionMenu(PointerEventData eventData)
        {
            var parent = _menuContainer.parent as RectTransform;
            if (parent == null)
            {
                _menuContainer.position = eventData.position + _menuOffset;
                return;
            }

            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, eventData.position, eventData.pressEventCamera, out var localPoint);
            _menuContainer.anchoredPosition = localPoint + _menuOffset;
        }

        // Near an edge of the screen (the filmstrip's first tile, the bottom row) the menu opened partly outside it.
        // Compared in the parent's own space, which works for every canvas mode and camera.
        private void KeepMenuOnScreen()
        {
            var canvas = _menuContainer.GetComponentInParent<Canvas>();
            var parent = _menuContainer.parent as RectTransform;
            if (canvas == null || parent == null) return;
            // Inside the filmstrip the menu also took the panel's fade and read washed out: it stays fully opaque.
            if (!_menuContainer.TryGetComponent(out CanvasGroup group)) group = _menuContainer.gameObject.AddComponent<CanvasGroup>();
            group.ignoreParentGroups = true;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_menuContainer); // the menu sizes itself to its labels
            var corners = new Vector3[4];
            _menuContainer.GetWorldCorners(corners);
            Vector2 menuMin = Vector2.positiveInfinity, menuMax = Vector2.negativeInfinity;
            foreach (var c in corners) { Vector2 p = parent.InverseTransformPoint(c); menuMin = Vector2.Min(menuMin, p); menuMax = Vector2.Max(menuMax, p); }
            ((RectTransform)canvas.rootCanvas.transform).GetWorldCorners(corners);
            Vector2 screenMin = Vector2.positiveInfinity, screenMax = Vector2.negativeInfinity;
            foreach (var c in corners) { Vector2 p = parent.InverseTransformPoint(c); screenMin = Vector2.Min(screenMin, p); screenMax = Vector2.Max(screenMax, p); }
            Vector2 shift = Vector2.zero;
            if (menuMin.x < screenMin.x) shift.x = screenMin.x - menuMin.x; else if (menuMax.x > screenMax.x) shift.x = screenMax.x - menuMax.x;
            if (menuMin.y < screenMin.y) shift.y = screenMin.y - menuMin.y; else if (menuMax.y > screenMax.y) shift.y = screenMax.y - menuMax.y;
            _menuContainer.anchoredPosition += shift;
        }

        private void CloseMenu()
        {
            foreach (var item in _spawnedItems)
                if (item != null)
                    Destroy(item);
            _spawnedItems.Clear();

            if (_menuContainer != null)
                _menuContainer.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (_menuContainer == null || !_menuContainer.gameObject.activeSelf)
                return;

            if (Time.frameCount == _openedOnFrame)
                return;

            if (!WasAnyMouseButtonPressedThisFrame(out Vector2 pointerScreenPosition))
                return;

            var canvas = _menuContainer.GetComponentInParent<Canvas>();
            var eventCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;

            if (!RectTransformUtility.RectangleContainsScreenPoint(_menuContainer, pointerScreenPosition, eventCamera))
                CloseMenu();
        }

        private static bool WasAnyMouseButtonPressedThisFrame(out Vector2 screenPosition)
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            screenPosition = Input.mousePosition;
            return Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
#elif QFS_INPUT_SYSTEM
            screenPosition = Vector2.zero;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return false;

            screenPosition = mouse.position.ReadValue();
            return mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame;
#else
            screenPosition = Vector2.zero;
            return false;
#endif
        }
    }
}
