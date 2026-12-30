using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace QFS
{
    internal static class PipelineExportStaging
    {
        internal static void Stage(IEnumerable<string> paths, string folder, Dictionary<string, string> replacements)
        {
            var staged = new List<(string source, string copy)>();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in paths.Where(path => path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)
                    || path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)))
                {
                    if (!replacements.TryGetValue(path, out string copy))
                    {
                        // A material's name is its file name; the GUID folder keeps same-named sources apart.
                        string guid = AssetDatabase.AssetPathToGUID(path);
                        AssetDatabase.CreateFolder(folder, guid);
                        copy = folder + "/" + guid + "/" + Path.GetFileName(path);
                        if (!AssetDatabase.CopyAsset(path, copy)) throw new InvalidOperationException("Cannot stage " + path);
                        AssetDatabase.ImportAsset(copy);
                        replacements.Add(path, copy);
                    }
                    staged.Add((path, copy));
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var pair in staged)
                {
                    if (pair.copy.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                    {
                        var source = AssetDatabase.LoadAssetAtPath<Material>(pair.source);
                        var copy = AssetDatabase.LoadAssetAtPath<Material>(pair.copy);
                        if (PipelineSurfaceTranslation.NeedsPreserveOffGraph(source))
                            throw new InvalidOperationException("Distribution material '" + source.name + "' requires a preserve-off graph variant.");
                        PipelineSurfaceTranslation.Translate(source, copy, CharacterRenderPipeline.Kind);
                        EditorUtility.SetDirty(copy);
                    }
                    else if (pair.copy.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    {
                        var root = PrefabUtility.LoadPrefabContents(pair.copy);
                        try
                        {
                            Strip(root);
                            PrefabUtility.SaveAsPrefabAsset(root, pair.copy, out bool saved);
                            if (!saved) throw new InvalidOperationException("Cannot save stripped prefab " + pair.source);
                        }
                        finally { PrefabUtility.UnloadPrefabContents(root); }
                    }
                    else
                    {
                        var scene = EditorSceneManager.OpenScene(pair.copy, OpenSceneMode.Additive);
                        try
                        {
                            foreach (var root in scene.GetRootGameObjects()) Strip(root);
                            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Cannot save stripped scene " + pair.source);
                        }
                        finally { EditorSceneManager.CloseScene(scene, true); }
                    }
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.SaveAssets();
        }

        internal static void Strip(GameObject root)
        {
            foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null) continue;
                string assembly = component.GetType().Assembly.GetName().Name;
                if (assembly.StartsWith("Unity.RenderPipelines.Universal.", StringComparison.Ordinal)
                    || assembly.StartsWith("Unity.RenderPipelines.HighDefinition.", StringComparison.Ordinal))
                    UnityEngine.Object.DestroyImmediate(component);
            }
        }

        internal static void ValidateSerializedReferences(string path, string text, ISet<string> includedPaths)
        {
            foreach (Match match in Regex.Matches(text, @"guid: ([0-9a-f]{32})"))
            {
                string dependency = AssetDatabase.GUIDToAssetPath(match.Groups[1].Value);
                if (dependency.StartsWith(PackagePaths.Root + "/", StringComparison.Ordinal) && !includedPaths.Contains(dependency))
                    throw new InvalidOperationException(path + " references an excluded asset: " + dependency);
            }
            foreach (Match match in Regex.Matches(text, @"m_Script:\s*\{[^}]*guid: ([0-9a-f]{32})"))
            {
                string scriptPath = AssetDatabase.GUIDToAssetPath(match.Groups[1].Value);
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
                var type = script != null ? script.GetClass() : null;
                if (type == null) throw new InvalidOperationException(path + " references an unresolved component script: " + match.Groups[1].Value);
                string assembly = type.Assembly.GetName().Name;
                if (assembly.StartsWith("Unity.RenderPipelines.Universal.", StringComparison.Ordinal)
                    || assembly.StartsWith("Unity.RenderPipelines.HighDefinition.", StringComparison.Ordinal))
                    throw new InvalidOperationException(path + " still references a native pipeline component: " + scriptPath);
            }
        }
    }
}
