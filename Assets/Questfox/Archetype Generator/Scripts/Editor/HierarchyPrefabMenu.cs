using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class HierarchyPrefabMenu
    {
        [MenuItem("GameObject/Archetype Generator/Character Spawner", false, 0)]
        private static void Spawn()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                PackagePaths.PathOf(PackagePaths.SpawnerPrefabGuid)
            );

            if (prefab == null)
            {
                Debug.LogError("Prefab not found!");
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            Undo.RegisterCreatedObjectUndo(instance, "Spawn Prefab");
            Selection.activeObject = instance;
        }

        [MenuItem("GameObject/Archetype Generator/Character Spawner", true)]
        private static bool ValidateSpawn()
        {
            return true;
        }
    }
}
