using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    internal sealed class ThumbnailStudio : IDisposable
    {
        private static readonly Vector3 StudioOrigin = new Vector3(0f, -500f, 0f);
        //private static readonly Vector3 StudioOrigin = new Vector3(0, 0.97f, 3.85f);
        private const float ClipMargin = 1.5f;

        private readonly GameObject _prefab;
        private GameObject _studioGO;
        private CharacterSpawner _spawner;
        private Camera _camera;
        private Transform _fullbodyPoint;
        private Transform _maleFacePoint;
        private Transform _femaleFacePoint;
        private Quaternion _fullbodyRotation;

        private readonly Dictionary<(int width, int height), RenderTexture> _renderTextures = new();
        private RenderTexture _activeRT;
        private GameObject _lastSpawnedRoot;
        private Material _silhouetteMaterial;
        internal CharacterAssembly CurrentAssembly => _spawner != null ? _spawner.Assembly : null;
        internal int LastProjectionGroupCount { get; private set; }

        private static ThumbnailStudioSettingSO _studioSettings;
        private static ThumbnailStudio _instance;
        internal static void ReleaseShared()
        {
            _instance?.Dispose();
            _instance = null;
        }
        public static ThumbnailStudio Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = new ThumbnailStudio();
                }
                return _instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart()
        {
            _instance?.Dispose();
            _instance = null;
        }

        public ThumbnailStudio()
        {
            if (_studioSettings == null)
                _studioSettings = Resources.Load<ThumbnailStudioSettingSO>("ThumbnailStudioSetting");
            _prefab = _studioSettings?.studioPrefab;
            try
            {
                Build();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public Texture2D Render(CharacterRecipeSO recipe, int width, int height, bool faceCloseup = false, float cameraYawDegrees = 0f, bool useRecipeFaceFraming = false, float bodyYawDegrees = 0f, bool captureResult = true)
        {
            if (recipe == null) return null;

            EnsureValid();

            ClearTintOverlays();

            _activeRT = GetOrCreateRenderTexture(width, height);
            _camera.targetTexture = _activeRT;

            var bodyPos = _fullbodyPoint.position;
            var recipeCopy = recipe.CloneRuntime();

            if (faceCloseup)
                StripFaceCloseupSlots(recipeCopy);

            try
            {
                SpawnPosed(recipeCopy);

                if (faceCloseup)
                {
                    recipeCopy.HeightData.HeightValue = 0;

                    var faceCamOffset = useRecipeFaceFraming ? _studioSettings.recipeFaceCamOffset : _studioSettings.faceCamOffset;
                    var faceFocalPointOffset = useRecipeFaceFraming ? _studioSettings.recipeFaceFocalPointOffset : _studioSettings.faceFocalPointOffset;
                    var rig = _spawner.Assembly.Rig;
                    var headBone = rig.FindBone(rig.Body.HeadIndex);
                    if (headBone != null)
                    {
                        Vector3 headCenter = headBone.position;
                        Quaternion yaw = Quaternion.Euler(0f, cameraYawDegrees, 0f);

                        _camera.transform.position = headCenter + yaw * faceCamOffset;
                        _camera.transform.LookAt(headCenter + yaw * faceFocalPointOffset);
                    }
                    else
                    {
                        _camera.transform.position = _maleFacePoint.position;
                    }
                }
                else
                {
                    _camera.transform.position = bodyPos;
                    _camera.transform.rotation = _fullbodyRotation;

                    // Full-body shots orbit the subject instead of the camera, giving the same visual
                    // result for a "camera angle" slider without needing per-shot camera framing math.
                    if (bodyYawDegrees != 0f && _lastSpawnedRoot != null)
                        _lastSpawnedRoot.transform.rotation = Quaternion.Euler(0f, bodyYawDegrees, 0f) * _lastSpawnedRoot.transform.rotation;
                }

                FitClipPlanesToCharacter();
                return captureResult ? CaptureWithIsolatedLighting() : null;
            }
            finally
            {
                RuntimeObjects.Destroy(recipeCopy);
            }
        }

        private void SpawnPosed(CharacterRecipeSO recipeCopy)
        {
            _spawner.DeleteCharacter();
            _lastSpawnedRoot = _spawner.SpawnCharacter(recipeCopy);
            var animator = _spawner.Assembly.Rig.Animator;
            var stateInfo = animator.GetCurrentAnimatorStateInfo(0);
            animator.Play(stateInfo.fullPathHash, 0, 0);
            animator.Update(0);
            IdleHands.ApplyTwistNow(animator); // the idle's forearm twist, before this frame's LateUpdate
        }

        // An archetype is a range, not a person, so its list picture shows three of its people from the chest up:
        // one in front and two a little smaller behind, left and right. Fixed seeds keep the picture the same on
        // every render. Each person is framed on their own head, so tall and short people and big hats all fit.
        private static readonly int[] GroupSeeds = { 11, 52, 93 };
        private static readonly Vector3 GroupCamOffset = new Vector3(0f, 0.65f, 5.8f);
        private static readonly Vector3 GroupFocalPointOffset = new Vector3(0f, -0.13f, 0f);
        private const float GroupBackScale = 0.85f;
        private const float GroupBackShiftX = 0.29f; // of the picture width
        private const float GroupBackShiftY = 0.06f; // of the picture height, downwards
        private const float GroupFadeHeight = 0.33f; // the bottom of the picture fades out, under the card's name

        public Texture2D RenderGroup(CharacterRecipeSO archetype, int width, int height)
        {
            if (archetype == null) return null;

            var people = new Texture2D[GroupSeeds.Length];
            try
            {
                for (int i = 0; i < GroupSeeds.Length; i++)
                {
                    people[i] = RenderChestUp(archetype, GroupSeeds[i], width, height, i == 0 ? 1f : GroupBackScale);
                    if (people[i] == null) return null;
                }

                var result = new Color32[width * height];
                int shiftX = Mathf.RoundToInt(width * GroupBackShiftX);
                int shiftY = Mathf.RoundToInt(height * GroupBackShiftY);
                // Back people first, the front one over them.
                DrawOver(result, people[1].GetPixels32(), width, height, -shiftX, -shiftY);
                DrawOver(result, people[2].GetPixels32(), width, height, shiftX, -shiftY);
                DrawOver(result, people[0].GetPixels32(), width, height, 0, 0);

                int fadeRows = Mathf.RoundToInt(height * GroupFadeHeight);
                for (int y = 0; y < fadeRows; y++)
                {
                    float fade = Mathf.SmoothStep(0f, 1f, (float)y / fadeRows);
                    for (int x = 0; x < width; x++)
                        result[y * width + x].a = (byte)(result[y * width + x].a * fade);
                }

                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.SetPixels32(result);
                texture.Apply();
                return texture;
            }
            finally
            {
                foreach (var person in people)
                    if (person != null) RuntimeObjects.Destroy(person);
            }
        }

        private Texture2D RenderChestUp(CharacterRecipeSO archetype, int seed, int width, int height, float scale)
        {
            EnsureValid();
            ClearTintOverlays();

            _activeRT = GetOrCreateRenderTexture(width, height);
            _camera.targetTexture = _activeRT;

            var recipeCopy = archetype.CloneRuntime();
            try
            {
                _spawner.SetSeed(seed);
                SpawnPosed(recipeCopy);

                var rig = _spawner.Assembly.Rig;
                var headBone = rig.FindBone(rig.Body.HeadIndex);
                if (headBone == null) return null;

                // Farther away is smaller; the aim scales with it, so the head keeps its place relative to the frame's centre.
                _camera.transform.position = headBone.position + GroupCamOffset / scale;
                _camera.transform.LookAt(headBone.position + GroupFocalPointOffset / scale);

                FitClipPlanesToCharacter();
                return CaptureWithIsolatedLighting();
            }
            finally
            {
                _spawner.UseSeed = false;
                RuntimeObjects.Destroy(recipeCopy);
            }
        }

        // Straight-alpha "over" of a same-sized layer, moved by (offsetX, offsetY) pixels; rows run bottom to top.
        private static void DrawOver(Color32[] destination, Color32[] layer, int width, int height, int offsetX, int offsetY)
        {
            for (int y = 0; y < height; y++)
            {
                int sourceY = y - offsetY;
                if (sourceY < 0 || sourceY >= height) continue;
                for (int x = 0; x < width; x++)
                {
                    int sourceX = x - offsetX;
                    if (sourceX < 0 || sourceX >= width) continue;

                    var source = layer[sourceY * width + sourceX];
                    if (source.a == 0) continue;
                    ref var target = ref destination[y * width + x];
                    float sourceAlpha = source.a / 255f;
                    float targetAlpha = target.a / 255f * (1f - sourceAlpha);
                    float alpha = sourceAlpha + targetAlpha;
                    target = new Color32(
                        (byte)((source.r * sourceAlpha + target.r * targetAlpha) / alpha),
                        (byte)((source.g * sourceAlpha + target.g * targetAlpha) / alpha),
                        (byte)((source.b * sourceAlpha + target.b * targetAlpha) / alpha),
                        (byte)(alpha * 255f));
                }
            }
        }

        // HDRP fits the sun's shadow map to the camera's clip range, as CameraRig does for the live view. Over
        // the prefab's 0.01–20 m its shadow filter left a dot pattern on face, neck and hair. The character
        // stays within about a metre of its root, so the range hugs it. URP keeps the prefab's range.
        private void FitClipPlanesToCharacter()
        {
            if (CharacterRenderPipeline.Kind != CharacterPipelineKind.HighDefinition || _lastSpawnedRoot == null) return;
            var camera = _camera.transform;
            float depth = Vector3.Dot(_lastSpawnedRoot.transform.position - camera.position, camera.forward);
            _camera.nearClipPlane = Mathf.Max(0.01f, depth - ClipMargin);
            _camera.farClipPlane = depth + ClipMargin;
        }

        // Accessories, pants, gloves and shoes never enter frame on a face closeup — strip them to
        // their empty definitions so GeneratorManager never has to instantiate/skin their meshes.
        private static void StripFaceCloseupSlots(CharacterRecipeSO recipeCopy)
        {
            foreach (var accessoryData in recipeCopy.AccessoryData)
            {
                accessoryData.AvailableOptions.SlotOptions.Clear();
                var emptyDef = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(DefinitionModelType.Accessory, accessoryData.AccessoryType);
                accessoryData.AvailableOptions.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(accessoryData, emptyDef));
            }

            foreach (var slotData in recipeCopy.SlotData)
            {
                if (slotData.Slot != Slots.Bottom && slotData.Slot != Slots.Hands && slotData.Slot != Slots.Feet)
                    continue;

                var emptyDef = DefinitionsManager.Instance.GetEmptyDefinitionOfCategory(slotData.Slot);
                slotData.AvailableOptions.SlotOptions.Clear();
                slotData.AvailableOptions.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(slotData, emptyDef));
                slotData.SupportingOptions.SlotOptions.Clear();
                slotData.SupportingOptions.SlotOptions.Add(new CharacterRecipeSlotData.Options.SlotOption(slotData, emptyDef));
            }
        }

        public Texture2D RenderAnchorSilhouette(IReadOnlyCollection<string> anchorNames, int width, int height)
        {
            if (_lastSpawnedRoot == null || anchorNames == null || anchorNames.Count == 0) return null;

            EnsureValid();

            var assembly = _spawner.Generator != null ? _spawner.Generator.Assembly : null;
            if (assembly == null || assembly.Selection == null || !assembly.Rig.IsBound) return null;

            var catalog = CharacterRuntimeHost.Instance.Content.Catalog;
            if (_silhouetteMaterial == null)
            {
                var shader = catalog.ThumbnailSilhouetteShader;
                if (shader == null) throw new InvalidOperationException("Compiled thumbnail silhouette shader is missing");
                _silhouetteMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }

            var targets = new HashSet<int>();
            foreach (var entry in assembly.Selection.Entries)
            {
                if (!anchorNames.Contains(catalog.PartAssets[entry.PartIndex].SourceRendererName)) continue;
                targets.Add(entry.PartIndex);
            }
            if (targets.Count == 0) return null;

            var silhouetteRoots = new List<GameObject>();
            var silhouetteMeshes = new List<Mesh>();
            var allRenderers = _lastSpawnedRoot.GetComponentsInChildren<Renderer>(true);
            var savedEnabled = new bool[allRenderers.Length];
            try
            {
                for (var i = 0; i < allRenderers.Length; i++)
                {
                    savedEnabled[i] = allRenderers[i].enabled;
                    allRenderers[i].enabled = false;
                }

                var projection = new ResolvedCharacter { BodyIndex = assembly.Current.BodyIndex, CatalogHash = assembly.Current.CatalogHash,
                    Morphs = assembly.Current.Morphs, Parts = assembly.Current.Parts.Where(part => targets.Contains(part.PartIndex)).ToList(), PhysicsMode = CharacterPhysicsMode.Disabled };
                var projectionPlan = CharacterDrawPlanner.Plan(projection, catalog, catalog.TextureLibrary);
                projectionPlan.Groups.RemoveAll(group => group.LevelIndex != 0);
                LastProjectionGroupCount = projectionPlan.Groups.Count;
                foreach (var projectionGroup in projectionPlan.Groups)
                {
                    var silhouetteGo = new GameObject("QFSSilhouette");
                    silhouetteRoots.Add(silhouetteGo);
                    silhouetteGo.transform.SetParent(assembly.Rig.Root, false);
                    var silhouetteRenderer = silhouetteGo.AddComponent<SkinnedMeshRenderer>();
                    var artifact = GeometryBuild.Build(projectionGroup, CharacterBuildService.BuildKey(projectionGroup, projection, catalog), catalog, projection, null);
                    silhouetteMeshes.Add(artifact.Mesh);
                    if (artifact.PreservesSourceSpace)
                    {
                        var matrix = catalog.PartAssets[projectionGroup.StandalonePartIndex].SourceToRig;
                        silhouetteGo.transform.localPosition = matrix.GetColumn(3);
                        silhouetteGo.transform.localRotation = matrix.rotation;
                        silhouetteGo.transform.localScale = matrix.lossyScale;
                    }
                    silhouetteRenderer.sharedMesh = artifact.Mesh;
                    silhouetteRenderer.bones = Array.ConvertAll(artifact.RigBoneIndices, assembly.Rig.FindBone);
                    silhouetteRenderer.rootBone = assembly.Rig.Root;
                    silhouetteRenderer.sharedMaterials = Enumerable.Repeat(_silhouetteMaterial, artifact.Mesh.subMeshCount).ToArray();
                    foreach (var channel in artifact.LiveChannels) silhouetteRenderer.SetBlendShapeWeight(channel.MeshChannelIndex, assembly.Morphs.GetValue(new MorphId(channel.MorphIndex)));
                }

                var rt = GetOrCreateRenderTexture(width, height);
                var savedTargetTexture = _camera.targetTexture;
                var savedClearFlags = _camera.clearFlags;
                var savedBackgroundColor = _camera.backgroundColor;
                var savedActive = RenderTexture.active;
                _camera.targetTexture = rt;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
                try
                {
                    return CharacterRenderPipeline.Capture(_camera, CharacterCapturePolicy.Silhouette);
                }
                finally
                {
                    _camera.targetTexture = savedTargetTexture;
                    _camera.clearFlags = savedClearFlags;
                    _camera.backgroundColor = savedBackgroundColor;
                    RenderTexture.active = savedActive;
                }
            }
            finally
            {
                foreach (var silhouetteRoot in silhouetteRoots)
                    UnityEngine.Object.DestroyImmediate(silhouetteRoot);
                foreach (var mesh in silhouetteMeshes) RuntimeObjects.Destroy(mesh);
                for (var i = 0; i < allRenderers.Length; i++)
                    allRenderers[i].enabled = savedEnabled[i];
            }
        }

        public void TintRenderers(IReadOnlyCollection<string> anchorNames, Color color)
        {
            if (_lastSpawnedRoot == null || anchorNames == null || anchorNames.Count == 0) return;

            var assembly = _spawner.Generator != null ? _spawner.Generator.Assembly : null;
            if (assembly == null || assembly.Selection == null) return;

            var partIndices = new HashSet<int>();
            foreach (var entry in assembly.Selection.Entries)
            {
                string anchorName = CharacterRuntimeHost.Instance.Content.Catalog.PartAssets[entry.PartIndex].SourceRendererName;
                if (!anchorNames.Contains(anchorName)) continue;
                partIndices.Add(entry.PartIndex);
            }
            if (partIndices.Count == 0) return;

            assembly.Appearance.SetTintOverlay(partIndices, color);
            assembly.Appearance.Flush();
        }

        // Re-renders and captures the character/camera pose set up by the most recent Render(...)
        // call, without re-spawning or re-posing — used after TintRenderers so the capture reflects
        // the tinted materials. Must be called in the same pass as that Render(...) call.
        public Texture2D RecaptureCurrentPose() => _lastSpawnedRoot != null ? CaptureWithIsolatedLighting() : null;

        public void ClearTintOverlays()
        {
            if (_spawner != null && _spawner.Generator.Assembly != null) _spawner.Generator.Assembly.Appearance.ClearTintOverlays();
        }

        public void Dispose()
        {
            ClearTintOverlays();
            foreach (var rt in _renderTextures.Values)
            {
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
            _renderTextures.Clear();
            _activeRT = null;

            if (_silhouetteMaterial != null)
            {
                UnityEngine.Object.DestroyImmediate(_silhouetteMaterial);
                _silhouetteMaterial = null;
            }

            if (_studioGO != null)
            {
                UnityEngine.Object.DestroyImmediate(_studioGO);
                _studioGO = null;
                _camera = null;
                _fullbodyPoint = null;
                _maleFacePoint = null;
                _femaleFacePoint = null;
            }
            _lastSpawnedRoot = null;
        }

        private void Build()
        {
            if (_prefab == null)
                throw new InvalidOperationException(
                    "ThumbnailStudio: studio prefab is missing. Assign it on the 'ThumbnailStudioSetting' asset in a Resources folder.");

            _studioGO = UnityEngine.Object.Instantiate(_prefab, StudioOrigin, Quaternion.identity);
            _studioGO.name = "__ThumbnailStudio__";
            SetHideFlagsRecursive(_studioGO, HideFlags.None);

            _camera = _studioGO.GetComponentInChildren<Camera>(true);
            _fullbodyPoint = _studioGO.transform.Find("Fullbody point");
            _maleFacePoint = _studioGO.transform.Find("Male Face point");
            _femaleFacePoint = _studioGO.transform.Find("Female Face point");
            _spawner = _studioGO.GetComponentInChildren<CharacterSpawner>(true);

            if (_camera == null || _spawner == null)
                throw new InvalidOperationException(
                    $"ThumbnailStudio: prefab '{_prefab.name}' is missing a " +
                    $"{(_camera == null ? "Camera" : "CharacterSpawner")}. If the project was just reimported, run Assets > Reimport All.");

            _camera.enabled = false;
            CharacterRenderPipeline.Configure(_camera, CharacterCapturePolicy.Transparent);
            _spawner.PhysicsMode = CharacterPhysicsMode.Disabled;
            _fullbodyRotation = _camera.transform.rotation;
        }

        private RenderTexture GetOrCreateRenderTexture(int width, int height)
        {
            var key = (width, height);
            if (!_renderTextures.TryGetValue(key, out var rt))
            {
                rt = CharacterRenderPipeline.CreateTarget(width, height);
                rt.hideFlags = HideFlags.HideAndDontSave;
                _renderTextures[key] = rt;
            }
            return rt;
        }

        private Texture2D CaptureWithIsolatedLighting()
        {
            using var lod = CurrentAssembly.ForceLodForCapture(0);
            using var scope = new CharacterCaptureScope(_camera, _studioGO);
            return CharacterRenderPipeline.Capture(_camera, CharacterCapturePolicy.Transparent);
        }

        private static void SetHideFlagsRecursive(GameObject go, HideFlags flags)
        {
            go.hideFlags = flags;
            foreach (Transform child in go.transform)
                SetHideFlagsRecursive(child.gameObject, flags);
        }

        private void EnsureValid()
        {
            if (_studioGO == null || _camera == null || _spawner == null)
            {
                Dispose();
                Build();
            }
        }
    }
}
