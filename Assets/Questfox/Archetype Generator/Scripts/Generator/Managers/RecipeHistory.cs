using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal class RecipeHistory : MonoBehaviour
    {
        private const int MaxEntries = 100;

        private static RecipeHistory _instance;
        private static bool _appQuitting;
        public static RecipeHistory Instance
        {
            get { Ensure(); return _instance; }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart()
        {
            _instance = null;
            _appQuitting = false;
        }

        public static void Ensure()
        {
            if (_instance != null || _appQuitting) return;
            var go = new GameObject("RecipeHistory");
            _instance = go.AddComponent<RecipeHistory>();
        }

        private void OnApplicationQuit()
        {
            _appQuitting = true;
        }

        private interface IHistoryEntry { }

        private class SnapshotEntry : IHistoryEntry
        {
            public readonly Dictionary<IUndoParticipant, object> snapshots = new();
        }

        private class ModeSwitchEntry : IHistoryEntry
        {
            public readonly bool EnteredDesigner;
            public ModeSwitchEntry(bool entered) { EnteredDesigner = entered; }
        }

        private readonly List<IUndoParticipant> _participants = new()
        {
            new RecipeParticipant(),
            new PaletteParticipant(),
        };

        private readonly List<IHistoryEntry> _undo = new();
        private readonly List<IHistoryEntry> _redo = new();

        private SnapshotEntry _pending;
        private bool _subscribed;
        private RecipeManager _subscribedManager;
        private bool _restoring;
        private bool _startupCleared;
        private int _gestureDepth;
        private bool _gestureCaptured;
        private int _modeSwitchDepth;
        private int _lastCaptureFrame = -1;

        public event Action<CharacterRecipeSO> OnHistoryNavigatedTo;
        public event Action<bool, bool> OnUndoRedoChanged;

        public bool IsRestoring => _restoring;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
        }

        private void OnDestroy()
        {
            if (_instance == this)
                _instance = null;
            Unsubscribe();
            ClearAll();
        }

        private void Update()
        {
            Subscribe();
            if (!_subscribed) return;

            if (_startupCleared == false)
            {
                _startupCleared = true;
                ClearAll();
                RefreshPending();
            }
        }

        public void BeginGesture() => _gestureDepth++;
        internal bool InGesture => _gestureDepth > 0;

        public void EndGesture()
        {
            _gestureDepth = Mathf.Max(0, _gestureDepth - 1);
            if (_gestureDepth > 0) return;

            _gestureCaptured = false;
            RefreshPending();
        }

        public void BeginModeSwitch() => _modeSwitchDepth++;

        public void EndModeSwitch(bool entered)
        {
            _modeSwitchDepth = Mathf.Max(0, _modeSwitchDepth - 1);
            if (_restoring) { RefreshPending(); return; }

            Push(_undo, new ModeSwitchEntry(entered));
            ClearEntries(_redo);
            RefreshPending();
        }

        public void Undo() => Restore(true);
        public void Redo() => Restore(false);

        private void Subscribe()
        {
            var rm = RecipeManager.Instance;
            if (_subscribed && ReferenceEquals(_subscribedManager, rm)) return;
            if (_subscribed)
            {
                Unsubscribe();
                ClearAll();
                _startupCleared = false;
            }
            if (rm == null) return;

            rm.OnRecipeChanged += OnRecipeChanged;
            rm.OnBlendShapesUpdated += OnBlendShapesUpdated;
            rm.OnHeightUpdated += OnHeightUpdated;
            rm.OnExpressionChanged += OnExpressionChanged;
            rm.OnMouthOpenChanged += OnMouthOpenChanged;
            rm.OnEyeColorPresetChanged += OnEyeColorPresetChanged;
            rm.OnSkinColorSelected += OnSkinColorSelected;
            rm.OnSlotColorPresetSelected += OnSlotColorPresetSelected;
            rm.OnAccessoryColorPresetSelected += OnAccessoryColorPresetSelected;
            rm.OnCategoryWideColorPresetSelected += OnCategoryWideColorPresetSelected;
            rm.OnAppearanceOptionsAdded += OnAppearanceOptionsChanged;
            rm.OnAppearanceOptionsRemoved += OnAppearanceOptionsChanged;
            rm.OnAccessoriesAdded += OnAppearanceOptionsChanged;
            rm.OnAccessoriesRemoved += OnAppearanceOptionsChanged;
            rm.OnAppearenceOptionWeightChanged += OnAppearenceOptionWeightChanged;
            rm.OnHatStyleChanged += OnHatStyleChanged;
            rm.OnGlassesStyleChanged += OnHatStyleChanged;
            RuntimeColorPaletteStore.OnPaletteLibraryChanged += Capture;
            _subscribedManager = rm;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (_subscribed == false) return;

            var rm = _subscribedManager;
            if (!ReferenceEquals(rm, null))
            {
                rm.OnRecipeChanged -= OnRecipeChanged;
                rm.OnBlendShapesUpdated -= OnBlendShapesUpdated;
                rm.OnHeightUpdated -= OnHeightUpdated;
                rm.OnExpressionChanged -= OnExpressionChanged;
                rm.OnMouthOpenChanged -= OnMouthOpenChanged;
                rm.OnEyeColorPresetChanged -= OnEyeColorPresetChanged;
                rm.OnSkinColorSelected -= OnSkinColorSelected;
                rm.OnSlotColorPresetSelected -= OnSlotColorPresetSelected;
                rm.OnAccessoryColorPresetSelected -= OnAccessoryColorPresetSelected;
                rm.OnCategoryWideColorPresetSelected -= OnCategoryWideColorPresetSelected;
                rm.OnAppearanceOptionsAdded -= OnAppearanceOptionsChanged;
                rm.OnAppearanceOptionsRemoved -= OnAppearanceOptionsChanged;
                rm.OnAccessoriesAdded -= OnAppearanceOptionsChanged;
                rm.OnAccessoriesRemoved -= OnAppearanceOptionsChanged;
                rm.OnAppearenceOptionWeightChanged -= OnAppearenceOptionWeightChanged;
                rm.OnHatStyleChanged -= OnHatStyleChanged;
                rm.OnGlassesStyleChanged -= OnHatStyleChanged;
            }
            RuntimeColorPaletteStore.OnPaletteLibraryChanged -= Capture;
            _subscribedManager = null;
            _subscribed = false;
        }

        private void OnRecipeChanged(RecipeChange change)
        {
            if (change.Reason == RecipeChangeReason.UndoRedo) return;
            Capture();
        }

        private void OnBlendShapesUpdated(CharacterRecipeSO recipe, List<BlendShapesData> blendShapes) => Capture();

        private void OnHeightUpdated(CharacterRecipeSO recipe, HeightControlData data, HeightControlData.HeightControlSectionEnum section) => Capture();

        private void OnExpressionChanged(CharacterRecipeSO recipe, Vector2 position, float radius) => Capture();

        private void OnMouthOpenChanged(CharacterRecipeSO recipe, float value, float radius) => Capture();

        private void OnEyeColorPresetChanged(CharacterRecipeSO recipe, EyeColorPreset preset, string fieldName) => Capture();

        private void OnSkinColorSelected(CharacterRecipeSO recipe, SkinColorPreset preset, ColorCategory category, List<Palette> oldPalettes) => Capture();

        private void OnSlotColorPresetSelected(CharacterRecipeSO recipe, CharacterRecipeSlotData.Options.SlotOption option, List<Palette> oldPalettes) => Capture();

        private void OnAccessoryColorPresetSelected(CharacterRecipeSO recipe, CharacterRecipeSlotData.Options.SlotOption option, List<Palette> oldPalettes) => Capture();

        private void OnCategoryWideColorPresetSelected(CharacterRecipeSO recipe, CharacterRecipeBodySlotData slotData, List<Palette> oldPalettes) => Capture();

        private void OnAppearanceOptionsChanged(CharacterRecipeSO recipe, DefinitionBaseSO definition) => Capture();

        private void OnAppearenceOptionWeightChanged(CharacterRecipeSO recipe, CharacterRecipeSlotData.Options.SlotOption option) => Capture();

        private void OnHatStyleChanged(CharacterRecipeSO recipe) => Capture();

        private void Capture()
        {
            if (_restoring || _modeSwitchDepth > 0) return;

            var rm = RecipeManager.Instance;
            if (rm == null || rm.CurrentRecipe == null) return;

            if (_gestureDepth > 0 && _gestureCaptured)
                return;

            var fresh = CaptureSnapshot();

            if (_pending == null)
            {
                _pending = fresh;
                return;
            }

            if (Time.frameCount == _lastCaptureFrame)
            {
                DestroyEntry(_pending);
                _pending = fresh;
                return;
            }

            if (BundleEquals(_pending, fresh))
            {
                DestroyEntry(_pending);
                _pending = fresh;
                return;
            }

            Push(_undo, _pending);
            ClearEntries(_redo);
            _pending = fresh;
            if (_gestureDepth > 0)
                _gestureCaptured = true;
            _lastCaptureFrame = Time.frameCount;
        }

        private bool BundleEquals(SnapshotEntry a, SnapshotEntry b)
        {
            if (a == null || b == null) return false;
            foreach (var participant in _participants)
            {
                if (!a.snapshots.TryGetValue(participant, out var av)) return false;
                if (!b.snapshots.TryGetValue(participant, out var bv)) return false;
                if (!participant.SnapshotEquals(av, bv)) return false;
            }
            return true;
        }

        public bool CanUndo() => _undo.Count != 0;
        public bool CanRedo() => _redo.Count != 0;
        
        private void Restore(bool undo)
        {
            if (_gestureDepth > 0 || _modeSwitchDepth > 0) return;

            var rm = RecipeManager.Instance;
            if (rm == null || rm.CurrentRecipe == null) return;

            if (undo ? CanUndo() == false : CanRedo() == false) return;
            var source = undo ? _undo : _redo;
            var target = undo ? _redo : _undo;

            var entry = source[source.Count - 1];
            source.RemoveAt(source.Count - 1);

            _restoring = true;
            if (entry is SnapshotEntry snap)
            {
                var current = CaptureSnapshot();
                if (TryRestoreParticipants(snap, current))
                    Push(target, current);
                else
                    DestroyEntry(current);
            }
            else if (entry is ModeSwitchEntry ms)
            {
                Push(target, ms);
                var rsp = RecipeSelectionPanel.Instance;
                if (rsp != null)
                {
                    bool shouldEnter = undo ? !ms.EnteredDesigner : ms.EnteredDesigner;
                    if (shouldEnter) rsp.EnterArchetypeDesigner();
                    else rsp.ExitArchetypeDesigner();
                }
            }
            _restoring = false;

            OnHistoryNavigatedTo?.Invoke(rm.CurrentRecipe);

            RefreshPending();
        }

        private bool TryRestoreParticipants(SnapshotEntry snap, SnapshotEntry current)
        {
            bool changed = false;
            foreach (var participant in _participants)
            {
                if (!snap.snapshots.TryGetValue(participant, out var snapshot)) continue;
                if (!current.snapshots.TryGetValue(participant, out var currentSnapshot)) continue;
                if (participant.SnapshotEquals(currentSnapshot, snapshot)) continue;
                participant.Restore(snapshot);
                changed = true;
            }
            return changed;
        }

        private SnapshotEntry CaptureSnapshot()
        {
            var entry = new SnapshotEntry();
            foreach (var participant in _participants)
                entry.snapshots[participant] = participant.Capture();
            return entry;
        }

        private void RefreshPending()
        {
            if (_pending != null)
                DestroyEntry(_pending);
            _pending = CaptureSnapshot();
        }

        private void Push(List<IHistoryEntry> stack, IHistoryEntry entry)
        {
            stack.Add(entry);
            while (stack.Count > MaxEntries)
            {
                DestroyEntry(stack[0]);
                stack.RemoveAt(0);
            }
            
            OnUndoRedoChanged?.Invoke(CanUndo(), CanRedo());
        }

        private void ClearEntries(List<IHistoryEntry> stack)
        {
            foreach (var entry in stack)
                DestroyEntry(entry);
            stack.Clear();
        }

        private void DestroyEntry(IHistoryEntry entry)
        {
            if (entry is SnapshotEntry snap)
                foreach (var participant in _participants)
                    if (snap.snapshots.TryGetValue(participant, out var snapshot))
                        participant.Discard(snapshot);
        }

        private void ClearAll()
        {
            ClearEntries(_undo);
            ClearEntries(_redo);
            if (_pending != null)
                DestroyEntry(_pending);
            _pending = null;
        }

    }
}
