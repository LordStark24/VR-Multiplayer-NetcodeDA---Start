using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    // Saves a spawned character as a prefab that works without the generator: its meshes, materials, the
    // textures it's drawn with and the shaders they need are saved under ExportRoot, and it keeps only Unity's
    // components and, with Magica Cloth installed, its cloth. Portable packages support URP and HDRP.
    internal static class CharacterPrefabExporter
    {
        internal const string ExportRoot = "Assets/Archetype Generator Exports";
        // Files several exports use (shader and texture copies), so a package of one export finds them.
        internal const string SharedFolder = ExportRoot + "/Shared";

        internal sealed class Result
        {
            public string Name;
            public string Folder;
            public string PrefabPath;
            public int MeshCount;
            public int MaterialCount;
            public int TextureCount;
            public double Milliseconds;
            public readonly List<string> Notes = new List<string>();
        }

        // Runs on every Inspector repaint, so it reads the spawner's GeneratorManager without the
        // CharacterSpawner.Generator getter, which adds one when it's missing.
        internal static bool CanExport(CharacterSpawner spawner, out string reason)
        {
            reason = null;
            var generator = spawner != null ? spawner.GetComponent<GeneratorManager>() : null;
            if (spawner != null && generator == null) generator = spawner.GetComponentInChildren<GeneratorManager>(true);
            if (spawner == null)
                reason = "No Character Spawner selected.";
            else if (EditorApplication.isPlayingOrWillChangePlaymode != EditorApplication.isPlaying)
                reason = "Wait until Play mode has started or stopped.";
            else if (generator == null || generator.ActiveRecipe == null || generator.Assembly == null || !generator.Assembly.Rig.IsBound)
                reason = "Spawn the character first.";
            else if (generator.Assembly.IsBuilding)
                reason = "Wait until the character has finished building.";
            return reason == null;
        }

        internal static string DefaultName(CharacterSpawner spawner)
        {
            var recipeFile = new SerializedObject(spawner).FindProperty("_recipeJson._asset")?.objectReferenceValue;
            string name = recipeFile != null ? recipeFile.name : spawner.ActiveRecipe != null ? spawner.ActiveRecipe.name : null;
            name = SafeFileName(name);
            return string.IsNullOrEmpty(name) ? "Character" : name;
        }

        // keepIdle: Character Idle goes on the prefab (Export as Prefab; not for packages made for other projects).
        // addCharacterLook: Character Look goes on the prefab too (Export as Prefab's box; off by default, ignored for
        // portable packages).
        internal static Result Export(CharacterSpawner spawner, string name = null, bool portable = false, bool keepIdle = false, bool addCharacterLook = false)
        {
            if (!CanExport(spawner, out string reason)) throw new InvalidOperationException(reason);
            name = SafeFileName(string.IsNullOrEmpty(name) ? DefaultName(spawner) : name);
            spawner.Assembly.CompleteLodLevels();
            return new CharacterPrefabExport(spawner.Assembly, string.IsNullOrEmpty(name) ? "Character" : name, portable, keepIdle, addCharacterLook,
                spawner.ExportOptions).Run();
        }

        // Whether the spawned character's glasses sit low enough for the chin to tip (the glasses style on): that look
        // needs a Character Look, so Export as Prefab ticks its box in advance.
        internal static bool LowGlassesNeedLook(CharacterSpawner spawner)
        {
            var current = BuiltCharacter(spawner);
            return current != null && current.GlassesDown > 0f && GlassesPlacement.ChinDegrees(current, CharacterContent.LoadCatalog()) > 0f;
        }

        // The spawned character as built, read like CanExport (without the getter that adds a GeneratorManager).
        internal static ResolvedCharacter BuiltCharacter(CharacterSpawner spawner)
        {
            var generator = spawner != null ? spawner.GetComponent<GeneratorManager>() : null;
            if (spawner != null && generator == null) generator = spawner.GetComponentInChildren<GeneratorManager>(true);
            return generator != null && generator.Assembly != null ? generator.Assembly.Current : null;
        }

        // The export checks its dependency closure before reaching this boundary.
        internal static string[] PackagePaths(Result result) =>
            AssetDatabase.GetDependencies(result.PrefabPath, true).Where(path => path.StartsWith(ExportRoot + "/", StringComparison.Ordinal)).ToArray();

        // Written next to the project first, so a failed export leaves an existing file at packagePath as it was.
        internal static void ExportPackage(Result result, string packagePath)
        {
            string temporary = Path.Combine("Temp", Guid.NewGuid().ToString("N") + ".unitypackage");
            try
            {
#if UNITY_6000_6_OR_NEWER
                UnityEditor.AssetPackage.Package.Export(new UnityEditor.AssetPackage.ExportPackageParameters(
                    PackagePaths(result), temporary, string.Empty, ExportPackageOptions.Default));
#else
                AssetDatabase.ExportPackage(PackagePaths(result), temporary, ExportPackageOptions.Default);
#endif
                if (!File.Exists(temporary)) throw new IOException("Unity didn't write the package.");
                File.Copy(temporary, packagePath, true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        internal static void ExportFromInspector(CharacterSpawner spawner, bool addCharacterLook = false)
        {
            if (!CanExport(spawner, out string reason))
            {
                EditorUtility.DisplayDialog("Export as Prefab", reason, "OK");
                return;
            }
            try
            {
                var result = Export(spawner, keepIdle: true, addCharacterLook: addCharacterLook);
                Report(result);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(result.PrefabPath);
                Selection.activeObject = prefab;
                EditorGUIUtility.PingObject(prefab);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("Export as Prefab", "The export failed: " + exception.Message, "OK");
            }
        }

        internal static void ExportPackageFromInspector(CharacterSpawner spawner, bool portable = false)
        {
            if (!CanExport(spawner, out string reason))
            {
                EditorUtility.DisplayDialog("Export as Unity Package", reason, "OK");
                return;
            }
            string packagePath = EditorUtility.SaveFilePanel("Export character as a Unity package", "", DefaultName(spawner) + ".unitypackage", "unitypackage");
            if (string.IsNullOrEmpty(packagePath))
                return;
            try
            {
                var result = Export(spawner, portable: portable);
                Report(result);
                ExportPackage(result, packagePath);
                Debug.Log("[Export as Prefab] Saved the package " + packagePath + ". In the other project: Assets > Import Package > Custom Package.");
                EditorUtility.RevealInFinder(packagePath);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog("Export as Unity Package", "The export failed: " + exception.Message, "OK");
            }
        }

        private static void Report(Result result)
        {
            Debug.Log($"[Export as Prefab] Saved {result.PrefabPath} in {result.Milliseconds / 1000:F1} s: {result.MeshCount} meshes, {result.MaterialCount} materials, " +
                      $"{result.TextureCount} textures.\n" + string.Join("\n", result.Notes));
        }

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            name = name.Replace("(Clone)", "");
            foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
            return name.Trim();
        }
    }
}
