using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace QFS
{
    [ExecuteAlways]
    public abstract class CharacterSpawnerBase : MonoBehaviour
    {
        public abstract void SpawnCharacter();

        // When false, the character is never built in the editor — not on load, not when returning
        // from Play Mode — and only spawns once Play Mode actually starts.
        protected virtual bool AutoSpawnInEditMode => true;

#if UNITY_EDITOR
        // Set just before a script reload while a character is shown in the editor. Not serialized into scenes or
        // prefabs, but Unity keeps private fields over a reload.
        private bool _shownBeforeReload;

        internal virtual bool HasRecipe => true;

        internal void NoteShownBeforeReload() => _shownBeforeReload = true;

        internal bool TakeShownBeforeReload()
        {
            bool shown = _shownBeforeReload;
            _shownBeforeReload = false;
            return shown;
        }

        private void OnEnable() => EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        private void OnDisable() => EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;

        private void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredEditMode) return;
            _shownBeforeReload = false;
            if (AutoSpawnInEditMode) SpawnCharacter();
        }
#endif
    }
}
