using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(BlendShapeTranslationSO))]
    internal class BlendShapeTranslationSOEditor : UnityEditor.Editor
    {
        private SerializedProperty categoriesProp;
        private SerializedProperty magicaOverrideCategoriesProp;

        private const float RemoveButtonWidth = 22f;
        private const float MinMaxWidth = 58f;
        private const float FoldoutWidth = 14f;
        private const float InvertWidth = 50f;
        private const float FieldGap = 6f;

        // Reorderable lists (one per category's Translations array) so drag state survives across
        // OnInspectorGUI calls; keyed by propertyPath since that's unique per category/root list.
        private class TranslationListState
        {
            public ReorderableList List;
            public int PendingRemoveIndex = -1;
        }
        private readonly Dictionary<string, TranslationListState> _translationLists = new();

        private void OnEnable()
        {
            categoriesProp = serializedObject.FindProperty("BlendShapeTranslations");
            magicaOverrideCategoriesProp = serializedObject.FindProperty("BlendShapeMagicaActiveOverrideTranslations");
            _translationLists.Clear();
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawCategoryList(categoriesProp);

            if (GUILayout.Button("Add Category"))
            {
                categoriesProp.InsertArrayElementAtIndex(categoriesProp.arraySize);
                _translationLists.Clear();
            }

            EditorGUILayout.Space(16);
            EditorGUILayout.LabelField("MAGICA", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Entries here override the limits above for the same blend shape while a character's Magica Cloth is active.", MessageType.None);
            EditorGUILayout.Space(4);

            DrawCategoryList(magicaOverrideCategoriesProp);

            if (GUILayout.Button("Add Category"))
            {
                magicaOverrideCategoriesProp.InsertArrayElementAtIndex(magicaOverrideCategoriesProp.arraySize);
                _translationLists.Clear();
            }

            serializedObject.ApplyModifiedProperties();
        }

        private void DrawCategoryList(SerializedProperty categoriesListProp)
        {
            for (int i = 0; i < categoriesListProp.arraySize; i++)
            {
                var block = categoriesListProp.GetArrayElementAtIndex(i);
                var category = block.FindPropertyRelative("Category");
                var translations = block.FindPropertyRelative("Translations");

                DrawCategoryBlock(categoriesListProp, i, category, translations);

                EditorGUILayout.Space(10);
            }
        }

        private void DrawCategoryBlock(SerializedProperty categoriesListProp, int index, SerializedProperty category, SerializedProperty translations)
        {
            EditorGUILayout.BeginVertical("box");

            // Header
            EditorGUILayout.BeginHorizontal();

            EditorGUILayout.BeginVertical(GUILayout.Width(FoldoutWidth));
            category.isExpanded = EditorGUILayout.Foldout(category.isExpanded, GUIContent.none, true);
            EditorGUILayout.EndVertical();

            category.enumValueIndex =
                EditorGUILayout.Popup(category.enumValueIndex, category.enumDisplayNames);

            GUILayout.FlexibleSpace();

            if (GUILayout.Button("Remove", GUILayout.Width(70)))
            {
                categoriesListProp.DeleteArrayElementAtIndex(index);
                _translationLists.Clear();

                EditorGUILayout.EndHorizontal();
                EditorGUILayout.EndVertical();
                return;
            }

            EditorGUILayout.EndHorizontal();

            if (!category.isExpanded)
            {
                EditorGUILayout.EndVertical();
                return;
            }

            EditorGUILayout.Space(4);

            DrawColumnHeaders();
            DrawTranslationsList(translations);

            EditorGUILayout.Space(4);

            if (GUILayout.Button("Add Entry"))
            {
                translations.InsertArrayElementAtIndex(translations.arraySize);
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawTranslationsList(SerializedProperty translations)
        {
            var state = GetOrCreateTranslationListState(translations);
            state.List.DoLayoutList();

            if (state.PendingRemoveIndex >= 0)
            {
                translations.DeleteArrayElementAtIndex(state.PendingRemoveIndex);
                state.PendingRemoveIndex = -1;
            }
        }

        private TranslationListState GetOrCreateTranslationListState(SerializedProperty translations)
        {
            string key = translations.propertyPath;
            if (_translationLists.TryGetValue(key, out var state))
            {
                state.List.serializedProperty = translations;
                return state;
            }

            state = new TranslationListState();
            state.List = new ReorderableList(translations.serializedObject, translations, true, false, false, false)
            {
                headerHeight = 0,
                elementHeightCallback = elementIndex => GetElementHeight(translations, elementIndex),
                drawElementCallback = (rect, elementIndex, _, _) => DrawTranslationElement(translations, rect, elementIndex, state)
            };
            _translationLists[key] = state;
            return state;
        }

        private static float RowStep => EditorGUIUtility.singleLineHeight + 2f;

        private static float GetElementHeight(SerializedProperty translations, int index)
        {
            var element = translations.GetArrayElementAtIndex(index);
            float height = RowStep;

            var maxSum = element.FindPropertyRelative("MaxSum");
            if (maxSum.floatValue >= 0)
            {
                var maxSumWith = element.FindPropertyRelative("MaxSumWith");
                height += RowStep * (maxSumWith.arraySize + 2); // label row + one per partner + add-button row
            }

            height += RowStep; // "Tie Movement:" label + Add Tie button row

            var tieMovementTo = element.FindPropertyRelative("TieMovementTo");
            for (int t = 0; t < tieMovementTo.arraySize; t++)
            {
                var tie = tieMovementTo.GetArrayElementAtIndex(t);
                var values = tie.FindPropertyRelative("Values");
                // tie entry row + Value/Result header row + one per point + add-point row
                height += RowStep * (values.arraySize + 3);
            }

            return height;
        }

        private void DrawTranslationElement(SerializedProperty translations, Rect rect, int index, TranslationListState state)
        {
            var element = translations.GetArrayElementAtIndex(index);

            var blend = element.FindPropertyRelative("BlendShape");
            var negative = element.FindPropertyRelative("NegativeBlendShape");
            var uiName = element.FindPropertyRelative("UIName");
            var limitMin = element.FindPropertyRelative("LimitMin");
            var limitMax = element.FindPropertyRelative("LimitMax");
            var negativeLimitMin = element.FindPropertyRelative("NegativeLimitMin");
            var negativeLimitMax = element.FindPropertyRelative("NegativeLimitMax");
            var invert = element.FindPropertyRelative("Invert");
            var maxSum = element.FindPropertyRelative("MaxSum");
            var maxSumWith = element.FindPropertyRelative("MaxSumWith");
            var tieMovementTo = element.FindPropertyRelative("TieMovementTo");

            float rowH = EditorGUIUtility.singleLineHeight;
            float y = rect.y + 1f;

            float fixedW = MinMaxWidth * 5 + InvertWidth + FieldGap * 6 + RemoveButtonWidth;
            float flexW = Mathf.Max(40f, (rect.width - fixedW) / 3f);

            float x = rect.x;
            var blendRect      = new Rect(x, y, flexW, rowH); x += flexW;
            var negRect        = new Rect(x, y, flexW, rowH); x += flexW;
            var uiNameRect     = new Rect(x, y, flexW, rowH); x += flexW;
            var limitMinRect   = new Rect(x, y, MinMaxWidth, rowH); x += MinMaxWidth + FieldGap;
            var limitMaxRect   = new Rect(x, y, MinMaxWidth, rowH); x += MinMaxWidth + FieldGap;
            var negMinRect     = new Rect(x, y, MinMaxWidth, rowH); x += MinMaxWidth + FieldGap;
            var negMaxRect     = new Rect(x, y, MinMaxWidth, rowH); x += MinMaxWidth + FieldGap;
            var invertRect     = new Rect(x, y, InvertWidth, rowH); x += InvertWidth + FieldGap;
            var maxSumRect     = new Rect(x, y, MinMaxWidth, rowH); x += MinMaxWidth + FieldGap;
            var removeRect     = new Rect(x, y, RemoveButtonWidth, rowH);

            blend.stringValue = EditorGUI.TextField(blendRect, blend.stringValue);
            negative.stringValue = EditorGUI.TextField(negRect, negative.stringValue);
            uiName.stringValue = EditorGUI.TextField(uiNameRect, uiName.stringValue);
            limitMin.floatValue = EditorGUI.FloatField(limitMinRect, limitMin.floatValue);
            limitMax.floatValue = EditorGUI.FloatField(limitMaxRect, limitMax.floatValue);
            negativeLimitMin.floatValue = EditorGUI.FloatField(negMinRect, negativeLimitMin.floatValue);
            negativeLimitMax.floatValue = EditorGUI.FloatField(negMaxRect, negativeLimitMax.floatValue);
            invert.boolValue = EditorGUI.Toggle(invertRect, invert.boolValue);
            maxSum.floatValue = EditorGUI.FloatField(maxSumRect, maxSum.floatValue);

            if (GUI.Button(removeRect, "X"))
                state.PendingRemoveIndex = index;

            y += RowStep;

            if (maxSum.floatValue >= 0)
            {
                DrawMaxSumWith(maxSumWith, rect, y);
                y += RowStep * (maxSumWith.arraySize + 2);
            }

            DrawTieMovementTo(tieMovementTo, rect, y);
        }

        // Only shown once Max Sum is set to something >= 0 — keeps the table compact for the common
        // case where a translation doesn't use this at all.
        private void DrawMaxSumWith(SerializedProperty maxSumWithProp, Rect rowRect, float y)
        {
            float rowH = EditorGUIUtility.singleLineHeight;
            float indent = rowRect.x + FoldoutWidth + 90f;

            EditorGUI.LabelField(new Rect(rowRect.x, y, 90f, rowH), "Max Sum With:");
            y += RowStep;

            int removeIndex = -1;
            for (int i = 0; i < maxSumWithProp.arraySize; i++)
            {
                var element = maxSumWithProp.GetArrayElementAtIndex(i);
                var name = element.FindPropertyRelative("BlendShapeName");
                var invert = element.FindPropertyRelative("Invert");

                float x = indent;
                var nameRect = new Rect(x, y, 100f, rowH); x += 104f;
                var invertLabelRect = new Rect(x, y, InvertWidth, rowH); x += InvertWidth;
                var invertRect = new Rect(x, y, InvertWidth, rowH); x += InvertWidth;
                var removeRect = new Rect(x, y, RemoveButtonWidth, rowH);

                name.stringValue = EditorGUI.TextField(nameRect, name.stringValue);
                EditorGUI.LabelField(invertLabelRect, "Invert");
                invert.boolValue = EditorGUI.Toggle(invertRect, invert.boolValue);
                if (GUI.Button(removeRect, "x"))
                    removeIndex = i;

                y += RowStep;
            }

            if (removeIndex >= 0)
                maxSumWithProp.DeleteArrayElementAtIndex(removeIndex);

            if (GUI.Button(new Rect(indent, y, RemoveButtonWidth, rowH), "+"))
                maxSumWithProp.InsertArrayElementAtIndex(maxSumWithProp.arraySize);
        }

        private void DrawTieMovementTo(SerializedProperty tieMovementToProp, Rect rowRect, float y)
        {
            float rowH = EditorGUIUtility.singleLineHeight;
            float indent = rowRect.x + FoldoutWidth + 90f;

            EditorGUI.LabelField(new Rect(rowRect.x, y, 90f, rowH), "Tie Movement:");
            if (GUI.Button(new Rect(indent, y, 90f, rowH), "Add Tie"))
                tieMovementToProp.InsertArrayElementAtIndex(tieMovementToProp.arraySize);
            y += RowStep;

            int removeTieIndex = -1;
            for (int t = 0; t < tieMovementToProp.arraySize; t++)
            {
                var tie = tieMovementToProp.GetArrayElementAtIndex(t);
                var blendShapeName = tie.FindPropertyRelative("BlendShapeName");
                var values = tie.FindPropertyRelative("Values");

                float x = indent;
                var nameRect = new Rect(x, y, 150f, rowH); x += 150f + FieldGap;
                var removeRect = new Rect(x, y, RemoveButtonWidth, rowH);

                blendShapeName.stringValue = EditorGUI.TextField(nameRect, blendShapeName.stringValue);
                if (GUI.Button(removeRect, "x"))
                    removeTieIndex = t;
                y += RowStep;

                y = DrawTieMovementValues(values, indent, y);
            }

            if (removeTieIndex >= 0)
                tieMovementToProp.DeleteArrayElementAtIndex(removeTieIndex);
        }

        private static float DrawTieMovementValues(SerializedProperty valuesProp, float indent, float y)
        {
            float rowH = EditorGUIUtility.singleLineHeight;

            var valueLabelRect = new Rect(indent, y, MinMaxWidth, rowH);
            var resultLabelRect = new Rect(indent + MinMaxWidth + FieldGap, y, MinMaxWidth, rowH);
            EditorGUI.LabelField(valueLabelRect, "Value", EditorStyles.miniLabel);
            EditorGUI.LabelField(resultLabelRect, "Result", EditorStyles.miniLabel);
            y += RowStep;

            int removeIndex = -1;
            for (int i = 0; i < valuesProp.arraySize; i++)
            {
                var element = valuesProp.GetArrayElementAtIndex(i);
                var value = element.FindPropertyRelative("Value");
                var result = element.FindPropertyRelative("Result");

                float x = indent;
                var valueRect = new Rect(x, y, MinMaxWidth, rowH); x += MinMaxWidth + FieldGap;
                var resultRect = new Rect(x, y, MinMaxWidth, rowH); x += MinMaxWidth + FieldGap;
                var removeRect = new Rect(x, y, RemoveButtonWidth, rowH);

                value.floatValue = EditorGUI.FloatField(valueRect, value.floatValue);
                result.floatValue = EditorGUI.FloatField(resultRect, result.floatValue);
                if (GUI.Button(removeRect, "x"))
                    removeIndex = i;

                y += RowStep;
            }

            if (removeIndex >= 0)
                valuesProp.DeleteArrayElementAtIndex(removeIndex);

            if (GUI.Button(new Rect(indent, y, RemoveButtonWidth, rowH), "+"))
                valuesProp.InsertArrayElementAtIndex(valuesProp.arraySize);
            y += RowStep;

            return y;
        }

        private void DrawColumnHeaders()
        {
            EditorGUILayout.BeginHorizontal();

            GUILayout.Space(FoldoutWidth);
            GUILayout.Label("Blend Shape", EditorStyles.boldLabel);
            GUILayout.Label("Negative", EditorStyles.boldLabel);
            GUILayout.Label("UI Name", EditorStyles.boldLabel);

            GUILayout.Label("Min",
                EditorStyles.boldLabel,
                GUILayout.Width(MinMaxWidth));
            GUILayout.Space(FieldGap);

            GUILayout.Label("Max",
                EditorStyles.boldLabel,
                GUILayout.Width(MinMaxWidth));
            GUILayout.Space(FieldGap);

            GUILayout.Label("Neg Min",
                EditorStyles.boldLabel,
                GUILayout.Width(MinMaxWidth));
            GUILayout.Space(FieldGap);

            GUILayout.Label("Neg Max",
                EditorStyles.boldLabel,
                GUILayout.Width(MinMaxWidth));
            GUILayout.Space(FieldGap);

            GUILayout.Label("Invert",
                EditorStyles.boldLabel,
                GUILayout.Width(InvertWidth));
            GUILayout.Space(FieldGap);

            GUILayout.Label("Max Sum",
                EditorStyles.boldLabel,
                GUILayout.Width(MinMaxWidth));
            GUILayout.Space(FieldGap);

            GUILayout.Space(RemoveButtonWidth);

            EditorGUILayout.EndHorizontal();
        }
    }
}
