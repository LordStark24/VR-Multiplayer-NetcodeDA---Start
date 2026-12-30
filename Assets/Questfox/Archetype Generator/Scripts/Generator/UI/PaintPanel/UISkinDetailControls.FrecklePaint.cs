using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    // The Touch up block of the Freckles tab: a heading, one row with the two tools (Paint, Erase: modes of the brush,
    // always the same width); while a tool is on, Mirror, the brush size and one line on the mouse. Clicking the tool
    // that is on puts the brush away. Under them, while the character has touch-ups, a short note that says so (looks
    // and sliders don't change them) with a small "Remove touch-ups" button: an action on everything done by hand, kept
    // apart from the tools (round 8: Reset in the tool row read as a third tool). The strengths are fixed
    // (FrecklePainter), and with Mirror painting always mirrors loosely, erasing exactly.
    internal sealed partial class UISkinDetailControls
    {
        // Small notes in the panel (the off note, the brush hint, the touch-ups note): close to the slider names' size
        // so they stay readable in a small Game view, set apart by a dimmer white instead of a smaller type.
        private const float NoteSize = .92f, NoteAlpha = .72f;

        private void AddFrecklePaint(Transform parent, System.Func<bool> visible)
        {
            float height = ((RectTransform)_tabPrefab.transform).rect.height;
            var title = CreateHeading(parent, "Touch up", Heading.Section);
            title.name = "Touch up label";
            title.raycastTarget = true;
            AddTooltip(title.gameObject, "Paint or erase freckles by hand, right on the face. Your touch-ups stay when you pick another look or move the sliders.");

            var row = Row(parent, "Freckle paint", height);
            var painter = row.AddComponent<FrecklePainter>();
            _painter = painter;
            var paint = AddTab(row.transform, "Paint");
            var erase = AddTab(row.transform, "Erase");
            AddTooltip(paint.gameObject, $"Paint freckles right on the face. Go over a spot again for more. {Key("Hold Shift")} to erase them.");
            AddTooltip(erase.gameObject, $"Erase freckles on the face, the look's and your painted ones alike. {Key("Hold Shift")} to paint for a moment.");

            var mirrorRow = Row(parent, "Freckle mirror", height);
            var mirror = AddTab(mirrorRow.transform, "Mirror");
            AddTooltip(mirror.gameObject, "Paints or erases both sides of the face at once. Mirror copies with small natural differences, so the two sides don't look identical; erasing copies exactly.");

            var size = AddBrushSlider(parent, "Brush size", FrecklePainter.MinSize, FrecklePainter.MaxSize, () => FrecklePainter.BrushSize, v => FrecklePainter.BrushSize = v);
            AddTooltip(size.Title, $"How big the brush is: the ring on the face shows it. You can also {Key("press [ and ]")} while painting.");
            var hint = CreateLabel(parent, "");
            hint.name = "Freckle paint hint";
            hint.fontSize *= NoteSize;
            { var c = hint.color; c.a = NoteAlpha; hint.color = c; }
#if UNITY_6000_0_OR_NEWER
            hint.textWrappingMode = TextWrappingModes.Normal;
#else
            hint.enableWordWrapping = true;
#endif
            hint.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var touchUps = AddTouchUpsNote(parent, height, out var note, out var remove);

            paint.Button.onClick.AddListener(() => painter.Use(FrecklePainter.Tool.Paint));
            erase.Button.onClick.AddListener(() => painter.Use(FrecklePainter.Tool.Erase));
            mirror.Button.onClick.AddListener(() => { FrecklePainter.Mirror = !FrecklePainter.Mirror; Show(painter.Painting); });
            remove.Button.onClick.AddListener(painter.Clear);
            painter.OnPaintingChanged += Show;
            OnFreckleRows(() =>
            {
                // The brush goes away with its block (the freckles off, or an archetype: no brush there).
                if ((!visible() || EditingArchetype) && painter.Painting) painter.SetPainting(false);
                Show(painter.Painting);
            });
            Show(false);
            return;

            void Show(bool painting)
            {
                // Archetypes have no brush: one painting would be stamped on every character they make. An archetype
                // that still holds touch-ups from an earlier build shows only the note with Remove touch-ups.
                bool shown = visible(), tools = shown && !EditingArchetype;
                painting &= tools;
                bool erasing = FrecklePainter.CurrentTool == FrecklePainter.Tool.Erase;
                title.gameObject.SetActive(tools);
                row.SetActive(tools);
                paint.SetSelected(painting && !erasing);
                erase.SetSelected(painting && erasing);
                mirrorRow.SetActive(painting);
                mirror.SetSelected(FrecklePainter.Mirror);
                size.gameObject.SetActive(painting);
                hint.gameObject.SetActive(painting);
                // Each shortcut kept on one line with its verb (no-break spaces), so a line never ends on "Hold Shift to".
                hint.text = !erasing
                    ? $"Drag to paint; go over a spot for more. {Key("Hold Shift")} to erase. {Key("[ and ]")} for size."
                    : $"Drag to erase; click one freckle to remove it. {Key("Hold Shift")} to paint. {Key("[ and ]")} for size.";
                size.Refresh((RangedFloat)FrecklePainter.BrushSize);
                touchUps.SetActive(shown && !string.IsNullOrEmpty(CurrentDetails.FrecklePaint));
                note.text = EditingArchetype
                    ? "Hand touch-ups: every character of this archetype gets them."
                    : "Hand touch-ups: looks and sliders don't change them.";
            }
        }

        // The line under the tools while the character has touch-ups: the note on the left, wrapping, and a small, quiet
        // button on the right (a smaller version of the panel's buttons, not a tool).
        private GameObject AddTouchUpsNote(Transform parent, float toolHeight, out TMP_Text note, out UISkinDetailTab remove)
        {
            var line = new GameObject("Freckle touch-ups", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
            line.transform.SetParent(parent, false);
            var layout = line.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 12;
            layout.padding = new RectOffset(0, 0, 2, 2);
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlHeight = layout.childControlWidth = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            line.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            note = CreateLabel(line.transform, "");
            note.name = "Touch-ups note";
            note.fontSize *= NoteSize;
#if UNITY_6000_0_OR_NEWER
            note.textWrappingMode = TextWrappingModes.Normal;
#else
            note.enableWordWrapping = true;
#endif
            note.alignment = TextAlignmentOptions.MidlineLeft;
            var colour = note.color; colour.a = NoteAlpha; note.color = colour;
            var noteSize = note.gameObject.AddComponent<LayoutElement>();
            noteSize.flexibleWidth = 1f;
            noteSize.minWidth = 0f;

            remove = AddTab(line.transform, "Remove touch-ups");
            var label = remove.GetComponentInChildren<TMP_Text>(true);
            foreach (var text in remove.GetComponentsInChildren<TMP_Text>(true)) text.fontSize *= .8f;
            var size = remove.GetComponent<LayoutElement>();
            float width = label != null ? label.GetPreferredValues(label.text).x : 120f;
            size.preferredWidth = Mathf.Ceil(width + 24f);
            size.minWidth = size.preferredWidth;
            size.flexibleWidth = 0f;
            size.preferredHeight = Mathf.Round(toolHeight * .7f);
            // Quieter than the tools: the label a little dimmer.
            if (label != null) { var c = label.color; c.a = .85f; label.color = c; }
            AddTooltip(remove.gameObject, () => (EditingArchetype
                ? "Removes all hand touch-ups on this archetype. Erased freckles come back. \n"
                : "Removes everything you painted and erased by hand. The look's freckles come back where you erased them. ")
                + $"{Key("Ctrl+Z")} brings the touch-ups back.");
            return line;
        }

        // A slider for a brush setting: one value, no dice.
        private UISkinDetailSlider AddBrushSlider(Transform parent, string title, float min, float max, System.Func<float> read, System.Action<float> write)
        {
            var slider = Instantiate(_sliderPrefab, parent);
            slider.name = title;
            slider.SingleValue = true;
            slider.Populate(title, min, max, value => write(value.Min), write, () => { });
            slider.RandomizeButton.gameObject.SetActive(false);
            slider.Refresh((RangedFloat)read());
            return slider;
        }
    }
}
