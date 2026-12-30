using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QFS
{
    [CustomEditor(typeof(SpeechVoiceTiming))]
    internal sealed class SpeechVoiceTimingEditor : UnityEditor.Editor
    {
        private const string MfaPreference = "QFS.Speech.MfaPath";
        private string _script;
        private bool _current;

        [MenuItem("Assets/Create/Archetype Generator/Speech Voice Timing", false, 400)]
        private static void CreateForSelection()
        {
            var created = new List<Object>();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var clip in Selection.GetFiltered<AudioClip>(SelectionMode.Assets)) created.Add(SpeechVoiceTimingBake.Create(clip));
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            Selection.objects = created.ToArray();
        }

        [MenuItem("Assets/Create/Archetype Generator/Speech Voice Timing", true)]
        private static bool CanCreateForSelection() => Selection.GetFiltered<AudioClip>(SelectionMode.Assets).Length > 0;

        private void OnEnable()
        {
            var timing = (SpeechVoiceTiming)target;
            _script = timing.Script;
            _current = SpeechVoiceTimingBake.IsCurrent(timing);
        }

        public override void OnInspectorGUI()
        {
            var timing = (SpeechVoiceTiming)target;
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Clip", timing.Clip, typeof(AudioClip), false);
            EditorGUILayout.LabelField("Length", $"{timing.Length:F2} s");
            if (!_current)
                EditorGUILayout.HelpBox("The clip changed since it was analysed, or was never analysed. Analyze it again; marks made for the old audio no longer apply.", MessageType.Warning);
            if (GUILayout.Button("Analyze Clip")) Apply(timing, () => SpeechVoiceTimingBake.Analyze(timing, timing.Clip));
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Word marks", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(timing.HasMarks
                ? $"{timing.Words.Count} words and {timing.Phones.Count} phones from {timing.MarksSource}. They are used when the spoken text equals the script."
                : "No marks: lines are fitted to the clip's pauses (approximate timing).", MessageType.Info);
            EditorGUILayout.LabelField("Script (spoken text)");
            _script = EditorGUILayout.TextArea(_script, GUILayout.MinHeight(36f));
            string mfa = EditorGUILayout.TextField("MFA Executable", EditorPrefs.GetString(MfaPreference, "mfa"));
            EditorPrefs.SetString(MfaPreference, mfa);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Import Marks File...")) Import(timing);
                if (GUILayout.Button("Align With MFA")) Apply(timing, () => SpeechVoiceTimingBake.AlignWithMfa(timing, _script, mfa));
                using (new EditorGUI.DisabledScope(!timing.HasMarks))
                    if (GUILayout.Button("Clear Marks")) Apply(timing, () => SpeechVoiceTimingBake.ClearMarks(timing));
            }
        }

        private void Import(SpeechVoiceTiming timing)
        {
            string path = EditorUtility.OpenFilePanelWithFilters("Import word marks", string.Empty, new[] { "Praat TextGrid", "TextGrid", "Label track", "txt,tsv,csv" });
            if (!string.IsNullOrEmpty(path)) Apply(timing, () => SpeechVoiceTimingBake.ImportMarks(timing, _script, path));
        }

        private void Apply(SpeechVoiceTiming timing, Action change)
        {
            try
            {
                change();
                AssetDatabase.SaveAssetIfDirty(timing);
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is ArgumentException || exception is IOException || exception is InvalidDataException || exception is OperationCanceledException)
            {
                EditorUtility.DisplayDialog("Voice Timing", exception.Message, "OK");
            }
            _current = SpeechVoiceTimingBake.IsCurrent(timing);
            _script = timing.HasMarks ? timing.Script : _script;
            GUIUtility.ExitGUI();
        }
    }
}
