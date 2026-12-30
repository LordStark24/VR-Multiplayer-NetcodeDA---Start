using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal class RecipePickerWindow : EditorWindow
    {
        private class RecipeEntry
        {
            public TextAsset Recipe;
            public string Name;
            public Texture2D FaceThumbnail;
            public string Category;
            public bool IsDefault;
            public string DefaultLabel;
        }

        private const float ThumbnailSize = 90f;
        private const float CellPadding = 10f;

        // Categories in this order appear first (matching the Resources/Recipes/* folder layout);
        // any other folder name found is appended alphabetically after these.
        private static readonly string[] PreferredCategoryOrder = { "Characters", "Default Characters", "Archetypes", "Default Archetypes" };

        private Action<TextAsset> _onSelected;
        private readonly List<RecipeEntry> _entries = new List<RecipeEntry>();
        private readonly Dictionary<string, bool> _categoryExpanded = new Dictionary<string, bool>();
        private Vector2 _scroll;
        private string _search = "";

        internal static void Open(Action<TextAsset> onSelected)
        {
            var window = CreateInstance<RecipePickerWindow>();
            window.titleContent = new GUIContent("Select Character Recipe");
            window._onSelected = onSelected;
            window.RefreshEntries();
            window.minSize = new Vector2(360, 300);
            window.ShowUtility();
        }

        private void RefreshEntries()
        {
            _entries.Clear();

            foreach (var guid in AssetDatabase.FindAssets("t:TextAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.Contains("/Resources/") || !path.EndsWith(".json"))
                    continue;

                string basePath = path.Substring(0, path.Length - ".json".Length);
                Texture2D faceTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(basePath + "_FaceTexture.png");
                Texture2D bodyTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(basePath + "_Texture.png");

                // Only files paired with a rendered screenshot are treated as character recipes.
                if (faceTexture == null && bodyTexture == null)
                    continue;

                var recipe = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                if (recipe == null)
                    continue;

                _entries.Add(new RecipeEntry
                {
                    Recipe = recipe,
                    Name = recipe.name,
                    FaceThumbnail = faceTexture != null ? faceTexture : bodyTexture,
                    Category = GetCategory(path)
                });
            }

            foreach (var recipe in DefaultArchetypeUtility.GetDefaultArchetypes())
            {
                if (recipe == null) continue;

                _entries.Add(new RecipeEntry
                {
                    Recipe = recipe,
                    Name = recipe.name,
                    FaceThumbnail = null,
                    Category = "Default",
                    IsDefault = true,
                    DefaultLabel = "DEFAULT " + DefaultArchetypeUtility.GuessGenderLabel(recipe.name)
                });
            }

            _entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        }

        private static string GetCategory(string assetPath)
        {
            string directory = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(directory))
                return "Other";

            int lastSlash = directory.LastIndexOf('/');
            return lastSlash >= 0 ? directory.Substring(lastSlash + 1) : directory;
        }

        private static int CategoryOrder(string category)
        {
            int index = Array.IndexOf(PreferredCategoryOrder, category);
            return index >= 0 ? index : PreferredCategoryOrder.Length;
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
                EditorGUILayout.HelpBox("No character recipes found under any Resources folder.", MessageType.Info);
                return;
            }

            var defaultEntries = filtered.Where(e => e.IsDefault).ToList();
            var groups = filtered
                .Where(e => !e.IsDefault)
                .GroupBy(e => e.Category)
                .OrderBy(g => CategoryOrder(g.Key))
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            float cellWidth = ThumbnailSize + CellPadding;
            int columns = Mathf.Max(1, Mathf.FloorToInt(position.width / cellWidth));

            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            if (defaultEntries.Count > 0)
                DrawCategory("Default", defaultEntries, columns);

            foreach (var group in groups)
                DrawCategory(group.Key, group.ToList(), columns);

            EditorGUILayout.EndScrollView();
        }

        private void DrawCategory(string category, List<RecipeEntry> entries, int columns)
        {
            if (!_categoryExpanded.TryGetValue(category, out bool expanded))
                expanded = true;

            string label = $"{category} ({entries.Count})";
            expanded = EditorGUILayout.Foldout(expanded, label, true, EditorStyles.foldoutHeader);
            _categoryExpanded[category] = expanded;

            if (!expanded)
                return;

            for (int i = 0; i < entries.Count; i += columns)
            {
                EditorGUILayout.BeginHorizontal();
                for (int c = 0; c < columns && i + c < entries.Count; c++)
                    DrawEntry(entries[i + c]);
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.Space(6);
        }

        private void DrawEntry(RecipeEntry entry)
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(ThumbnailSize));

            Rect thumbRect = GUILayoutUtility.GetRect(ThumbnailSize, ThumbnailSize, GUILayout.Width(ThumbnailSize), GUILayout.Height(ThumbnailSize));
            GUI.Box(thumbRect, GUIContent.none);

            if (entry.IsDefault)
            {
                var defaultLabelStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 14,
                    wordWrap = true
                };
                GUI.Label(thumbRect, entry.DefaultLabel, defaultLabelStyle);
            }
            else
            {
                RecipeThumbnailUtility.DrawAspectFit(thumbRect, entry.FaceThumbnail);
            }

            if (GUI.Button(thumbRect, GUIContent.none, GUIStyle.none))
            {
                _onSelected?.Invoke(entry.Recipe);
                Close();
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
