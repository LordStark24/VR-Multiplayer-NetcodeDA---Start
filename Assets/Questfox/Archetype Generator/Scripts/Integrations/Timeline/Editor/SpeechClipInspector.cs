using UnityEditor;
using UnityEditor.Timeline;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(SpeechClip))]
    internal sealed class SpeechClipInspector : UnityEditor.Editor
    {
        private static readonly string[] Excluded = { "m_Script", "_wordFixes" };
        private static readonly GUIContent ShiftLabel = new GUIContent("Shift", "Seconds the word starts earlier (negative) or later (positive).");
        private static readonly GUIContent AmountLabel = new GUIContent("Amount", "How far the mouth opens on the word; 1 is unchanged.");

        private bool _fixesOpen = true;

        public override bool RequiresConstantRepaint() => ((SpeechClip)target).Preparation.IsPreparing;

        public override void OnInspectorGUI()
        {
            var speech = (SpeechClip)target;
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, Excluded);
            serializedObject.ApplyModifiedProperties();
            _fixesOpen = EditorGUILayout.Foldout(_fixesOpen, "Word Fixes", true);
            if (_fixesOpen) DrawFixes(speech);
            DrawOrphans(speech);
            DrawStatus(speech.Preparation);
            DrawBake(speech);
        }

        private static void DrawFixes(SpeechClip speech)
        {
            var words = SpeechWordAlignment.Words(speech.Text);
            var fixes = speech.WordFixes;
            for (int word = 0; word < words.Length; word++)
            {
                int fix = -1;
                for (int index = 0; index < fixes.Count; index++)
                    if (fixes[index].Word == word) fix = index;
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool fixedNow = EditorGUILayout.ToggleLeft(word + " " + words[word], fix >= 0, GUILayout.Width(150f));
                    float shift = fix >= 0 ? fixes[fix].Shift : 0f;
                    float amount = fix >= 0 ? fixes[fix].Amount : 1f;
                    EditorGUI.BeginChangeCheck();
                    using (new EditorGUI.DisabledScope(!fixedNow))
                    {
                        GUILayout.Label(ShiftLabel, GUILayout.Width(34f));
                        shift = EditorGUILayout.FloatField(shift);
                        GUILayout.Label(AmountLabel, GUILayout.Width(48f));
                        amount = Mathf.Max(0f, EditorGUILayout.FloatField(amount));
                    }
                    if (EditorGUI.EndChangeCheck() || fixedNow != (fix >= 0)) Edit(speech, word, fixedNow, shift, amount);
                }
            }
        }

        private static void Edit(SpeechClip speech, int word, bool fixedNow, float shift, float amount)
        {
            Undo.RecordObject(speech, "Speech Word Fix");
            if (fixedNow) speech.SetWordFix(word, shift, amount);
            else speech.ClearWordFix(word);
            EditorUtility.SetDirty(speech);
            TimelineEditor.Refresh(RefreshReason.SceneNeedsUpdate);
        }

        private static void DrawOrphans(SpeechClip speech)
        {
            var orphans = speech.Orphans;
            if (orphans.Count == 0) return;
            EditorGUILayout.HelpBox("These word fixes lost their word when the text changed. They are kept but not applied: remove them or fix the word again.", MessageType.Warning);
            foreach (var orphan in orphans)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField("\"" + orphan.Word + "\"", ReasonOf(orphan.Reason));
                    if (!GUILayout.Button("Remove", GUILayout.Width(70f))) continue;
                    Undo.RecordObject(speech, "Remove Speech Word Fix");
                    speech.RemoveAnchoredFix(orphan.Fix);
                    EditorUtility.SetDirty(speech);
                    TimelineEditor.Refresh(RefreshReason.SceneNeedsUpdate);
                    GUIUtility.ExitGUI();
                }
            }
        }

        private static string ReasonOf(SpeechFixOrphanReason reason)
        {
            switch (reason)
            {
                case SpeechFixOrphanReason.WordAmbiguous: return "the word repeats; its place is unclear";
                case SpeechFixOrphanReason.WordShared: return "another fix lands on the same word";
                default: return "the word was removed";
            }
        }

        private static void DrawStatus(SpeechClipPreparation preparation)
        {
            if (preparation.IsPreparing) EditorGUILayout.LabelField("Preparing the preview...", EditorStyles.miniLabel);
            if (preparation.Superseded > 0) EditorGUILayout.LabelField(preparation.Superseded + " superseded edits were skipped", EditorStyles.miniLabel);
            if (preparation.Failure != null) EditorGUILayout.HelpBox(preparation.Failure.Message, MessageType.Error);
        }

        private static void DrawBake(SpeechClip speech)
        {
            var clip = SpeechClipPreview.TimelineClipOf(speech);
            var director = TimelineEditor.inspectedDirector;
            var bound = clip != null && director != null ? director.GetGenericBinding(clip.GetParentTrack()) as CharacterSpeech : null;
            bool ready = bound != null && (Application.isPlaying || new SpeechFacePreview(bound).Draw());
            using (new EditorGUI.DisabledScope(!ready))
            {
                if (!GUILayout.Button(new GUIContent("Bake to Animation Clip...", "Bakes this line on the character bound to its Speech Track."))) return;
            }
            string path = EditorUtility.SaveFilePanelInProject("Bake spoken line", "Speech", "anim", "Save the spoken line as an Animation Clip");
            if (string.IsNullOrEmpty(path)) return;
            var ticket = speech.TicketFor(bound, false, out var inputs);
            AssetDatabase.CreateAsset(SpeechBake.ToClip(bound, ticket, inputs.Style), path);
        }
    }
}
