using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace QFS
{
    internal class ArchetypePaintWindow : EditorWindow
    {
        private static string SpawnerPrefabPath => PackagePaths.PathOf(PackagePaths.SpawnerPrefabGuid);
        private const float BrushRadius = 0.4f;
        private const float GroundRaycastHeight = 500f;
        private const int ScatterMaxAttemptsPerPoint = 30;

        private enum ToolMode { None, Paint, Scatter }

        [System.Serializable]
        private class WeightedArchetype
        {
            // Pre-weighted window layouts stored the recipe asset directly in each list entry.
            [SerializeField, HideInInspector] private TextAsset _asset;
            public ArchetypeGeneratorRecipe Recipe = new();
            public float Weight = 1f;
        }

        [SerializeField] private List<WeightedArchetype> _archetypes = new();

        [SerializeField] private bool _async = true;
        [SerializeField] private bool _magicaActive = true;
        [SerializeField] private bool _spawnPlaceholderCharacter = true;
        [SerializeField] private RuntimeAnimatorController _animatorController;
        [SerializeField] private HatStyleMode _hatStyle = HatStyleMode.Default;

        [SerializeField] private int _scatterCount = 10;
        [SerializeField] private int _scatterSeed = 1;

        private SerializedObject _serializedObject;
        private SerializedProperty _archetypesProp;
        private SerializedProperty _asyncProp;
        private SerializedProperty _magicaActiveProp;
        private SerializedProperty _spawnPlaceholderCharacterProp;
        private SerializedProperty _animatorControllerProp;
        private SerializedProperty _hatStyleProp;
        private SerializedProperty _scatterCountProp;
        private SerializedProperty _scatterSeedProp;

        private ReorderableList _archetypeList;
        private Vector2 _scroll;
        private ToolMode _mode = ToolMode.None;
        private GameObject _spawnerPrefab;
        private bool _mouseIsDown;
        private bool _scatterDragging;
        private Vector3 _scatterStart;
        private Vector3 _scatterCurrent;

        [MenuItem("Tools/Archetype Generator/Archetype Paint Tool")]
        private static void Open()
        {
            var window = GetWindow<ArchetypePaintWindow>("Archetype Paint Tool");
            window.minSize = new Vector2(300, 260);
        }

        private void OnEnable()
        {
            _archetypes ??= new List<WeightedArchetype>();
            _serializedObject = new SerializedObject(this);
            _archetypesProp = _serializedObject.FindProperty("_archetypes");
            MigrateArchetypes();
            _asyncProp = _serializedObject.FindProperty("_async");
            _magicaActiveProp = _serializedObject.FindProperty("_magicaActive");
            _spawnPlaceholderCharacterProp = _serializedObject.FindProperty("_spawnPlaceholderCharacter");
            _animatorControllerProp = _serializedObject.FindProperty("_animatorController");
            _hatStyleProp = _serializedObject.FindProperty("_hatStyle");
            _scatterCountProp = _serializedObject.FindProperty("_scatterCount");
            _scatterSeedProp = _serializedObject.FindProperty("_scatterSeed");

            _archetypeList = new ReorderableList(_serializedObject, _archetypesProp, true, true, true, true)
            {
                elementHeight = ArchetypeGeneratorRecipeDrawer.CompactHeight + 4f,
                drawHeaderCallback = rect => EditorGUI.LabelField(rect, $"Archetypes ({_archetypesProp.arraySize})"),
                drawElementCallback = DrawArchetypeRow,
                // A copy of the last entry would silently double that recipe's share; start empty instead.
                onAddCallback = list =>
                {
                    _archetypesProp.arraySize++;
                    var added = _archetypesProp.GetArrayElementAtIndex(_archetypesProp.arraySize - 1);
                    added.FindPropertyRelative("Recipe._asset").objectReferenceValue = null;
                    added.FindPropertyRelative("Weight").floatValue = 1f;
                }
            };

            if (_archetypes.Count == 0)
                PopulateDefaultArchetypes();

            SceneView.duringSceneGui += OnSceneGUI;
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            SetMode(ToolMode.None);
        }

        private void MigrateArchetypes()
        {
            for (int index = 0; index < _archetypesProp.arraySize; index++)
            {
                var entry = _archetypesProp.GetArrayElementAtIndex(index);
                var legacyAsset = entry.FindPropertyRelative("_asset");
                if (legacyAsset.objectReferenceValue == null) continue;
                var asset = entry.FindPropertyRelative("Recipe._asset");
                if (asset.objectReferenceValue == null)
                {
                    asset.objectReferenceValue = legacyAsset.objectReferenceValue;
                    entry.FindPropertyRelative("Weight").floatValue = 1f;
                }
                legacyAsset.objectReferenceValue = null;
            }
            _serializedObject.ApplyModifiedPropertiesWithoutUndo();
        }

        // Stepping away from the window drops out of Paint/Scatter so it can't stay silently armed.
        // Deferred so focusedWindow reflects where focus landed: clicking into the Scene view to
        // place a character also fires OnLostFocus, and the tool must stay armed for that.
        private void OnLostFocus()
        {
            if (_mode == ToolMode.None) return;
            EditorApplication.delayCall += DisableUnlessSceneViewFocused;
        }

        private void DisableUnlessSceneViewFocused()
        {
            if (this == null || _mode == ToolMode.None || focusedWindow is SceneView)
                return;
            SetMode(ToolMode.None);
        }

        private void PopulateDefaultArchetypes()
        {
            var defaults = DefaultArchetypeUtility.GetDefaultArchetypes();
            if (defaults.Count == 0) return;

            _archetypesProp.arraySize = defaults.Count;
            for (int i = 0; i < defaults.Count; i++)
            {
                var entry = _archetypesProp.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("Recipe._asset").objectReferenceValue = defaults[i];
                entry.FindPropertyRelative("Weight").floatValue = 1f;
            }

            _serializedObject.ApplyModifiedProperties();
        }

        private void DrawArchetypeRow(Rect rect, int index, bool active, bool focused)
        {
            const float weightWidth = 48f, shareWidth = 44f, gap = 4f;
            var entry = _archetypesProp.GetArrayElementAtIndex(index);
            var weightProp = entry.FindPropertyRelative("Weight");
            rect.y += 2f;
            rect.height = ArchetypeGeneratorRecipeDrawer.CompactHeight;

            var recipeRect = new Rect(rect.x, rect.y, rect.width - weightWidth - shareWidth - gap * 2, rect.height);
            ArchetypeGeneratorRecipeDrawer.DrawCompact(recipeRect, entry.FindPropertyRelative("Recipe._asset"));

            float lineY = rect.y + (rect.height - EditorGUIUtility.singleLineHeight) * 0.5f;
            var weightRect = new Rect(recipeRect.xMax + gap, lineY, weightWidth, EditorGUIUtility.singleLineHeight);
            weightProp.floatValue = Mathf.Max(0f, EditorGUI.FloatField(weightRect, GUIContent.none, weightProp.floatValue));

            float total = 0f;
            foreach (var candidate in ValidArchetypes()) total += candidate.weight;
            bool counts = weightProp.floatValue > 0f && entry.FindPropertyRelative("Recipe._asset").objectReferenceValue != null && total > 0f;
            var shareRect = new Rect(weightRect.xMax + gap, lineY, shareWidth, EditorGUIUtility.singleLineHeight);
            EditorGUI.LabelField(shareRect, new GUIContent(counts ? (weightProp.floatValue / total).ToString("P0") : "off",
                "Share of placed characters that use this recipe. Weight 0 leaves the recipe out."));
        }

        private void OnGUI()
        {
            _serializedObject.Update();
            using var scroll = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = scroll.scrollPosition;

            EditorGUILayout.LabelField("Archetypes / NPCs", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Both tools below randomly pick one of these recipes for each character they place. Click a row to change its recipe; the number next to it is its weight.", MessageType.None);
            _archetypeList.DoLayoutList();

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Spawn Settings", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Applied to every Character Spawner that gets placed.", MessageType.None);
            EditorGUILayout.PropertyField(_asyncProp);
            EditorGUILayout.PropertyField(_magicaActiveProp);
            EditorGUILayout.PropertyField(_spawnPlaceholderCharacterProp, new GUIContent(
                "Spawn Placeholder Character",
                "On: each placement only drops a configured Character Spawner - the character is built when Play Mode starts, so painting stays fast and the scene stays light.\n\n" +
                "Off: the character is fully instantiated in the editor the moment it's placed (and re-instantiated when you leave Play Mode)."));
            EditorGUILayout.PropertyField(_animatorControllerProp);
            EditorGUILayout.PropertyField(_hatStyleProp, new GUIContent("Hat Style",
                "How each placed character wears its hat. \nPersonalities: pick between the pre-existing hat wear styles. \nPure Random: complete random hat wear. \nOff: every hat sits normally, whatever the archetype says. \nYour own archetype uses its own choice instead. The crowd seed keeps it the same every time."));

            _serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space(8);

            int validCount = ValidArchetypes().Count;

            using (new EditorGUI.DisabledScope(validCount == 0))
            {
                EditorGUILayout.LabelField("Paint", EditorStyles.boldLabel);
                string paintLabel = _mode == ToolMode.Paint ? "Stop Painting" : "Start Painting";
                if (GUILayout.Button(paintLabel, GUILayout.Height(32)))
                    SetMode(_mode == ToolMode.Paint ? ToolMode.None : ToolMode.Paint);

                EditorGUILayout.Space(8);
                EditorGUILayout.LabelField("Scatter", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(_scatterCountProp, new GUIContent("Character Count"));
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.PropertyField(_scatterSeedProp, new GUIContent("Crowd Seed",
                        "The same seed, area and character count scatter the same crowd: same positions, recipes and characters."));
                    if (GUILayout.Button("New", GUILayout.Width(48)))
                        _scatterSeedProp.intValue = RecipeRandom.NewSeed();
                }
                _serializedObject.ApplyModifiedProperties();

                string scatterLabel = _mode == ToolMode.Scatter ? "Stop Scattering" : "Start Scattering";
                if (GUILayout.Button(scatterLabel, GUILayout.Height(32)))
                    SetMode(_mode == ToolMode.Scatter ? ToolMode.None : ToolMode.Scatter);
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Selection", EditorStyles.boldLabel);
            if (GUILayout.Button("Reroll Selected Characters"))
                RerollSelected();

            if (Application.isPlaying)
                EditorGUILayout.HelpBox("Play Mode: characters are built as soon as they are placed, but Unity removes them when Play Mode stops. Place them outside Play Mode to keep them in the scene.", MessageType.Warning);
            else if (!_spawnPlaceholderCharacterProp.boolValue)
                EditorGUILayout.HelpBox("Each placed character is built in the editor right away.", MessageType.None);
            else
                EditorGUILayout.HelpBox("Placed spawners show the grey template body until Play Mode builds their characters. Turn off Spawn Placeholder Character to see them while placing.", MessageType.None);

            if (validCount == 0)
                EditorGUILayout.HelpBox("Add at least one archetype/NPC recipe with a weight above 0 before painting.", MessageType.Warning);
            else if (_mode == ToolMode.Paint)
                EditorGUILayout.HelpBox("Click in the Scene View to place a character. Esc or the button above stops painting. Each placement builds a full character and can take a moment.", MessageType.Info);
            else if (_mode == ToolMode.Scatter)
                EditorGUILayout.HelpBox("Drag a rectangle in the Scene View to scatter the character count above inside it, spaced apart. Esc or the button above cancels.", MessageType.Info);
        }

        private void SetMode(ToolMode mode)
        {
            _mode = mode;
            _mouseIsDown = false;
            _scatterDragging = false;
            SceneView.RepaintAll();
            Repaint();
        }

        private void OnSceneGUI(SceneView sceneView)
        {
            if (_mode == ToolMode.None) return;

            Event e = Event.current;

            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                SetMode(ToolMode.None);
                e.Use();
                return;
            }

            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout)
                HandleUtility.AddDefaultControl(controlId);

            if (_mode == ToolMode.Paint)
                HandlePaintInput(e, sceneView);
            else
                HandleScatterInput(e, sceneView);
        }

        private void HandlePaintInput(Event e, SceneView sceneView)
        {
            if (e.type == EventType.MouseMove)
            {
                sceneView.Repaint();
                return;
            }

            if (e.type == EventType.Repaint && TryGetPaintPosition(e.mousePosition, out Vector3 hoverPos))
            {
                Handles.color = new Color(0.2f, 0.8f, 1f, 0.9f);
                Handles.DrawWireDisc(hoverPos, Vector3.up, BrushRadius);
            }

            if (e.button != 0 || e.alt) return;

            if (e.type == EventType.MouseUp)
            {
                _mouseIsDown = false;
                return;
            }

            if (e.type != EventType.MouseDown) return;

            // Guards against MouseDown being redelivered across GUI passes for the same press.
            if (_mouseIsDown)
            {
                e.Use();
                return;
            }
            _mouseIsDown = true;

            if (TryGetPaintPosition(e.mousePosition, out Vector3 worldPos))
                PlaceArchetype(worldPos, RecipeRandom.NewSeed());

            e.Use();
        }

        private void HandleScatterInput(Event e, SceneView sceneView)
        {
            if (e.type == EventType.Repaint && _scatterDragging)
                DrawScatterPreview(_scatterStart, _scatterCurrent);

            if (e.button != 0 || e.alt) return;

            if (e.type == EventType.MouseDown)
            {
                if (_scatterDragging)
                {
                    e.Use();
                    return;
                }

                if (TryGetPaintPosition(e.mousePosition, out Vector3 startPos))
                {
                    _scatterDragging = true;
                    _scatterStart = startPos;
                    _scatterCurrent = startPos;
                }
                e.Use();
                return;
            }

            if (!_scatterDragging) return;

            if (e.type == EventType.MouseDrag)
            {
                if (TryGetPaintPosition(e.mousePosition, out Vector3 dragPos))
                    _scatterCurrent = dragPos;
                sceneView.Repaint();
                e.Use();
                return;
            }

            if (e.type == EventType.MouseUp)
            {
                _scatterDragging = false;

                if (TryGetPaintPosition(e.mousePosition, out Vector3 endPos))
                    _scatterCurrent = endPos;

                ScatterArchetypes(_scatterStart, _scatterCurrent, _scatterCount);
                e.Use();
            }
        }

        private static void DrawScatterPreview(Vector3 cornerA, Vector3 cornerB)
        {
            float minX = Mathf.Min(cornerA.x, cornerB.x);
            float maxX = Mathf.Max(cornerA.x, cornerB.x);
            float minZ = Mathf.Min(cornerA.z, cornerB.z);
            float maxZ = Mathf.Max(cornerA.z, cornerB.z);

            TryGetGroundPosition(minX, minZ, out Vector3 p1);
            TryGetGroundPosition(maxX, minZ, out Vector3 p2);
            TryGetGroundPosition(maxX, maxZ, out Vector3 p3);
            TryGetGroundPosition(minX, maxZ, out Vector3 p4);

            Handles.DrawSolidRectangleWithOutline(
                new[] { p1, p2, p3, p4 },
                new Color(0.2f, 0.8f, 1f, 0.15f),
                new Color(0.2f, 0.8f, 1f, 0.9f));
        }

        private static bool TryGetPaintPosition(Vector2 mousePosition, out Vector3 worldPosition)
        {
            Ray ray = HandleUtility.GUIPointToWorldRay(mousePosition);

            if (Physics.Raycast(ray, out RaycastHit hit, 1000f))
            {
                worldPosition = hit.point;
                return true;
            }

            if (Mathf.Abs(ray.direction.y) > 0.0001f)
            {
                float t = -ray.origin.y / ray.direction.y;
                if (t > 0f)
                {
                    worldPosition = ray.origin + ray.direction * t;
                    return true;
                }
            }

            worldPosition = default;
            return false;
        }

        private static bool TryGetGroundPosition(float x, float z, out Vector3 worldPosition)
        {
            Vector3 origin = new Vector3(x, GroundRaycastHeight, z);
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, GroundRaycastHeight * 2f))
            {
                worldPosition = hit.point;
                return true;
            }

            worldPosition = new Vector3(x, 0f, z);
            return true;
        }

        private void ScatterArchetypes(Vector3 cornerA, Vector3 cornerB, int count)
        {
            if (count <= 0) return;

            float minX = Mathf.Min(cornerA.x, cornerB.x);
            float maxX = Mathf.Max(cornerA.x, cornerB.x);
            float minZ = Mathf.Min(cornerA.z, cornerB.z);
            float maxZ = Mathf.Max(cornerA.z, cornerB.z);

            if (maxX - minX < 0.01f || maxZ - minZ < 0.01f) return;

            var points = GenerateSpacedPositions(_scatterSeed, minX, maxX, minZ, maxZ, count);

            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Scatter Characters");

            for (int index = 0; index < points.Count; index++)
            {
                TryGetGroundPosition(points[index].x, points[index].y, out Vector3 position);
                PlaceArchetype(position, ScatterCharacterSeed(_scatterSeed, index));
            }

            Undo.CollapseUndoOperations(undoGroup);
        }

        internal static int ScatterCharacterSeed(int scatterSeed, int index) => new RecipeRandom(scatterSeed).Int("scatter/character/" + index);

        // Mitchell's best-candidate algorithm - approximates an evenly-spaced distribution.
        internal static List<Vector2> GenerateSpacedPositions(int seed, float minX, float maxX, float minZ, float maxZ, int count)
        {
            var random = new System.Random(seed);
            Vector2 RandomPoint() => new Vector2(Mathf.Lerp(minX, maxX, (float)random.NextDouble()), Mathf.Lerp(minZ, maxZ, (float)random.NextDouble()));
            float area = Mathf.Max(0.01f, (maxX - minX) * (maxZ - minZ));
            float targetSpacing = Mathf.Sqrt(area / count) * 0.8f;

            var points = new List<Vector2>(count);
            for (int i = 0; i < count; i++)
            {
                Vector2 bestCandidate = RandomPoint();
                float bestDistance = NearestDistance(points, bestCandidate);

                for (int attempt = 1; attempt < ScatterMaxAttemptsPerPoint && bestDistance < targetSpacing; attempt++)
                {
                    var candidate = RandomPoint();
                    float distance = NearestDistance(points, candidate);
                    if (distance > bestDistance)
                    {
                        bestDistance = distance;
                        bestCandidate = candidate;
                    }
                }

                points.Add(bestCandidate);
            }
            return points;
        }

        private static float NearestDistance(List<Vector2> points, Vector2 candidate)
        {
            if (points.Count == 0) return float.MaxValue;

            float nearest = float.MaxValue;
            foreach (var point in points)
                nearest = Mathf.Min(nearest, Vector2.Distance(point, candidate));
            return nearest;
        }

        private void PlaceArchetype(Vector3 position, int seed)
        {
            var archetype = PickArchetype(seed, ValidArchetypes());
            if (archetype == null) return;

            // Not ??=: after a script reload or Play the field can hold a destroyed object, which only == sees as null.
            if (_spawnerPrefab == null) _spawnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SpawnerPrefabPath);
            if (_spawnerPrefab == null)
            {
                Debug.LogError($"[ArchetypePaintWindow] Character Spawner prefab not found (Prefabs/CharacterSpawner.prefab in the package, GUID {PackagePaths.SpawnerPrefabGuid}).");
                SetMode(ToolMode.None);
                return;
            }

            // In Play Mode a prefab-connected instance cannot drop its preview body (Unity refuses to
            // reparent or destroy prefab children), so the template would stay instead of the character.
            GameObject instance;
            if (Application.isPlaying)
            {
                instance = Instantiate(_spawnerPrefab);
                instance.name = _spawnerPrefab.name;
            }
            else
            {
                instance = (GameObject)PrefabUtility.InstantiatePrefab(_spawnerPrefab);
                Undo.RegisterCreatedObjectUndo(instance, "Place Character");
            }
            instance.transform.position = position;

            var spawner = instance.GetComponent<CharacterSpawner>();
            if (spawner == null)
            {
                Debug.LogError("[ArchetypePaintWindow] Character Spawner prefab has no CharacterSpawner component.");
                return;
            }

            var spawnerSO = new SerializedObject(spawner);
            spawnerSO.FindProperty("_recipeJson").FindPropertyRelative("_asset").objectReferenceValue = archetype;
            spawnerSO.FindProperty("_async").boolValue = _async;
            spawnerSO.FindProperty("_magicaActive").boolValue = _magicaActive;
            spawnerSO.FindProperty("_animatorController").objectReferenceValue = _animatorController;
            spawnerSO.FindProperty("_autoSpawnInEditMode").boolValue = !_spawnPlaceholderCharacter;
            spawnerSO.FindProperty("_useSeed").boolValue = true;
            spawnerSO.FindProperty("_seed").intValue = seed;
            spawnerSO.FindProperty("_samplerVersion").intValue = RecipeRandom.SamplerVersion;
            spawnerSO.FindProperty("_hatStyle").enumValueIndex = (int)_hatStyle;
            spawnerSO.ApplyModifiedProperties();

            EditorUtility.SetDirty(spawner);
        }

        // Keyed by asset GUID with rendezvous hashing: adding a recipe to the list only converts the
        // characters it wins, and list order does not matter.
        internal static TextAsset PickArchetype(int seed, IReadOnlyList<(TextAsset asset, float weight)> candidates)
        {
            if (candidates.Count == 0) return null;
            return new RecipeRandom(seed).Pick("archetype", candidates, candidate =>
            {
                string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(candidate.asset));
                return string.IsNullOrEmpty(guid) ? candidate.asset.name : guid;
            }, candidate => candidate.weight).asset;
        }

        private List<(TextAsset asset, float weight)> ValidArchetypes()
        {
            var candidates = new List<(TextAsset, float)>();
            foreach (var entry in _archetypes)
            {
                TextAsset asset = entry.Recipe;
                if (asset != null && entry.Weight > 0f)
                    candidates.Add((asset, entry.Weight));
            }
            return candidates;
        }

        private static void RerollSelected()
        {
            var spawners = new List<CharacterSpawner>();
            foreach (var selected in Selection.gameObjects)
                spawners.AddRange(selected.GetComponentsInChildren<CharacterSpawner>());
            if (spawners.Count == 0)
            {
                Debug.LogWarning("[ArchetypePaintWindow] Select Character Spawners to reroll.");
                return;
            }

            Undo.RecordObjects(spawners.ToArray(), "Reroll Characters");
            foreach (var spawner in spawners)
            {
                spawner.SetSeed(RecipeRandom.NewSeed());
                EditorUtility.SetDirty(spawner);
                if (spawner.ActiveRecipe != null)
                    spawner.SpawnCharacter();
            }
        }

    }
}
