using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomPropertyDrawer(typeof(ArchetypeGeneratorExpressionMap))]
    internal class ArchetypeGeneratorExpressionMapDrawer : PropertyDrawer
    {
        private const float PadSize = 130f;
        private const float PreviewSize = 130f;
        private const float Spacing = 6f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            return EditorGUIUtility.singleLineHeight + Spacing + Mathf.Max(PadSize, PreviewSize)
                + Spacing + EditorGUIUtility.singleLineHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);

            SerializedProperty positionProp = property.FindPropertyRelative("_position");
            SerializedProperty mouthOpenProp = property.FindPropertyRelative("_mouthOpen");

            float y = position.y;
            Rect labelRect = new Rect(position.x, y, position.width, EditorGUIUtility.singleLineHeight);
            EditorGUI.LabelField(labelRect, label, EditorStyles.boldLabel);
            y += EditorGUIUtility.singleLineHeight + Spacing;

            Rect padRect = new Rect(position.x, y, PadSize, PadSize);
            Rect previewRect = new Rect(padRect.xMax + Spacing, y, PreviewSize, PreviewSize);
            y += Mathf.Max(PadSize, PreviewSize) + Spacing;

            Rect sliderRect = new Rect(position.x, y, position.width, EditorGUIUtility.singleLineHeight);

            Vector2 currentPosition = positionProp.vector2Value;
            bool draggingPad = DrawPad(padRect, positionProp, ref currentPosition);

            float currentMouthOpen = mouthOpenProp.floatValue;
            bool mouthLive = currentPosition.sqrMagnitude > 0.0001f;
            bool draggingSlider = DrawMouthOpenSlider(sliderRect, mouthOpenProp, ref currentMouthOpen, mouthLive);

            DrawPreview(previewRect, currentPosition, currentMouthOpen, draggingPad || draggingSlider);

            EditorGUI.EndProperty();
        }

        // Returns true while the pad is being actively dragged (i.e. this control currently owns
        // GUIUtility.hotControl), so the caller can skip the expensive preview re-render until release.
        private static bool DrawPad(Rect padRect, SerializedProperty positionProp, ref Vector2 currentPosition)
        {
            EditorGUI.DrawRect(padRect, EditorGUIUtility.isProSkin ? new Color(0.18f, 0.18f, 0.18f) : new Color(0.75f, 0.75f, 0.75f));
            DrawGridLines(padRect);
            DrawCornerLabels(padRect);

            Vector2 cursorPixel = PositionToPixel(padRect, currentPosition);
            const float cursorSize = 8f;
            EditorGUI.DrawRect(new Rect(cursorPixel.x - cursorSize * 0.5f, cursorPixel.y - cursorSize * 0.5f, cursorSize, cursorSize), Color.red);

            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            Event evt = Event.current;

            switch (evt.GetTypeForControl(controlId))
            {
                case EventType.MouseDown:
                    if (padRect.Contains(evt.mousePosition))
                    {
                        GUIUtility.hotControl = controlId;
                        ApplyDrag(padRect, evt.mousePosition, positionProp, ref currentPosition);
                        evt.Use();
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == controlId)
                    {
                        ApplyDrag(padRect, evt.mousePosition, positionProp, ref currentPosition);
                        evt.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        evt.Use();
                    }
                    break;
            }

            EditorGUIUtility.AddCursorRect(padRect, MouseCursor.MoveArrow);
            return GUIUtility.hotControl == controlId;
        }

        private static void ApplyDrag(Rect padRect, Vector2 mousePosition, SerializedProperty positionProp, ref Vector2 currentPosition)
        {
            Vector2 clamped = new Vector2(
                Mathf.Clamp(mousePosition.x, padRect.xMin, padRect.xMax),
                Mathf.Clamp(mousePosition.y, padRect.yMin, padRect.yMax));

            currentPosition = PixelToPosition(padRect, clamped);
            positionProp.vector2Value = currentPosition;
            positionProp.serializedObject.ApplyModifiedProperties();
        }

        // Same manual drag pattern as DrawPad, so the slider only commits its value (which the pad's
        // preview render keys off of) continuously, while the caller still only re-renders on release.
        private static bool DrawMouthOpenSlider(Rect rect, SerializedProperty mouthOpenProp, ref float currentValue, bool live)
        {
            using var dim = new EditorGUI.DisabledScope(!live);
            const float labelWidth = 70f;
            const float valueWidth = 32f;
            Rect labelRect = new Rect(rect.x, rect.y, labelWidth, rect.height);
            Rect valueRect = new Rect(rect.xMax - valueWidth, rect.y, valueWidth, rect.height);
            Rect trackRect = new Rect(labelRect.xMax + Spacing, rect.y, rect.width - labelWidth - valueWidth - Spacing * 2f, rect.height);

            string tooltip = live
                ? "Picks the emotion's open-mouth (1) or closed-mouth (0) version. It does not move the jaw: speech and face capture drive JawOpen separately."
                : "Pick an expression first: the middle of the map is the neutral face, which has no emotion. Mouth Open picks the emotion's open- or closed-mouth version; it does not move the jaw.";
            GUI.Label(labelRect, new GUIContent("Mouth Open", tooltip), EditorStyles.miniLabel);
            GUI.Label(valueRect, currentValue.ToString("0.00"), EditorStyles.miniLabel);

            EditorGUI.DrawRect(new Rect(trackRect.x, trackRect.y + trackRect.height * 0.5f - 1f, trackRect.width, 2f),
                EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.3f) : new Color(0f, 0f, 0f, 0.3f));

            const float handleSize = 10f;
            float handleX = Mathf.Lerp(trackRect.xMin, trackRect.xMax, currentValue);
            Rect handleRect = new Rect(handleX - handleSize * 0.5f, trackRect.y + trackRect.height * 0.5f - handleSize * 0.5f, handleSize, handleSize);
            EditorGUI.DrawRect(handleRect, live ? Color.red : new Color(1f, 0f, 0f, 0.35f));

            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            Event evt = Event.current;
            Rect interactRect = new Rect(trackRect.x - handleSize * 0.5f, rect.y, trackRect.width + handleSize, rect.height);
            if (!live)
            {
                GUI.Label(interactRect, new GUIContent("", tooltip));
                return false;
            }

            switch (evt.GetTypeForControl(controlId))
            {
                case EventType.MouseDown:
                    if (interactRect.Contains(evt.mousePosition))
                    {
                        GUIUtility.hotControl = controlId;
                        ApplySliderDrag(trackRect, evt.mousePosition, mouthOpenProp, ref currentValue);
                        evt.Use();
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == controlId)
                    {
                        ApplySliderDrag(trackRect, evt.mousePosition, mouthOpenProp, ref currentValue);
                        evt.Use();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        evt.Use();
                    }
                    break;
            }

            EditorGUIUtility.AddCursorRect(interactRect, MouseCursor.SlideArrow);
            return GUIUtility.hotControl == controlId;
        }

        private static void ApplySliderDrag(Rect trackRect, Vector2 mousePosition, SerializedProperty mouthOpenProp, ref float currentValue)
        {
            currentValue = Mathf.Clamp01(Mathf.InverseLerp(trackRect.xMin, trackRect.xMax, mousePosition.x));
            mouthOpenProp.floatValue = currentValue;
            mouthOpenProp.serializedObject.ApplyModifiedProperties();
        }

        // position.x in [-1,1] maps left-to-right; position.y in [-1,1] maps bottom-to-top
        // (matching ExpressionBlendSpace's "y=0 is bottom" grid), which is inverted relative to
        // IMGUI's top-down pixel Y.
        private static Vector2 PositionToPixel(Rect rect, Vector2 pos)
        {
            return new Vector2(
                Mathf.Lerp(rect.xMin, rect.xMax, (pos.x + 1f) * 0.5f),
                Mathf.Lerp(rect.yMax, rect.yMin, (pos.y + 1f) * 0.5f));
        }

        private static Vector2 PixelToPosition(Rect rect, Vector2 pixel)
        {
            return new Vector2(
                Mathf.InverseLerp(rect.xMin, rect.xMax, pixel.x) * 2f - 1f,
                Mathf.InverseLerp(rect.yMax, rect.yMin, pixel.y) * 2f - 1f);
        }

        private static void DrawGridLines(Rect padRect)
        {
            Color lineColor = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.15f) : new Color(0f, 0f, 0f, 0.15f);
            for (int i = 1; i < 3; i++)
            {
                float t = i / 3f;
                float x = Mathf.Lerp(padRect.xMin, padRect.xMax, t);
                float y = Mathf.Lerp(padRect.yMin, padRect.yMax, t);
                EditorGUI.DrawRect(new Rect(x, padRect.yMin, 1f, padRect.height), lineColor);
                EditorGUI.DrawRect(new Rect(padRect.xMin, y, padRect.width, 1f), lineColor);
            }
        }

        private static void DrawCornerLabels(Rect padRect)
        {
            var style = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 8
            };
            Color prevColor = GUI.color;
            GUI.color = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.6f) : new Color(0f, 0f, 0f, 0.6f);

            // Labels are placed on a rect inset from the pad's edges (rather than the edges
            // themselves) so a corner label's text sits fully inside the pad instead of spilling
            // outside it or under whatever is drawn below the field.
            const float labelWidth = 36f;
            const float labelHeight = 12f;
            const float margin = 20f;
            Rect labelBoundsRect = new Rect(
                padRect.x + margin, padRect.y + margin,
                padRect.width - margin * 2f, padRect.height - margin * 2f);

            foreach (var (gx, gy, name) in ExpressionBlendSpace.Grid)
            {
                if (name == null) continue;

                Vector2 gridPosition = new Vector2(gx - 1f, gy - 1f); // gx/gy in [0,2] -> [-1,1]
                Vector2 pixel = PositionToPixel(labelBoundsRect, gridPosition);
                string shortName = name.StartsWith("EX_") ? name.Substring(3) : name;
                Rect labelRect = new Rect(pixel.x - labelWidth * 0.5f, pixel.y - labelHeight * 0.5f, labelWidth, labelHeight);
                GUI.Label(labelRect, shortName, style);
            }

            GUI.color = prevColor;
        }

        // While dragging (pad or slider), the position/mouthOpen values are already updating live for
        // the cursor dot and slider handle, but we only pay for a fresh face render once the mouse is
        // released — dragging instead just keeps showing the last rendered texture.
        private static void DrawPreview(Rect previewRect, Vector2 position, float mouthOpen, bool isDragging)
        {
            GUI.Box(previewRect, GUIContent.none);

            Texture2D preview = isDragging
                ? ExpressionMapPreviewRenderer.PeekCachedPreview()
                : ExpressionMapPreviewRenderer.GetPreview(position, mouthOpen);
            if (preview != null)
                GUI.DrawTexture(previewRect, preview, ScaleMode.ScaleToFit);
        }
    }
}
