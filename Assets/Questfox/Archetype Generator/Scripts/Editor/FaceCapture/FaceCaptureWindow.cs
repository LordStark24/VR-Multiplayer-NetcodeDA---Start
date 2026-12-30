using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureWindow : EditorWindow
    {
        private static readonly string[] Tabs = { "Character", "Session" };
        private static readonly FaceRegion[] PreviewRegions = { FaceRegion.Gaze, FaceRegion.Blink, FaceRegion.EyeArea, FaceRegion.Brows, FaceRegion.JawMouth, FaceRegion.Nose };

        [SerializeField] private int _tab;
        [SerializeField] private Vector2 _scroll;
        private readonly float[] _preview = new float[FaceCaptureShapes.OutputCount];
        private CharacterFaceCapture _previewTarget;
        private UnityEditor.Editor _captureEditor;
        private FaceCaptureCalibration _calibration;
        private CharacterFaceCapture _calibrating;
        private double _calibrationEnd;
        private string _calibrationMessage = string.Empty;

        [MenuItem("Tools/Archetype Generator/Face Capture")]
        internal static void Open() => GetWindow<FaceCaptureWindow>("Face Capture", focus: false);

        private void OnSelectionChange() => Repaint();

        private void OnInspectorUpdate()
        {
            if (_calibrating != null && EditorApplication.timeSinceStartup >= _calibrationEnd) EndCalibration();
            if (EditorApplication.isPlaying) Repaint();
        }

        private void OnDisable()
        {
            if (_calibrating != null) _calibrating.RawFrameTaken -= _calibration.Feed;
            _calibrating = null;
            if (_previewTarget != null) FaceCapturePreview.Reset(_previewTarget);
            _previewTarget = null;
            if (_captureEditor != null) DestroyImmediate(_captureEditor);
        }

        private void OnGUI()
        {
            _tab = GUILayout.Toolbar(_tab, Tabs);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            if (_tab == 0) DrawCharacter();
            else DrawSession();
            EditorGUILayout.EndScrollView();
        }

        internal static CharacterSpawner SelectedSpawner()
        {
            var selected = Selection.activeGameObject;
            return selected != null ? selected.GetComponentInParent<CharacterSpawner>() : null;
        }

        private void DrawCharacter()
        {
            var spawner = SelectedSpawner();
            if (spawner == null)
            {
                EditorGUILayout.HelpBox("Select a Character Spawner in the Hierarchy.", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField("Export", EditorStyles.boldLabel);
            DrawExportOptions(spawner);
            var capture = spawner.GetComponentInParent<CharacterFaceCapture>();
            if (capture == null)
            {
                EditorGUILayout.Space();
                EditorGUILayout.HelpBox("This character has no face capture. Adding it gives the face the 52 ARKit shapes and 15 visemes.", MessageType.Info);
                if (GUILayout.Button("Add Face Capture")) Undo.AddComponent<CharacterFaceCapture>(spawner.gameObject);
                return;
            }
            EditorGUILayout.Space();
            // After Play Mode the character is a new object with the old one's id, so the cached editor passes for its own.
            if (_captureEditor != null && _captureEditor.target == null) DestroyImmediate(_captureEditor);
            UnityEditor.Editor.CreateCachedEditor(capture, typeof(CharacterFaceCaptureEditor), ref _captureEditor);
            _captureEditor.OnInspectorGUI();
            EditorGUILayout.Space();
            DrawPreview(capture);
            DrawValidation(spawner);
        }

        private static void DrawValidation(CharacterSpawner spawner)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Validation", EditorStyles.boldLabel);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("Validation runs in edit mode.", MessageType.Info);
                return;
            }
            if (spawner.Assembly == null || spawner.Assembly.Current == null)
            {
                EditorGUILayout.HelpBox("Spawn the character to validate its face.", MessageType.Info);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Validate Designed Face"))
                {
                    FaceCaptureValidationMenu.RunCharacter(spawner, FaceCaptureValidationScope.Designed);
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("Validate All Face Variations"))
                {
                    FaceCaptureValidationMenu.RunCharacter(spawner, FaceCaptureValidationScope.Full);
                    GUIUtility.ExitGUI();
                }
            }
            if (!System.IO.File.Exists(FaceCaptureValidator.MarkdownPath)) return;
            EditorGUILayout.LabelField("Last report", System.IO.File.GetLastWriteTime(FaceCaptureValidator.MarkdownPath).ToString("g"));
            if (GUILayout.Button("Open Last Report"))
                EditorUtility.OpenWithDefaultApp(System.IO.Path.GetFullPath(FaceCaptureValidator.MarkdownPath));
        }

        private static void DrawExportOptions(CharacterSpawner spawner)
        {
            var options = spawner.ExportOptions;
            var serialized = new SerializedObject(spawner);
            serialized.Update();
            EditorGUILayout.PropertyField(serialized.FindProperty("_exportOptions"), true);
            serialized.ApplyModifiedProperties();
            if (options.AnimateFaceAtEveryLevel) return;
            EditorGUILayout.HelpBox("This character exports faces per LOD level, as characters saved before these settings did.", MessageType.Info);
            if (!GUILayout.Button("Use one shared face at every LOD level")) return;
            Undo.RecordObject(spawner, "Use Shared Face Export Settings");
            options.AnimateFaceAtEveryLevel = true;
            EditorUtility.SetDirty(spawner);
        }

        private void DrawPreview(CharacterFaceCapture capture)
        {
            EditorGUILayout.LabelField("Preview", EditorStyles.boldLabel);
            if (!ReferenceEquals(_previewTarget, capture))
            {
                if (_previewTarget != null) FaceCapturePreview.Reset(_previewTarget);
                System.Array.Clear(_preview, 0, _preview.Length);
                _previewTarget = capture;
            }
            if (!FaceCapturePreview.CanPreview(capture))
            {
                EditorGUILayout.HelpBox("Spawn the character to preview its face shapes.", MessageType.Info);
                return;
            }
            if (GUILayout.Button("Reset Preview"))
            {
                System.Array.Clear(_preview, 0, _preview.Length);
                FaceCapturePreview.Reset(capture);
            }
            foreach (var region in PreviewRegions)
                DrawPreviewGroup(capture, region.ToString(), output => !FaceCaptureShapes.IsViseme(output) && FaceCaptureShapes.RegionOf(output) == region);
            DrawPreviewGroup(capture, "Visemes", FaceCaptureShapes.IsViseme);
        }

        private void DrawPreviewGroup(CharacterFaceCapture capture, string label, System.Func<int, bool> include)
        {
            string key = "QFS.FaceCapture.Preview." + label;
            bool open = SessionState.GetBool(key, false);
            bool nowOpen = EditorGUILayout.Foldout(open, label, true);
            if (nowOpen != open) SessionState.SetBool(key, nowOpen);
            if (!nowOpen) return;
            EditorGUI.indentLevel++;
            for (int output = 0; output < FaceCaptureShapes.OutputCount; output++)
            {
                if (!include(output)) continue;
                bool provided = capture.Assembly != null && capture.Assembly.FaceChannels != null && capture.Assembly.FaceChannels.Provides(output);
                using (new EditorGUI.DisabledScope(!provided))
                {
                    float value = EditorGUILayout.Slider(FaceCaptureShapes.NameOf(output), _preview[output], 0f, 1f);
                    if (value != _preview[output])
                    {
                        _preview[output] = value;
                        FaceCapturePreview.Write(capture, output, value);
                    }
                }
            }
            EditorGUI.indentLevel--;
        }

        private void DrawSession()
        {
            var captures = FindObjectsByType<CharacterFaceCapture>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(item => item.name).ToArray();
            if (captures.Length == 0) EditorGUILayout.HelpBox("No Character Face Capture in the open scenes.", MessageType.Info);
            foreach (var capture in captures)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(capture.name, EditorStyles.boldLabel);
                        if (GUILayout.Button("Select", GUILayout.Width(60))) Selection.activeGameObject = capture.gameObject;
                    }
                    var serialized = new SerializedObject(capture);
                    serialized.Update();
                    EditorGUI.BeginChangeCheck();
                    EditorGUILayout.PropertyField(serialized.FindProperty(nameof(CharacterFaceCapture.Connection)));
                    EditorGUILayout.PropertyField(serialized.FindProperty(nameof(CharacterFaceCapture.Profile)));
                    bool changed = EditorGUI.EndChangeCheck();
                    serialized.ApplyModifiedProperties();
                    if (changed) capture.ApplySettings();
                    DrawStatus(capture);
                    if (EditorApplication.isPlaying && capture.IsCapturing)
                    {
                        DrawRecording(capture);
                        DrawCalibration(capture);
                    }
                }
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Running sources", EditorStyles.boldLabel);
            foreach (var receiver in FaceCaptureConnections.Active)
                EditorGUILayout.LabelField(receiver.Key, receiver.State + " — " + receiver.Status);
        }

        private static void DrawStatus(CharacterFaceCapture capture)
        {
            EditorGUILayout.LabelField("Capturing", capture.IsCapturing ? "Yes" : "No");
            EditorGUILayout.LabelField("Driven regions", capture.DrivenRegions.ToString());
            EditorGUILayout.LabelField("Frames", capture.Buffer.PublishedFrames + " published, " + capture.Buffer.MergedFrames + " merged into a later frame");
            var receiver = capture.Receiver;
            if (receiver != null)
                EditorGUILayout.LabelField("Source", receiver.State + " — " + receiver.Status + " (" + receiver.FramesReceived + " received, " + receiver.FramesRejected + " rejected)");
        }

        private static void DrawRecording(CharacterFaceCapture capture)
        {
            if (!capture.IsRecording)
            {
                if (GUILayout.Button("Start Recording")) capture.StartRecording();
                return;
            }
            if (!GUILayout.Button("Stop Recording and Save Performance")) return;
            var recording = capture.StopRecording();
            if (recording.FrameCount < 2) return;
            string folder = FaceCaptureEditorAssets.Folder("Recordings");
            string path = FaceCaptureClips.SavePortable(FaceCaptureClips.Snapshot(recording, capture.name, FaceCaptureClipTarget.PolicyOf(capture.Assembly)), folder + "/" + capture.name + ".asset");
            var clip = FaceCaptureClips.Build(recording, FaceCaptureClipTarget.FromCharacter(capture.Assembly));
            AssetDatabase.CreateAsset(clip, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + capture.name + ".anim"));
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<FaceCapturePerformance>(path));
        }

        private void DrawCalibration(CharacterFaceCapture capture)
        {
            EditorGUILayout.LabelField("Calibration", EditorStyles.boldLabel);
            if (capture.Profile == null)
            {
                EditorGUILayout.HelpBox("Assign or create a performer profile to calibrate.", MessageType.Info);
                return;
            }
            if (capture.Connection != null && !capture.Connection.IsValid())
            {
                EditorGUILayout.HelpBox("Fix the face capture connection settings before calibrating.", MessageType.Error);
                return;
            }
            if (_calibrating == capture)
            {
                EditorGUILayout.HelpBox(FaceCaptureCalibration.Instructions[(int)_calibration.Step] + "  (" + _calibration.Frames + " frames)", MessageType.None);
                return;
            }
            foreach (FaceCaptureCalibrationStep step in System.Enum.GetValues(typeof(FaceCaptureCalibrationStep)))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(FaceCaptureCalibration.Instructions[(int)step], EditorStyles.wordWrappedLabel);
                    using (new EditorGUI.DisabledScope(_calibrating != null))
                        if (GUILayout.Button("Capture", GUILayout.Width(70))) BeginCalibration(capture, step);
                }
            }
            if (_calibrationMessage.Length > 0) EditorGUILayout.HelpBox(_calibrationMessage, MessageType.Info);
        }

        private void BeginCalibration(CharacterFaceCapture capture, FaceCaptureCalibrationStep step)
        {
            _calibration = new FaceCaptureCalibration(capture.Profile, capture.Connection);
            _calibration.Begin(step);
            _calibrating = capture;
            _calibrationEnd = EditorApplication.timeSinceStartup + FaceCaptureCalibration.Seconds;
            capture.RawFrameTaken += _calibration.Feed;
        }

        private void EndCalibration()
        {
            _calibrating.RawFrameTaken -= _calibration.Feed;
            _calibrating = null;
            _calibrationMessage = _calibration.Finish();
            Repaint();
        }
    }
}
