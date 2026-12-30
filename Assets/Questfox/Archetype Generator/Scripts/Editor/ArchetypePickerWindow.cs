using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    // Grid-based archetype picker (bundled defaults + saved archetype files), mirroring
    // RecipePickerWindow's UX — click a "None (click to choose...)" field to open this, click a
    // thumbnail to pick it, with search + category grouping.
    internal class ArchetypePickerWindow : EditorWindow
    {
        internal class ArchetypeEntry
        {
            public string Name;
            public string Category;
            public Texture2D Thumbnail;
            public CharacterRecipeSO PreloadedRecipe; // bundled default archetype — shared, never destroy.
            public RuntimeRecipeEntry RuntimeEntry;   // saved archetype file — loaded lazily on demand.
            private CharacterRecipeSO _cachedResolved;

            public CharacterRecipeSO Resolve()
            {
                if (PreloadedRecipe != null) return PreloadedRecipe;
                return _cachedResolved ??= RuntimeRecipeStore.Load(RuntimeEntry);
            }

            public void Cleanup()
            {
                if (Thumbnail != null) UnityEngine.Object.DestroyImmediate(Thumbnail);
                if (_cachedResolved != null) UnityEngine.Object.DestroyImmediate(_cachedResolved);
            }
        }

        private const int ThumbnailResolution = 128;
        private const float ThumbnailSize = 90f;
        private const float CellPadding = 10f;

        private const string DefaultCategory = "Default Archetypes";
        private const string SavedCategory = "Saved Archetypes";

        private Action<ArchetypeEntry> _onSelected;
        private readonly List<ArchetypeEntry> _entries = new();
        private readonly Dictionary<string, bool> _categoryExpanded = new();
        private ArchetypeEntry _pickedEntry;
        private Vector2 _scroll;
        private string _search = "";

        internal static void Open(Action<ArchetypeEntry> onSelected)
        {
            var window = CreateInstance<ArchetypePickerWindow>();
            window.titleContent = new GUIContent("Select Archetype");
            window._onSelected = onSelected;
            window.RefreshEntries();
            window.minSize = new Vector2(360, 300);
            window.ShowUtility();
        }

        // The picked entry's Thumbnail/resolved recipe transfer ownership to whoever received it via
        // _onSelected — only clean up the entries that weren't picked.
        private void OnDestroy()
        {
            foreach (var entry in _entries)
                if (entry != _pickedEntry)
                    entry.Cleanup();
        }

        private void RefreshEntries()
        {
            foreach (var entry in _entries)
                if (entry != _pickedEntry)
                    entry.Cleanup();
            _entries.Clear();

            foreach (var archetype in DefinitionsManager.Instance.GetDefaultArchetypes())
            {
                if (archetype == null) continue;
                _entries.Add(new ArchetypeEntry
                {
                    Name = archetype.NameWithoutSuffix,
                    Category = DefaultCategory,
                    Thumbnail = ThumbnailPreviewUtility.CompositeCharacterPreview(archetype, ThumbnailResolution),
                    PreloadedRecipe = archetype
                });
            }

            foreach (var runtimeEntry in RuntimeRecipeStore.GetEntries(true))
            {
                _entries.Add(new ArchetypeEntry
                {
                    Name = runtimeEntry.Name,
                    Category = SavedCategory,
                    Thumbnail = RuntimeRecipeStore.LoadThumbnail(runtimeEntry),
                    RuntimeEntry = runtimeEntry
                });
            }

            _entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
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
                EditorGUILayout.HelpBox("No archetypes found.", MessageType.Info);
                return;
            }

            var groups = filtered
                .GroupBy(e => e.Category)
                .OrderBy(g => g.Key == DefaultCategory ? 0 : 1)
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            float cellWidth = ThumbnailSize + CellPadding;
            int columns = Mathf.Max(1, Mathf.FloorToInt(position.width / cellWidth));

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var group in groups)
                DrawCategory(group.Key, group.ToList(), columns);
            EditorGUILayout.EndScrollView();
        }

        private void DrawCategory(string category, List<ArchetypeEntry> entries, int columns)
        {
            if (!_categoryExpanded.TryGetValue(category, out bool expanded))
                expanded = true;

            expanded = EditorGUILayout.Foldout(expanded, $"{category} ({entries.Count})", true, EditorStyles.foldoutHeader);
            _categoryExpanded[category] = expanded;
            if (!expanded) return;

            for (int i = 0; i < entries.Count; i += columns)
            {
                EditorGUILayout.BeginHorizontal();
                for (int c = 0; c < columns && i + c < entries.Count; c++)
                    DrawEntry(entries[i + c]);
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.Space(6);
        }

        private void DrawEntry(ArchetypeEntry entry)
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(ThumbnailSize));

            Rect thumbRect = GUILayoutUtility.GetRect(ThumbnailSize, ThumbnailSize, GUILayout.Width(ThumbnailSize), GUILayout.Height(ThumbnailSize));
            GUI.Box(thumbRect, GUIContent.none);
            if (entry.Thumbnail != null)
                GUI.DrawTexture(thumbRect, entry.Thumbnail, ScaleMode.ScaleToFit);

            if (GUI.Button(thumbRect, GUIContent.none, GUIStyle.none))
            {
                _pickedEntry = entry;
                _onSelected?.Invoke(entry);
                Close();
            }

            var labelStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter, wordWrap = true };
            GUILayout.Label(entry.Name, labelStyle, GUILayout.Width(ThumbnailSize));

            EditorGUILayout.EndVertical();
            GUILayout.Space(CellPadding * 0.5f);
        }
    }
}
