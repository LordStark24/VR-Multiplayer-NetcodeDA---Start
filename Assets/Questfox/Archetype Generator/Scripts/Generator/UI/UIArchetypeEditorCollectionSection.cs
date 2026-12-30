/*
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    /// <summary>
    /// Manages one expandable section inside the Archetype Editor right panel.
    /// Each section corresponds to one collection type on the selected ArchetypeSO
    /// (Body, Face, Clothing, ClothingColor, HairColor, SkinColor).
    ///
    /// Prefab-driven — all UI references are wired via SerializeField in the Inspector.
    /// The parent panel instantiates the section prefab and calls SetupUI.
    /// </summary>
    internal class UIArchetypeEditorCollectionSection : MonoBehaviour
    {
        // -----------------------------------------------------------------------
        // SerializeField — wired in the section prefab
        // -----------------------------------------------------------------------

        [SerializeField] private Button _headerButton;
        [SerializeField] private TextMeshProUGUI _headerLabel;
        [SerializeField] private Button _addButton;
        [SerializeField] private RectTransform _contentContainer;

        [Header("Sub-Prefabs")]
        [SerializeField] private GameObject _collectionRowPrefab;
        [SerializeField] private GameObject _colorPreviewStripPrefab;
        [SerializeField] private GameObject _thumbnailPreviewStripPrefab;
        [SerializeField] private GameObject _colorSwatchPrefab;
        [SerializeField] private GameObject _slotGroupPrefab;
        [SerializeField] private GameObject _thumbnailItemPrefab;

        // -----------------------------------------------------------------------
        // Internal state
        // -----------------------------------------------------------------------

        private bool _isExpanded = true;
        private string _sectionName;
        private System.Collections.IList _weightedList;
        private Type _collectionSOType;
        private ArchetypeSO _archetype;
        private Action _onChanged;
        private UINameModal _nameModal;
        private TMP_FontAsset _font;

        private readonly Dictionary<object, bool> _expandedRows = new();
        private readonly Dictionary<object, UIArchetypeEditorCollectionRow> _rowComponents = new();

        // Asset creation paths per SO type
        private static readonly Dictionary<Type, string> AssetFolders = new()
        {
            { typeof(BodyCollectionSO),     "Assets/Questfox/Archetype Generator/Data/Body Collections" },
            { typeof(FaceCollectionSO),     "Assets/Questfox/Archetype Generator/Data/Face Collections" },
            { typeof(ClothingCollectionSO), "Assets/Questfox/Archetype Generator/Data/Clothing Collections" },
            { typeof(ColorPaletteSO),       "Assets/Questfox/Archetype Generator/Data/Color Palettes" }
        };

        // -----------------------------------------------------------------------
        // Public API
        // -----------------------------------------------------------------------

        /// <summary>Whether the section content is currently visible.</summary>
        public bool IsExpanded => _isExpanded;

        /// <summary>
        /// Configures the section for a specific collection list on an archetype.
        /// All UI references must be wired in the section prefab before this is called.
        /// </summary>
        /// <param name="sectionName">Display title shown in the header.</param>
        /// <param name="weightedList">The list of weighted entries to render rows for.</param>
        /// <param name="collectionSOType">The SO type of the collection entries (for creation).</param>
        /// <param name="archetype">The parent archetype asset — used for saving on edit/add.</param>
        /// <param name="nameModal">Scene-resident name modal for create flows.</param>
        /// <param name="onChanged">Called after any mutation so the parent can refresh.</param>
        public void SetupUI(string sectionName, System.Collections.IList weightedList, Type collectionSOType,
            ArchetypeSO archetype, UINameModal nameModal, Action onChanged)
        {
            _sectionName = sectionName;
            _weightedList = weightedList;
            _collectionSOType = collectionSOType;
            _archetype = archetype;
            _nameModal = nameModal;
            _onChanged = onChanged;

            if (_headerButton == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionSection] _headerButton is not assigned.");
            if (_headerLabel == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionSection] _headerLabel is not assigned.");
            if (_addButton == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionSection] _addButton is not assigned.");
            if (_contentContainer == null)
                Debug.LogWarning("[UIArchetypeEditorCollectionSection] _contentContainer is not assigned.");

            if (_headerButton != null)
                _headerButton.onClick.AddListener(ToggleExpanded);
            if (_addButton != null)
                _addButton.onClick.AddListener(OnAddClicked);

            RefreshHeader();
            RefreshRows();
        }

        /// <summary>
        /// Overload that accepts a font forwarded from the panel's FixFontsOnInstance pass.
        /// Font is stored and used for sub-components instantiated in secondary passes (slot groups, thumbnails).
        /// </summary>
        public void SetupUI(string sectionName, System.Collections.IList weightedList, Type collectionSOType,
            ArchetypeSO archetype, UINameModal nameModal, Action onChanged, TMP_FontAsset font)
        {
            _font = font;
            SetupUI(sectionName, weightedList, collectionSOType, archetype, nameModal, onChanged);
        }

        /// <summary>Shows or hides the content container.</summary>
        public void ToggleExpanded()
        {
            _isExpanded = !_isExpanded;
            if (_contentContainer != null)
            {
                _contentContainer.gameObject.SetActive(_isExpanded);
                RebuildLayoutUpwards(_contentContainer);
            }
        }

        // -----------------------------------------------------------------------
        // Private helpers
        // -----------------------------------------------------------------------

        private void RefreshHeader()
        {
            if (_headerLabel != null)
            {
                int count = _weightedList?.Count ?? 0;
                _headerLabel.text = $"{_sectionName}  ({count})";
            }
        }

        private void RefreshRows()
        {
            _rowComponents.Clear();
            ClearAllChildren(_contentContainer);

            if (_weightedList == null) return;

            foreach (var entry in _weightedList)
                BuildRow(entry);
        }

        private void BuildRow(object weightedEntry)
        {
            if (_collectionRowPrefab == null)
            {
                Debug.LogWarning("[UIArchetypeEditorCollectionSection] _collectionRowPrefab is not assigned.");
                return;
            }

            bool hasPreview = _collectionSOType == typeof(ColorPaletteSO)
                           || _collectionSOType == typeof(ClothingCollectionSO);

            var go = Instantiate(_collectionRowPrefab, _contentContainer);
            var row = go.GetComponent<UIArchetypeEditorCollectionRow>();
            if (row == null)
            {
                Debug.LogWarning("[UIArchetypeEditorCollectionSection] _collectionRowPrefab is missing UIArchetypeEditorCollectionRow component.");
                return;
            }

            var capturedEntry = weightedEntry;
            var capturedGo = go;

            row.Setup(
                weightedEntry,
                hasPreview,
                _font,
                onEdit:   () => OnEditEntry(capturedEntry),
                onRemove: () => OnRemoveEntry(capturedEntry),
                onToggle: () => ToggleRowPreview(capturedEntry, capturedGo.transform)
            );

            _rowComponents[weightedEntry] = row;

            // Restore expanded preview strip if previously expanded
            if (hasPreview && _expandedRows.TryGetValue(weightedEntry, out var wasExpanded) && wasExpanded)
                BuildPreviewStrip(weightedEntry, go.transform);
        }

        private void ToggleRowPreview(object weightedEntry, Transform wrapper)
        {
            bool isExpanded = _expandedRows.TryGetValue(weightedEntry, out var ex) && ex;
            _expandedRows[weightedEntry] = !isExpanded;

            if (!isExpanded)
            {
                BuildPreviewStrip(weightedEntry, wrapper);
            }
            else
            {
                var strip = wrapper.Find("PreviewStrip");
                if (strip != null) DestroyImmediate(strip.gameObject);
            }

            if (_rowComponents.TryGetValue(weightedEntry, out var row))
                row.SetToggleLabel(_expandedRows[weightedEntry]);

            if (wrapper is RectTransform wrapperRect)
                RebuildLayoutUpwards(wrapperRect);
        }

        private void BuildPreviewStrip(object weightedEntry, Transform wrapper)
        {
            var paletteField = weightedEntry.GetType().GetField("Palette");
            if (paletteField == null) return;

            var so = paletteField.GetValue(weightedEntry) as UnityEngine.Object;
            if (so == null) return;

            GameObject prefab = null;
            if (so is ColorPaletteSO)
            {
                prefab = _colorPreviewStripPrefab;
                if (prefab == null)
                {
                    Debug.LogWarning("[UIArchetypeEditorCollectionSection] _colorPreviewStripPrefab is not assigned.");
                    return;
                }
            }
            else if (so is ClothingCollectionSO)
            {
                prefab = _thumbnailPreviewStripPrefab;
                if (prefab == null)
                {
                    Debug.LogWarning("[UIArchetypeEditorCollectionSection] _thumbnailPreviewStripPrefab is not assigned.");
                    return;
                }
            }

            if (prefab == null) return;

            var stripGo = Instantiate(prefab, wrapper);
            stripGo.name = "PreviewStrip";
            var strip = stripGo.GetComponent<UIArchetypeEditorPreviewStrip>();
            if (strip == null) return;

            if (so is ColorPaletteSO palette)
                strip.PopulateSwatches(palette, _colorSwatchPrefab);
            else if (so is ClothingCollectionSO clothing)
                strip.PopulateThumbnails(clothing, _slotGroupPrefab, _thumbnailItemPrefab, _font);
        }

        private void OnEditEntry(object weightedEntry)
        {
            var paletteField = weightedEntry.GetType().GetField("Palette");
            if (paletteField == null) return;

            var so = paletteField.GetValue(weightedEntry) as ScriptableObject;
            if (so == null) return;

            ArchetypeCollectionEditorWindow.Show(so, () =>
            {
                RefreshHeader();
                RefreshRows();
                _onChanged?.Invoke();
            });
        }

        private void OnRemoveEntry(object weightedEntry)
        {
            if (_weightedList == null || !_weightedList.Contains(weightedEntry)) return;

            Undo.RecordObject(_archetype, $"Remove {_sectionName} entry");
            _weightedList.Remove(weightedEntry);
            EditorUtility.SetDirty(_archetype);
            AssetDatabase.SaveAssets();

            RefreshHeader();
            RefreshRows();
            _onChanged?.Invoke();
        }

        private void OnAddClicked()
        {
            if (_nameModal == null)
            {
                Debug.LogWarning("[UIArchetypeEditorCollectionSection] NameModal reference is null — cannot create collection.");
                return;
            }

            _nameModal.Show(
                title: $"New {_sectionName}",
                initialName: $"New{_collectionSOType.Name.Replace("SO", string.Empty)}",
                nameConflictCheck: name => AssetDatabase.LoadAssetAtPath(BuildAssetPath(name), _collectionSOType) != null,
                onConfirm: CreateNewCollection,
                onOverwrite: CreateNewCollection
            );
        }

        private void CreateNewCollection(string collectionName)
        {
            string path = BuildAssetPath(collectionName);
            string folder = AssetFolders.TryGetValue(_collectionSOType, out var f) ? f : "Assets/Questfox/Archetype Generator/Data";

            if (!AssetDatabase.IsValidFolder(folder))
            {
                var parts = folder.Split('/');
                var parent = string.Join("/", parts[..^1]);
                AssetDatabase.CreateFolder(parent, parts[^1]);
            }

            var newSO = ScriptableObject.CreateInstance(_collectionSOType);

            // Set the CollectionName / PaletteName field if it exists
            var nameField = _collectionSOType.GetField("CollectionName") ?? _collectionSOType.GetField("PaletteName");
            nameField?.SetValue(newSO, collectionName);

            AssetDatabase.CreateAsset(newSO, path);
            AssetDatabase.SaveAssets();

            // Add weighted entry to archetype list via reflection
            AddWeightedEntryToList(newSO);

            EditorUtility.SetDirty(_archetype);
            AssetDatabase.SaveAssets();

            DefinitionsManager.Instance?.RefreshArchetypes();
            RefreshHeader();
            RefreshRows();
            _onChanged?.Invoke();
        }

        private void AddWeightedEntryToList(ScriptableObject so)
        {
            if (_weightedList == null) return;

            // Determine the generic type argument of the list to construct the correct wrapper struct
            var listType = _weightedList.GetType();
            var elementType = listType.IsGenericType ? listType.GetGenericArguments()[0] : null;
            if (elementType == null) return;

            var newEntry = Activator.CreateInstance(elementType);
            var paletteField = elementType.GetField("Palette");
            paletteField?.SetValue(newEntry, so);

            var weightField = elementType.GetField("Weight");
            weightField?.SetValue(newEntry, 1f);

            Undo.RecordObject(_archetype, $"Add {_sectionName} entry");
            _weightedList.Add(newEntry);
        }

        private string BuildAssetPath(string name)
        {
            string folder = AssetFolders.TryGetValue(_collectionSOType, out var f) ? f : "Assets/Questfox/Archetype Generator/Data";
            return $"{folder}/{name}.asset";
        }

        private void ClearAllChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
                DestroyImmediate(parent.GetChild(i).gameObject);
        }

        /// <summary>
        /// Walks up the RectTransform hierarchy and forces an immediate layout rebuild
        /// on every parent, ensuring nested ContentSizeFitters and LayoutGroups propagate
        /// size changes correctly after children are added, removed, or toggled.
        /// </summary>
        private static void RebuildLayoutUpwards(RectTransform start)
        {
            if (start == null) return;

            var current = start;
            while (current != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(current);
                current = current.parent as RectTransform;
            }
        }
    }
}
#endif
*/
