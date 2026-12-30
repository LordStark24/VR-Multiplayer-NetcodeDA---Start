using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace QFS
{
    [CustomEditor(typeof(RecordedDialogue))]
    internal sealed class RecordedDialogueEditor : UnityEditor.Editor
    {
        private const string Hint = "Click or drag to scrub. Drag a word's label to move its start. Shift-drag selects a range to loop. Scroll to zoom.";
        private static readonly GUIContent LookTargetsLabel = new GUIContent("Look Targets",
            "Shared with Character Speech, so Say and Timeline use them too: [look Name] turns the head and eyes to the target called Name.");
        private static readonly GUIContent CreateTiming = new GUIContent("Create", "Analyse the clip into a new Voice Timing asset next to it.");
        private static readonly GUIContent LoopRange = new GUIContent("Loop Range", "Shift-drag in the waveform to choose the range.");
        private static readonly GUIContent ToPlayhead = new GUIContent("To Playhead", "Start the word at the playhead.");
        private static readonly GUIContent ResetWord = new GUIContent("Reset", "Return the word to its estimated start.");

        private readonly SpeechDialogueView _view = new SpeechDialogueView();
        private SerializedObject _speech;
        private SerializedProperty _lookTargets;
        private RecordedDialogueInputs _inputs;
        private SpeechTicket _ticket;
        private bool[] _retimed = Array.Empty<bool>();
        private bool _unmatched;
        private string _prepareError;
        private RecordedDialogueInputs _checked;
        private int _checkedTargets;
        private List<SpeechDiagnostic> _diagnostics = new List<SpeechDiagnostic>();
        private SpeechWaveform _waveform;
        private AudioClip _waveClip;
        private Hash128 _waveHash;
        private string _waveKey;
        private string _waveError;
        private float _cursor;
        private string _error;
        private bool _showTags;

        private void OnEnable()
        {
            _speech = new SerializedObject(((RecordedDialogue)target).GetComponent<CharacterSpeech>());
            _lookTargets = _speech.FindProperty(nameof(CharacterSpeech.LookTargets));
            Undo.undoRedoPerformed += Invalidate;
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseBeforeReload;
            EditorSceneManager.sceneSaving += ReleaseBeforeSave;
            EditorApplication.playModeStateChanged += ReleaseBeforePlay;
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= Invalidate;
            AssemblyReloadEvents.beforeAssemblyReload -= ReleaseBeforeReload;
            EditorSceneManager.sceneSaving -= ReleaseBeforeSave;
            EditorApplication.playModeStateChanged -= ReleaseBeforePlay;
            _speech.Dispose();
            ReleasePreview();
        }

        public override bool RequiresConstantRepaint() => Application.isPlaying && ((RecordedDialogue)target).IsPlaying;

        public override void OnInspectorGUI()
        {
            var dialogue = (RecordedDialogue)target;
            var speech = dialogue.GetComponent<CharacterSpeech>();
            serializedObject.Update();
            DrawFields(dialogue);
            serializedObject.ApplyModifiedProperties();
            _speech.Update();
            EditorGUILayout.PropertyField(_lookTargets, LookTargetsLabel, true);
            _speech.ApplyModifiedProperties();
            var ticket = Ticket(dialogue, speech);
            if (ticket != null) DrawRecording(dialogue, speech, ticket);
            else if (dialogue.ActiveTicket != null) dialogue.Stop();
            DrawMessages(dialogue, speech);
            EditorGUILayout.Space();
            _showTags = EditorGUILayout.Foldout(_showTags, "Tags", true);
            if (_showTags) SpeechTagGuide.Draw(speech.LookTargets);
        }

        private void DrawFields(RecordedDialogue dialogue)
        {
            var property = serializedObject.GetIterator();
            for (bool enter = true; property.NextVisible(enter); enter = false)
            {
                switch (property.propertyPath)
                {
                    case "m_Script":
                        break;
                    case nameof(RecordedDialogue.Text):
                        using (new EditorGUI.DisabledScope(dialogue.Transcript != null)) EditorGUILayout.PropertyField(property);
                        break;
                    case nameof(RecordedDialogue.VoiceTiming):
                        DrawVoiceTiming(property, dialogue.Clip);
                        break;
                    default:
                        EditorGUILayout.PropertyField(property, true);
                        break;
                }
            }
        }

        private void DrawVoiceTiming(SerializedProperty property, AudioClip clip)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(property);
                if (property.objectReferenceValue == null && clip != null && GUILayout.Button(CreateTiming, EditorStyles.miniButton, GUILayout.Width(56f)))
                    Run(() => property.objectReferenceValue = SpeechVoiceTimingBake.Create(clip));
            }
        }

        private SpeechTicket Ticket(RecordedDialogue dialogue, CharacterSpeech speech)
        {
            if (_inputs != null && _inputs.Matches(dialogue, speech)) return _ticket;
            _inputs = new RecordedDialogueInputs(dialogue, speech);
            _ticket = null;
            _retimed = Array.Empty<bool>();
            _unmatched = false;
            _prepareError = null;
            if (dialogue.Clip == null || dialogue.Script.Length == 0) return null;
            try
            {
                var ticket = dialogue.Prepare();
                if (dialogue.ActiveTicket != null && dialogue.ActiveTicket != ticket)
                {
                    if (dialogue.ActiveTicket.Clip != ticket.Clip) dialogue.Stop();
                    else dialogue.Seek(dialogue.Line.Time);
                }
                var retimed = new bool[ticket.WordCount];
                for (int word = 0; word < retimed.Length; word++) retimed[word] = dialogue.WordTimes.Contains(word);
                _unmatched = dialogue.HasUnmatchedWordTimes;
                _retimed = retimed;
                _ticket = ticket;
            }
            catch (InvalidOperationException exception)
            {
                _prepareError = exception.Message;
            }
            catch (ArgumentException exception)
            {
                _prepareError = exception.Message;
            }
            return _ticket;
        }

        private void DrawRecording(RecordedDialogue dialogue, CharacterSpeech speech, SpeechTicket ticket)
        {
            bool live = Application.isPlaying;
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Recording", EditorStyles.boldLabel);
            bool preview = live || new SpeechFacePreview(speech).Draw();
            float playhead = Playhead(dialogue);
            _view.Show(ticket, dialogue.Clip.length, _retimed);
            DrawTransport(dialogue, ticket.TimingSource, playhead, live);
            var rect = GUILayoutUtility.GetRect(0f, SpeechDialogueView.Height, GUILayout.ExpandWidth(true));
            var edit = _view.Draw(rect, Waveform(dialogue), playhead, live && dialogue.IsPlaying);
            _view.DrawScrollbar();
            if (_waveError != null) EditorGUILayout.LabelField(_waveError, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField(Hint, EditorStyles.wordWrappedMiniLabel);
            if (edit.Kind == SpeechViewEditKind.Seek)
            {
                if (dialogue.IsLooping && (edit.Time < _view.RangeStart || edit.Time >= _view.RangeEnd)) dialogue.StopLooping();
                Seek(dialogue, edit.Time, preview);
            }
            else if (edit.Kind == SpeechViewEditKind.SelectRange) dialogue.StopLooping();
            else if (edit.Kind == SpeechViewEditKind.MoveWord) Edit(dialogue, "Move Word", () => dialogue.SetWordTime(edit.Word, edit.Time));
            DrawWord(dialogue, ticket, playhead);
            DrawKeep(dialogue, live);
        }

        private float Playhead(RecordedDialogue dialogue)
        {
            var line = dialogue.Line;
            return line != null && !line.IsEnded ? line.Time : _cursor;
        }

        private void DrawTransport(RecordedDialogue dialogue, SpeechTimingSource timing, float playhead, bool live)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!live))
                {
                    var line = dialogue.Line;
                    bool paused = line != null && !line.IsEnded && line.State == SpeechLineState.Paused;
                    bool playing = dialogue.IsPlaying;
                    if (GUILayout.Button(playing ? "Pause" : "Play", EditorStyles.miniButtonLeft, GUILayout.Width(56f)))
                    {
                        if (playing) dialogue.Pause();
                        else if (paused) Run(dialogue.Resume);
                        else Run(dialogue.Play);
                    }
                }
                if (GUILayout.Button("Stop", EditorStyles.miniButtonMid, GUILayout.Width(48f)))
                {
                    dialogue.Stop();
                    _cursor = 0f;
                    if (!live) InternalEditorUtility.RepaintAllViews();
                }
                using (new EditorGUI.DisabledScope(!live || !_view.HasRange && !dialogue.IsLooping))
                {
                    if (dialogue.IsLooping)
                    {
                        if (GUILayout.Button("End Loop", EditorStyles.miniButtonRight, GUILayout.Width(80f))) dialogue.StopLooping();
                    }
                    else if (GUILayout.Button(LoopRange, EditorStyles.miniButtonRight, GUILayout.Width(80f)))
                        Run(() => dialogue.PlayRange(_view.RangeStart, Math.Min(_view.RangeEnd, dialogue.Clip.length)));
                }
                GUILayout.Label($"{playhead:F2} / {dialogue.Clip.length:F2} s", EditorStyles.miniLabel);
            }
            EditorGUILayout.LabelField($"Timing: {TimingLabel(timing)}", EditorStyles.miniLabel);
            if (!live) EditorGUILayout.LabelField("Enter Play Mode to hear the recording.", EditorStyles.miniLabel);
        }

        private void Seek(RecordedDialogue dialogue, float time, bool preview)
        {
            _cursor = time;
            if (preview)
            {
                Run(() => dialogue.Seek(time));
                if (!Application.isPlaying) InternalEditorUtility.RepaintAllViews();
            }
            Repaint();
        }

        private void DrawWord(RecordedDialogue dialogue, SpeechTicket ticket, float playhead)
        {
            int word = _view.SelectedWord;
            if (word < 0) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                float start = EditorGUILayout.DelayedFloatField($"\u201c{_view.WordText(word)}\u201d starts at", ticket.GetWord(word).Start);
                if (EditorGUI.EndChangeCheck()) Move(dialogue, word, start);
                if (GUILayout.Button(ToPlayhead, EditorStyles.miniButtonLeft, GUILayout.Width(80f))) Move(dialogue, word, playhead);
                using (new EditorGUI.DisabledScope(!_retimed[word]))
                    if (GUILayout.Button(ResetWord, EditorStyles.miniButtonRight, GUILayout.Width(48f)))
                        Edit(dialogue, "Reset Word Time", () => dialogue.ClearWordTime(word));
            }
        }

        private void Move(RecordedDialogue dialogue, int word, float time)
        {
            float start = _view.ClampWordStart(word, time);
            Edit(dialogue, "Move Word", () => dialogue.SetWordTime(word, start));
        }

        private void DrawKeep(RecordedDialogue dialogue, bool live)
        {
            if (live)
            {
                bool keeping = RecordedDialogueKeep.IsKeeping(dialogue);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(keeping ? "Words moved in Play are kept when Play ends." : "Words moved in Play are lost when Play ends.",
                        EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button(keeping ? "Don't Keep" : "Keep After Play", EditorStyles.miniButton, GUILayout.Width(100f)))
                        RecordedDialogueKeep.SetKeeping(dialogue, !keeping);
                }
                return;
            }
            var kept = RecordedDialogueKeep.KeptFor(dialogue);
            if (kept == null) return;
            EditorGUILayout.HelpBox($"{kept.Count} word times kept from Play are waiting for this clip and script.", MessageType.Info);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Apply"))
                {
                    kept.ApplyTo(dialogue);
                    Invalidate();
                }
                if (GUILayout.Button("Discard")) kept.Discard();
            }
        }

        private void DrawMessages(RecordedDialogue dialogue, CharacterSpeech speech)
        {
            if (_error != null) EditorGUILayout.HelpBox(_error, MessageType.Warning);
            if (_prepareError != null) EditorGUILayout.HelpBox(_prepareError, MessageType.Warning);
            if (_unmatched)
            {
                EditorGUILayout.HelpBox("Some moved word times were made for another clip or for words no longer in the script, so they are ignored.", MessageType.Warning);
                if (GUILayout.Button("Clear Unmatched Word Times")) Edit(dialogue, "Clear Unmatched Word Times", dialogue.ClearUnmatchedWordTimes);
            }
            foreach (var diagnostic in Diagnostics(dialogue, speech)) diagnostic.Draw();
        }

        private List<SpeechDiagnostic> Diagnostics(RecordedDialogue dialogue, CharacterSpeech speech)
        {
            int targets = Fingerprint(speech.LookTargets);
            if (_checked == _inputs && _checkedTargets == targets) return _diagnostics;
            _checked = _inputs;
            _checkedTargets = targets;
            _diagnostics = RecordedDialogueCheck.Of(dialogue, speech.LookTargets, _ticket);
            return _diagnostics;
        }

        private SpeechWaveform Waveform(RecordedDialogue dialogue)
        {
            var clip = dialogue.Clip;
            var timing = dialogue.VoiceTiming;
            var hash = AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(clip));
            string key = timing != null ? timing.ContentKey : null;
            if (clip == _waveClip && hash == _waveHash && key == _waveKey) return _waveform;
            _waveClip = clip;
            _waveHash = hash;
            _waveKey = key;
            _waveform = null;
            _waveError = null;
            try
            {
                _waveform = SpeechWaveform.Of(clip, timing);
            }
            catch (InvalidOperationException exception)
            {
                _waveError = exception.Message;
            }
            catch (IOException exception)
            {
                _waveError = exception.Message;
            }
            return _waveform;
        }

        private void Edit(RecordedDialogue dialogue, string name, Action change)
        {
            Undo.RecordObject(dialogue, name);
            Run(change);
            if (PrefabUtility.IsPartOfPrefabInstance(dialogue)) PrefabUtility.RecordPrefabInstancePropertyModifications(dialogue);
            EditorUtility.SetDirty(dialogue);
            Invalidate();
        }

        private void Run(Action action)
        {
            try
            {
                action();
                _error = null;
            }
            catch (InvalidOperationException exception)
            {
                _error = exception.Message;
            }
            catch (ArgumentException exception)
            {
                _error = exception.Message;
            }
            catch (IOException exception)
            {
                _error = exception.Message;
            }
        }

        private void Invalidate()
        {
            _inputs = null;
            Repaint();
        }

        private void ReleasePreview()
        {
            if (Application.isPlaying || !(target is RecordedDialogue dialogue) || dialogue == null) return;
            var line = dialogue.Line;
            if (line != null && !line.IsEnded) dialogue.Stop();
        }

        private void ReleaseBeforeSave(Scene scene, string path) => ReleasePreview();

        private void ReleaseBeforePlay(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) ReleasePreview();
        }

        private void ReleaseBeforeReload()
        {
            try
            {
                ReleasePreview();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private static int Fingerprint(SpeechLookTarget[] targets)
        {
            int hash = targets.Length;
            foreach (var target in targets)
                hash = unchecked((hash * 31 + (target.Name?.GetHashCode() ?? 0)) * 31 + (target.Target != null ? UnityObjectId.Of(target.Target) : 0));
            return hash;
        }

        private static string TimingLabel(SpeechTimingSource source) => source switch
        {
            SpeechTimingSource.AlignedPhones => "sound marks",
            SpeechTimingSource.AlignedWords => "word marks",
            SpeechTimingSource.Estimated => "estimated from audio and text",
            SpeechTimingSource.Stretched => "text stretched to the clip",
            _ => "text only"
        };
    }
}
