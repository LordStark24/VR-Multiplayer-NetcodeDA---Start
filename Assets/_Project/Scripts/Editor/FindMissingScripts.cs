using UnityEditor;
using UnityEngine;

public static class FindMissingScripts
{
    [MenuItem("Tools/Diagnostics/Find Missing Scripts")]
    private static void Find()
    {
        int total = 0;

        foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (!go.scene.IsValid() || !go.scene.isLoaded)
                continue;

            int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
            if (count == 0)
                continue;

            total += count;
            Debug.LogWarning(
                $"Found {count} missing script(s) on: {GetPath(go)}",
                go);
        }

        Debug.Log($"Scan complete. Missing scripts found: {total}");
    }

    private static string GetPath(GameObject go)
    {
        string path = go.name;
        Transform parent = go.transform.parent;

        while (parent != null)
        {
            path = parent.name + "/" + path;
            parent = parent.parent;
        }

        return path;
    }
}