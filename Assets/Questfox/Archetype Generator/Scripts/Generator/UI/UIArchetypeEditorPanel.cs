/*#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    /// <summary>
    /// Full-screen UGUI overlay for authoring ArchetypeSO assets.
    /// Three-panel layout: Left (archetype browser), Centre (character lineup),
    /// Right (collection inspector).
    ///
    /// Completely independent of UIManager — the only connection is the visibility
    /// toggle in UIManager.OnShowArchetypePanelClicked() and the OnPanelClosed event.
    /// </summary>
    internal class UIArchetypeEditorPanel : MonoBehaviour
    {
        // -----------------------------------------------------------------------
        // Constants
        // -----------------------------------------------------------------------

        private const int MaxLineupCharacters = 10;
        private const int RowSize = 5;

        // -----------------------------------------------------------------------
        // Inspector references — left panel
        // -----------------------------------------------------------------------

        [Header("Left Panel — Archetype List")]
        [SerializeField] private RectTransform _archetypeListContent;
        [SerializeField] private GameObject _archetypeRowPrefab;
        [SerializeField] private Button _createArchetypeButton;

        // -----------------------------------------------------------------------
        // Inspector references — centre panel
        // -----------------------------------------------------------------------

        [Header("Centre Panel — Lineup Layout")]
        [SerializeField] private float _lineupSpacing = 1.8f;
        [SerializeField] private float _lineupRowYOffset = 2.0f;

        [Header("Centre Panel — Lineup Controls")]
        [SerializeField] private Button _addCharacterButton;
        [SerializeField] private Button _removeCharacterButton;
        [SerializeField] private Button _regenerateAllButton;
        [SerializeField] private Transform _lineupSpawnRoot;
        [SerializeField] private GameObject _lineupCharacterPrefab;
        [SerializeField] private LineupCameraController _lineupCamera;

        /// <summary>
        /// Default animator controller applied to every lineup character so they play idle
        /// instead of freezing in T-pose. Assign the same controller used by GeneratorManager.
        /// </summary>
        [SerializeField] private RuntimeAnimatorController _lineupAnimatorController;

        /// <summary>
        /// Humanoid avatar matching the body prefab rig. Required for the Animator to retarget correctly.
        /// Assign the same avatar used by GeneratorManager.
        /// </summary>
        [SerializeField] private Avatar _lineupAnimatorAvatar;

        // -----------------------------------------------------------------------
        // Inspector references — right panel
        // -----------------------------------------------------------------------

        [Header("Right Panel — Collections")]
        [SerializeField] private RectTransform _collectionListContent;
        [SerializeField] private GameObject _collectionSectionPrefab;

        // -----------------------------------------------------------------------
        // Inspector references — shared
        // -----------------------------------------------------------------------

        [Header("Shared")]
        [SerializeField] private Button _backButton;
        [SerializeField] private TextMeshProUGUI _fontReference;
        [SerializeField] private UINameModal _nameModal;

        // -----------------------------------------------------------------------
        // Events
        // -----------------------------------------------------------------------

        /// <summary>Fired when the user closes the panel via the back button.</summary>
        public static event Action OnPanelClosed;

        // -----------------------------------------------------------------------
        // Internal state
        // -----------------------------------------------------------------------

        private ArchetypeSO _selectedArchetype;
        private TMP_FontAsset _resolvedFont;
        private readonly List<UIArchetypeEditorLineupSlot> _lineupSlots = new();
        private readonly List<UIArchetypeEditorCollectionSection> _collectionSections = new();

        // -----------------------------------------------------------------------
        // Unity lifecycle
        // -----------------------------------------------------------------------

        private void OnEnable()
        {
            if (_backButton != null) _backButton.onClick.AddListener(OnBackClicked);
            if (_createArchetypeButton != null) _createArchetypeButton.onClick.AddListener(OnCreateArchetypeClicked);
            if (_addCharacterButton != null) _addCharacterButton.onClick.AddListener(OnAddCharacterClicked);
            if (_removeCharacterButton != null) _removeCharacterButton.onClick.AddListener(OnRemoveCharacterClicked);
            if (_regenerateAllButton != null) _regenerateAllButton.onClick.AddListener(OnRegenerateAllClicked);
        }

        private void OnDisable()
        {
            if (_backButton != null) _backButton.onClick.RemoveListener(OnBackClicked);
            if (_createArchetypeButton != null) _createArchetypeButton.onClick.RemoveListener(OnCreateArchetypeClicked);
            if (_addCharacterButton != null) _addCharacterButton.onClick.RemoveListener(OnAddCharacterClicked);
            if (_removeCharacterButton != null) _removeCharacterButton.onClick.RemoveListener(OnRemoveCharacterClicked);
            if (_regenerateAllButton != null) _regenerateAllButton.onClick.RemoveListener(OnRegenerateAllClicked);
        }

        // -----------------------------------------------------------------------
        // Public API
        // -----------------------------------------------------------------------

        /// <summary>
        /// Called when the panel becomes visible. Resets state and populates all three panels.
        /// </summary>
        public void SetupUI()
        {
            ResolveFont();
            _selectedArchetype = null;
            CleanupAllLineupSlots();
            RefreshArchetypeList();
            ClearCollectionSections();
            OnAddCharacterClicked();   // spawn one bare default character on open
        }

        /// <summary>
        /// Destroys all lineup characters and fires OnPanelClosed.
        /// </summary>
        public void OnBackClicked()
        {
            CleanupAllLineupSlots();
            OnPanelClosed?.Invoke();
        }

        // -----------------------------------------------------------------------
        // Font resolution
        // -----------------------------------------------------------------------

        /// <summary>
        /// Resolves the TMP font asset once and caches it. Falls back to finding
        /// any TMP component in the scene if _fontReference is not wired.
        /// </summary>
        private void ResolveFont()
        {
            if (_resolvedFont != null) return;

            if (_fontReference != null)
                _resolvedFont = _fontReference.font;

            if (_resolvedFont == null)
            {
                var fallback = FindAnyObjectByType<TextMeshProUGUI>();
                if (fallback != null)
                    _resolvedFont = fallback.font;
            }

            if (_resolvedFont == null)
                Debug.LogWarning("[UIArchetypeEditorPanel] Could not resolve a TMP font — dynamically created text may be invisible.");
        }

        // -----------------------------------------------------------------------
        // Left panel — archetype list
        // -----------------------------------------------------------------------

        private void RefreshArchetypeList()
        {
            ClearAllChildren(_archetypeListContent);

            var archetypes = DefinitionsManager.Instance?.GetAllArchetypes();
            if (archetypes == null || archetypes.Count == 0) return;

            foreach (var archetype in archetypes)
            {
                var captured = archetype;
                CreateArchetypeRow(captured);
            }
        }

        private void CreateArchetypeRow(ArchetypeSO archetype)
        {
            GameObject go;
            if (_archetypeRowPrefab != null)
            {
                go = Instantiate(_archetypeRowPrefab, _archetypeListContent);
                FixFontsOnInstance(go);

                var label = go.GetComponentInChildren<TextMeshProUGUI>();
                if (label != null)
                    label.text = GetArchetypeDisplayName(archetype);

                var button = go.GetComponentInChildren<Button>();
                if (button != null)
                    button.onClick.AddListener(() => OnArchetypeRowClicked(archetype));
            }
            else
            {
                // Procedural fallback row
                go = BuildProceduralRow(GetArchetypeDisplayName(archetype), () => OnArchetypeRowClicked(archetype));
            }
        }

        private void OnArchetypeRowClicked(ArchetypeSO archetype)
        {
            _selectedArchetype = archetype;
            RefreshCollectionSections();

            // If no slots exist yet, spawn one for immediate visual feedback.
            // Otherwise, regenerate all existing slots in place so the user's
            // current count is preserved and animations are not interrupted.
            if (_lineupSlots.Count == 0)
            {
                OnAddCharacterClicked();
            }
            else
            {
                foreach (var slot in _lineupSlots)
                    slot.Regenerate(archetype);
            }
        }

        private void OnCreateArchetypeClicked()
        {
            if (_nameModal == null)
            {
                Debug.LogWarning("[UIArchetypeEditorPanel] NameModal is not assigned — cannot create archetype.");
                return;
            }

            _nameModal.Show(
                title: "New Archetype",
                initialName: "NewArchetype",
                nameConflictCheck: name => AssetDatabase.LoadAssetAtPath<ArchetypeSO>(BuildArchetypePath(name)) != null,
                onConfirm: CreateArchetype,
                onOverwrite: CreateArchetype
            );
        }

        private void CreateArchetype(string archetypeName)
        {
            const string folder = "Assets/Questfox/Archetype Generator/Data/Archetypes";

            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/Questfox/Archetype Generator/Data", "Archetypes");

            var newArchetype = ScriptableObject.CreateInstance<ArchetypeSO>();
            newArchetype.ArchetypeName = archetypeName;

            string path = BuildArchetypePath(archetypeName);
            AssetDatabase.CreateAsset(newArchetype, path);
            AssetDatabase.SaveAssets();

            DefinitionsManager.Instance?.RefreshArchetypes();
            RefreshArchetypeList();

            // Auto-select the new archetype
            _selectedArchetype = newArchetype;
            RefreshCollectionSections();
        }

        private static string BuildArchetypePath(string name) =>
            $"Assets/Questfox/Archetype Generator/Data/Archetypes/{name}.asset";

        // -----------------------------------------------------------------------
        // Centre panel — lineup controls
        // -----------------------------------------------------------------------

        /// <summary>Returns the local-space spawn offset for a given slot index in a 2-row grid.</summary>
        private Vector3 GetSlotOffset(int index)
        {
            int row = index / RowSize;   // 0 = top row, 1 = bottom row
            int col = index % RowSize;
            float centeredX = (RowSize - 1) * 0.5f * _lineupSpacing - col * _lineupSpacing;
            return new Vector3(centeredX, -row * _lineupRowYOffset, 0f);
        }

        private void OnAddCharacterClicked()
        {
            if (_lineupSlots.Count >= MaxLineupCharacters)
            {
                Debug.LogWarning($"[UIArchetypeEditorPanel] Lineup is at max capacity ({MaxLineupCharacters}).");
                return;
            }

            if (_lineupCharacterPrefab == null)
            {
                Debug.LogWarning("[UIArchetypeEditorPanel] _lineupCharacterPrefab is not assigned — cannot spawn lineup character.");
                return;
            }

            var slot = new UIArchetypeEditorLineupSlot();
            int index = _lineupSlots.Count;
            var offset = GetSlotOffset(index);
            slot.Initialize(_selectedArchetype, _lineupSpawnRoot, offset, index, _lineupCharacterPrefab, _lineupAnimatorController, _lineupAnimatorAvatar);
            _lineupSlots.Add(slot);
        }

        private void OnRemoveCharacterClicked()
        {
            if (_lineupSlots.Count == 0) return;

            var last = _lineupSlots[^1];
            last.Cleanup();
            _lineupSlots.RemoveAt(_lineupSlots.Count - 1);
        }

        private void OnRegenerateAllClicked()
        {
            if (_selectedArchetype == null) return;

            foreach (var slot in _lineupSlots)
                slot.Regenerate(_selectedArchetype);
        }

        private void CleanupAllLineupSlots()
        {
            foreach (var slot in _lineupSlots)
                slot.Cleanup();
            _lineupSlots.Clear();
        }

        // -----------------------------------------------------------------------
        // Right panel — collection sections
        // -----------------------------------------------------------------------

        private void RefreshCollectionSections()
        {
            ClearCollectionSections();

            if (_selectedArchetype == null) return;

            BuildSection("Body Collections", _selectedArchetype.BodyCollections, typeof(BodyCollectionSO));
            BuildSection("Face Collections", _selectedArchetype.FaceCollections, typeof(FaceCollectionSO));
            BuildSection("Clothing Collections", _selectedArchetype.ClothingCollections, typeof(ClothingCollectionSO));
            BuildSection("Clothing Colors", _selectedArchetype.ClothingColorPalettes, typeof(ColorPaletteSO));
            BuildSection("Hair Colors", _selectedArchetype.HairColorPalettes, typeof(ColorPaletteSO));
            BuildSection("Skin Colors", _selectedArchetype.SkinColorPalettes, typeof(ColorPaletteSO));
        }

        /// <summary>
        /// Instantiates the section prefab and calls SetupUI on the section component.
        /// </summary>
        private void BuildSection(string sectionName, System.Collections.IList weightedList, Type collectionSOType)
        {
            if (_collectionSectionPrefab == null)
            {
                Debug.LogWarning("[UIArchetypeEditorPanel] _collectionSectionPrefab is not assigned.");
                return;
            }
            var go = Instantiate(_collectionSectionPrefab, _collectionListContent);
            FixFontsOnInstance(go);
            var section = go.GetComponent<UIArchetypeEditorCollectionSection>();
            section.SetupUI(sectionName, weightedList, collectionSOType, _selectedArchetype, _nameModal, OnCollectionChanged);
            _collectionSections.Add(section);
        }

        private void OnCollectionChanged()
        {
            // Regenerate all lineup characters when a collection is modified
            OnRegenerateAllClicked();
        }

        private void ClearCollectionSections()
        {
            _collectionSections.Clear();
            ClearAllChildren(_collectionListContent);
        }

        // -----------------------------------------------------------------------
        // Shared utilities
        // -----------------------------------------------------------------------

        private string GetArchetypeDisplayName(ArchetypeSO archetype)
        {
            if (archetype == null) return "(None)";
            return string.IsNullOrEmpty(archetype.ArchetypeName) ? archetype.name : archetype.ArchetypeName;
        }

        private GameObject BuildProceduralRow(string labelText, Action onClick)
        {
            var rowGo = new GameObject("ArchetypeRow", typeof(RectTransform));
            rowGo.transform.SetParent(_archetypeListContent, false);

            var layout = rowGo.AddComponent<HorizontalLayoutGroup>();
            layout.childControlHeight = true;
            layout.childControlWidth = false;
            layout.childForceExpandWidth = true;
            layout.padding = new RectOffset(4, 4, 2, 2);

            var le = rowGo.AddComponent<LayoutElement>();
            le.minHeight = 34f;
            le.preferredHeight = 34f;

            // Background image
            rowGo.AddComponent<Image>().color = new Color(0.2f, 0.2f, 0.2f, 0.6f);

            // Button covering entire row
            var btn = rowGo.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());

            // Label
            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(rowGo.transform, false);
            var tmp = labelGo.GetComponent<TextMeshProUGUI>();
            FixFont(tmp);
            tmp.text = labelText;
            tmp.fontSize = 14f;
            tmp.color = Color.white;

            var labelLE = labelGo.AddComponent<LayoutElement>();
            labelLE.flexibleWidth = 1f;

            return rowGo;
        }

        private void FixFontsOnInstance(GameObject instance)
        {
            if (_resolvedFont == null) return;
            foreach (var tmp in instance.GetComponentsInChildren<TextMeshProUGUI>(true))
                tmp.font = _resolvedFont;
        }

        private void FixFont(TextMeshProUGUI tmp)
        {
            if (_resolvedFont != null && tmp != null)
                tmp.font = _resolvedFont;
        }

        private void ClearAllChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                if (Application.isPlaying)
                    Destroy(parent.GetChild(i).gameObject);
                else
                    DestroyImmediate(parent.GetChild(i).gameObject);
            }
        }
    }
}
#endif*/
