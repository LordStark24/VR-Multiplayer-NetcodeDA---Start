using System;
using System.Linq;
using UnityEngine;

namespace QFS
{
    [Serializable]
    internal sealed class CharacterLodState
    {
        [SerializeField] private string _revision;
        [SerializeField] private string[] _keys = Array.Empty<string>();

        // count keeps the first levels of the layout; the last kept level never culls, as the layout's last level.
        internal LOD[] Prepare(LODGroup group, CharacterLodLayout layout, int count)
        {
            var previous = group != null ? group.GetLODs() : Array.Empty<LOD>();
            // A removed LODGroup took its settings with it; the next publication recreates it from the layout.
            var keys = group != null ? _keys : Array.Empty<string>();
            if (keys.Length == 0 && previous.Length > 0)
                throw new InvalidOperationException("The existing LODGroup has no generator layout metadata. Explicitly reset its settings before spawning.");
            if (keys.Length > 0 && previous.Length != keys.Length)
                throw new InvalidOperationException("LODGroup level count was changed independently of its layout. Reset LOD settings explicitly.");
            // Levels map by key, so a changed layout migrates the same way in Play, a player and the editor.
            var result = new LOD[count];
            for (int level = 0; level < count; level++)
            {
                var definition = layout.Levels[level];
                int old = Array.IndexOf(keys, definition.Key);
                bool wasLast = old >= 0 && old == keys.Length - 1, isLast = level == count - 1;
                result[level] = old >= 0 ? previous[old] : new LOD(definition.TransitionHeight, Array.Empty<Renderer>()) { fadeTransitionWidth = definition.FadeWidth };
                // A level that stops being last gets its layout threshold back; one that becomes last stops culling.
                if (old >= 0 && wasLast && !isLast) result[level].screenRelativeTransitionHeight = definition.TransitionHeight;
                else if (isLast && (old < 0 || !wasLast)) result[level].screenRelativeTransitionHeight = 0;
                result[level].renderers = Array.Empty<Renderer>();
            }
            ValidateSettings(result);
            return result;
        }

        internal bool IsInitialized => _keys.Length != 0;
        internal int LevelCount => _keys.Length;

        internal static void ValidateSettings(LOD[] levels)
        {
            float previous = 1f;
            foreach (var level in levels)
            {
                if (!float.IsFinite(level.screenRelativeTransitionHeight) || level.screenRelativeTransitionHeight < 0
                    || level.screenRelativeTransitionHeight >= previous || !float.IsFinite(level.fadeTransitionWidth)
                    || level.fadeTransitionWidth < 0 || level.fadeTransitionWidth > 1)
                    throw new InvalidOperationException("LOD thresholds cannot preserve these edits in the new layout. Adjust them or explicitly reset; the previous settings were retained.");
                previous = level.screenRelativeTransitionHeight;
            }
        }

        internal void Publish(GeneratorManager owner, CharacterLodLayout layout, LOD[] levels)
        {
            bool created = !owner.TryGetComponent(out LODGroup group);
            if (created)
            {
                group = owner.gameObject.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.CrossFade;
                group.animateCrossFading = true;
            }
            var keys = layout.Levels.GetRange(0, levels.Length).ConvertAll(level => level.Key).ToArray();
            // Membership is rebuilt by every spawn from unsaved renderers; only the settings are the instance's state,
            // so an unchanged instance must not dirty its scene or record prefab overrides.
            bool changed = created || _revision != layout.Revision || !keys.SequenceEqual(_keys) || !SameSettings(group.GetLODs(), levels);
            group.SetLODs(levels);
            _revision = layout.Revision;
            _keys = keys;
#if UNITY_EDITOR
            if (changed && !Application.isPlaying)
            {
                UnityEditor.EditorUtility.SetDirty(owner);
                UnityEditor.EditorUtility.SetDirty(group);
                UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
                UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(group);
            }
#endif
        }

        private static bool SameSettings(LOD[] saved, LOD[] levels)
        {
            if (saved.Length != levels.Length) return false;
            for (int level = 0; level < levels.Length; level++)
                if (saved[level].screenRelativeTransitionHeight != levels[level].screenRelativeTransitionHeight
                    || saved[level].fadeTransitionWidth != levels[level].fadeTransitionWidth) return false;
            return true;
        }

        internal void Reset(GeneratorManager owner, CharacterLodLayout layout, int count)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                UnityEditor.Undo.RecordObject(owner, "Reset character LOD settings");
                if (owner.TryGetComponent(out LODGroup existing)) UnityEditor.Undo.RecordObject(existing, "Reset character LOD settings");
                else UnityEditor.Undo.AddComponent<LODGroup>(owner.gameObject);
            }
#endif
            var levels = new LOD[count];
            for (int index = 0; index < levels.Length; index++) levels[index] = new LOD(index == count - 1 ? 0 : layout.Levels[index].TransitionHeight, Array.Empty<Renderer>()) { fadeTransitionWidth = layout.Levels[index].FadeWidth };
            Publish(owner, layout, levels);
            var group = owner.GetComponent<LODGroup>();
            group.fadeMode = LODFadeMode.CrossFade; group.animateCrossFading = true;
            owner.Assembly?.RefreshLodMembership();
        }
    }
}
