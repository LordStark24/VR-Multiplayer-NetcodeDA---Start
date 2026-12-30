using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    // Global runtime "eyedropper": call ActivateColorPicker from anywhere, click anywhere on screen,
    // get the color of the pixel you clicked. Built entirely at runtime (no prefab/scene setup
    // required) — creates its own hidden singleton GameObject on first use, same approach as
    // RuntimeFileBrowser. Samples the actual rendered frame (via ScreenCapture), so it picks up
    // whatever's really on screen — 3D character, UI, anything.
    internal class ColorPickerTool : MonoBehaviour, IPointerClickHandler
    {
        private static ColorPickerTool _instance;
        private static ColorPickerTool Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("ColorPickerTool");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<ColorPickerTool>();
                    _instance.BuildBlocker();
                }
                return _instance;
            }
        }

        private static Texture2D _cursorTexture;

        // The full-screen raycast blocker only stops clicks routed through Unity's UI event system —
        // it can't intercept a script polling Input/Mouse.current directly. This is the escape hatch
        // for that case (see UIColorWheelPanel.Update's click-outside-closes-panel check).
        public static bool IsActive => _instance != null && _instance._active;

        private GameObject _blockerCanvasGO;
        private Action<Color> _onHoveredColorChanged;
        private Action _onColorPicked;
        private bool _active;

        // Captured once per Activate() (see CaptureScreenshot) and reused for every hover sample —
        // re-capturing every frame would mean a GPU readback per frame, which is genuinely slow.
        private Texture2D _screenshot;
        private Color? _lastHoveredColor;

        // hoveredColorChanged fires whenever the color under the cursor changes while picking is
        // active; pickedColor fires once on click — it carries no color of its own, since the caller
        // already has the latest one from hoveredColorChanged.
        public static void ActivateColorPicker(Action<Color> hoveredColorChanged, Action pickedColor) =>
            Instance.Activate(hoveredColorChanged, pickedColor);

        private void Activate(Action<Color> hoveredColorChanged, Action pickedColor)
        {
            if (_active) Deactivate();

            _onHoveredColorChanged = hoveredColorChanged;
            _onColorPicked = pickedColor;
            _active = true;
            _lastHoveredColor = null;
            _blockerCanvasGO.SetActive(true);

            if (_cursorTexture == null)
                _cursorTexture = GenerateCursorTexture();
            Cursor.SetCursor(_cursorTexture, new Vector2(_cursorTexture.width, _cursorTexture.height) * 0.5f, CursorMode.Auto);

            StartCoroutine(CaptureScreenshot());
        }

        private IEnumerator CaptureScreenshot()
        {
            // ScreenCapture.CaptureScreenshotAsTexture reads the last fully-rendered backbuffer —
            // wait for this frame to finish presenting so what we capture matches what was just seen.
            yield return new WaitForEndOfFrame();
            if (!_active) yield break; // cancelled before the capture landed

            if (_screenshot != null) Destroy(_screenshot);
            _screenshot = ScreenCapture.CaptureScreenshotAsTexture();
        }

        private void Update()
        {
            if (!_active) return;

            if (EscapePressed())
            {
                Deactivate();
                return;
            }

            if (_screenshot == null) return; // still waiting on the one-time capture
            if (!TryReadPointer(out var pointer)) return;

            var color = SampleScreenshot(pointer);
            if (_lastHoveredColor == null || color != _lastHoveredColor.Value)
            {
                _lastHoveredColor = color;
                _onHoveredColorChanged?.Invoke(color);
            }
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!_active || _screenshot == null) return;

            var callback = _onColorPicked;
            Deactivate();
            callback?.Invoke();
        }

        // Guarded like the rest of the pack: UnityEngine.Input throws when the old Input Manager is off.
        private static bool EscapePressed()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKeyDown(KeyCode.Escape);
#elif QFS_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
#else
            return false;
#endif
        }

        private static bool TryReadPointer(out Vector2 pointer)
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            pointer = Input.mousePosition;
            return true;
#elif QFS_INPUT_SYSTEM
            var mouse = UnityEngine.InputSystem.Mouse.current;
            pointer = mouse != null ? mouse.position.ReadValue() : Vector2.zero;
            return mouse != null;
#else
            pointer = Vector2.zero;
            return false;
#endif
        }

        private Color SampleScreenshot(Vector2 screenPosition)
        {
            int x = Mathf.Clamp(Mathf.RoundToInt(screenPosition.x), 0, _screenshot.width - 1);
            int y = Mathf.Clamp(Mathf.RoundToInt(screenPosition.y), 0, _screenshot.height - 1);
            return _screenshot.GetPixel(x, y);
        }

        // Cancels picking (Escape, or a fresh Activate call while already active) without invoking
        // pickedColor — only a real click does that.
        private void Deactivate()
        {
            _active = false;
            _onHoveredColorChanged = null;
            _onColorPicked = null;
            _lastHoveredColor = null;
            _blockerCanvasGO.SetActive(false);
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);

            if (_screenshot != null)
            {
                Destroy(_screenshot);
                _screenshot = null;
            }
        }

        private void BuildBlocker()
        {
            EnsureEventSystem();

            // Full-screen, invisible, raycast-blocking overlay above everything else, so a click
            // anywhere (over UI or the 3D scene) reaches this tool instead of whatever's underneath.
            _blockerCanvasGO = new GameObject("ColorPickerBlocker", typeof(Canvas), typeof(GraphicRaycaster));
            _blockerCanvasGO.transform.SetParent(transform, false);
            var canvas = _blockerCanvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;

            var imageGO = new GameObject("Blocker", typeof(RectTransform), typeof(Image));
            imageGO.transform.SetParent(_blockerCanvasGO.transform, false);
            var rect = imageGO.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var image = imageGO.GetComponent<Image>();
            image.color = new Color(0f, 0f, 0f, 0f);
            image.raycastTarget = true;

            var forwarder = imageGO.AddComponent<ClickForwarder>();
            forwarder.Target = this;

            _blockerCanvasGO.SetActive(false);
        }

        // OnPointerClick only fires on the GameObject actually under the pointer, so the click
        // handler has to live on the blocker image itself, not on this (inactive-scene, DontDestroyOnLoad) component.
        private class ClickForwarder : MonoBehaviour, IPointerClickHandler
        {
            public ColorPickerTool Target;
            public void OnPointerClick(PointerEventData eventData) => Target?.OnPointerClick(eventData);
        }

        private static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            DontDestroyOnLoad(go);
        }

        // A simple crosshair/reticle, drawn once and cached — no external cursor asset required.
        private static Texture2D GenerateCursorTexture()
        {
            const int size = 32;
            const int center = size / 2;
            const int radius = 10;

            var pixels = new Color32[size * size];
            var clear = new Color32(0, 0, 0, 0);
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = clear;

            void SetPixel(int x, int y, Color32 c)
            {
                if (x < 0 || x >= size || y < 0 || y >= size) return;
                pixels[y * size + x] = c;
            }

            var white = new Color32(255, 255, 255, 255);
            var black = new Color32(0, 0, 0, 255);

            for (float angle = 0f; angle < 360f; angle += 1f)
            {
                float rad = angle * Mathf.Deg2Rad;
                SetPixel(center + Mathf.RoundToInt(Mathf.Cos(rad) * radius), center + Mathf.RoundToInt(Mathf.Sin(rad) * radius), black);
                SetPixel(center + Mathf.RoundToInt(Mathf.Cos(rad) * (radius - 1)), center + Mathf.RoundToInt(Mathf.Sin(rad) * (radius - 1)), white);
            }

            for (int i = -(radius + 4); i <= radius + 4; i++)
            {
                SetPixel(center + i, center, black);
                SetPixel(center, center + i, black);
            }
            SetPixel(center, center, white);

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }
    }
}
