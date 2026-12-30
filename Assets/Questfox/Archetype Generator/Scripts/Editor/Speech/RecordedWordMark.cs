using UnityEditor;

namespace QFS
{
    [System.Serializable]
    internal struct RecordedWordMark
    {
        private const string ClipField = "Clip";
        private const string ScriptField = "Script";
        private const string WordField = "Word";
        private const string StartField = "Start";

        [UnityEngine.SerializeField] private string _clip;
        [UnityEngine.SerializeField] private string _script;
        [UnityEngine.SerializeField] private int _word;
        [UnityEngine.SerializeField] private float _start;

        internal static RecordedWordMark Read(SerializedProperty mark)
        {
            var clip = mark.FindPropertyRelative(ClipField).objectReferenceValue;
            return new RecordedWordMark
            {
                _clip = clip != null ? GlobalObjectId.GetGlobalObjectIdSlow(clip).ToString() : string.Empty,
                _script = mark.FindPropertyRelative(ScriptField).stringValue,
                _word = mark.FindPropertyRelative(WordField).intValue,
                _start = mark.FindPropertyRelative(StartField).floatValue
            };
        }

        internal void Write(SerializedProperty mark)
        {
            mark.FindPropertyRelative(ClipField).objectReferenceValue = GlobalObjectId.TryParse(_clip, out var id) ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) : null;
            mark.FindPropertyRelative(ScriptField).stringValue = _script;
            mark.FindPropertyRelative(WordField).intValue = _word;
            mark.FindPropertyRelative(StartField).floatValue = _start;
        }
    }
}
