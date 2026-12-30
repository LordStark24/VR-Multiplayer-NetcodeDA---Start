using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal class AppearanceOptionPickerWindow : EditorWindow
    {
        private class OptionEntry
        {
            public DefinitionBaseSO Definition;
            public string Name;
            public string GenderGroup;
            public string TypeGroup;
            public string SubGroup;
        }

        private const float ThumbnailSize = 90f;
        private const float CellPadding = 10f;
        private const int ThumbnailResolution = 128;
        private const float GenderTabHeight = 26f;

        private static readonly Color SelectionColor = new Color(0.24f, 0.49f, 0.9f);

        // Concrete types in this order appear first; any other type found is appended alphabetically.
        private static readonly string[] PreferredTypeOrder =
        {
            "Hair Definition SO", "Top Definition SO", "Bottom Definition SO",
            "Top Bottom Definition SO", "Accessory Definition SO", "Facial Hair Definition SO",
            "Feet Definition SO", "Hands Definition SO"
        };

        private Action<DefinitionBaseSO> _onSelected;
        private Action<List<DefinitionBaseSO>> _onMultipleSelected;
        private bool _multiSelect;
        private readonly HashSet<DefinitionBaseSO> _selectedItems = new HashSet<DefinitionBaseSO>();
        private readonly List<OptionEntry> _entries = new List<OptionEntry>();
        private Vector2 _scroll;
        private string _search = "";
        private GUIStyle _genderTabStyle;

        // Foldout state persists across reopens (and Editor restarts) via EditorPrefs, keyed by
        // the same Gender/Type/SubGroup path used to nest the foldouts, so e.g. collapsing "Male"
        // stays collapsed the next time this popup is opened.
        private const string FoldoutPrefPrefix = "QFS.AppearanceOptionPicker.Foldout.";

        private static bool GetFoldout(string key) => EditorPrefs.GetBool(FoldoutPrefPrefix + key, true);
        private static void SetFoldout(string key, bool value) => EditorPrefs.SetBool(FoldoutPrefPrefix + key, value);

        internal static void Open(Action<DefinitionBaseSO> onSelected)
        {
            var window = CreateInstance<AppearanceOptionPickerWindow>();
            window.titleContent = new GUIContent("Select Appearance Option");
            window._onSelected = onSelected;
            window.RefreshEntries();
            window.minSize = new Vector2(360, 300);
            window.ShowUtility();
        }

        // Lets the user tick multiple thumbnails before confirming with a button, instead of
        // closing immediately on the first click.
        internal static void OpenMultiple(Action<List<DefinitionBaseSO>> onSelected)
        {
            var window = CreateInstance<AppearanceOptionPickerWindow>();
            window.titleContent = new GUIContent("Select Appearance Options");
            window._onMultipleSelected = onSelected;
            window._multiSelect = true;
            window.RefreshEntries();
            window.minSize = new Vector2(360, 300);
            window.ShowUtility();
        }

        private void RefreshEntries()
        {
            _entries.Clear();

            BodyDefinitionSO maleBody = AppearanceOptionDisplayUtility.FindBodyById(AppearanceOptionDisplayUtility.MaleBodyId);
            BodyDefinitionSO femaleBody = AppearanceOptionDisplayUtility.FindBodyById(AppearanceOptionDisplayUtility.FemaleBodyId);

            foreach (var guid in AssetDatabase.FindAssets("t:DefinitionBaseSO"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var definition = AssetDatabase.LoadAssetAtPath<DefinitionBaseSO>(path);

                // Bodies aren't an "appearance option" of a body — they're the thing everything
                // else is attached to — so they're excluded from this picker entirely.
                if (definition == null || definition is BodyDefinitionSO || !definition.ExposeInGenerator)
                    continue;

                foreach (string genderGroup in AppearanceOptionDisplayUtility.GetGenderGroups(definition, maleBody, femaleBody))
                {
                    _entries.Add(new OptionEntry
                    {
                        Definition = definition,
                        Name = AppearanceOptionDisplayUtility.GetDisplayName(definition),
                        GenderGroup = genderGroup,
                        TypeGroup = ObjectNames.NicifyVariableName(definition.GetType().Name),
                        SubGroup = GetSubGroup(definition)
                    });
                }
            }

            _entries.Sort((a, b) =>
            {
                int emptyCompare = AppearanceOptionDisplayUtility.IsEmptyOption(b.Definition)
                    .CompareTo(AppearanceOptionDisplayUtility.IsEmptyOption(a.Definition));
                return emptyCompare != 0 ? emptyCompare : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        // Per-type sub-category used to further split a type group's grid — accessories by
        // slot (Glasses, Hat, ...), hair by whether it's a bangs layer rather than a full hairstyle.
        private static string GetSubGroup(DefinitionBaseSO definition)
        {
            if (definition is AccessoryDefinitionSO accessory)
                return accessory.AccessoryType.ToString();

            if (definition is HairDefinitionSO hair)
                return hair.IsHairBang ? "Bangs" : "Hairstyles";

            return null;
        }

        private static int TypeOrder(string typeGroup)
        {
            int index = Array.IndexOf(PreferredTypeOrder, typeGroup);
            return index >= 0 ? index : PreferredTypeOrder.Length;
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(4);
            _search = EditorGUILayout.TextField("Search", _search);
            EditorGUILayout.Space(4);

            var filtered = string.IsNullOrEmpty(_search)
                ? _entries
                : _entries.Where(e => e.Name.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            if (filtered.Count == 0)
            {
                EditorGUILayout.HelpBox("No appearance options found.", MessageType.Info);
                return;
            }

            var groups = filtered
                .GroupBy(e => e.GenderGroup)
                .OrderBy(g => AppearanceOptionDisplayUtility.GenderOrder(g.Key));

            float cellWidth = ThumbnailSize + CellPadding;
            int columns = Mathf.Max(1, Mathf.FloorToInt(position.width / cellWidth));

            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            foreach (var group in groups)
                DrawGenderTab(group.Key, group.ToList(), columns);

            EditorGUILayout.EndScrollView();

            if (_multiSelect)
                DrawMultiSelectFooter();
        }

        private void DrawMultiSelectFooter()
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();

            using (new EditorGUI.DisabledScope(_selectedItems.Count == 0))
            {
                if (GUILayout.Button($"Add Selected ({_selectedItems.Count})"))
                {
                    _onMultipleSelected?.Invoke(_selectedItems.ToList());
                    Close();
                }
            }

            if (GUILayout.Button("Cancel", GUILayout.Width(60)))
                Close();

            EditorGUILayout.EndHorizontal();
        }

        private GUIStyle GenderTabStyle => _genderTabStyle ??= new GUIStyle(EditorStyles.foldoutHeader)
        {
            fontSize = 13,
            fontStyle = FontStyle.Bold
        };

        private void DrawGenderTab(string genderGroup, List<OptionEntry> entries, int columns)
        {
            string key = "Gender/" + genderGroup;
            bool expanded = GetFoldout(key);

            Rect bandRect = GUILayoutUtility.GetRect(0, GenderTabHeight, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(bandRect, EditorGUIUtility.isProSkin ? new Color(0.16f, 0.16f, 0.16f) : new Color(0.7f, 0.7f, 0.7f));

            string label = $"{genderGroup} ({entries.Count})";
            expanded = EditorGUI.Foldout(bandRect, expanded, label, true, GenderTabStyle);
            SetFoldout(key, expanded);

            if (!expanded)
                return;

            EditorGUILayout.Space(2);
            EditorGUI.indentLevel++;

            var typeGroups = entries
                .GroupBy(e => e.TypeGroup)
                .OrderBy(g => TypeOrder(g.Key))
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var typeGroup in typeGroups)
                DrawTypeGroup(genderGroup, typeGroup.Key, typeGroup.ToList(), columns);

            EditorGUI.indentLevel--;
            EditorGUILayout.Space(8);
        }

        private void DrawTypeGroup(string genderGroup, string typeGroup, List<OptionEntry> entries, int columns)
        {
            string typeKey = "Type/" + genderGroup + "/" + typeGroup;
            bool expanded = GetFoldout(typeKey);

            string label = $"{typeGroup} ({entries.Count})";
            expanded = EditorGUILayout.Foldout(expanded, label, true, EditorStyles.foldoutHeader);
            SetFoldout(typeKey, expanded);

            if (!expanded)
                return;

            bool hasSubGroups = entries.Any(e => !string.IsNullOrEmpty(e.SubGroup));
            if (hasSubGroups)
            {
                EditorGUI.indentLevel++;

                var subgroups = entries
                    .GroupBy(e => string.IsNullOrEmpty(e.SubGroup) ? "Other" : e.SubGroup)
                    .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

                foreach (var subgroup in subgroups)
                    DrawSubGroup(typeKey, subgroup.Key, subgroup.ToList(), columns);

                EditorGUI.indentLevel--;
            }
            else
            {
                DrawEntryGrid(entries, columns);
            }

            EditorGUILayout.Space(6);
        }

        private void DrawSubGroup(string typeKey, string subGroup, List<OptionEntry> entries, int columns)
        {
            string key = typeKey + "/" + subGroup;
            bool expanded = GetFoldout(key);

            string label = $"{subGroup} ({entries.Count})";
            expanded = EditorGUILayout.Foldout(expanded, label, true);
            SetFoldout(key, expanded);

            if (!expanded)
                return;

            DrawEntryGrid(entries, columns);
            EditorGUILayout.Space(4);
        }

        private void DrawEntryGrid(List<OptionEntry> entries, int columns)
        {
            for (int i = 0; i < entries.Count; i += columns)
            {
                EditorGUILayout.BeginHorizontal();
                for (int c = 0; c < columns && i + c < entries.Count; c++)
                    DrawEntry(entries[i + c]);
                EditorGUILayout.EndHorizontal();
            }
        }

        private void DrawEntry(OptionEntry entry)
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(ThumbnailSize));

            Rect thumbRect = GUILayoutUtility.GetRect(ThumbnailSize, ThumbnailSize, GUILayout.Width(ThumbnailSize), GUILayout.Height(ThumbnailSize));

            if (AppearanceOptionDisplayUtility.IsEmptyOption(entry.Definition))
            {
                ArchetypeGeneratorAppearanceOptionDrawer.DrawEmptyIcon(thumbRect);
            }
            else
            {
                GUI.Box(thumbRect, GUIContent.none);
                Texture2D thumb = ThumbnailPreviewUtility.GetPreviewOnBlack(entry.Definition, ThumbnailResolution);
                if (thumb != null)
                    EditorGUI.DrawPreviewTexture(thumbRect, thumb, null, ScaleMode.ScaleToFit);
            }

            bool isSelected = _multiSelect && _selectedItems.Contains(entry.Definition);
            if (isSelected)
            {
                const float border = 3f;
                EditorGUI.DrawRect(new Rect(thumbRect.x, thumbRect.y, thumbRect.width, border), SelectionColor);
                EditorGUI.DrawRect(new Rect(thumbRect.x, thumbRect.yMax - border, thumbRect.width, border), SelectionColor);
                EditorGUI.DrawRect(new Rect(thumbRect.x, thumbRect.y, border, thumbRect.height), SelectionColor);
                EditorGUI.DrawRect(new Rect(thumbRect.xMax - border, thumbRect.y, border, thumbRect.height), SelectionColor);
            }

            if (GUI.Button(thumbRect, GUIContent.none, GUIStyle.none))
            {
                if (_multiSelect)
                {
                    if (!_selectedItems.Remove(entry.Definition))
                        _selectedItems.Add(entry.Definition);
                }
                else
                {
                    _onSelected?.Invoke(entry.Definition);
                    Close();
                }
            }

            var labelStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.UpperCenter,
                wordWrap = true
            };
            GUILayout.Label(entry.Name, labelStyle, GUILayout.Width(ThumbnailSize));

            EditorGUILayout.EndVertical();
            GUILayout.Space(CellPadding * 0.5f);
        }
    }
}
