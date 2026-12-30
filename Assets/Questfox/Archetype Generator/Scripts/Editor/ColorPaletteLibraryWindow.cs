using UnityEditor;
using UnityEngine;

namespace QFS
{
    // Standalone window for editing ColorPalettes/library.json. Hosts the same
    // ColorPaletteLibraryEditorSOEditor used to render the palette list, but as a free-floating/
    // dockable EditorWindow instead of an Inspector tab — so it isn't capped to the Inspector's
    // (often much narrower) width.
    internal class ColorPaletteLibraryWindow : EditorWindow
    {
        private ColorPaletteLibraryEditorSO _editorSO;
        private UnityEditor.Editor          _innerEditor;
        [SerializeField] private DefinitionBaseSO _definition;

        [MenuItem("Tools/Archetype Generator/Color Palette Library")]
        internal static void Open()
        {
            GetOrOpen();
        }

        // The old place of this menu. The clothing guide (PDF) still names Tools > QFS, so it keeps working there.
        [MenuItem("Tools/QFS/Color Palette Library")]
        private static void OpenFromOldMenu()
        {
            GetOrOpen();
        }

        internal static void OpenFor(DefinitionBaseSO definition)
        {
            var window = GetOrOpen();
            window._definition = definition;
            window.Repaint();
        }

        private static ColorPaletteLibraryWindow GetOrOpen()
        {
            var window = GetWindow<ColorPaletteLibraryWindow>("Color Palette Library", focus: false);
            window.minSize = new Vector2(480, 300);

            // A freshly-docked window defaults to whatever slim tab group it landed in (often the
            // same width the old Inspector-embedded version was stuck with). Give it a wide,
            // centered size the first time it opens; leave it alone once the user has resized it.
            if (window.position.width < 700)
            {
                var main = EditorGUIUtility.GetMainWindowPosition();
                float w = Mathf.Min(1000f, main.width - 100f);
                float h = Mathf.Min(800f, main.height - 100f);
                window.position = new Rect(main.x + (main.width - w) * 0.5f, main.y + (main.height - h) * 0.5f, w, h);
            }
            return window;
        }

        private void OnEnable()
        {
            _editorSO           = ScriptableObject.CreateInstance<ColorPaletteLibraryEditorSO>();
            _editorSO.hideFlags = HideFlags.HideAndDontSave;
            var lib             = RuntimeColorPaletteStore.LoadLibrary();
            _editorSO.Palettes  = lib.Palettes;
            _innerEditor        = UnityEditor.Editor.CreateEditor(_editorSO);
        }

        private void OnDisable()
        {
            if (_innerEditor != null) DestroyImmediate(_innerEditor);
            if (_editorSO   != null) DestroyImmediate(_editorSO);
            _innerEditor = null;
            _editorSO    = null;
        }

        // Colours may have been saved since the list was read (in the creator during Play). An edit writes the whole list,
        // so an old one would delete them.
        private void OnFocus()
        {
            (_innerEditor as ColorPaletteLibraryEditorSOEditor)?.ReloadUnlessEdited();
        }

        // "Deselecting the JSON" for a floating window means clicking away from it — flush the
        // autosave here rather than on every edit (see ColorPaletteLibraryEditorSOEditor.FlushPendingSaveIfNeeded).
        private void OnLostFocus()
        {
            (_innerEditor as ColorPaletteLibraryEditorSOEditor)?.FlushPendingSaveIfNeeded();
        }

        private void OnGUI()
        {
            _definition = (DefinitionBaseSO)EditorGUILayout.ObjectField("Item", _definition, typeof(DefinitionBaseSO), false);
            if (_innerEditor is ColorPaletteLibraryEditorSOEditor editor)
                editor.DefinitionContext = _definition;
            _innerEditor?.OnInspectorGUI();
        }
    }
}
