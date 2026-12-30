#if QFS_SALSA
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class ArchetypeSalsaMenu
    {
        private const string MenuPath = "GameObject/Archetype Generator/Set Up SALSA Lip-Sync";

        [MenuItem(MenuPath, false, 20)]
        private static void SetUp()
        {
            var root = Selection.activeGameObject;
            if (root.GetComponent<CharacterFaceCapture>() != null)
            {
                if (root.GetComponent<ArchetypeSalsaBinding>() == null) Undo.AddComponent<ArchetypeSalsaBinding>(root);
                return;
            }
            var faces = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(renderer => renderer.sharedMesh != null && renderer.sharedMesh.GetBlendShapeIndex("viseme_aa") >= 0)
                .ToArray();
            if (faces.Length == 0)
            {
                EditorUtility.DisplayDialog("Archetype Generator",
                    "No viseme shapes were found under the selection. Add Character Face Capture to the character spawner, or export the character with face capture enabled.",
                    "OK");
                return;
            }
            Undo.RegisterFullObjectHierarchyUndo(root, "Set Up SALSA Lip-Sync");
            ArchetypeSalsa.Configure(root, faces);
            EditorUtility.SetDirty(root);
        }

        [MenuItem(MenuPath, true)]
        private static bool CanSetUp() => Selection.activeGameObject != null;
    }
}
#endif
