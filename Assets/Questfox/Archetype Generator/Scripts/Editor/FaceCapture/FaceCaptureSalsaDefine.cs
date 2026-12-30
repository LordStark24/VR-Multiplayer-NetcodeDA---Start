using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace QFS
{
    internal static class FaceCaptureSalsaDefine
    {
        internal const string Define = "QFS_SALSA";
        internal const string SalsaTypeName = "CrazyMinnow.SALSA.Salsa";

        [MenuItem("Tools/Archetype Generator/Face Capture/Enable SALSA Integration")]
        private static void Enable()
        {
            if (!TypeCache.GetTypesDerivedFrom<MonoBehaviour>().Any(type => type.FullName == SalsaTypeName))
                throw new InvalidOperationException("Import SALSA v2 before enabling its integration.");
            Set(true);
        }

        [MenuItem("Tools/Archetype Generator/Face Capture/Disable SALSA Integration")]
        private static void Disable() => Set(false);

        internal static string Apply(string defines, bool present)
        {
            var list = defines.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(item => item.Trim()).Where(item => item.Length > 0).ToList();
            bool has = list.Contains(Define);
            if (has == present) return defines;
            if (present) list.Add(Define);
            else list.RemoveAll(item => item == Define);
            return string.Join(";", list);
        }

        private static void Set(bool present)
        {
            var target = NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup);
            string current = PlayerSettings.GetScriptingDefineSymbols(target);
            string next = Apply(current, present);
            if (next != current) PlayerSettings.SetScriptingDefineSymbols(target, next);
        }
    }
}
