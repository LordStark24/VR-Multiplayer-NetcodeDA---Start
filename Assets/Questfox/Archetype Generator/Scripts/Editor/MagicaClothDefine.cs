using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Compilation;
using UnityEngine;

namespace QFS
{
    // Magica Cloth 2 adds its scripting define when it is imported and leaves it behind when it is deleted. Our Magica
    // integration switches on by that define, so it then failed to compile and the project with it. This assembly doesn't
    // need Magica Cloth and is still running while the asset is deleted, so it takes the define out before the compile.
    internal sealed class MagicaClothDefine : AssetPostprocessor
    {
        internal const string Define = "MAGICACLOTH2";
        private const string MagicaAssembly = "MagicaClothV2", MagicaDefinition = "MagicaCloth2.asmdef";

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (!deleted.Any(path => path.EndsWith("/" + MagicaDefinition, StringComparison.OrdinalIgnoreCase))) return;
            string left = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(MagicaAssembly);
            if (!string.IsNullOrEmpty(left) && AssetDatabase.LoadMainAssetAtPath(left) != null) return;
            bool removed = false;
            foreach (var field in typeof(BuildTargetGroup).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var group = (BuildTargetGroup)field.GetValue(null);
                if (group == BuildTargetGroup.Unknown || field.IsDefined(typeof(ObsoleteAttribute), false)) continue;
                removed |= RemoveFrom(NamedBuildTarget.FromBuildTargetGroup(group));
            }
            removed |= RemoveFrom(NamedBuildTarget.Server);
            if (!removed) return;
            AssetDatabase.SaveAssets();
            Debug.Log($"[Archetype Generator] Magica Cloth 2 was removed, so its scripting define {Define} was removed from the Player settings too. Characters work without cloth physics.");
        }

        private static bool RemoveFrom(NamedBuildTarget target)
        {
            string current = PlayerSettings.GetScriptingDefineSymbols(target), next = Without(current);
            if (next == current) return false;
            PlayerSettings.SetScriptingDefineSymbols(target, next);
            return true;
        }

        internal static string Without(string defines)
        {
            var list = defines.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var kept = list.Where(item => item.Trim() != Define).ToArray();
            return kept.Length == list.Length ? defines : string.Join(";", kept);
        }
    }
}
