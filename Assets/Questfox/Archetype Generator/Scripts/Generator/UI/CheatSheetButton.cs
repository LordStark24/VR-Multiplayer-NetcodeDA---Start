using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    // The "Cheat sheet" button: shows the generator's keys and mouse controls in the modal window. It glows once,
    // softly, when the generator starts, so first-time users notice it; nothing is saved, so it does that every start.
    // The glow is a soft halo drawn in code (no texture asset), on its own Image behind the button.
    // Character view only: in the archetype view its spot under Undo/Redo is taken by the preview count, so it hides
    // there and comes back when the character view does.
    [RequireComponent(typeof(Button))]
    internal class CheatSheetButton : MonoBehaviour
    {
        [SerializeField] private Image _glow;
        [SerializeField] private Color _glowColor = new Color(1f, 0.96f, 0.8f, 0.75f);
        [SerializeField] private float _glowSeconds = 1.8f;

        private const string Title = "Cheat sheet";
        private const string KeyColor = "<color=#FFE7A0>";

        // Keys in the left column, what they do on the right (TextMeshPro rich text; wrapped lines stay in the column).
        // Keep in step with the code: Space is RegenerateHotkey, Q/E RecipeHistoryMovementButtons, F1 CharacterCreator,
        // turning and zoom CameraManager, the look spot and its marker PreviewIdleFace, the filmstrip menu
        // UIVersionHistoryItem, Adjust hat CharacterRecipeRightClickTrigger, Esc HatStyleFloatingPanel, Shift and the
        // double-click on the hat controls HatStyleGizmo (the glasses track GlassesStyleWidget), the brush FrecklePainter.
        private static readonly string[,] Rows =
        {
            { "Space", "New character" },
            { "Q / E", "Back / forward in the filmstrip" },
            { "F1", "Wink (Female body)" },
            { "Right-drag", "Turn the camera" },
            { "Wheel", "Zoom in and out" },
            { "Double-click", "The character looks at that spot" },
            { "Right-click", "Return to free look" },
            { "Double-click", "On the look marker: free look" },
            { "Right-click", "On Filmstrip: more options" },
            { "Right-click", "On the head: adjust hat" },
            { "Esc", "Close the hat panel" },
            { "Shift + drag", "Hat controls: fine moves" },
            { "Double-click", "Hat or glasses control: as made" },
            { "Shift", "Freckles: Paint / Erase" },
            { "[ / ]", "Freckle brush size" },
        };

        // Soft edge of the halo, in canvas units, and the corner radius of the button it sits behind.
        private const int GlowSpread = 22;
        private const int GlowCornerRadius = 20;
        private static Sprite _glowSprite;

        private Button _button;
        private RecipeSelectionPanel _views;
        private bool _started;
        private bool _glowPlayed;

        private void Awake()
        {
            _button = GetComponent<Button>();
            _button.onClick.AddListener(Open);
            if (_glow != null) _glow.enabled = false;
        }

        private void OnDestroy()
        {
            if (_button != null) _button.onClick.RemoveListener(Open);
            if (_views != null)
            {
                _views.OnEnterArchetypeDesigner.RemoveListener(OnEnterArchetypeView);
                _views.OnExitArchetypeDesigner.RemoveListener(OnExitArchetypeView);
            }
        }

        private void Start()
        {
            _started = true;
            _views = RecipeSelectionPanel.Instance != null ? RecipeSelectionPanel.Instance : FindAnyObjectByType<RecipeSelectionPanel>();
            if (_views != null)
            {
                _views.OnEnterArchetypeDesigner.AddListener(OnEnterArchetypeView);
                _views.OnExitArchetypeDesigner.AddListener(OnExitArchetypeView);
                if (_views.IsInArchetypeDesigner)
                {
                    gameObject.SetActive(false);
                    return;
                }
            }
            PlayGlowOnce();
        }

        // Back in the character view. If the generator started in the archetype view, the one glow plays now.
        private void OnEnable()
        {
            if (_started) PlayGlowOnce();
        }

        // Hidden mid-glow (a switch to the archetype view): no halo is left behind, and it doesn't play again.
        private void OnDisable()
        {
            if (_glow != null) _glow.enabled = false;
        }

        private void OnEnterArchetypeView(string recipeName) => gameObject.SetActive(false);

        private void OnExitArchetypeView(string recipeName) => gameObject.SetActive(true);

        private void PlayGlowOnce()
        {
            if (_glowPlayed || _glow == null) return;
            _glowPlayed = true;
            StartCoroutine(GlowOnce());
        }

        internal void Open()
        {
            if (ModalWindow.Instance == null) return;
            ModalWindow.Instance.Show(Title, BuildBody(), "Close");
        }

        private static string BuildBody()
        {
            var body = new System.Text.StringBuilder("<align=left><size=20>");
            for (int i = 0; i < Rows.GetLength(0); i++)
            {
                // A short blank line between rows, so a wrapped description still reads as one row.
                if (i > 0) body.Append("\n<size=45%> </size>\n");
                body.Append(KeyColor).Append(Rows[i, 0]).Append("</color><indent=37%>").Append(Rows[i, 1]).Append("</indent>");
            }
            return body.ToString();
        }

        // Waits for the start-up hitch to pass (the first characters build in the first frames), so the pulse is seen
        // rather than skipped over, then fades the halo in and out once.
        private IEnumerator GlowOnce()
        {
            float waited = 0f;
            int smoothFrames = 0;
            while (waited < 8f && (waited < 0.5f || smoothFrames < 5))
            {
                yield return null;
                waited += Time.unscaledDeltaTime;
                smoothFrames = Time.unscaledDeltaTime < 0.1f ? smoothFrames + 1 : 0;
            }

            _glow.sprite = GlowSprite();
            _glow.type = Image.Type.Sliced;
            _glow.raycastTarget = false;
            var rect = _glow.rectTransform;
            _glow.enabled = true;
            for (float t = 0f; t < _glowSeconds; t += Time.unscaledDeltaTime)
            {
                float k = t / _glowSeconds;
                float strength = Mathf.Sin(Mathf.PI * k);
                strength *= strength;
                var color = _glowColor;
                color.a *= strength;
                _glow.color = color;
                // The halo breathes out a little as it fades.
                float grow = Mathf.Lerp(0.85f, 1.15f, k) * GlowSpread;
                rect.offsetMin = new Vector2(-grow, -grow);
                rect.offsetMax = new Vector2(grow, grow);
                yield return null;
            }
            _glow.enabled = false;
        }

        // A white rounded rectangle with a soft outer edge, as a 9-sliced sprite: the corners match the button's.
        private static Sprite GlowSprite()
        {
            if (_glowSprite != null) return _glowSprite;
            const int border = GlowSpread + GlowCornerRadius;
            const int size = border * 2 + 2;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                name = "Cheat sheet glow"
            };
            var pixels = new Color32[size * size];
            float centre = size * 0.5f, halfInner = 1f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(Mathf.Abs(x + 0.5f - centre) - halfInner, 0f);
                    float dy = Mathf.Max(Mathf.Abs(y + 0.5f - centre) - halfInner, 0f);
                    float outside = Mathf.Sqrt(dx * dx + dy * dy) - GlowCornerRadius;
                    float u = Mathf.Max(outside, 0f) / GlowSpread;
                    // Brightest at the button's rim, fading out over the spread; under the see-through button only a
                    // little, so the label stays crisp.
                    float alpha = outside <= 0f
                        ? Mathf.Lerp(0.3f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-8f, 0f, outside)))
                        : Mathf.Exp(-3f * u * u) * (1f - u * u * u);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(alpha)));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            _glowSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            _glowSprite.name = texture.name;
            return _glowSprite;
        }
    }
}
