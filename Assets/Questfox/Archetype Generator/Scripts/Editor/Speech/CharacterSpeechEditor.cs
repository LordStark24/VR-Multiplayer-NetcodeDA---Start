using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(CharacterSpeech))]
    internal sealed class CharacterSpeechEditor : UnityEditor.Editor
    {
        private string _line = "Hello there! Pop by the shop, maybe?";
        private SpeechVoiceTiming _timing;
        private bool _tags;
        private bool _prepare;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var speech = (CharacterSpeech)target;
            EditorGUILayout.Space();
            if (!speech.TryGetComponent<RecordedDialogue>(out var dialogue) && GUILayout.Button("Add Recorded Dialogue"))
            {
                dialogue = Undo.AddComponent<RecordedDialogue>(speech.gameObject);
                EditorGUIUtility.PingObject(dialogue);
            }
            EditorGUILayout.LabelField("Try a line", EditorStyles.boldLabel);
            _line = EditorGUILayout.TextArea(_line, GUILayout.MinHeight(36f));
            _tags = EditorGUILayout.Foldout(_tags, "Acting tags", true);
            if (_tags) SpeechTagGuide.Draw(speech.LookTargets);
            _timing = (SpeechVoiceTiming)EditorGUILayout.ObjectField("Voice Timing", _timing, typeof(SpeechVoiceTiming), false);
            var options = new SpeechOptions { Style = speech.Style, Pronunciations = speech.Pronunciations, VoiceTiming = _timing };
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!Application.isPlaying))
                    if (GUILayout.Button("Say")) speech.Say(_line, options);
                if (GUILayout.Button("Bake to Animation Clip..."))
                {
                    _prepare = speech.GetComponentInParent<CharacterFaceCapture>(true)?.Assembly == null;
                    if (!_prepare) Bake(speech, options);
                }
            }
            if (_prepare) _prepare = !new SpeechFacePreview(speech).Draw();
            if (speech.Current != null)
                EditorGUILayout.HelpBox($"{speech.Current.State} {speech.Current.Time:F2}/{speech.Current.Duration:F2} s, {speech.Current.Publication}", MessageType.None);
        }

        private void Bake(CharacterSpeech speech, SpeechOptions options)
        {
            string path = EditorUtility.SaveFilePanelInProject("Bake spoken line", "Speech", "anim", "Save the spoken line as an Animation Clip");
            if (string.IsNullOrEmpty(path)) return;
            var clip = SpeechBake.ToClip(speech, SpeechTicket.Prepare(_line, options));
            AssetDatabase.CreateAsset(clip, path);
            EditorGUIUtility.PingObject(clip);
        }
    }
}
