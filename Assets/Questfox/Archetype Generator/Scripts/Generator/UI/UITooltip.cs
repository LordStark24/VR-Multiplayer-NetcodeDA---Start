using TMPro;
using UnityEngine;

namespace QFS
{
    internal class UITooltip : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI _text;
        [SerializeField] private RectTransform _panel;
        [SerializeField] private Vector2 _offset = new(15f, -15f);
        [SerializeField] private float _minWidth = 80f;
        [SerializeField] private float _maxWidth = 200f;
        [SerializeField] private Vector2 _padding = new(20f, 10f);

        public static UITooltip Instance { get; private set; }

        private RectTransform _canvasRect;
        private Canvas _parentCanvas;
        private UnityEngine.UI.Image _box;
        // One box for every tooltip: dark and almost opaque, so the words read over the bright background, over white
        // slider knobs and over the black panels alike (the see-through box let whatever was behind it show through
        // the words; the mid grey was too bright for the white text and the red keys). A thin light edge keeps the
        // box apart from a black panel behind it.
        private static readonly Color Box = new Color(.105f, .11f, .125f, .96f);
        private static readonly Color BoxEdge = new Color(1f, 1f, 1f, .3f);

        // Every tooltip's text is this much bigger than the prefab's, and its box wider by the same factor (so lines
        // break where they did): most people run the creator in the editor's Game view, where the prefab's size was
        // too small to read.
        private const float TextScale = 1.35f;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            _text.fontSize *= TextScale;
            _parentCanvas = GetComponentInParent<Canvas>();
            _canvasRect = _parentCanvas.GetComponent<RectTransform>();
            Hide();
        }
        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }
        private void Update()
        {
            if (!_panel.gameObject.activeSelf) return;
            UpdatePosition();
        }
        
        public void Show(string text) => Show(text, 0f, false);

        // maxWidth > 0: a wider box for a longer explanation (else the prefab's width). solid: kept for callers; every
        // tooltip has the same dark box now.
        public void Show(string text, float maxWidth, bool solid)
        {
            if (_box == null)
            {
                _box = _panel.GetComponent<UnityEngine.UI.Image>();
                if (_box != null)
                {
                    _box.color = Box;
                    var edge = _box.gameObject.AddComponent<UnityEngine.UI.Outline>();
                    edge.effectColor = BoxEdge;
                    edge.effectDistance = new Vector2(1.2f, -1.2f);
                }
            }
            _text.text = text;
            var contentWidth = Mathf.Clamp(_text.GetPreferredValues(text).x, _minWidth * TextScale, (maxWidth > 0f ? maxWidth : _maxWidth) * TextScale);
            var contentHeight = _text.GetPreferredValues(text, contentWidth, 0f).y;
            _panel.sizeDelta = new Vector2(Mathf.Ceil(contentWidth + _padding.x), Mathf.Ceil(contentHeight + _padding.y));
            _panel.gameObject.SetActive(true);
            KeepOnTop();
            UpdatePosition();
        }
        public void Hide()
        {
            _panel.gameObject.SetActive(false);
        }

        // The box draws above every panel (the generator panel comes after it in the canvas and covered it) and never
        // takes the pointer. Set while shown: a nested canvas keeps its own sorting only while it is active.
        private Canvas _sorting;
        private void KeepOnTop()
        {
            if (_sorting == null)
            {
                _sorting = _panel.GetComponent<Canvas>();
                if (_sorting == null) _sorting = _panel.gameObject.AddComponent<Canvas>();
                foreach (var graphic in _panel.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) graphic.raycastTarget = false;
            }
            _sorting.overrideSorting = true;
            _sorting.sortingOrder = 31000;
        }

        private void UpdatePosition()
        {
            // The mouse (or a scripted capture's pointer).
            PreviewIdleFace.ReadPointer(out var pointer);
            Vector3 mousePosition = pointer;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                _canvasRect, mousePosition, _parentCanvas.worldCamera, out var localPoint);

            var pos = localPoint + _offset;
            var canvasSize = _canvasRect.rect.size;
            var panelSize = _panel.sizeDelta;
            var pivot = _panel.pivot;
            var halfCanvas = canvasSize * 0.5f;

            var right = pos.x + panelSize.x * (1f - pivot.x);
            if (right > halfCanvas.x)
                pos.x -= right - halfCanvas.x;

            var left = pos.x - panelSize.x * pivot.x;
            if (left < -halfCanvas.x)
                pos.x += -halfCanvas.x - left;

            var top = pos.y + panelSize.y * (1f - pivot.y);
            if (top > halfCanvas.y)
                pos.y -= top - halfCanvas.y;

            var bottom = pos.y - panelSize.y * pivot.y;
            if (bottom < -halfCanvas.y)
                pos.y += -halfCanvas.y - bottom;

            _panel.localPosition = new Vector3(Mathf.Round(pos.x), Mathf.Round(pos.y), 0f);
        }
    }
}
