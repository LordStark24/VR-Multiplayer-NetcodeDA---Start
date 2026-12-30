using System;
using UnityEditor;
using UnityEngine;

namespace QFS.MagicaPreBuild
{
    internal sealed class MagicaRecipeSelectionWindow : EditorWindow
    {
        private CharacterRecipeSO[] _recipes = Array.Empty<CharacterRecipeSO>();
        private bool[] _selected = Array.Empty<bool>();
        private string[] _signatures = Array.Empty<string>();
        private Vector2 _scroll;

        internal static void ShowRecipes(CharacterRecipeSO[] recipes)
        {
            var window = GetWindow<MagicaRecipeSelectionWindow>("Exact Recipe PreBuilds");
            window._recipes = recipes; window._selected = new bool[recipes.Length]; window._signatures = new string[recipes.Length];
            for (int index = 0; index < recipes.Length; index++) window._signatures[index] = MagicaPreBuildCompiler.DescribeRecipeSignatures(recipes[index]);
            window.Show();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Select concrete recipes to bake", EditorStyles.boldLabel);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            for (int index = 0; index < _recipes.Length; index++)
            {
                _selected[index] = EditorGUILayout.ToggleLeft(_recipes[index].name, _selected[index]);
                EditorGUILayout.SelectableLabel(_signatures[index], EditorStyles.wordWrappedLabel, GUILayout.Height(36));
            }
            EditorGUILayout.EndScrollView();
            using var disabled = new EditorGUI.DisabledScope(Array.IndexOf(_selected, true) < 0);
            if (GUILayout.Button("Bake selected exact signatures"))
            {
                var selected = new System.Collections.Generic.List<CharacterRecipeSO>();
                for (int index = 0; index < _recipes.Length; index++) if (_selected[index]) selected.Add(_recipes[index]);
                MagicaPreBuildCompiler.PrewarmRecipes(selected);
                Close();
            }
        }
    }
}
