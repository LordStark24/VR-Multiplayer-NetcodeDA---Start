#if UNITY_EDITOR
using UnityEditor;

namespace QFS
{
    [CustomEditor(typeof(MultiGraphicsToggle))]
    [CanEditMultipleObjects]
    internal class MultiGraphicsToggleEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI() => DrawDefaultInspector();
    }
}
#endif
