using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace QFS
{
    // The freckle brush of the Skin & Age panel: while it is on, dragging on the preview character's face paints where
    // freckles grow, or erases them (the Erase tool, or Shift for a moment). What it paints is freckle density, read by
    // the same generator as the sliders, so size, tone, clusters and the pattern ID keep working on painted freckles.
    // Erasing removes every freckle under it, generated or painted, as whole freckles, and the skin stays clean when the
    // sliders change later. Painting and erasing never touch the generated freckles' settings, and the Look buttons
    // never touch the painting.
    //   - The panel always works on Freckle source Both: an edit of a character saved as Generated or Painted turns it
    //     into Both first, looking the same (OnBoth).
    //   - Only the face's own UV piece takes paint (the chart's blue channel): on the female head the neck, the back of
    //     the head and the ears share the face rect, and each of them shares its UVs between both sides, so paint there
    //     would show on the other side too. Over them the ring shows the brush can't paint.
    //   - The painting lives in face-rect UV (FrecklePaintMap), the space of the face chart: no seam across the face. The
    //     brush is measured in millimetres on the face through the chart, so it keeps its size where the UVs stretch,
    //     and Mirror finds the other side through the chart too (x = 0 is the midline).
    //   - One stroke is one change: the stroke is shown live from the painter's own texture and stored in the recipe
    //     when the button goes up, so undo, the filmstrip and saving see whole strokes.
    //   - The mouse keeps its other jobs: right-drag still turns the view and the wheel still zooms. Only the left
    //     button paints, and only over the face.
    // Lives on the panel's paint row, so it stops with the Freckles tab.
    // Runs after everything that poses the head this frame (the Animator, Idle Variety, the idle face, Character Look at
    // 500, the generator's frame driver, the hand scripts at 32000), so the face it aims at is the face that is drawn.
    // Earlier (order 0) it read the head before Character Look turned it toward the camera: the paint landed several
    // centimetres beside the pointer as soon as the head was turned (three-quarter view, idle look).
    [DefaultExecutionOrder(32100)]
    internal sealed class FrecklePainter : MonoBehaviour
    {
        internal const float MinSize = 2f, MaxSize = 30f, MinStrength = .05f, MaxStrength = 1f;

        internal enum Tool { Paint, Erase }

        // Read by the preview's idle face (she holds still, straight ahead of her body, while the brush is on).
        internal static bool Active => _active != null && _active.isActiveAndEnabled && _active._on;
        // The brush is on and the pointer is over the face where it paints (as of its last frame): a press there is a dab,
        // so the idle face doesn't count it toward a double-click (the gaze hold).
        internal static bool OverPaintable => Active && _active.HasHover;
        // Scripted runs: Shift for the virtual pointer (PreviewIdleFace.VirtualPointer).
        internal static bool VirtualErase;
        private static FrecklePainter _active;

        // Brush radius in millimetres on the face, and how far one stroke moves the density (1 = all the way). The
        // strengths are fixed (the panel has no strength slider): painting moves halfway, so going over an area again
        // builds it up; erasing is full, so one pass leaves the skin clean. Lab checks may set them.
        internal static float BrushSize = 8f;
        internal static float BrushStrength = .5f;
        internal static float EraseStrength = 1f;
        internal static Tool CurrentTool = Tool.Paint;
        internal static bool Mirror;
        // With Mirror, painting always mirrors loosely: the mirrored copy of each stroke varies a little (place,
        // strength, size, a broken edge), so the two sides don't look identical. Each stroke draws its own variation from
        // a seed; undo and redo restore the stored result. Erasing always mirrors exactly. Not in the panel; lab checks
        // may switch it off.
        internal static bool Loose = true;

        internal event System.Action<bool> OnPaintingChanged;
        internal bool Painting => _on;
        // The last face hit under the pointer where the brush can paint (for tests and the cursor), and a hit where it can't
        // (the neck, the back of the head, the ears).
        internal bool HasHover { get; private set; }
        internal bool HoverBlocked { get; private set; }
        // Why the last scripted lookup failed.
        internal string Problem { get; private set; }
        internal Vector2 HoverFaceUv { get; private set; }
        internal Vector3 HoverWorld { get; private set; }

        private bool _on;

        // the character under the pointer
        private GeneratorManager _generator;
        private Camera _cam;
        private RawImage _view;
        private float _nextScan;
        private readonly List<GeneratorManager> _generators = new List<GeneratorManager>();

        // its face
        private SkinnedMeshRenderer _faceRenderer;
        private Mesh _faceMesh;
        private int[] _faceTriangles;
        private Vector2[] _faceUvs;
        private Vector4 _faceRect;
        private SkinDetailProfileSO _profile;
        private Vector2[] _chart;
        private bool[] _paintable;
        private Mesh _baked;
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Material> _materials = new List<Material>();
        private static readonly Dictionary<SkinDetailProfileSO, Vector2[]> Charts = new Dictionary<SkinDetailProfileSO, Vector2[]>();
        private static readonly Dictionary<SkinDetailProfileSO, bool[]> Faces = new Dictionary<SkinDetailProfileSO, bool[]>();

        // the painting
        private byte[] _values;
        private byte[] _start;
        private float[] _cover;
        private string _valuesOf;
        private bool _valuesRead;
        private Texture2D _liveTexture;
        private string _liveKey;
        private static int _strokes;
        private bool _stroking, _erasing, _hadLast;
        private Vector2 _lastUv;
        private RectInt _dirty;
        private LooseCopy _loose;

        // the cursor
        private RectTransform _ring;
        private RawImage _ringImage, _footprint;
        private static Texture2D _ringTexture, _blockedTexture, _footprintTexture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _active = null; VirtualErase = false; _strokes = 0;
            BrushSize = 8f; BrushStrength = .5f; EraseStrength = 1f; CurrentTool = Tool.Paint; Mirror = false; Loose = true;
            Charts.Clear(); Faces.Clear();
        }

        internal void SetPainting(bool on)
        {
            if (on == _on) return;
            if (!on) EndStroke();
            _on = on;
            if (on)
            {
                if (_active != null && _active != this) _active.SetPainting(false);
                _active = this;
                // A tool going on brings the face in close, unless the view already is. Only in: putting the tool
                // away, or switching between Paint and Erase (Use), never moves the camera (requester, 2026-11-22:
                // the zoom out on every second click was a back and forth).
                if (!CameraManager.Instance.IsCloseOnFace) CameraManager.Instance.ZoomIn(CameraPosition.Face);
            }
            else
            {
                if (_active == this) _active = null;
                ShowRing(false, default, 0f);
            }
            OnPaintingChanged?.Invoke(on);
        }

        // The panel's tool buttons: a tool's button turns the brush on with that tool, and off again when it is the one on.
        internal void Use(Tool tool)
        {
            if (_on && CurrentTool == tool) { SetPainting(false); return; }
            CurrentTool = tool;
            if (_on) OnPaintingChanged?.Invoke(true);
            else SetPainting(true);
        }

        // The tool a stroke would use now: the chosen one, or the other while Shift is held.
        internal static Tool Effective(bool shift) => shift ? (CurrentTool == Tool.Paint ? Tool.Erase : Tool.Paint) : CurrentTool;

        // Remove touch-ups: removes everything the brush did to the character being edited, painting and erasing (one
        // change, undoable). The generated freckles come back where they were erased.
        internal void Clear()
        {
            EndStroke();
            var manager = RecipeManager.Instance;
            if (manager == null || manager.CurrentRecipe == null) return;
            var details = OnBoth(manager.CurrentRecipe.SkinColor.Details.Normalized());
            details.FrecklePaint = null;
            manager.SetSkinDetails(details);
        }

        // The panel always edits freckles as Both: the generated freckles (the sliders) and the touch-ups (painting and
        // erasing) together. A character saved with another Freckle source (made with an earlier panel) is turned into
        // Both, looking the same: Painted gets Amount 0 (on an archetype, its whole amount range); Generated keeps its
        // erasing and drops the painted freckles it was hiding. Both comes back unchanged. A character's face area other
        // than 1 is folded into the four face areas first (FoldFaceArea), in the same edit.
        internal static SkinDetailSettings OnBoth(SkinDetailSettings details)
        {
            details = FoldFaceArea(details);
            switch (details.FreckleSource)
            {
                case FreckleSource.Painted:
                    details.Freckles = 0f;
                    if (details.HasUpperBounds) { var upper = details.UpperBounds; upper.Freckles = 0f; details.UpperBounds = upper; }
                    break;
                case FreckleSource.Generated:
                    if (!string.IsNullOrEmpty(details.FrecklePaint))
                    {
                        var values = FrecklePaintMap.NewValues();
                        if (FrecklePaintMap.TryDecode(details.FrecklePaint, values))
                        {
                            for (int i = 0; i < values.Length; i++) if (values[i] > FrecklePaintMap.Neutral) values[i] = FrecklePaintMap.Neutral;
                            details.FrecklePaint = FrecklePaintMap.Encode(values);
                        }
                    }
                    break;
                default:
                    return details;
            }
            details.FreckleSource = FreckleSource.Both;
            return details;
        }

        // The face area (FreckleRegions.x, round 5's Whole face slider) has no control in the panel any more, so a
        // character keeping another value would carry a factor nobody can see or change: at 0 no generated freckle shows
        // on the face whatever Nose or Cheeks say. Her first freckle edit folds it into the four face areas (Nose, Cheeks,
        // Forehead, Chin & mouth, each times the factor, within the slider range) and sets it to 1. At 0 the fold is
        // exact (every area 0 draws no generated face freckle, as a face area of 0 did; the painting does not depend on
        // either). In between it is the closest the areas can come: the shader scales the face's amount by the face area
        // (how far the freckles reach and how dark they are), while an area scales how early that part of the face takes
        // freckles. Archetypes (amount and area ranges, rolled independently) are left as they are.
        internal static SkinDetailSettings FoldFaceArea(SkinDetailSettings details)
        {
            if (details.HasUpperBounds || details.FreckleMode != FreckleMode.Procedural || details.GetFreckleRegions().x == 1f) return details;
            details = details.Normalized();
            float face = details.FreckleRegions.x;
            float top = SkinDetailSettings.MaximumValues.FreckleZones.x;
            var zones = details.FreckleZones;
            details.FreckleZones = new Vector4(Mathf.Clamp(zones.x * face, 0f, top), Mathf.Clamp(zones.y * face, 0f, top),
                Mathf.Clamp(zones.z * face, 0f, top), Mathf.Clamp(zones.w * face, 0f, top));
            details.FreckleRegions.x = 1f;
            return details;
        }

        private void OnDisable()
        {
            SetPainting(false);
        }

        private void OnDestroy()
        {
            if (_liveTexture != null) RuntimeObjects.Destroy(_liveTexture);
            if (_baked != null) RuntimeObjects.Destroy(_baked);
            if (_ring != null) Destroy(_ring.gameObject);
        }

        private void LateUpdate()
        {
            if (!_on) return;
            if (Time.unscaledTime >= _nextScan) Scan();
            ReadBrushKeys();
            if (!PreviewIdleFace.ReadPointer(out Vector2 pointer)) return;
            bool overView = PickView(pointer);
            Vector2 faceUv = default; Vector3 world = default;
            bool hit = overView && FindFace() && RaycastFace(pointer, out faceUv, out world);
            bool paintable = hit && Paintable(faceUv);
            // The gaze hold's marker wins over the brush: a press on it (a click or the double-click that releases the
            // hold) is never a dab, also where zooming has moved the marker onto the face. A stroke begun elsewhere
            // goes on across it. The ring makes way for the marker and its tooltip.
            bool onMarker = paintable && !_stroking && PreviewIdleFace.OnAnyHoldMarker(pointer);
            HasHover = paintable && !onMarker;
            HoverBlocked = hit && !paintable;
            if (paintable) { HoverFaceUv = faceUv; HoverWorld = world; }

            if (!_stroking && paintable && !onMarker && PreviewIdleFace.ButtonDown(0)) BeginStroke(Erasing());
            if (_stroking)
            {
                if (!PreviewIdleFace.ButtonHeld(0)) EndStroke();
                else if (paintable) StrokeTo(faceUv);
                else _hadLast = false;
            }
            if (hit && !onMarker) ShowRing(true, pointer, ScreenRadius(world), !paintable);
            else ShowRing(false, default, 0f);
        }

        private static bool Erasing() => Effective(Shift()) == Tool.Erase;

        private static bool Shift()
        {
            if (PreviewIdleFace.VirtualPointer.HasValue) return VirtualErase;
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#elif QFS_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null && keyboard.shiftKey.isPressed;
#else
            return false;
#endif
        }

        // Whether this face-rect point (0..1) is on the face's own UV piece.
        private bool Paintable(Vector2 faceUv)
        {
            if (faceUv.x <= 0f || faceUv.y <= 0f || faceUv.x >= 1f || faceUv.y >= 1f) return false;
            int size = FrecklePaintMap.Size;
            return _paintable[Mathf.Min(size - 1, (int)(faceUv.y * size)) * size + Mathf.Min(size - 1, (int)(faceUv.x * size))];
        }

        // [ and ] change the brush size, as in most paint programs.
        private void ReadBrushKeys()
        {
            int step = 0;
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.LeftBracket)) step = -1;
            if (Input.GetKeyDown(KeyCode.RightBracket)) step = 1;
#elif QFS_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.leftBracketKey.wasPressedThisFrame) step = -1;
            if (keyboard != null && keyboard.rightBracketKey.wasPressedThisFrame) step = 1;
#endif
            if (step == 0 || EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null
                && EventSystem.current.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>() != null) return;
            BrushSize = Mathf.Clamp(BrushSize * (step > 0 ? 1.25f : 0.8f), MinSize, MaxSize);
            OnPaintingChanged?.Invoke(_on);
        }

        // ---------- the character under the pointer ----------
        private void Scan()
        {
            _nextScan = Time.unscaledTime + .5f;
            _generators.Clear();
            foreach (var generator in UnityFind.All<GeneratorManager>())
                if (generator.Camera != null && generator.Camera.Camera != null && generator.Camera.Camera.targetTexture != null) _generators.Add(generator);
        }

        // The view whose picture the pointer is over, with nothing of the panels on top of it.
        private bool PickView(Vector2 pointer)
        {
            var es = EventSystem.current;
            GameObject top = null;
            if (es != null)
            {
                var data = new PointerEventData(es) { position = pointer };
                var hits = new List<RaycastResult>();
                es.RaycastAll(data, hits);
                foreach (var h in hits) if (h.gameObject != null) { top = h.gameObject; break; }
                if (top == null || top.GetComponentInParent<CharacterRenderTextureInstance>() == null) return false;
            }
            foreach (var generator in _generators)
            {
                if (!Bind(generator)) continue;
                if (top != null && top.GetComponentInParent<CharacterRenderTextureInstance>() != _view.GetComponentInParent<CharacterRenderTextureInstance>()) continue;
                if (RectTransformUtility.RectangleContainsScreenPoint(_view.rectTransform, pointer, UiCamera(_view))) return true;
            }
            return false;
        }

        private bool Bind(GeneratorManager generator)
        {
            if (generator == null || generator.Camera == null || generator.Camera.Camera == null) return false;
            var rt = generator.Camera.Camera.targetTexture;
            if (_generator != generator || _view == null || _view.texture != rt)
            {
                _view = null;
                foreach (var image in UnityFind.All<RawImage>())
                    if (image.texture == rt) { _view = image; break; }
                _generator = generator;
                _cam = generator.Camera.Camera;
            }
            return _view != null && _view.isActiveAndEnabled;
        }

        // Scripted runs: the screen point over the face spot at these chart millimetres (the nearest face vertex that
        // faces the camera), on the first character on show.
        internal bool TryScreenPoint(Vector2 chartMm, out Vector2 screen)
        {
            screen = default;
            Scan();
            bool bound = false;
            foreach (var generator in _generators) if (Bind(generator)) { bound = true; break; }
            if (!bound) { Problem = $"no view ({_generators.Count} generators)"; return false; }
            if (!FindFace()) { Problem = "no face: " + Problem; return false; }
            if (_baked == null) _baked = new Mesh { name = "Freckle brush pose", hideFlags = HideFlags.DontSave };
            _faceRenderer.BakeMesh(_baked, true);
            _baked.GetVertices(_vertices);
            var normals = new List<Vector3>();
            _baked.GetNormals(normals);
            var t = _faceRenderer.transform;
            var toWorld = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
            // Face vertices near the spot by the chart (they are 5 to 10 mm apart), nearest first; the first whose screen point the brush ray also
            // finds at that spot (another part of the UVs can hold similar chart values).
            var candidates = new List<(float d, Vector3 p)>();
            foreach (int v in _faceTriangles)
            {
                var uv = _faceUvs[v];
                var faceUv = new Vector2((uv.x - _faceRect.x) / _faceRect.z, (uv.y - _faceRect.y) / _faceRect.w);
                if (!Paintable(faceUv)) continue;
                var texel = faceUv * FrecklePaintMap.Size;
                float d = (ChartAt(texel) - chartMm).magnitude;
                if (d > 8f) continue;
                var p = toWorld.MultiplyPoint3x4(_vertices[v]);
                if (normals.Count > v && Vector3.Dot(toWorld.MultiplyVector(normals[v]), _cam.transform.position - p) <= 0f) continue;
                candidates.Add((d, p));
            }
            candidates.Sort((a, b) => a.d.CompareTo(b.d));
            float nearest = float.MaxValue;
            for (int c = 0; c < candidates.Count && c < 60; c++)
            {
                var point = ScreenOf(candidates[c].p);
                if (!point.HasValue || !RaycastFace(point.Value, out var hitUv, out _) || !Paintable(hitUv)) continue;
                float off = (ChartAt(hitUv * FrecklePaintMap.Size) - chartMm).magnitude;
                nearest = Mathf.Min(nearest, off);
                if (off > 6f) continue;
                screen = point.Value;
                return true;
            }
            Problem = $"{candidates.Count} face vertices near it, none reached by the brush within 6 mm (nearest {nearest:0.0} mm)";
            return false;
        }

        private static Camera UiCamera(Graphic graphic)
        {
            var canvas = graphic.canvas;
            return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }

        // The face's renderer (the most detailed one drawing the face record), its triangles and the chart. Every triangle of
        // the face material takes the ray (so the neck and ears hide what is behind them, and the ring can show the brush
        // can't paint there); only points on the face's own UV piece take paint.
        private bool FindFace()
        {
            var assembly = _generator != null ? _generator.Assembly : null;
            if (assembly == null) return false;
            var profile = FaceProfile(assembly, out var faceMaterial);
            if (faceMaterial == null) { Problem = "no face record"; return false; }
            SkinnedMeshRenderer best = null; int bestSubmesh = -1, bestCount = 0;
            foreach (var group in assembly.RenderSet.Groups)
            {
                var renderer = group.Renderer;
                if (renderer == null || !renderer.enabled || renderer.sharedMesh == null || group.Plan.LevelIndex != 0) continue;
                renderer.GetSharedMaterials(_materials);
                for (int sub = 0; sub < _materials.Count && sub < renderer.sharedMesh.subMeshCount; sub++)
                {
                    if (_materials[sub] != faceMaterial) continue;
                    int count = (int)renderer.sharedMesh.GetIndexCount(sub);
                    if (count > bestCount) { best = renderer; bestSubmesh = sub; bestCount = count; }
                }
            }
            if (best == null) { Problem = "no renderer draws the face material"; return false; }
            if (profile == null || profile.Chart == null) return false;
            if (best != _faceRenderer || best.sharedMesh != _faceMesh || profile != _profile)
            {
                _faceRenderer = best;
                _faceMesh = best.sharedMesh;
                _profile = profile;
                _faceRect = profile.FaceRect;
                _chart = ChartOf(profile);
                _paintable = FaceOf(profile);
                var uvs = new List<Vector2>();
                _faceMesh.GetUVs(0, uvs);
                _faceUvs = uvs.ToArray();
                _faceTriangles = _faceMesh.GetTriangles(bestSubmesh);
            }
            return _faceTriangles.Length > 0;
        }

        // The skin detail profile of a character's face (its chart and zone map) and the face's material; null without one.
        internal static SkinDetailProfileSO FaceProfile(CharacterAssembly assembly, out Material faceMaterial)
        {
            faceMaterial = null;
            if (assembly == null) return null;
            foreach (var binding in assembly.Appearance.Bindings)
            {
                AppearanceRecord record = binding.UniformRecord ? binding.GetRecord(binding.UniformRecordId)
                    : binding.RecordParts.Count == 1 ? binding.GetRecord(binding.RecordParts[0].RecordIndex) : null;
                if (record == null || !record.SkinDetailFace || record.SkinDetailBodyIndex < 0) continue;
                faceMaterial = binding.Material;
                var body = CharacterContent.LoadCatalog().Bodies[record.SkinDetailBodyIndex];
                return body.SkinDetailProfile ?? body.AcquireSkinDetailProfile();
            }
            return null;
        }

        // Which paint texels lie on the face's own UV piece (the chart's blue below one half), read back with the chart.
        // Charts without it (blue 0 everywhere) leave every texel paintable, as before.
        internal static bool[] FaceOf(SkinDetailProfileSO profile)
        {
            if (!Faces.TryGetValue(profile, out var face)) { ChartOf(profile); face = Faces[profile]; }
            return face;
        }

        // The face chart (millimetres on the face) at the centre of each paint texel, read back once per body.
        internal static Vector2[] ChartOf(SkinDetailProfileSO profile)
        {
            if (Charts.TryGetValue(profile, out var grid)) return grid;
            var face = new bool[FrecklePaintMap.Size * FrecklePaintMap.Size];
            var chart = profile.Chart;
            var target = RenderTexture.GetTemporary(chart.width, chart.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var read = new Texture2D(chart.width, chart.height, TextureFormat.RGBAFloat, false, true);
            try
            {
                Graphics.Blit(chart, target);
                RenderTexture.active = target;
                read.ReadPixels(new Rect(0, 0, chart.width, chart.height), 0, 0, false);
                var pixels = read.GetPixels();
                int size = FrecklePaintMap.Size;
                grid = new Vector2[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        var c = pixels[Mathf.Min(chart.height - 1, (int)((y + .5f) / size * chart.height)) * chart.width + Mathf.Min(chart.width - 1, (int)((x + .5f) / size * chart.width))];
                        grid[y * size + x] = new Vector2(c.r, c.g);
                        face[y * size + x] = c.b < .5f;
                    }
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                RuntimeObjects.Destroy(read);
            }
            Charts[profile] = grid;
            Faces[profile] = face;
            return grid;
        }

        private bool RaycastFace(Vector2 pointer, out Vector2 faceUv, out Vector3 world)
        {
            faceUv = default; world = default;
            var canvasCam = UiCamera(_view);
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_view.rectTransform, pointer, canvasCam, out var local)) return false;
            var rect = _view.rectTransform.rect;
            var viewUv = new Vector2((local.x - rect.xMin) / rect.width, (local.y - rect.yMin) / rect.height);
            var viewport = _view.uvRect.position + Vector2.Scale(viewUv, _view.uvRect.size);
            var ray = _cam.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));

            if (_baked == null) _baked = new Mesh { name = "Freckle brush pose", hideFlags = HideFlags.DontSave };
            _faceRenderer.BakeMesh(_baked, true);
            _baked.GetVertices(_vertices);
            var t = _faceRenderer.transform;
            var toWorld = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
            var toLocal = toWorld.inverse;
            Vector3 o = toLocal.MultiplyPoint3x4(ray.origin), d = toLocal.MultiplyVector(ray.direction);
            float best = float.MaxValue; int hitTriangle = -1; float hb1 = 0, hb2 = 0;
            for (int i = 0; i < _faceTriangles.Length; i += 3)
            {
                Vector3 a = _vertices[_faceTriangles[i]], e1 = _vertices[_faceTriangles[i + 1]] - a, e2 = _vertices[_faceTriangles[i + 2]] - a;
                var p = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, p);
                if (det > -1e-12f && det < 1e-12f) continue;
                float inv = 1f / det;
                var s = o - a;
                float b1 = Vector3.Dot(s, p) * inv;
                if (b1 < 0f || b1 > 1f) continue;
                var q = Vector3.Cross(s, e1);
                float b2 = Vector3.Dot(d, q) * inv;
                if (b2 < 0f || b1 + b2 > 1f) continue;
                float dist = Vector3.Dot(e2, q) * inv;
                if (dist <= 0f || dist >= best) continue;
                best = dist; hitTriangle = i; hb1 = b1; hb2 = b2;
            }
            if (hitTriangle < 0) return false;
            var uv = _faceUvs[_faceTriangles[hitTriangle]] * (1f - hb1 - hb2) + _faceUvs[_faceTriangles[hitTriangle + 1]] * hb1 + _faceUvs[_faceTriangles[hitTriangle + 2]] * hb2;
            faceUv = new Vector2((uv.x - _faceRect.x) / _faceRect.z, (uv.y - _faceRect.y) / _faceRect.w);
            world = toWorld.MultiplyPoint3x4(o + d * best);
            return true;
        }

        // ---------- strokes ----------
        private void BeginStroke(bool erase)
        {
            var manager = RecipeManager.Instance;
            if (manager == null || manager.CurrentRecipe == null) return;
            manager.UpgradeLegacyFreckles();
            int count = FrecklePaintMap.Size * FrecklePaintMap.Size;
            _values ??= new byte[count];
            _start ??= new byte[count];
            _cover ??= new float[count];
            string stored = OnBoth(manager.CurrentRecipe.SkinColor.Details.Normalized()).FrecklePaint;
            if (!_valuesRead || !string.Equals(stored, _valuesOf, System.StringComparison.Ordinal))
            {
                _valuesRead = true;
                if (!FrecklePaintMap.TryDecode(stored, _values))
                    for (int i = 0; i < count; i++) _values[i] = FrecklePaintMap.Neutral;
                _valuesOf = stored;
            }
            // Paint off the face piece (saved before it was kept to the face) goes with this stroke.
            for (int i = 0; i < count; i++) if (!_paintable[i]) _values[i] = FrecklePaintMap.Neutral;
            System.Array.Copy(_values, _start, count);
            System.Array.Clear(_cover, 0, count);
            if (_liveTexture == null) _liveTexture = FrecklePaintMap.CreateTexture("FrecklePaint (painting)");
            _liveTexture.SetPixelData(_values, 0);
            _liveTexture.Apply(false, false);
            _liveKey = "painting:" + (++_strokes);
            FrecklePaintMap.SetLive(_liveKey, _liveTexture);
            string key = _liveKey;
            // Drawn as Both while it is made (a character saved as Generated or Painted becomes Both with the stroke).
            manager.PreviewSkinDetails(details => { details.FrecklePaint = null; details = OnBoth(details); details.FrecklePaint = key; return details; });
            _stroking = true;
            _erasing = erase;
            _hadLast = false;
            // The eraser mirrors exactly: clean skin is an exact intent.
            _loose = Mirror && Loose && !erase ? new LooseCopy(_strokes) : null;
            _dirty = new RectInt(0, 0, 0, 0);
        }

        // Stamps from the last point to this one, a quarter of the brush apart, and shows the result.
        private void StrokeTo(Vector2 faceUv)
        {
            int size = FrecklePaintMap.Size;
            var point = faceUv * size;
            float spacing = Mathf.Max(BrushSize * .25f, .5f);
            if (_hadLast)
            {
                float mm = (ChartAt(point) - ChartAt(_lastUv)).magnitude;
                int steps = Mathf.Clamp(Mathf.CeilToInt(mm / spacing), 1, 64);
                for (int s = 1; s <= steps; s++) Stamp(Vector2.Lerp(_lastUv, point, s / (float)steps));
            }
            else Stamp(point);
            _lastUv = point;
            _hadLast = true;
            ApplyStroke();
        }

        private void Stamp(Vector2 texel)
        {
            var center = ChartAt(texel);
            StampAround(texel, center);
            if (!Mirror || Mathf.Abs(center.x) < BrushSize * .5f) return;
            var target = new Vector2(-center.x, center.y);
            if (_loose != null) target += _loose.Offset(target);
            if (FindChart(target, new Vector2(FrecklePaintMap.Size - texel.x, texel.y), out var mirrored))
                StampAround(mirrored, target, _loose);
        }

        // Loose mirror: how the mirrored copy of one stroke differs from the stroke. Shifted a few millimetres (one
        // direction per stroke, drifting slowly along it), 20 to 30 % stronger or weaker, a slightly other size, and an
        // edge broken by noise on the face. From the stroke's own seed, so the same stroke gives the same copy.
        private sealed class LooseCopy
        {
            internal readonly float Strength, Radius;
            private readonly Vector2 _shift, _drift, _edge;
            private readonly float _wander;

            internal LooseCopy(int stroke)
            {
                var random = new System.Random(unchecked(stroke * 7919 + 104729));
                float Next(float a, float b) => a + (float)random.NextDouble() * (b - a);
                float angle = Next(0f, Mathf.PI * 2f), distance = Next(1.8f, 3.5f);
                _shift = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                Strength = 1f + (random.Next(2) == 0 ? -1f : 1f) * Next(.2f, .3f);
                Radius = Next(.85f, 1.15f);
                _drift = new Vector2(Next(0f, 500f), Next(0f, 500f));
                _edge = new Vector2(Next(0f, 500f), Next(0f, 500f));
                _wander = Next(.6f, 1.4f);
            }

            // Millimetres to move the mirrored point at this chart point.
            internal Vector2 Offset(Vector2 chart)
            {
                var p = chart / 14f + _drift;
                return _shift + new Vector2(Mathf.PerlinNoise(p.x, p.y) - .5f, Mathf.PerlinNoise(p.y + 31.7f, p.x) - .5f) * 2f * _wander;
            }

            // Scales a texel's distance from the brush centre: below 1 at a bump of the edge, above 1 at a dent.
            internal float Edge(Vector2 chart, float radius)
            {
                var p = chart / Mathf.Max(radius * .45f, 1.5f) + _edge;
                return 1f + .7f * (Mathf.PerlinNoise(p.x, p.y) - .5f);
            }
        }

        // A soft round brush, measured in millimetres on the face: every texel near the point whose chart position is
        // within the radius gets covered, the most in the middle. Only texels close in the UVs too, so a part of the
        // face elsewhere in the UVs whose chart values happen to be near is left alone, and only texels of the face piece.
        // The eraser is crisp: full to 88 % of the radius, gone at the ring, so the ring shows what it removes.
        private void StampAround(Vector2 texel, Vector2 center, LooseCopy loose = null)
        {
            int size = FrecklePaintMap.Size;
            float radius = BrushSize * (loose != null ? loose.Radius : 1f);
            Vector2 du = (ChartAt(texel + Vector2.right) - ChartAt(texel - Vector2.right)) * .5f;
            Vector2 dv = (ChartAt(texel + Vector2.up) - ChartAt(texel - Vector2.up)) * .5f;
            float mmU = Mathf.Clamp(du.magnitude, .2f, 8f), mmV = Mathf.Clamp(dv.magnitude, .2f, 8f);
            float reach = loose != null ? 2f : 1.6f;
            int rx = Mathf.Clamp(Mathf.CeilToInt(radius / mmU * reach) + 1, 2, 96), ry = Mathf.Clamp(Mathf.CeilToInt(radius / mmV * reach) + 1, 2, 96);
            int cx = Mathf.FloorToInt(texel.x), cy = Mathf.FloorToInt(texel.y);
            int x0 = Mathf.Max(0, cx - rx), x1 = Mathf.Min(size - 1, cx + rx), y0 = Mathf.Max(0, cy - ry), y1 = Mathf.Min(size - 1, cy + ry);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = y * size + x;
                    if (!_paintable[i]) continue;
                    float d = (_chart[i] - center).magnitude / radius;
                    if (loose != null) d *= loose.Edge(_chart[i], radius);
                    if (d >= 1f) continue;
                    float w;
                    if (_erasing) w = Mathf.Clamp01((1f - d) / .12f);
                    else { w = 1f - d * d; w *= w; }
                    if (loose != null) w *= loose.Strength;
                    if (w > _cover[i]) _cover[i] = w;
                }
            Grow(x0, y0, x1, y1);
        }

        private void Grow(int x0, int y0, int x1, int y1)
        {
            if (_dirty.width == 0) { _dirty = new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1); return; }
            int minX = Mathf.Min(_dirty.xMin, x0), minY = Mathf.Min(_dirty.yMin, y0);
            _dirty = new RectInt(minX, minY, Mathf.Max(_dirty.xMax, x1 + 1) - minX, Mathf.Max(_dirty.yMax, y1 + 1) - minY);
        }

        // Painting moves a texel toward fully painted, erasing toward fully erased, by Strength at the brush's middle.
        // Within one stroke a texel moves once (the most any stamp covered it), so going over a spot again in the same
        // drag doesn't build up; a new stroke does.
        private void ApplyStroke()
        {
            int size = FrecklePaintMap.Size;
            float strength = Mathf.Clamp(_erasing ? EraseStrength : BrushStrength, MinStrength, MaxStrength);
            for (int y = _dirty.yMin; y < _dirty.yMax; y++)
                for (int x = _dirty.xMin; x < _dirty.xMax; x++)
                {
                    int i = y * size + x;
                    float cover = _cover[i];
                    if (cover <= 0f) continue;
                    float p = (_start[i] - 128f) / 127f;
                    float amount = Mathf.Min(strength * cover, 1f);
                    p = _erasing ? p - (p + 1f) * amount : p + (1f - p) * amount;
                    _values[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(128f + 127f * p), 0, 255);
                }
            _liveTexture.SetPixelData(_values, 0);
            _liveTexture.Apply(false, false);
        }

        private void EndStroke()
        {
            if (!_stroking) return;
            _stroking = false;
            string data = FrecklePaintMap.Encode(_values);
            _valuesOf = data;
            var manager = RecipeManager.Instance;
            if (manager != null && manager.CurrentRecipe != null)
            {
                var details = OnBoth(manager.CurrentRecipe.SkinColor.Details.Normalized());
                details.FrecklePaint = data;
                if (details.Equals(manager.CurrentRecipe.SkinColor.Details))
                    manager.PreviewSkinDetails(current => { current.FrecklePaint = data; return current; });
                else manager.SetSkinDetails(details);
            }
            FrecklePaintMap.ClearLive(_liveKey);
            _liveKey = null;
        }

        // The chart at a point in paint texels, bilinear (nearest across a UV seam, where neighbours jump apart).
        private Vector2 ChartAt(Vector2 texel)
        {
            int size = FrecklePaintMap.Size;
            float fx = Mathf.Clamp(texel.x - .5f, 0f, size - 1.001f), fy = Mathf.Clamp(texel.y - .5f, 0f, size - 1.001f);
            int x = (int)fx, y = (int)fy;
            float tx = fx - x, ty = fy - y;
            Vector2 a = _chart[y * size + x], b = _chart[y * size + x + 1], c = _chart[(y + 1) * size + x], d = _chart[(y + 1) * size + x + 1];
            float spread = Mathf.Max(Mathf.Max((a - b).sqrMagnitude, (a - c).sqrMagnitude), (a - d).sqrMagnitude);
            if (spread > 100f) return tx < .5f ? (ty < .5f ? a : c) : (ty < .5f ? b : d);
            return Vector2.Lerp(Vector2.Lerp(a, b, tx), Vector2.Lerp(c, d, tx), ty);
        }

        // Where on the face (paint texels) the chart reads `target`, by Newton steps from a guess; false if not found.
        private bool FindChart(Vector2 target, Vector2 guess, out Vector2 texel)
        {
            texel = guess;
            for (int step = 0; step < 8; step++)
            {
                var c = ChartAt(texel);
                var error = target - c;
                if (error.sqrMagnitude < .25f) return true;
                Vector2 du = (ChartAt(texel + Vector2.right) - ChartAt(texel - Vector2.right)) * .5f;
                Vector2 dv = (ChartAt(texel + Vector2.up) - ChartAt(texel - Vector2.up)) * .5f;
                float det = du.x * dv.y - du.y * dv.x;
                if (Mathf.Abs(det) < 1e-4f) return false;
                var move = new Vector2(error.x * dv.y - error.y * dv.x, du.x * error.y - du.y * error.x) / det;
                texel += Vector2.ClampMagnitude(move, 24f);
                texel = new Vector2(Mathf.Clamp(texel.x, 1f, FrecklePaintMap.Size - 1f), Mathf.Clamp(texel.y, 1f, FrecklePaintMap.Size - 1f));
            }
            return (target - ChartAt(texel)).sqrMagnitude < 2.25f;
        }

        // ---------- the cursor: a soft ring the size of the brush on the face ----------
        private float ScreenRadius(Vector3 world)
        {
            float scale = _faceRenderer.transform.lossyScale.y;
            float meters = BrushSize * .001f * (scale > 0f ? scale : 1f);
            var a = ScreenOf(world);
            var b = ScreenOf(world + _cam.transform.right * meters);
            return a.HasValue && b.HasValue ? (b.Value - a.Value).magnitude : 0f;
        }

        private Vector2? ScreenOf(Vector3 world)
        {
            var vp = _cam.WorldToViewportPoint(world);
            if (vp.z <= 0f) return null;
            var uv = new Vector2((vp.x - _view.uvRect.x) / _view.uvRect.width, (vp.y - _view.uvRect.y) / _view.uvRect.height);
            var rect = _view.rectTransform.rect;
            return RectTransformUtility.WorldToScreenPoint(UiCamera(_view), _view.rectTransform.TransformPoint(new Vector2(rect.xMin + uv.x * rect.width, rect.yMin + uv.y * rect.height)));
        }

        // blocked: over a part the brush can't paint (the neck, the back of the head, the ears): a grey ring with a bar.
        private void ShowRing(bool show, Vector2 screen, float radius, bool blocked = false)
        {
            if (!show)
            {
                if (_ring != null) _ring.gameObject.SetActive(false);
                return;
            }
            var canvas = _view.canvas != null ? _view.canvas.rootCanvas : null;
            if (canvas == null) return;
            if (_ring == null || _ring.parent != canvas.transform)
            {
                if (_ring != null) Destroy(_ring.gameObject);
                var go = new GameObject("Freckle brush", typeof(RectTransform), typeof(RawImage));
                go.transform.SetParent(canvas.transform, false);
                _ring = (RectTransform)go.transform;
                _ring.anchorMin = _ring.anchorMax = Vector2.zero;
                _ring.pivot = new Vector2(.5f, .5f);
                _ringImage = go.GetComponent<RawImage>();
                _ringImage.raycastTarget = false;
                // The eraser's footprint, at its true size inside the ring (the ring itself never gets smaller than 18 px).
                var fill = new GameObject("Freckle eraser footprint", typeof(RectTransform), typeof(RawImage));
                fill.transform.SetParent(_ring, false);
                var fillRect = (RectTransform)fill.transform;
                fillRect.anchorMin = fillRect.anchorMax = fillRect.pivot = new Vector2(.5f, .5f);
                fillRect.anchoredPosition = Vector2.zero;
                _footprint = fill.GetComponent<RawImage>();
                _footprint.raycastTarget = false;
                _footprint.texture = FootprintTexture();
            }
            _ring.gameObject.SetActive(true);
            _ring.SetAsLastSibling();
            float scale = Mathf.Max(canvas.scaleFactor, 1e-3f);
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)canvas.transform, screen, canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, out var local);
            var canvasRect = ((RectTransform)canvas.transform).rect;
            _ring.anchoredPosition = local - canvasRect.min;
            // Never smaller than 18 px on screen, so a small brush on a far face still shows where it is.
            float diameter = Mathf.Max(radius * 2f, 18f) / scale;
            _ring.sizeDelta = new Vector2(diameter, diameter);
            bool erase = _stroking ? _erasing : Erasing();
            _ringImage.texture = blocked ? BlockedTexture() : RingTexture();
            _footprint.gameObject.SetActive(erase && !blocked);
            float footprint = radius * 2f / scale;
            _footprint.rectTransform.sizeDelta = new Vector2(footprint, footprint);
            _footprint.color = new Color(1f, .45f, .4f, 1f);
            _ringImage.color = blocked ? new Color(.75f, .75f, .75f, .8f) : erase ? new Color(1f, .5f, .45f, 1f) : new Color(1f, 1f, 1f, .95f);
        }

        // A white ring with a dark edge on both sides (reads on light and dark skin), a faint fill and a small dot in the
        // middle where the brush is centred; drawn in code.
        private static Texture2D RingTexture()
        {
            if (_ringTexture != null) return _ringTexture;
            const int size = 128;
            _ringTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Freckle brush ring", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float px = new Vector2(x + .5f - size * .5f, y + .5f - size * .5f).magnitude;
                    float r = px / (size * .5f);
                    float ring = Mathf.Clamp01(1f - Mathf.Abs(r - .9f) * size * .5f / 2.6f);
                    float halo = Mathf.Clamp01(1f - Mathf.Abs(r - .9f) * size * .5f / 6f) * .7f;
                    float dot = Mathf.Clamp01(5f - px), dotEdge = Mathf.Clamp01(8f - px) * .7f;
                    float fill = r < .86f ? .1f : 0f;
                    float light = Mathf.Max(ring, Mathf.Max(dot, fill));
                    float a = Mathf.Max(light, Mathf.Max(halo, dotEdge));
                    float white = a > 0f ? light / a : 0f;
                    byte v = (byte)Mathf.RoundToInt(255f * white);
                    pixels[y * size + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(255f * a));
                }
            _ringTexture.SetPixels32(pixels);
            _ringTexture.Apply(false, true);
            return _ringTexture;
        }

        // The eraser's footprint: a light disc with a crisp edge, drawn at the eraser's true size.
        private static Texture2D FootprintTexture()
        {
            if (_footprintTexture != null) return _footprintTexture;
            const int size = 64;
            _footprintTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Freckle eraser footprint", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float r = new Vector2(x + .5f - size * .5f, y + .5f - size * .5f).magnitude / (size * .5f);
                    float inside = Mathf.Clamp01((1f - r) * size * .5f);
                    float edge = r > .86f ? 1f : .12f;
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * inside * edge));
                }
            _footprintTexture.SetPixels32(pixels);
            _footprintTexture.Apply(false, true);
            return _footprintTexture;
        }

        // The ring where the brush can't paint: a plain ring with a bar across it, no centre dot, no fill.
        private static Texture2D BlockedTexture()
        {
            if (_blockedTexture != null) return _blockedTexture;
            const int size = 128;
            _blockedTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Freckle brush blocked", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            float half = size * .5f, bar = .9f * half / Mathf.Sqrt(2f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var p = new Vector2(x + .5f - half, y + .5f - half);
                    float r = p.magnitude / half;
                    float ring = Mathf.Clamp01(1f - Mathf.Abs(r - .9f) * half / 2.6f);
                    float halo = Mathf.Clamp01(1f - Mathf.Abs(r - .9f) * half / 6f) * .7f;
                    // a bar from top left to bottom right, inside the ring
                    float across = Mathf.Abs(p.x + p.y) / Mathf.Sqrt(2f), along = Mathf.Abs(p.x - p.y) / Mathf.Sqrt(2f);
                    float inside = along < bar ? 1f : 0f;
                    float barLight = Mathf.Clamp01(3.2f - across) * inside, barHalo = Mathf.Clamp01(6.5f - across) * inside * .7f;
                    float light = Mathf.Max(ring, barLight);
                    float a = Mathf.Max(light, Mathf.Max(halo, barHalo));
                    byte v = (byte)Mathf.RoundToInt(255f * (a > 0f ? light / a : 0f));
                    pixels[y * size + x] = new Color32(v, v, v, (byte)Mathf.RoundToInt(255f * a));
                }
            _blockedTexture.SetPixels32(pixels);
            _blockedTexture.Apply(false, true);
            return _blockedTexture;
        }
    }
}
