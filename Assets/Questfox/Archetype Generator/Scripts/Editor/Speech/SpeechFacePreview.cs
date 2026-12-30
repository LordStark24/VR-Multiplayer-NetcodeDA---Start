using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal readonly struct SpeechFacePreview
    {
        private readonly CharacterSpawner _spawner;
        private readonly CharacterFaceCapture _capture;
        private readonly bool _needsLook;

        internal SpeechFacePreview(CharacterSpeech speech)
        {
            _spawner = speech.GetComponentInParent<CharacterSpawner>();
            _capture = speech.GetComponentInParent<CharacterFaceCapture>(true);
            _needsLook = _spawner != null && _spawner.FaceAndGaze
                         && _spawner.GetComponentInParent<CharacterLook>(true) == null && _spawner.GetComponentInChildren<CharacterLook>(true) == null;
        }

        internal bool Draw()
        {
            bool ready = _capture != null && _capture.isActiveAndEnabled && _capture.CanPreview;
            if (ready && !_needsLook) return true;
            if (_spawner == null)
                Note("Scrubbing previews the face of an Archetype Generator character: put Character Speech on its Character Spawner.");
            else if (_spawner.Assembly?.Current == null)
            {
                Note("Spawn the character to preview its face while scrubbing.");
                if (GUILayout.Button("Spawn Character")) Spawn();
            }
            else if (_capture == null || _needsLook)
            {
                Note($"Scrubbing and baking in Edit Mode need {Missing()} on the character. Play Mode adds it by itself; Prepare adds it to the scene now.");
                if (GUILayout.Button("Prepare Face Preview")) Prepare();
            }
            else Note(_capture.isActiveAndEnabled ? "The face preview starts once the character's face is built." : "Enable Character Face Capture to preview the face while scrubbing.");
            return ready;
        }

        private string Missing()
        {
            if (_capture == null && _needsLook) return "Character Face Capture and Character Look";
            return _capture == null ? "Character Face Capture" : "Character Look (for [look] and [lean])";
        }

        private void Spawn()
        {
            _spawner.SpawnCharacter();
            EditorUtility.SetDirty(_spawner);
        }

        private void Prepare()
        {
            if (_capture == null)
            {
                var capture = Undo.AddComponent<CharacterFaceCapture>(_spawner.gameObject);
                capture.EmotionMode = FaceCaptureEmotionMode.Combine;
                EditorUtility.SetDirty(capture);
            }
            if (_needsLook) Undo.AddComponent<CharacterLook>(_spawner.gameObject);
        }

        private static void Note(string message) => EditorGUILayout.HelpBox(message, MessageType.Info);
    }
}
