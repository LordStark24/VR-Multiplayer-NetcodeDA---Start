using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    [InitializeOnLoad]
    [System.Serializable]
    internal sealed class RecordedDialogueKeep
    {
        internal const string MarksPath = "_wordTimes._marks";

        private const string SessionKey = "QFS.RecordedDialogue.Kept.";
        private static readonly object s_gate = new object();
        private static readonly List<RecordedDialogue> s_keeping = new List<RecordedDialogue>();
        private static readonly List<RecordedDialogueKeep> s_kept = new List<RecordedDialogueKeep>();

        [SerializeField] private string _owner;
        [SerializeField] private string _clip;
        [SerializeField] private string _script;
        [SerializeField] private RecordedWordMark[] _marks;

        static RecordedDialogueKeep()
        {
            int count = SessionState.GetInt(SessionKey, 0);
            for (int i = 0; i < count; i++)
                s_kept.Add(JsonUtility.FromJson<RecordedDialogueKeep>(SessionState.GetString(SessionKey + i, string.Empty)));
            EditorApplication.playModeStateChanged += Changed;
        }

        private static void SavePending()
        {
            int count = SessionState.GetInt(SessionKey, 0);
            for (int i = s_kept.Count; i < count; i++) SessionState.EraseString(SessionKey + i);
            for (int i = 0; i < s_kept.Count; i++) SessionState.SetString(SessionKey + i, JsonUtility.ToJson(s_kept[i]));
            SessionState.SetInt(SessionKey, s_kept.Count);
        }

        private RecordedDialogueKeep(RecordedDialogue dialogue)
        {
            _owner = GlobalObjectId.GetGlobalObjectIdSlow(dialogue).ToString();
            _clip = GlobalObjectId.GetGlobalObjectIdSlow(dialogue.Clip).ToString();
            _script = dialogue.Script;
            using (var serialized = new SerializedObject(dialogue))
            {
                var marks = serialized.FindProperty(MarksPath);
                _marks = new RecordedWordMark[marks.arraySize];
                for (int index = 0; index < _marks.Length; index++) _marks[index] = RecordedWordMark.Read(marks.GetArrayElementAtIndex(index));
            }
        }

        internal int Count => _marks.Length;

        internal static bool IsKeeping(RecordedDialogue dialogue)
        {
            lock (s_gate) return s_keeping.Contains(dialogue);
        }

        internal static void SetKeeping(RecordedDialogue dialogue, bool keep)
        {
            lock (s_gate)
            {
                s_keeping.Remove(dialogue);
                if (keep) s_keeping.Add(dialogue);
            }
        }

        internal static RecordedDialogueKeep KeptFor(RecordedDialogue dialogue)
        {
            lock (s_gate)
                foreach (var kept in s_kept)
                    if (kept.Fits(dialogue)) return kept;
            return null;
        }

        internal void ApplyTo(RecordedDialogue dialogue)
        {
            using (var serialized = new SerializedObject(dialogue))
            {
                var marks = serialized.FindProperty(MarksPath);
                marks.arraySize = _marks.Length;
                for (int index = 0; index < _marks.Length; index++) _marks[index].Write(marks.GetArrayElementAtIndex(index));
                serialized.ApplyModifiedProperties();
            }
            Undo.SetCurrentGroupName("Keep Word Times From Play");
            Discard();
        }

        internal void Discard()
        {
            lock (s_gate)
            {
                s_kept.Remove(this);
                SavePending();
            }
        }

        private bool Fits(RecordedDialogue dialogue) => dialogue.Clip != null && GlobalObjectId.GetGlobalObjectIdSlow(dialogue.Clip).ToString() == _clip && dialogue.Script == _script;

        private static void Changed(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode) Capture();
            else if (change == PlayModeStateChange.EnteredEditMode) Restore();
        }

        private static void Capture()
        {
            lock (s_gate)
            {
                foreach (var dialogue in s_keeping)
                {
                    if (dialogue == null || dialogue.Clip == null) continue;
                    var kept = new RecordedDialogueKeep(dialogue);
                    s_kept.RemoveAll(older => older._owner == kept._owner && older._clip == kept._clip && older._script == kept._script);
                    s_kept.Add(kept);
                }
                s_keeping.Clear();
                SavePending();
            }
        }

        private static void Restore()
        {
            RecordedDialogueKeep[] pending;
            lock (s_gate) pending = s_kept.ToArray();
            foreach (var kept in pending)
            {
                if (!GlobalObjectId.TryParse(kept._owner, out var id)) continue;
                if (!(GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is RecordedDialogue dialogue) || dialogue == null || !kept.Fits(dialogue)) continue;
                kept.ApplyTo(dialogue);
                Debug.Log($"Kept the word times moved in Play on '{dialogue.name}'.", dialogue);
            }
        }
    }
}
