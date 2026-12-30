using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechVoiceTimingImport : AssetPostprocessor, IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] previous)
        {
            HashSet<string> changed = null;
            foreach (string path in imported)
                if (AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(AudioClip))
                {
                    changed ??= new HashSet<string>(StringComparer.Ordinal);
                    changed.Add(path);
                }
            if (changed != null) EditorApplication.delayCall += () => Refresh(changed);
        }

        private static void Refresh(HashSet<string> changed)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:SpeechVoiceTiming", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var timing = AssetDatabase.LoadAssetAtPath<SpeechVoiceTiming>(path);
                if (timing == null || timing.Clip == null || changed != null && !changed.Contains(AssetDatabase.GetAssetPath(timing.Clip))) continue;
                if (SpeechVoiceTimingBake.IsCurrent(timing)) continue;
                try
                {
                    SpeechVoiceTimingBake.Analyze(timing, timing.Clip);
                    AssetDatabase.SaveAssetIfDirty(timing);
                    if (!timing.HasMarks && timing.Words.Count > 0) Debug.LogWarning($"{path}: the voice recording changed. Re-align the script to use word marks again.", timing);
                }
                catch (Exception error) when (error is InvalidOperationException || error is IOException || error is InvalidDataException)
                {
                    string message = $"Cannot refresh voice timing for {path}: {error.Message}";
                    if (changed == null) throw new BuildFailedException(message);
                    Debug.LogWarning(message, timing);
                }
            }
        }

        public void OnPreprocessBuild(BuildReport report) => Refresh(null);
    }
}
