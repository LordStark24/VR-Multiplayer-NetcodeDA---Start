using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    // Minimal cross-platform in-game file picker for standalone builds (Windows/Mac/Linux), where
    // Unity has no built-in native "open file" dialog outside the Editor. Built entirely at runtime
    // (no prefab dependency) so it works regardless of what's wired up in the scene — mirrors the
    // Editor's EditorUtility.OpenFilePanel / WebGL's WebGLFilePicker for the same "pick a .json to
    // import" use case (see RecipeSelectionPanel.ImportFromFile).
    internal class RuntimeFileBrowser : MonoBehaviour
    {
        private const string FileExtension = ".json";
        private static readonly Font _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        private RectTransform _listContent;
        private Text _pathText;
        private Text _errorText;
        private string _currentDirectory;
        private Action<string> _onFilePicked;
        private readonly List<GameObject> _rows = new();

        public static void Show(string title, Action<string> onFilePicked)
        {
            var go = new GameObject("RuntimeFileBrowser");
            go.AddComponent<RuntimeFileBrowser>().Build(title, onFilePicked);
        }

        private void Build(string title, Action<string> onFilePicked)
        {
            _onFilePicked = onFilePicked;
            EnsureEventSystem();

            var canvasGO = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000;
            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand; // like the generator's canvas: fits windows of any shape

            var overlay = CreatePanel(canvasGO.transform, new Color(0f, 0f, 0f, 0.75f));
            Stretch(overlay);

            var window = CreatePanel(overlay.transform, new Color(0.13f, 0.13f, 0.13f, 1f));
            var windowRect = window.GetComponent<RectTransform>();
            windowRect.anchorMin = new Vector2(0.5f, 0.5f);
            windowRect.anchorMax = new Vector2(0.5f, 0.5f);
            windowRect.sizeDelta = new Vector2(760, 620);

            var vlayout = window.AddComponent<VerticalLayoutGroup>();
            vlayout.padding = new RectOffset(20, 20, 20, 20);
            vlayout.spacing = 10;
            vlayout.childForceExpandHeight = false;
            vlayout.childForceExpandWidth = true;

            CreateText(window.transform, title, 22, FontStyle.Bold, 32);

            var quickAccessRow = CreateRow(window.transform, 32);
            AddQuickAccessButton(quickAccessRow, "Home", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            AddQuickAccessButton(quickAccessRow, "Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddQuickAccessButton(quickAccessRow, "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddQuickAccessButton(quickAccessRow, "Downloads", GuessDownloadsFolder());
            var recipesRoot = RuntimeRecipeStore.GetPersistentRootDirectory();
            Directory.CreateDirectory(recipesRoot);
            AddQuickAccessButton(quickAccessRow, "Recipes", recipesRoot);

            var pathRow = CreateRow(window.transform, 28);
            AddButton(pathRow, "↑ Up", 60, NavigateUp);
            _pathText = CreateText(pathRow.transform, "", 14, FontStyle.Italic, 0);
            _pathText.horizontalOverflow = HorizontalWrapMode.Overflow;
            var pathLayout = _pathText.gameObject.AddComponent<LayoutElement>();
            pathLayout.flexibleWidth = 1;

            var scrollGO = new GameObject("Scroll", typeof(RectTransform), typeof(Image), typeof(ScrollRect), typeof(Mask));
            scrollGO.transform.SetParent(window.transform, false);
            scrollGO.GetComponent<Image>().color = new Color(0.08f, 0.08f, 0.08f, 1f);
            scrollGO.GetComponent<Mask>().showMaskGraphic = true;
            var scrollLayout = scrollGO.AddComponent<LayoutElement>();
            scrollLayout.flexibleHeight = 1;

            var contentGO = new GameObject("Content", typeof(RectTransform));
            contentGO.transform.SetParent(scrollGO.transform, false);
            _listContent = contentGO.GetComponent<RectTransform>();
            _listContent.anchorMin = new Vector2(0, 1);
            _listContent.anchorMax = new Vector2(1, 1);
            _listContent.pivot = new Vector2(0.5f, 1);
            var contentLayout = contentGO.AddComponent<VerticalLayoutGroup>();
            contentLayout.childForceExpandHeight = false;
            contentLayout.childForceExpandWidth = true;
            contentLayout.spacing = 2;
            var fitter = contentGO.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scrollRect = scrollGO.GetComponent<ScrollRect>();
            scrollRect.content = _listContent;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;

            _errorText = CreateText(window.transform, "", 14, FontStyle.Normal, 20);
            _errorText.color = new Color(1f, 0.5f, 0.5f);

            var bottomRow = CreateRow(window.transform, 36);
            AddButton(bottomRow, "Cancel", 120, () => Destroy(gameObject));

            NavigateTo(recipesRoot);
        }

        private void NavigateUp()
        {
            var parent = Directory.GetParent(_currentDirectory);
            if (parent != null)
                NavigateTo(parent.FullName);
        }

        private void NavigateTo(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                _errorText.text = $"Folder not found: {directory}";
                return;
            }

            _currentDirectory = directory;
            _pathText.text = directory;
            _errorText.text = "";

            foreach (var row in _rows)
                Destroy(row);
            _rows.Clear();

            List<string> subDirectories;
            List<string> jsonFiles;
            try
            {
                subDirectories = Directory.GetDirectories(directory).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
                jsonFiles = Directory.GetFiles(directory, "*" + FileExtension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception e)
            {
                _errorText.text = $"Could not read folder: {e.Message}";
                return;
            }

            foreach (var dir in subDirectories)
                _rows.Add(AddRow($"\U0001F4C1 {Path.GetFileName(dir)}", () => NavigateTo(dir)));

            foreach (var file in jsonFiles)
                _rows.Add(AddRow(Path.GetFileName(file), () => PickFile(file)));

            if (subDirectories.Count == 0 && jsonFiles.Count == 0)
                _errorText.text = "(empty folder)";
        }

        private void PickFile(string path)
        {
            var callback = _onFilePicked;
            Destroy(gameObject);
            callback?.Invoke(path);
        }

        private static string GuessDownloadsFolder()
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var downloads = Path.Combine(home, "Downloads");
            return Directory.Exists(downloads) ? downloads : home;
        }

        private void AddQuickAccessButton(GameObject row, string label, string path)
        {
            AddButton(row, label, 110, () => NavigateTo(path));
        }

        private GameObject AddRow(string label, UnityEngine.Events.UnityAction onClick)
        {
            var rowGO = new GameObject("Row", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            rowGO.transform.SetParent(_listContent, false);
            var rowImage = rowGO.GetComponent<Image>();
            rowImage.color = new Color(1f, 1f, 1f, 0.03f);
            rowGO.GetComponent<LayoutElement>().preferredHeight = 30;
            var rowButton = rowGO.GetComponent<Button>();
            rowButton.targetGraphic = rowImage;
            rowButton.onClick.AddListener(onClick);

            var text = CreateText(rowGO.transform, label, 15, FontStyle.Normal, 0);
            text.alignment = TextAnchor.MiddleLeft;
            var textRect = text.rectTransform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(10, 0);
            textRect.offsetMax = new Vector2(-10, 0);

            return rowGO;
        }

        // ── Small procedural-UI helpers ─────────────────────────────────────────

        private static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            DontDestroyOnLoad(go);
        }

        private static GameObject CreatePanel(Transform parent, Color color)
        {
            var go = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color;
            return go;
        }

        private static void Stretch(GameObject go)
        {
            var rect = go.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static GameObject CreateRow(Transform parent, float height)
        {
            var go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var layout = go.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 8;
            layout.childForceExpandHeight = true;
            layout.childForceExpandWidth = false;
            layout.childAlignment = TextAnchor.MiddleLeft;
            if (height > 0)
                go.GetComponent<LayoutElement>().preferredHeight = height;
            return go;
        }

        private static Text CreateText(Transform parent, string content, int size, FontStyle style, float preferredHeight)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            text.font = _font;
            text.fontSize = size;
            text.fontStyle = style;
            text.color = Color.white;
            text.text = content;
            text.alignment = TextAnchor.MiddleLeft;
            if (preferredHeight > 0)
                go.AddComponent<LayoutElement>().preferredHeight = preferredHeight;
            return text;
        }

        private static void AddButton(GameObject row, string label, float width, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            go.transform.SetParent(row.transform, false);
            var image = go.GetComponent<Image>();
            image.color = new Color(0.25f, 0.25f, 0.25f, 1f);
            go.GetComponent<LayoutElement>().preferredWidth = width;
            var button = go.GetComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);

            var text = CreateText(go.transform, label, 14, FontStyle.Normal, 0);
            text.alignment = TextAnchor.MiddleCenter;
            Stretch(text.gameObject);
        }
    }
}
