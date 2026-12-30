using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QFS.CharacterCompilation;
using UnityEditor;
using UnityEngine;
using Unity.Collections;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace QFS
{
    // Adds what an optional integration (Magica Cloth) puts on an exported character. Found through TypeCache,
    // so the exporter needs no reference to the integration's assembly.
    internal interface ICharacterPrefabExportExtension
    {
        // Asset files Export will reference; they're copied into the shared export folder first.
        IEnumerable<Object> SharedInputs(CharacterAssembly source);

        // Runs on the copy about to be saved, after its meshes are saved, inside the export's last asset batch.
        void Export(CharacterPrefabExport export);
    }

    // One export of a spawned character: copies the character as it is drawn, saves everything the copy uses
    // that isn't a plain file under the export root, and saves the copy as a prefab. Whatever it created goes
    // again if any step fails.
    internal sealed class CharacterPrefabExport
    {
        private sealed class Flipbook
        {
            public string Path;
            public Texture2DArray Source;
            public List<int> Slices;
            public bool Normal;
            public TextureImporter Template;
            public int Columns;
            public int Rows;
            public byte[] Png;
            public bool Created;
            public Texture2DArray Result;
        }

        private static readonly string[] PlatformOverrides = { "Standalone", "Android", "iPhone", "WebGL", "tvOS" };
        private static readonly (string Role, string Prefix)[] PageProperties =
        {
            ("base", CharacterApparelProgram.BaseBindingPrefix), ("mask", CharacterApparelProgram.MaskBindingPrefix), ("normal", CharacterApparelProgram.NormalBindingPrefix)
        };

        private readonly TextureLibrarySO _library = CharacterContent.LoadCatalog().TextureLibrary;
        private readonly List<string> _created = new List<string>();
        private readonly HashSet<string> _paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private GameObject _holder;
        private readonly Dictionary<RenderGroupInstance, SkinnedMeshRenderer> _groupRenderers = new Dictionary<RenderGroupInstance, SkinnedMeshRenderer>();
        private readonly Dictionary<Material, CharacterMaterialBinding> _bindings = new Dictionary<Material, CharacterMaterialBinding>();
        private readonly Dictionary<string, List<int>> _pageSlices = new Dictionary<string, List<int>>();
        private readonly Dictionary<object, Flipbook> _flipbooks = new Dictionary<object, Flipbook>();
        private readonly Dictionary<Object, string> _sharedPaths = new Dictionary<Object, string>();
        private readonly Dictionary<Object, Object> _shared = new Dictionary<Object, Object>();
        private readonly Dictionary<Material, Material> _savedMaterials = new Dictionary<Material, Material>();
        private readonly List<Material> _animationMaterials = new List<Material>();
        private CharacterAnimationExport _animation;
        private readonly Dictionary<Shader, string> _preserveOffPaths = new Dictionary<Shader, string>();
        // Character Look's eyelid and blink shapes for the saved face meshes, by the generator mesh they're copies of.
        private Dictionary<Mesh, List<CharacterLook.ExportShape>> _lookShapes = new Dictionary<Mesh, List<CharacterLook.ExportShape>>();
        private Dictionary<SkinnedMeshRenderer, Dictionary<string, float>> _designedFace =
            new Dictionary<SkinnedMeshRenderer, Dictionary<string, float>>();
        private readonly bool _portable;
        // Export as Prefab (the prefab stays in this project): Character Idle goes on the root with the character's
        // settings. Package exports for other projects stay free of the package's scripts.
        private readonly bool _keepIdle;
        // Export as Prefab's "Add Character Look" box: Character Look on the root with the character's look settings.
        private readonly bool _addLook;
        private readonly List<ICharacterPrefabExportExtension> _extensions = TypeCache.GetTypesDerivedFrom<ICharacterPrefabExportExtension>()
            .Where(type => !type.IsAbstract).Select(type => (ICharacterPrefabExportExtension)Activator.CreateInstance(type)).ToList();

        internal CharacterPrefabExport(CharacterAssembly source, string name, bool portable = false, bool keepIdle = false, bool addLook = false,
            CharacterExportOptions options = null)
        {
            // A drag preview on show is built in full first: the export holds the character as it really is.
            source.SettleDragPreview(now: true);
            Source = source;
            Name = name;
            _portable = portable;
            _keepIdle = keepIdle;
            _addLook = addLook;
            Options = options ?? new CharacterExportOptions();
        }

        internal CharacterAssembly Source { get; }

        internal CharacterExportOptions Options { get; }
        private SkinnedMeshRenderer _mergedFace;
        private readonly Dictionary<int, SkinnedMeshRenderer> _mergedParts = new Dictionary<int, SkinnedMeshRenderer>();
        internal string Name { get; }
        // Export as Prefab, for use in this project: it may use the project's own scripts. Packages may not.
        internal bool StaysInProject => _keepIdle && !_portable;
        internal string Folder { get; private set; }
        internal GameObject Root { get; private set; }
        // The copy's bones, in the order of Source.Rig.Bones.
        internal Transform[] Bones { get; private set; }
        internal readonly List<string> Notes = new List<string>();

        internal SkinnedMeshRenderer RendererForPart(int partIndex)
        {
            foreach (var pair in _groupRenderers)
                if (pair.Key.Plan.LevelIndex == 0)
                foreach (var source in pair.Key.Plan.Sources)
                    if (source.PartIndex == partIndex) return pair.Value;
            return _mergedParts.TryGetValue(partIndex, out var merged) ? merged : null;
        }

        // The export's copy of an asset its extension listed in SharedInputs.
        internal T Shared<T>(T asset) where T : Object => asset == null || IsPortable(asset) ? asset : (T)_shared[asset];

        internal string NewAssetPath(string fileName) => UniquePath(Folder, fileName);
        internal CharacterPhysicsRequest CreatePhysicsRequest()
        {
            var request = Source.CreatePhysicsRequest();
            request.ActorRoot = Root.transform; request.RigBones = Bones;
            foreach (var input in request.RenderSources)
            {
                var pair = _groupRenderers.FirstOrDefault(candidate => candidate.Key.Plan.LevelIndex == input.LevelIndex
                    && candidate.Key.Plan.Sources.Any(source => source.PartIndex == input.PartIndex));
                input.Renderer = pair.Value != null ? pair.Value : RendererForPart(input.PartIndex);
                if (input.Renderer == null) throw new InvalidOperationException("The export has no renderer for part " + input.PartIndex + ".");
            }
            request.RendererProvider = RendererForPart;
            return request;
        }

        internal IReadOnlyDictionary<RenderGroupInstance, SkinnedMeshRenderer> ExportedRenderers => _groupRenderers;
        internal Material AnimationMaterial(Material source) => _savedMaterials[source];
        internal Material ExportMaterial(Material source) => SaveMaterial(source, AssetName(source.name));

        internal CharacterPrefabExporter.Result Run()
        {
            var watch = Stopwatch.StartNew();
            RejectPlaceholderFaceCapture(Source, CharacterContent.LoadCatalog());
            try
            {
                // The face as the character's own (no blink or smile caught halfway), and the eyelid shapes Character
                // Look builds on it, which a prefab without the generator couldn't build the same way (glasses, eye size).
                _designedFace = CharacterLook.DesignedFaceWeights(Source);
                _lookShapes = CharacterLook.BakeForExport(Source);
                CopyCharacter();
                PlanTextures();
                Batch(() =>
                {
                    string folder = CharacterPrefabExporter.ExportRoot + "/" + Name;
                    for (int suffix = 1; Directory.Exists(folder); suffix++) folder = CharacterPrefabExporter.ExportRoot + "/" + Name + " " + suffix;
                    EnsureOwnedFolder(folder);
                    Folder = folder;
                    WriteFlipbooks();
                    CopySharedInputs();
                });
                Batch(CopyShaderGraphs);
                foreach (var pair in _sharedPaths)
                {
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(pair.Key, out string guid, out long sourceId);
                    _shared[pair.Key] = AssetDatabase.LoadAllAssetsAtPath(pair.Value).First(copy => copy.GetType() == pair.Key.GetType()
                        && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(copy, out string copyGuid, out long copyId) && copyId == sourceId);
                }
                var result = new CharacterPrefabExporter.Result { Name = Name, Folder = Folder, PrefabPath = Folder + "/" + Name + ".prefab" };
                Batch(() =>
                {
                    ConfigureFlipbooks();
                    result.MeshCount = SaveMeshes();
                    SaveAvatar();
                });
                foreach (var flipbook in _flipbooks.Values) flipbook.Result = AssetDatabase.LoadAssetAtPath<Texture2DArray>(flipbook.Path);
                Batch(() =>
                {
                    result.MaterialCount = SaveMaterials();
                    _animation.Save();
                });
                _animation.ExportFacePerformance(); // outside a batch: it loads the controller copy it makes
                Batch(() =>
                {
                    foreach (var extension in _extensions) extension.Export(this);
                    PipelineExportStaging.Strip(Root);
                });
                string idleScript = AddCharacterIdle();
                string lookScript = AddCharacterLook();
                AssetDatabase.SaveAssets();
                PrefabUtility.SaveAsPrefabAsset(Root, result.PrefabPath, out bool saved);
                if (!saved) throw new InvalidOperationException("Could not save " + result.PrefabPath);
                var allowed = new HashSet<string>(StringComparer.Ordinal);
                if (idleScript != null) allowed.Add(idleScript);
                if (lookScript != null) allowed.Add(lookScript);
                if (_keptController != null) allowed.UnionWith(AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(_keptController), true));
                allowed.UnionWith(_animation.ProjectFiles);
                if (_keptHands != null) allowed.Add(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(_keptHands)));
                CheckDependencies(result.PrefabPath, allowed);
                result.TextureCount = _flipbooks.Count + _shared.Values.Count(asset => asset is Texture);
                result.Notes.AddRange(Notes);
                result.Milliseconds = watch.Elapsed.TotalMilliseconds;
                return result;
            }
            catch
            {
                for (int index = _created.Count - 1; index >= 0; index--) AssetDatabase.DeleteAsset(_created[index]);
                throw;
            }
            finally
            {
                if (_holder != null) Object.DestroyImmediate(_holder);
                foreach (var mesh in _readableCopies) Object.DestroyImmediate(mesh);
            }
        }

        internal static void RejectPlaceholderFaceCapture(CharacterAssembly assembly, CharacterCatalogSO catalog)
        {
            if (!assembly.RenderSet.Groups.Any(group => group.Artifact.HasCaptureChannels)) return;
            var placeholder = assembly.Current.Parts.FirstOrDefault(part => catalog.Parts[part.PartIndex].MorphNames.Contains(FaceCaptureContentValidation.PlaceholderMarker));
            if (placeholder != null)
                throw new InvalidOperationException("This character's face capture uses development placeholder face shapes (" + placeholder.DefinitionId
                    + "), which can't be exported. Turn Face Capture off for this character, or export it once its head has final face shapes.");
        }

        // Every write in one import pass. Assets written inside are loadable only after it ends.
        private static void Batch(Action work)
        {
            AssetDatabase.StartAssetEditing();
            try { work(); }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        private readonly List<Mesh> _readableCopies = new List<Mesh>();

        // The copy lives under an inactive object so that, in Play mode, none of its components (the cloth
        // added by extensions included) start running before it is saved.
        private void CopyCharacter()
        {
            var rig = Source.Rig.Root;
            _holder = new GameObject("QFS Prefab Export") { hideFlags = HideFlags.HideAndDontSave };
            _holder.SetActive(false);
            Root = new GameObject(Name);
            Root.transform.SetParent(_holder.transform, false);
            var copy = Object.Instantiate(rig.gameObject, Root.transform, false).transform;
            copy.name = rig.name.Replace("(Clone)", "").Trim();
            // The idle's hand twist (and, on a preview character, its hand motion) is put back below only with the
            // generator's controller, whose idle clips drive it (SaveAvatar).
            foreach (var motion in copy.GetComponentsInChildren<IdleHandMotion>(true)) Object.DestroyImmediate(motion);
            foreach (var hands in copy.GetComponentsInChildren<IdleHands>(true)) Object.DestroyImmediate(hands);
            // In Play mode the lively idle may have moved the rig a few cm to keep the feet planted: the copy sits on
            // the rig's own place.
            foreach (var idle in Source.Owner.GetComponentsInParent<IdleVariety>(true).Concat(Source.Owner.GetComponentsInChildren<IdleVariety>(true)).Distinct())
                if (idle.TryGetRigShift(out var shifted, out var world) && shifted.IsChildOf(rig) && shifted.parent != null)
                    Counterpart(rig, copy, shifted).localPosition -= shifted.parent.InverseTransformVector(world);
            copy.gameObject.SetActive(true);
            Bones = Array.ConvertAll(Source.Rig.Bones, bone => Counterpart(rig, copy, bone));
            Source.Rig.ApplyRestPose(Bones);
            var animator = Source.Rig.Animator;
            var hips = animator != null && animator.isHuman && !animator.avatar.humanDescription.hasTranslationDoF ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
            _hips = hips != null ? Counterpart(rig, copy, hips) : null;
            var catalog = CharacterContent.LoadCatalog();
            foreach (var group in Source.RenderSet.Groups)
            {
                if (group.Renderer == null) continue;
                var renderer = Counterpart(rig, copy, group.Renderer.transform).GetComponent<SkinnedMeshRenderer>();
                var weights = new float[Math.Min(renderer.sharedMesh.blendShapeCount, group.Artifact.Mesh.blendShapeCount)];
                for (int channel = 0; channel < weights.Length; channel++) weights[channel] = renderer.GetBlendShapeWeight(channel);
                var artifact = group.Artifact;
                if (!artifact.Mesh.isReadable)
                {
                    // Reduced-level composites keep no CPU copy at runtime; the saved mesh needs one.
                    artifact = GeometryBuild.Build(group.Plan, CharacterBuildService.BuildKey(group.Plan, Source.Current, catalog), catalog, Source.Current, null);
                    _readableCopies.Add(artifact.Mesh);
                }
                CharacterBuildService.BindGeometry(renderer, group.Plan, artifact, catalog, Source.Rig.Body, Bones, copy);
                if (!CharacterDrawPlanner.IsSimulatedCloth(group.Plan)) BoundEveryPose(renderer, artifact);
                for (int channel = 0; channel < weights.Length; channel++) renderer.SetBlendShapeWeight(channel, weights[channel]);
                foreach (var channel in artifact.LiveChannels)
                    if (channel.Domain != LiveChannelDomain.Source) renderer.SetBlendShapeWeight(channel.MeshChannelIndex, 0f);
                _groupRenderers.Add(group, renderer);
                foreach (var binding in group.SubmeshBindings) _bindings[binding.Material] = binding;
            }
            DropRuntimeObjects(rig, copy);
            // Native curves can toggle each segment independently; a script-free composite cannot.
            bool customController = Root.GetComponentsInChildren<Animator>(true).Any(item => item.runtimeAnimatorController != null && item.runtimeAnimatorController != Source.Body.BodyController);
            if (customController)
                SplitAnimationComposites(copy, catalog);
            if (Options.MergeFaceRenderers && customController)
                throw new InvalidOperationException("Merge Face Renderers can't be combined with a custom Animator controller: its clips address the separate face renderers. Turn the option off or remove the controller.");
            if (Options.EyeRotationShapes) AddEyeRotationShapes();
            var shared = Options.AnimateFaceAtEveryLevel ? ShareFaceAcrossLevels(copy, catalog) : new HashSet<RenderGroupInstance>();
            if (Options.MergeFaceRenderers) MergeFaceRenderers(shared, catalog);
            var originalLod = Source.Owner.GetComponent<LODGroup>();
            var lod = Root.AddComponent<LODGroup>();
            lod.enabled = originalLod.enabled; lod.fadeMode = originalLod.fadeMode; lod.animateCrossFading = originalLod.animateCrossFading;
            var levels = originalLod.GetLODs();
            for (int level = 0; level < levels.Length; level++) levels[level].renderers = _groupRenderers.Where(pair => CharacterDrawPlanner.DrawsAtLevel(pair.Key.Plan, level) || shared.Contains(pair.Key)).Select(pair => (Renderer)pair.Value).ToArray();
            lod.SetLODs(levels);
            // SetLODs recalculates bounds; retain the source's transition distances instead.
            lod.localReferencePoint = originalLod.localReferencePoint; lod.size = originalLod.size;
            ResetTransientWeights();
            _animation = new CharacterAnimationExport(this);
            _animationMaterials.AddRange(_animation.MaterialInputs());
            foreach (var pair in _groupRenderers)
                pair.Value.name = pair.Key.Plan.LevelIndex == 0 && pair.Key.Artifact.HasCaptureChannels ? pair.Key.Renderer.name : ExportedName(pair.Key.Plan, catalog);
            if (_mergedFace != null) _mergedFace.name = "Face";
            foreach (var transform in Root.GetComponentsInChildren<Transform>(true))
            {
                transform.gameObject.hideFlags = HideFlags.None;
                foreach (var component in transform.GetComponents<Component>())
                    if (component != null) component.hideFlags = HideFlags.None;
            }
            StripScripts();
        }

        private Transform _hips;

        private void SplitAnimationComposites(Transform rig, CharacterCatalogSO catalog)
        {
            foreach (var pair in _groupRenderers.ToArray())
            {
                var group = pair.Key;
                if (group.Plan.LevelIndex == 0 || group.Plan.Segments == null) continue;
                var correspondence = Source.RendererAnimation.Bindings.First(binding => binding.Target == group);
                foreach (var source in correspondence.Sources)
                {
                    var plan = group.Plan.Segments[source.Segment];
                    var artifact = GeometryBuild.Build(plan, CharacterBuildService.BuildKey(plan, Source.Current, catalog), catalog, Source.Current, null);
                    _readableCopies.Add(artifact.Mesh);
                    var renderer = new GameObject(pair.Value.name + " Segment " + source.Segment).AddComponent<SkinnedMeshRenderer>();
                    renderer.transform.SetParent(pair.Value.transform.parent, false);
                    renderer.transform.SetLocalPositionAndRotation(pair.Value.transform.localPosition, pair.Value.transform.localRotation);
                    renderer.transform.localScale = pair.Value.transform.localScale;
                    EditorUtility.CopySerialized(pair.Value, renderer);
                    CharacterBuildService.BindGeometry(renderer, plan, artifact, catalog, Source.Rig.Body, Bones, rig);
                    BoundEveryPose(renderer, artifact);
                    var primary = source.Group.Renderer;
                    renderer.sharedMaterials = primary.sharedMaterials.Skip(source.SourceSlot).Take(source.SlotCount).ToArray();
                    renderer.enabled = primary.enabled;
                    renderer.gameObject.SetActive(primary.gameObject.activeSelf);
                    var block = new MaterialPropertyBlock();
                    primary.GetPropertyBlock(block); renderer.SetPropertyBlock(block.isEmpty ? null : block);
                    for (int slot = 0; slot < source.SlotCount; slot++)
                    {
                        primary.GetPropertyBlock(block, source.SourceSlot + slot);
                        renderer.SetPropertyBlock(block.isEmpty ? null : block, slot);
                    }
                    foreach (var channel in artifact.LiveChannels)
                    {
                        var original = group.Artifact.LiveChannels.FirstOrDefault(candidate => candidate.SourceSegment == source.Segment
                            && candidate.SourcePartIndex == channel.SourcePartIndex && candidate.SourceChannelIndex == channel.SourceChannelIndex);
                        if (original != null) renderer.SetBlendShapeWeight(channel.MeshChannelIndex, pair.Value.GetBlendShapeWeight(original.MeshChannelIndex));
                    }
                    _groupRenderers.Add(new RenderGroupInstance { Plan = plan, Artifact = artifact, Renderer = renderer, RendererRoot = renderer.gameObject }, renderer);
                }
                _groupRenderers.Remove(group);
                Object.DestroyImmediate(pair.Value.gameObject);
            }
        }

        private bool IsFaceGroup(RenderGroupInstance group) => group.Plan.LevelIndex == 0 && group.Plan.Segments == null && group.Plan.StandalonePartIndex >= 0
            && !CharacterDrawPlanner.RequiresEveryLevel(group.Plan)
            && (group.Artifact.LiveChannels.Count > 0 || Options.EyeRotationShapes && group.Plan.Kind == SegmentKind.EyeSegment);

        internal Vector3 GazeLimits()
        {
            var performance = CharacterAnimationExport.PerformancePlayback(Source)?.Performance;
            var policy = performance != null ? performance.Policy : FaceCaptureClipTarget.PolicyOf(Source);
            return new Vector3(policy.EyeYaw, policy.EyeUp, policy.EyeDown);
        }

        private void AddEyeRotationShapes()
        {
            var animator = Root.GetComponentInChildren<Animator>(true);
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                throw new InvalidOperationException("Eye Rotation Shapes need a humanoid rig.");
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var leftEye = animator.GetBoneTransform(HumanBodyBones.LeftEye);
            var rightEye = animator.GetBoneTransform(HumanBodyBones.RightEye);
            if (leftEye == null && head != null) leftEye = head.Find("LeftEye");
            if (rightEye == null && head != null) rightEye = head.Find("RightEye");
            if (head == null || leftEye == null || rightEye == null || !CharacterLook.TPoseHead(animator, out var forward, out var up))
                throw new InvalidOperationException("Eye Rotation Shapes need the rig's head and eye bones.");
            var basis = Quaternion.LookRotation(head.TransformDirection(forward), head.TransformDirection(up));
            var limits = GazeLimits();
            var turns = new (string Name, Transform Eye, Vector2 Gaze)[]
            {
                ("eyeLookDownLeft", leftEye, new Vector2(0f, -limits.z)),
                ("eyeLookInLeft", leftEye, new Vector2(limits.x, 0f)),
                ("eyeLookOutLeft", leftEye, new Vector2(-limits.x, 0f)),
                ("eyeLookUpLeft", leftEye, new Vector2(0f, limits.y)),
                ("eyeLookDownRight", rightEye, new Vector2(0f, -limits.z)),
                ("eyeLookInRight", rightEye, new Vector2(-limits.x, 0f)),
                ("eyeLookOutRight", rightEye, new Vector2(limits.x, 0f)),
                ("eyeLookUpRight", rightEye, new Vector2(0f, limits.y))
            };
            foreach (var group in _groupRenderers.Keys.Where(group => group.Plan.LevelIndex == 0 && group.Plan.Kind == SegmentKind.EyeSegment).ToList())
            {
                var renderer = _groupRenderers[group];
                var mesh = renderer.sharedMesh;
                int count = mesh.vertexCount;
                var vertices = mesh.vertices;
                var normals = mesh.normals.Length == count ? mesh.normals : new Vector3[count];
                var tangents = mesh.tangents.Length == count ? mesh.tangents : new Vector4[count];
                var dominant = new int[count];
                using var perVertex = mesh.GetBonesPerVertex();
                using var weights = mesh.GetAllBoneWeights();
                int cursor = 0;
                for (int vertex = 0; vertex < count; vertex++)
                {
                    int best = -1;
                    float strongest = -1f;
                    for (int influence = 0; influence < perVertex[vertex]; influence++)
                    {
                        var weight = weights[cursor + influence];
                        if (weight.weight > strongest) { strongest = weight.weight; best = weight.boneIndex; }
                    }
                    cursor += perVertex[vertex];
                    dominant[vertex] = best;
                }
                if (!_lookShapes.TryGetValue(mesh, out var shapes))
                {
                    shapes = new List<CharacterLook.ExportShape>();
                    _lookShapes.Add(mesh, shapes);
                }
                var bindposes = mesh.bindposes;
                foreach (var turn in turns)
                {
                    if (mesh.GetBlendShapeIndex(turn.Name) >= 0 || shapes.Any(shape => shape.Name == turn.Name)) continue;
                    int bone = Array.IndexOf(renderer.bones, turn.Eye);
                    if (bone < 0) continue;
                    var toWorld = renderer.bones[bone].localToWorldMatrix * bindposes[bone];
                    var toMesh = toWorld.inverse;
                    var rotation = FaceCaptureMath.EyeTurn(basis, turn.Gaze);
                    var pivot = turn.Eye.position;
                    var shape = new CharacterLook.ExportShape { Name = turn.Name, Vertices = new Vector3[count], Normals = new Vector3[count], Tangents = new Vector3[count] };
                    for (int vertex = 0; vertex < count; vertex++)
                    {
                        if (dominant[vertex] != bone) continue;
                        var world = toWorld.MultiplyPoint3x4(vertices[vertex]);
                        shape.Vertices[vertex] = toMesh.MultiplyPoint3x4(pivot + rotation * (world - pivot)) - vertices[vertex];
                        if (normals[vertex] != Vector3.zero)
                            shape.Normals[vertex] = toMesh.MultiplyVector(rotation * toWorld.MultiplyVector(normals[vertex])).normalized - normals[vertex];
                        var tangent = (Vector3)tangents[vertex];
                        if (tangent != Vector3.zero)
                            shape.Tangents[vertex] = toMesh.MultiplyVector(rotation * toWorld.MultiplyVector(tangent)).normalized - tangent;
                    }
                    shapes.Add(shape);
                }
            }
        }

        private static Transform HumanBone(Animator animator, string humanName)
        {
            foreach (var bone in animator.avatar.humanDescription.human)
                if (bone.humanName == humanName)
                    return animator.GetComponentsInChildren<Transform>(true).FirstOrDefault(transform => transform.name == bone.boneName);
            return null;
        }

        private HashSet<RenderGroupInstance> ShareFaceAcrossLevels(Transform rig, CharacterCatalogSO catalog)
        {
            var shared = new HashSet<RenderGroupInstance>(_groupRenderers.Keys.Where(IsFaceGroup));
            var parts = new HashSet<int>(shared.Select(group => group.Plan.StandalonePartIndex));
            foreach (var pair in _groupRenderers.ToArray())
            {
                var group = pair.Key;
                if (group.Plan.LevelIndex == 0) continue;
                if (group.Plan.Segments == null)
                {
                    if (group.Plan.Sources.Any(source => parts.Contains(source.PartIndex))) DropGroup(pair.Key, pair.Value);
                    continue;
                }
                var kept = group.Plan.Segments.Where(segment => !segment.Sources.Any(source => parts.Contains(source.PartIndex))).ToList();
                if (kept.Count == group.Plan.Segments.Count) continue;
                if (kept.Count == 0)
                {
                    DropGroup(pair.Key, pair.Value);
                    continue;
                }
                RebuildComposite(group, pair.Value, kept, rig, catalog);
            }
            return shared;
        }

        private void DropGroup(RenderGroupInstance group, SkinnedMeshRenderer renderer)
        {
            _groupRenderers.Remove(group);
            Object.DestroyImmediate(renderer.gameObject);
        }

        private void RebuildComposite(RenderGroupInstance group, SkinnedMeshRenderer renderer, List<RenderGroupPlan> kept, Transform rig, CharacterCatalogSO catalog)
        {
            var plan = group.Plan.Copy();
            plan.Segments = kept;
            plan.Sources = kept.SelectMany(segment => segment.Sources).Select(source => source.Copy()).ToList();
            var slots = group.Plan.MaterialSlots;
            var materials = renderer.sharedMaterials;
            var keptSlots = Enumerable.Range(0, slots.Count).Where(slot => kept.Contains(slots[slot].Segment)).ToList();
            var blocks = new List<MaterialPropertyBlock>();
            foreach (int slot in keptSlots)
            {
                var block = new MaterialPropertyBlock();
                if (group.Renderer != null) group.Renderer.GetPropertyBlock(block, slot);
                blocks.Add(block);
            }
            var weights = new Dictionary<(int, int), float>();
            foreach (var channel in group.Artifact.LiveChannels)
                if (channel.Domain == LiveChannelDomain.Source)
                    weights[(channel.SourcePartIndex, channel.SourceChannelIndex)] = renderer.GetBlendShapeWeight(channel.MeshChannelIndex);
            var artifact = GeometryBuild.Build(plan, CharacterBuildService.BuildKey(plan, Source.Current, catalog), catalog, Source.Current, null);
            _readableCopies.Add(artifact.Mesh);
            CharacterBuildService.BindGeometry(renderer, plan, artifact, catalog, Source.Rig.Body, Bones, rig);
            renderer.sharedMaterials = keptSlots.Select(slot => materials[slot]).ToArray();
            for (int slot = 0; slot < blocks.Count; slot++) renderer.SetPropertyBlock(blocks[slot].isEmpty ? null : blocks[slot], slot);
            foreach (var channel in artifact.LiveChannels)
                if (channel.Domain == LiveChannelDomain.Source && weights.TryGetValue((channel.SourcePartIndex, channel.SourceChannelIndex), out float weight)) renderer.SetBlendShapeWeight(channel.MeshChannelIndex, weight);
            BoundEveryPose(renderer, artifact);
            _groupRenderers.Remove(group);
            _groupRenderers.Add(new RenderGroupInstance { Plan = plan, Artifact = artifact, Renderer = renderer, RendererRoot = renderer.gameObject }, renderer);
        }

        private void MergeFaceRenderers(HashSet<RenderGroupInstance> shared, CharacterCatalogSO catalog)
        {
            var groups = _groupRenderers.Keys
                .Where(group => IsFaceGroup(group) && catalog.Parts[group.Plan.StandalonePartIndex].FaceRole != (int)FaceRole.None
                    && (group.Plan.Kind != SegmentKind.EyeSegment || Options.EyeRotationShapes))
                .OrderBy(group => catalog.Parts[group.Plan.StandalonePartIndex].FaceRole == (int)FaceRole.Head ? 0 : 1)
                .ThenBy(group => group.Plan.StandalonePartIndex)
                .ToList();
            if (groups.Count == 0 || catalog.Parts[groups[0].Plan.StandalonePartIndex].FaceRole != (int)FaceRole.Head)
                throw new InvalidOperationException("Merge Face Renderers needs the character's head renderer; this character has none.");
            var renderers = groups.Select(group => _groupRenderers[group]).ToList();
            var primary = renderers[0];
            _mergedFace = primary;
            if (groups.Count == 1) return;
            var meshes = renderers.Select(renderer =>
            {
                var prepared = Object.Instantiate(renderer.sharedMesh);
                if (_lookShapes.TryGetValue(renderer.sharedMesh, out var shapes)) CharacterLook.AddExportShapes(prepared, shapes);
                return prepared;
            }).ToList();
            try
            {
                var merged = MergeMeshes(renderers, meshes, out var bones, out var materials, out var blocks);
                var weights = new Dictionary<string, float>(StringComparer.Ordinal);
                foreach (var renderer in renderers)
                    for (int shape = 0; shape < renderer.sharedMesh.blendShapeCount; shape++)
                    {
                        string name = renderer.sharedMesh.GetBlendShapeName(shape);
                        if (!weights.ContainsKey(name)) weights.Add(name, renderer.GetBlendShapeWeight(shape));
                    }
                var root = renderers[0].rootBone != null ? renderers[0].rootBone : renderers[0].transform;
                while (!renderers.TrueForAll(renderer => (renderer.rootBone != null ? renderer.rootBone : renderer.transform).IsChildOf(root))) root = root.parent;
                bool offscreen = renderers.Any(renderer => renderer.updateWhenOffscreen);
                float radius = 0f;
                foreach (var renderer in renderers)
                {
                    var partRoot = renderer.rootBone != null ? renderer.rootBone : renderer.transform;
                    float chain = 0f;
                    for (var node = partRoot; node != root; node = node.parent) chain += node.localPosition.magnitude * Stretch(node.parent, root);
                    radius = Mathf.Max(radius, chain + (renderer.localBounds.center.magnitude + renderer.localBounds.extents.magnitude) * Stretch(partRoot, root));
                }
                primary.sharedMesh = merged;
                primary.bones = bones;
                primary.rootBone = root;
                primary.sharedMaterials = materials;
                primary.SetPropertyBlock(null);
                for (int slot = 0; slot < blocks.Length; slot++) primary.SetPropertyBlock(blocks[slot].isEmpty ? null : blocks[slot], slot);
                for (int shape = 0; shape < merged.blendShapeCount; shape++)
                    primary.SetBlendShapeWeight(shape, weights.TryGetValue(merged.GetBlendShapeName(shape), out float weight) ? weight : 0f);
                if (offscreen) primary.updateWhenOffscreen = true;
                else
                {
                    primary.localBounds = new Bounds(Vector3.zero, Vector3.one * (2f * radius));
                    primary.updateWhenOffscreen = false;
                }
                _readableCopies.Add(merged);
                for (int index = 1; index < groups.Count; index++)
                {
                    foreach (var source in groups[index].Plan.Sources) _mergedParts[source.PartIndex] = primary;
                    shared.Remove(groups[index]);
                    DropGroup(groups[index], renderers[index]);
                }
            }
            finally
            {
                foreach (var mesh in meshes) Object.DestroyImmediate(mesh);
            }
        }

        private static Mesh MergeMeshes(List<SkinnedMeshRenderer> renderers, List<Mesh> meshes, out Transform[] mergedBones, out Material[] mergedMaterials, out MaterialPropertyBlock[] mergedBlocks)
        {
            int total = meshes.Sum(mesh => mesh.vertexCount);
            var starts = new int[meshes.Count];
            var positions = new List<Vector3>(total);
            var normals = new List<Vector3>(total);
            var tangents = new List<Vector4>(total);
            var uvUsed = Enumerable.Range(0, 8).Select(channel => meshes.Any(mesh => mesh.HasVertexAttribute((VertexAttribute)((int)VertexAttribute.TexCoord0 + channel)))).ToArray();
            var uvs = Enumerable.Range(0, 8).Select(_ => new List<Vector4>(total)).ToArray();
            bool hasColors = meshes.Any(mesh => mesh.HasVertexAttribute(VertexAttribute.Color));
            var colors = new List<Color>(total);
            var bones = new List<Transform>();
            var bindposes = new List<Matrix4x4>();
            var boneIndex = new Dictionary<Transform, int>();
            var perVertex = new List<byte>(total);
            var boneWeights = new List<BoneWeight1>();
            for (int part = 0; part < meshes.Count; part++)
            {
                var mesh = meshes[part];
                int count = mesh.vertexCount;
                starts[part] = positions.Count;
                positions.AddRange(mesh.vertices);
                normals.AddRange(mesh.normals.Length == count ? mesh.normals : new Vector3[count]);
                tangents.AddRange(mesh.tangents.Length == count ? mesh.tangents : new Vector4[count]);
                for (int channel = 0; channel < 8; channel++)
                {
                    if (!uvUsed[channel]) continue;
                    var list = new List<Vector4>();
                    mesh.GetUVs(channel, list);
                    uvs[channel].AddRange(list.Count == count ? list : Enumerable.Repeat(Vector4.zero, count));
                }
                if (hasColors) colors.AddRange(mesh.colors.Length == count ? mesh.colors : Enumerable.Repeat(Color.white, count).ToArray());
                var partBones = renderers[part].bones;
                var partBindposes = mesh.bindposes;
                var map = new int[partBones.Length];
                for (int bone = 0; bone < partBones.Length; bone++)
                {
                    if (!boneIndex.TryGetValue(partBones[bone], out int index))
                    {
                        index = bones.Count;
                        boneIndex.Add(partBones[bone], index);
                        bones.Add(partBones[bone]);
                        bindposes.Add(partBindposes[bone]);
                    }
                    else
                    {
                        for (int element = 0; element < 16; element++)
                            if (Mathf.Abs(bindposes[index][element] - partBindposes[bone][element]) > 1e-4f)
                                throw new InvalidOperationException("Merge Face Renderers: " + renderers[part].name + " binds " + partBones[bone].name + " differently from " + renderers[0].name + ".");
                    }
                    map[bone] = index;
                }
                using (var counts = mesh.GetBonesPerVertex())
                using (var weights = mesh.GetAllBoneWeights())
                {
                    foreach (byte influences in counts) perVertex.Add(influences);
                    foreach (var weight in weights) boneWeights.Add(new BoneWeight1 { boneIndex = map[weight.boneIndex], weight = weight.weight });
                }
            }
            var merged = new Mesh { name = "QFSMergedFace", hideFlags = HideFlags.DontSave, indexFormat = total > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            merged.SetVertices(positions);
            merged.SetNormals(normals);
            merged.SetTangents(tangents);
            for (int channel = 0; channel < 8; channel++)
                if (uvUsed[channel]) merged.SetUVs(channel, uvs[channel]);
            if (hasColors) merged.SetColors(colors);
            merged.subMeshCount = meshes.Sum(mesh => mesh.subMeshCount);
            var materials = new List<Material>();
            var blocks = new List<MaterialPropertyBlock>();
            int submesh = 0;
            for (int part = 0; part < meshes.Count; part++)
            {
                var shared = renderers[part].sharedMaterials;
                for (int index = 0; index < meshes[part].subMeshCount; index++)
                {
                    var indices = meshes[part].GetIndices(index);
                    for (int element = 0; element < indices.Length; element++) indices[element] += starts[part];
                    merged.SetIndices(indices, meshes[part].GetTopology(index), submesh++, false);
                    materials.Add(index < shared.Length ? shared[index] : null);
                    var block = new MaterialPropertyBlock();
                    renderers[part].GetPropertyBlock(block, index);
                    if (block.isEmpty) renderers[part].GetPropertyBlock(block);
                    blocks.Add(block);
                }
            }
            merged.bindposes = bindposes.ToArray();
            using (var counts = new NativeArray<byte>(perVertex.ToArray(), Allocator.Temp))
            using (var weights = new NativeArray<BoneWeight1>(boneWeights.ToArray(), Allocator.Temp))
                merged.SetBoneWeights(counts, weights);
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var mesh in meshes)
                for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                    if (seen.Add(mesh.GetBlendShapeName(shape))) names.Add(mesh.GetBlendShapeName(shape));
            foreach (string name in names)
            {
                var knots = new SortedSet<float>();
                float range = float.NaN;
                string owner = null;
                for (int part = 0; part < meshes.Count; part++)
                {
                    int shape = meshes[part].GetBlendShapeIndex(name);
                    if (shape < 0) continue;
                    int frames = meshes[part].GetBlendShapeFrameCount(shape);
                    for (int frame = 0; frame < frames; frame++) knots.Add(meshes[part].GetBlendShapeFrameWeight(shape, frame));
                    float last = meshes[part].GetBlendShapeFrameWeight(shape, frames - 1);
                    if (owner == null) { range = last; owner = renderers[part].name; }
                    else if (last != range)
                        throw new InvalidOperationException("Merge Face Renderers: '" + name + "' reaches full weight at " + range + " on " + owner + " but at " + last + " on " + renderers[part].name + ".");
                }
                foreach (float knot in knots)
                {
                    var deltaPositions = new Vector3[total];
                    var deltaNormals = new Vector3[total];
                    var deltaTangents = new Vector3[total];
                    for (int part = 0; part < meshes.Count; part++)
                    {
                        int shape = meshes[part].GetBlendShapeIndex(name);
                        if (shape >= 0) ShapeDeltaAt(meshes[part], shape, knot, starts[part], deltaPositions, deltaNormals, deltaTangents);
                    }
                    merged.AddBlendShapeFrame(name, knot, deltaPositions, deltaNormals, deltaTangents);
                }
            }
            merged.RecalculateBounds();
            mergedBones = bones.ToArray();
            mergedMaterials = materials.ToArray();
            mergedBlocks = blocks.ToArray();
            return merged;
        }

        internal static void ShapeDeltaAt(Mesh mesh, int shape, float weight, int start, Vector3[] positions, Vector3[] normals, Vector3[] tangents)
        {
            int count = mesh.vertexCount;
            int frames = mesh.GetBlendShapeFrameCount(shape);
            int upper = 0;
            while (upper < frames - 1 && mesh.GetBlendShapeFrameWeight(shape, upper) < weight) upper++;
            float upperWeight = mesh.GetBlendShapeFrameWeight(shape, upper);
            var upperPositions = new Vector3[count];
            var upperNormals = new Vector3[count];
            var upperTangents = new Vector3[count];
            mesh.GetBlendShapeFrameVertices(shape, upper, upperPositions, upperNormals, upperTangents);
            if (upperWeight == weight)
            {
                Array.Copy(upperPositions, 0, positions, start, count);
                Array.Copy(upperNormals, 0, normals, start, count);
                Array.Copy(upperTangents, 0, tangents, start, count);
                return;
            }
            float lowerWeight = 0f;
            var lowerPositions = new Vector3[count];
            var lowerNormals = new Vector3[count];
            var lowerTangents = new Vector3[count];
            if (upper > 0)
            {
                lowerWeight = mesh.GetBlendShapeFrameWeight(shape, upper - 1);
                mesh.GetBlendShapeFrameVertices(shape, upper - 1, lowerPositions, lowerNormals, lowerTangents);
            }
            float t = (weight - lowerWeight) / (upperWeight - lowerWeight);
            for (int vertex = 0; vertex < count; vertex++)
            {
                positions[start + vertex] = Vector3.LerpUnclamped(lowerPositions[vertex], upperPositions[vertex], t);
                normals[start + vertex] = Vector3.LerpUnclamped(lowerNormals[vertex], upperNormals[vertex], t);
                tangents[start + vertex] = Vector3.LerpUnclamped(lowerTangents[vertex], upperTangents[vertex], t);
            }
        }

        private void ResetTransientWeights()
        {
            var reset = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in Source.RenderSet.Groups)
                if (group.Artifact != null)
                    foreach (var channel in group.Artifact.LiveChannels)
                        if (channel.Domain != LiveChannelDomain.Source) reset.Add(channel.Name);
            foreach (var pair in _designedFace)
            {
                var renderer = ExportedRenderer(pair.Key);
                if (renderer == null || renderer.sharedMesh == null) continue;
                foreach (var weight in pair.Value)
                {
                    int shape = renderer.sharedMesh.GetBlendShapeIndex(weight.Key);
                    if (shape >= 0) renderer.SetBlendShapeWeight(shape, weight.Value);
                }
            }
            foreach (var renderer in Root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = renderer.sharedMesh;
                if (mesh == null) continue;
                for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                {
                    string name = mesh.GetBlendShapeName(shape);
                    if (reset.Contains(name) || FaceCaptureShapes.TryParseExact(name, out _)) renderer.SetBlendShapeWeight(shape, 0f);
                }
            }
        }

        private SkinnedMeshRenderer ExportedRenderer(SkinnedMeshRenderer sourceRenderer)
        {
            foreach (var group in Source.RenderSet.Groups)
            {
                if (group.Renderer != sourceRenderer || group.Plan == null || group.Plan.LevelIndex != 0) continue;
                int part = group.Plan.StandalonePartIndex >= 0 ? group.Plan.StandalonePartIndex
                    : group.Plan.Sources.Count > 0 ? group.Plan.Sources[0].PartIndex : -1;
                if (part >= 0) return RendererForPart(part);
            }
            return null;
        }

        // Nothing publishes deformation bounds in a script-free export, so the bounds hold every pose: humanoid clips only
        // rotate the bones below the hips, which keeps a vertex within its bone chain's rest length from the envelopes'
        // common ancestor plus the farthest corner of its bone's envelope. Hidden levels then skip skinning, as imported
        // LOD meshes do. Bones that can translate or scale (the hips' ancestors, any bone of a generic rig) keep skinning.
        private void BoundEveryPose(SkinnedMeshRenderer renderer, GeometryArtifact artifact)
        {
            renderer.updateWhenOffscreen = true;
            if (artifact.Envelopes.Count == 0 || _hips == null) return;
            var bones = artifact.Envelopes.ConvertAll(envelope => Bones[envelope.RigBoneIndex]);
            var root = bones[0];
            while (!bones.TrueForAll(bone => bone.IsChildOf(root))) root = root.parent;
            if (!root.IsChildOf(_hips)) return;
            float scale = artifact.FullRangeEnvelopeScale(), radius = 0f;
            foreach (var envelope in artifact.Envelopes)
            {
                var bone = Bones[envelope.RigBoneIndex];
                float chain = 0f;
                for (var node = bone; node != root; node = node.parent)
                    chain += node.localPosition.magnitude * Stretch(node.parent, root);
                float reach = Stretch(bone, root);
                var extents = envelope.BoneLocalBounds.extents * scale;
                for (int corner = 0; corner < 8; corner++)
                {
                    var local = envelope.BoneLocalBounds.center + Vector3.Scale(extents,
                        new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                    radius = Mathf.Max(radius, chain + local.magnitude * reach);
                }
            }
            renderer.rootBone = root;
            var bounds = new Bounds(Vector3.zero, Vector3.one * (2f * radius));
            float skinRadius = Source.Appearance.SkinDisplacementRadius;
            if (skinRadius > 0f)
            {
                var matrix = root.worldToLocalMatrix;
                bounds.extents += skinRadius * new Vector3(new Vector3(matrix.m00, matrix.m01, matrix.m02).magnitude,
                    new Vector3(matrix.m10, matrix.m11, matrix.m12).magnitude, new Vector3(matrix.m20, matrix.m21, matrix.m22).magnitude);
            }
            renderer.localBounds = bounds;
            renderer.updateWhenOffscreen = false;
        }

        // How far a rotation below the root can stretch an offset in this node's space: rig adjustments scale bones
        // non-uniformly, and a rotation under a non-uniform scale changes the offset's length up to the largest axis.
        private static float Stretch(Transform node, Transform root)
        {
            float stretch = 1f;
            for (; node != root; node = node.parent)
            {
                var axes = node.localScale;
                stretch *= Mathf.Max(Mathf.Abs(axes.x), Mathf.Max(Mathf.Abs(axes.y), Mathf.Abs(axes.z)));
            }
            return stretch;
        }

        // The generator names renderers by draw order (QFSGroup5) or level binding hash; the prefab names them by their
        // parts: one part's own name, or the parts' names without their shared prefix, cut short to keep paths short.
        private const int MaxMergedNameLength = 60;

        private static string ExportedName(RenderGroupPlan group, CharacterCatalogSO catalog)
        {
            var names = group.Sources.Select(source => catalog.PartAssets[source.PartIndex].SourceRendererName).Distinct().ToList();
            string merged = names[0];
            int used = 1;
            if (names.Count > 1)
            {
                string prefix = names.Aggregate((common, name) => common.Substring(0, Enumerable.Range(0, Math.Min(common.Length, name.Length)).TakeWhile(i => common[i] == name[i]).Count()));
                prefix = prefix.Substring(0, prefix.LastIndexOf('_') + 1);
                merged = names[0].Substring(prefix.Length);
                for (; used < names.Count; used++)
                {
                    string next = merged + " + " + names[used].Substring(prefix.Length);
                    if (next.Length > MaxMergedNameLength) break;
                    merged = next;
                }
            }
            if (used < names.Count) merged += " +" + (names.Count - used) + " more";
            return group.LevelIndex == 0 ? merged : merged + " LOD" + group.LevelIndex;
        }

        // While the character plays, cloth physics adds its colliders and cloth objects under the rig. Only what the
        // generator built goes into the prefab: the rig shell's own nodes, the renderers and the parts' objects.
        private void DropRuntimeObjects(Transform rig, Transform copy)
        {
            var built = new HashSet<Transform>();
            foreach (var group in Source.RenderSet.Groups)
                if (group.RendererRoot != null) built.Add(group.RendererRoot.transform);
            foreach (var entry in Source.Selection.Entries)
                if (entry.OwnedObject != null) built.Add(entry.OwnedObject.transform);
            var dropped = new List<GameObject>();
            CollectRuntimeObjects(rig, Source.Rig.Body.RigShellPrefab.transform, copy, built, dropped);
            foreach (var node in dropped) Object.DestroyImmediate(node);
        }

        // Objects added to the shell come after its own children, so a shell child keeps its sibling index.
        private static void CollectRuntimeObjects(Transform node, Transform shell, Transform copy, HashSet<Transform> built, List<GameObject> dropped)
        {
            for (int index = 0; index < node.childCount; index++)
            {
                var child = node.GetChild(index);
                if (built.Contains(child)) continue;
                var shellChild = index < shell.childCount && shell.GetChild(index).name == child.name ? shell.GetChild(index) : null;
                if (shellChild == null) dropped.Add(copy.GetChild(index).gameObject);
                else CollectRuntimeObjects(child, shellChild, copy.GetChild(index), built, dropped);
            }
        }

        // Instantiate keeps the child order, so a node's sibling indices find its copy even among equal names.
        private static Transform Counterpart(Transform sourceRoot, Transform copyRoot, Transform node)
        {
            var path = new List<int>();
            for (var current = node; current != sourceRoot; current = current.parent) path.Add(current.GetSiblingIndex());
            var counterpart = copyRoot;
            for (int depth = path.Count - 1; depth >= 0; depth--) counterpart = counterpart.GetChild(path[depth]);
            return counterpart;
        }

        // Every script goes: the other project has none of ours. Components that require another script go
        // first so Unity lets the required one go too.
        private void StripScripts()
        {
            var behaviours = Root.GetComponentsInChildren<MonoBehaviour>(true)
                .Where(behaviour => behaviour != null)
                .OrderBy(behaviour => Attribute.IsDefined(behaviour.GetType(), typeof(RequireComponent), true) ? 0 : 1)
                .ToList();
            foreach (var behaviour in behaviours) Object.DestroyImmediate(behaviour);
            foreach (var transform in Root.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(transform.gameObject);
        }

        private IEnumerable<(Renderer Renderer, int Index, Material Material)> Materials()
        {
            foreach (var renderer in Root.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int index = 0; index < materials.Length; index++)
                    if (materials[index] != null) yield return (renderer, index, materials[index]);
            }
        }

        // Decides what every texture of every material becomes, before anything is written.
        private void PlanTextures()
        {
            foreach (var binding in _bindings.Values.Where(binding => binding.UsesTexturePages))
                for (int index = 0; index < AppearanceRecord.RecordsPerGroup; index++)
                {
                    var record = binding.GetRecord(index);
                    if (record == null) continue;
                    AddSlice("base", record.BaseAddress);
                    AddSlice("mask", record.MaskAddress);
                    AddSlice("normal", record.NormalAddress);
                }
            foreach (var slices in _pageSlices.Values) slices.Sort();

            foreach (var material in Materials().Select(item => item.Material).Concat(_animationMaterials).Distinct())
            {
                if (IsUnderAssets(material.shader))
                {
                    AddSharedInput(material.shader, "Shaders");
                    foreach (string dependency in AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(material.shader), true))
                        if (dependency.EndsWith(".hlsl", StringComparison.Ordinal) && dependency.StartsWith("Assets/", StringComparison.Ordinal))
                            AddSharedInput(AssetDatabase.LoadAssetAtPath<ShaderInclude>(dependency), "Shaders");
                    string shaderPath = AssetDatabase.GetAssetPath(material.shader);
                    if (shaderPath.EndsWith(".shadergraph", StringComparison.Ordinal))
                        foreach (string includePath in ShaderGraphIncludes(shaderPath))
                        {
                            if (!includePath.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                            var include = AssetDatabase.LoadAssetAtPath<ShaderInclude>(includePath);
                            if (include == null) throw new InvalidOperationException("Cannot load shader graph include " + includePath);
                            AddSharedInput(include, "Shaders");
                        }
                }
                if (_portable && PipelineSurfaceTranslation.NeedsPreserveOffGraph(material) && !_preserveOffPaths.ContainsKey(material.shader))
                {
                    string graph = File.ReadAllText(AssetDatabase.GetAssetPath(material.shader));
                    var pattern = new Regex("(\"m_Type\"\\s*:\\s*\"UnityEditor.Rendering.HighDefinition.ShaderGraph.LightingData\"[^}]*?\"m_BlendPreserveSpecular\"\\s*:\\s*)true", RegexOptions.Singleline);
                    if (pattern.Matches(graph).Count != 1) throw new InvalidOperationException("Cannot create preserve-off HD graph for " + material.name);
                    graph = pattern.Replace(graph, "${1}false");
                    var identity = Hash128.Compute(graph);
                    identity.Append(AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(material.shader)).ToString());
                    foreach (string includePath in ShaderGraphIncludes(AssetDatabase.GetAssetPath(material.shader)))
                        identity.Append(AssetDatabase.GetAssetDependencyHash(includePath).ToString());
                    string path = CharacterPrefabExporter.SharedFolder + "/Shaders/" + material.shader.name.Split('/').Last()
                        + " preserve off " + identity + ".shadergraph";
                    _preserveOffPaths.Add(material.shader, path);
                }
                _bindings.TryGetValue(material, out var binding);
                foreach (string property in material.GetTexturePropertyNames())
                {
                    var texture = material.GetTexture(property);
                    if (texture == null || binding != null && binding.UsesTexturePages && property == CharacterApparelProgram.TableProperty) continue;
                    if (property == FrecklePaintMap.TextureProperty && !IsUnderAssets(texture)) continue;
                    object key = TextureKey(material, binding, property, texture);
                    if (key is string || key is Texture2DArray)
                    {
                        if (!_flipbooks.ContainsKey(key)) _flipbooks.Add(key, PlanFlipbook(key, property, (Texture2DArray)texture));
                    }
                    else if (key is Texture file) AddSharedInput(file, "Textures");
                }
            }
            foreach (var extension in _extensions)
                foreach (var input in extension.SharedInputs(Source))
                    if (input != null && !IsPortable(input)) AddSharedInput(input, input is Texture ? "Textures" : "Assets");
        }

        private static IEnumerable<string> ShaderGraphIncludes(string path)
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(path), "\"m_FunctionSource\"\\s*:\\s*\"([0-9a-fA-F]{32})\""))
            {
                string include = AssetDatabase.GUIDToAssetPath(match.Groups[1].Value);
                if (string.IsNullOrEmpty(include)) throw new InvalidOperationException("Shader graph " + path + " references missing include " + match.Groups[1].Value);
                yield return include;
            }
        }

        private void AddSlice(string role, TextureAddress address)
        {
            if (!address.IsValid) return;
            string key = role + ":" + address.Page;
            if (!_pageSlices.TryGetValue(key, out var slices)) _pageSlices.Add(key, slices = new List<int>());
            if (!slices.Contains(address.Slice)) slices.Add(address.Slice);
        }

        // A page array becomes a per-character array of the slices this character uses (key "role:page"), another
        // array (a placeholder) a shared copy of the whole array (key: the array), a texture file under Assets/ a
        // shared copy of the file (key: the texture), and anything in Packages/ or built into Unity stays (null).
        private object TextureKey(Material material, CharacterMaterialBinding binding, string property, Texture texture)
        {
            if (texture is Texture2DArray array)
            {
                if (binding != null && binding.UsesTexturePages)
                    foreach (var (role, prefix) in PageProperties)
                        for (int slot = 0; slot < CharacterApparelProgram.BindingSlots; slot++)
                            if (property == CharacterApparelProgram.BindingProperty(prefix, slot) && binding.PagesFor(role)[slot] >= 0)
                                return role + ":" + binding.PagesFor(role)[slot];
                return array;
            }
            if (IsPortable(texture)) return null;
            if (IsUnderAssets(texture)) return texture;
            throw new InvalidOperationException($"Material '{material.name}' uses '{texture.name}' ({property}), which exists only in memory and can't be exported.");
        }

        private Flipbook PlanFlipbook(object key, string property, Texture2DArray array)
        {
            bool normal = property.StartsWith(CharacterApparelProgram.NormalBindingPrefix, StringComparison.Ordinal);
            if (key is string page)
            {
                var source = _library.Pages[int.Parse(page.Substring(page.IndexOf(':') + 1))];
                var slices = _pageSlices[page];
                var template = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(source.Entries.First(entry => slices.Contains(entry.Slice)).Source));
                return new Flipbook { Source = array, Slices = slices, Normal = normal, Template = template, Path = "Textures/" + Name + " " + page.Replace(':', ' ') + ".png" };
            }
            var flipbook = new Flipbook { Source = array, Slices = Enumerable.Range(0, array.depth).ToList(), Normal = normal };
            Encode(flipbook);
            var hash = Hash128.Compute(flipbook.Png);
            hash.Append(normal ? "normal" : "color");
            string role = normal ? "normal" : property.StartsWith(CharacterApparelProgram.MaskBindingPrefix, StringComparison.Ordinal) ? "mask" : "base";
            flipbook.Path = CharacterPrefabExporter.SharedFolder + "/Textures/" + role + " placeholder " + hash.ToString().Substring(0, 8) + ".png";
            return flipbook;
        }

        // Copies of the files go under content-addressed names, so exports share an unchanged file and a changed
        // one never overwrites what earlier exports use.
        private void AddSharedInput(Object asset, string subfolder)
        {
            if (_sharedPaths.ContainsKey(asset)) return;
            string path = AssetDatabase.GetAssetPath(asset);
            var hash = Hash128.Compute(File.ReadAllBytes(path));
            hash.Append(Regex.Replace(File.ReadAllText(path + ".meta"), @"(?m)^guid: .*$", ""));
            if (asset is Shader)
            {
                hash.Append(AssetDatabase.GetAssetDependencyHash(path).ToString());
                if (path.EndsWith(".shadergraph", StringComparison.Ordinal))
                    foreach (string includePath in ShaderGraphIncludes(path))
                        hash.Append(AssetDatabase.GetAssetDependencyHash(includePath).ToString());
            }
            _sharedPaths.Add(asset, CharacterPrefabExporter.SharedFolder + "/" + subfolder + "/" + Path.GetFileNameWithoutExtension(path) + " " + hash.ToString().Substring(0, 8) + Path.GetExtension(path));
        }

        private void CopySharedInputs()
        {
            foreach (var pair in _sharedPaths)
            {
                if (pair.Key is Shader && pair.Value.EndsWith(".shadergraph", StringComparison.Ordinal)) continue;
                if (File.Exists(pair.Value)) continue;
                EnsureOwnedFolder(Path.GetDirectoryName(pair.Value).Replace('\\', '/'));
                if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(pair.Key), pair.Value))
                    throw new InvalidOperationException("Could not copy " + AssetDatabase.GetAssetPath(pair.Key) + " to " + pair.Value);
                // Inside an asset-editing batch a copy isn't imported when the batch ends unless it's queued.
                AssetDatabase.ImportAsset(pair.Value);
                _created.Add(pair.Value);
            }
        }

        private void CopyShaderGraphs()
        {
            var graphs = _sharedPaths.Where(item => item.Key is Shader && item.Value.EndsWith(".shadergraph", StringComparison.Ordinal))
                .Select(item => (Source: (Shader)item.Key, Path: item.Value, PreserveOff: false))
                .Concat(_preserveOffPaths.Select(item => (Source: item.Key, Path: item.Value, PreserveOff: true)));
            foreach (var entry in graphs)
            {
                string graph = File.ReadAllText(AssetDatabase.GetAssetPath(entry.Source));
                if (entry.PreserveOff)
                    graph = Regex.Replace(graph, "(\"m_Type\"\\s*:\\s*\"UnityEditor.Rendering.HighDefinition.ShaderGraph.LightingData\"[^}]*?\"m_BlendPreserveSpecular\"\\s*:\\s*)true", "${1}false", RegexOptions.Singleline);
                foreach (var include in _sharedPaths.Where(item => item.Key is ShaderInclude))
                {
                    string sourceGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(include.Key));
                    string destinationGuid = AssetDatabase.AssetPathToGUID(include.Value);
                    if (string.IsNullOrEmpty(destinationGuid)) throw new InvalidOperationException("Shader include was not imported: " + include.Value);
                    graph = graph.Replace(sourceGuid, destinationGuid);
                }
                if (File.Exists(entry.Path) && File.ReadAllText(entry.Path) == graph) continue;
                EnsureOwnedFolder(Path.GetDirectoryName(entry.Path).Replace('\\', '/'));
                if (!File.Exists(entry.Path)) _created.Add(entry.Path);
                File.WriteAllText(entry.Path, graph);
                AssetDatabase.ImportAsset(entry.Path);
            }
        }

        private void WriteFlipbooks()
        {
            foreach (var flipbook in _flipbooks.Values)
            {
                if (flipbook.Png == null)
                {
                    flipbook.Path = UniquePath(Folder, flipbook.Path);
                    Encode(flipbook);
                }
                else if (File.Exists(flipbook.Path)) continue;
                else EnsureOwnedFolder(Path.GetDirectoryName(flipbook.Path).Replace('\\', '/'));
                File.WriteAllBytes(flipbook.Path, flipbook.Png);
                if (!flipbook.Path.StartsWith(Folder + "/", StringComparison.Ordinal)) _created.Add(flipbook.Path);
                flipbook.Created = true;
                AssetDatabase.ImportAsset(flipbook.Path);
            }
        }

        // Draws each slice the GPU samples into one sheet (slice 0 at the top left, as Unity's flipbook import
        // reads it), so the copy gets the pixels the character is drawn with. Normal maps go back to plain RGB
        // normals the importer packs again for the target platform.
        private static void Encode(Flipbook flipbook)
        {
            var array = flipbook.Source;
            int count = flipbook.Slices.Count, width = array.width, height = array.height;
            flipbook.Columns = Mathf.NextPowerOfTwo(Mathf.CeilToInt(Mathf.Sqrt(count)));
            flipbook.Rows = Mathf.NextPowerOfTwo((count + flipbook.Columns - 1) / flipbook.Columns);
            bool srgb = GraphicsFormatUtility.IsSRGBFormat(array.graphicsFormat);
            var sheet = new Texture2D(width * flipbook.Columns, height * flipbook.Rows, TextureFormat.RGBA32, false, !srgb);
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            try
            {
                for (int cell = 0; cell < flipbook.Columns * flipbook.Rows; cell++)
                {
                    Graphics.Blit(array, target, flipbook.Slices[cell < count ? cell : 0], 0);
                    RenderTexture.active = target;
                    sheet.ReadPixels(new Rect(0, 0, width, height), cell % flipbook.Columns * width, (flipbook.Rows - 1 - cell / flipbook.Columns) * height, false);
                }
                if (flipbook.Normal)
                {
                    // Reads x where the shader's UnpackNormal does: alpha for DXT5nm-style normal maps on Android, iOS
                    // and tvOS (ASTC copies y into red), red for XYZ normal maps, and red times alpha on PC, where the
                    // other of the two is 1.
                    bool xInAlpha = UnityEngine.Rendering.GraphicsSettings.HasShaderDefine(UnityEngine.Rendering.BuiltinShaderDefine.UNITY_ASTC_NORMALMAP_ENCODING);
                    bool xInRed = UnityEngine.Rendering.GraphicsSettings.HasShaderDefine(UnityEngine.Rendering.BuiltinShaderDefine.UNITY_NO_DXT5nm);
                    var pixels = sheet.GetPixels32();
                    for (int index = 0; index < pixels.Length; index++)
                    {
                        var packed = pixels[index];
                        float red = packed.r / 255f, alpha = packed.a / 255f;
                        float x = (xInAlpha ? alpha : xInRed ? red : alpha * red) * 2f - 1f, y = packed.g / 255f * 2f - 1f;
                        float z = Mathf.Sqrt(Mathf.Max(0f, 1f - x * x - y * y));
                        pixels[index] = new Color32((byte)Mathf.RoundToInt((x * .5f + .5f) * 255f), (byte)Mathf.RoundToInt((y * .5f + .5f) * 255f),
                            (byte)Mathf.RoundToInt((z * .5f + .5f) * 255f), 255);
                    }
                    sheet.SetPixels32(pixels);
                }
                flipbook.Png = sheet.EncodeToPNG();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(sheet);
            }
        }

        private void ConfigureFlipbooks()
        {
            foreach (var flipbook in _flipbooks.Values.Where(flipbook => flipbook.Created))
            {
                var array = flipbook.Source;
                var importer = (TextureImporter)AssetImporter.GetAtPath(flipbook.Path);
                var settings = new TextureImporterSettings();
                (flipbook.Template != null ? flipbook.Template : importer).ReadTextureSettings(settings);
                settings.textureType = flipbook.Normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                settings.textureShape = TextureImporterShape.Texture2DArray;
                settings.flipbookColumns = flipbook.Columns;
                settings.flipbookRows = flipbook.Rows;
                settings.sRGBTexture = GraphicsFormatUtility.IsSRGBFormat(array.graphicsFormat);
                settings.readable = false;
                settings.npotScale = TextureImporterNPOTScale.None;
                settings.mipmapEnabled = array.mipmapCount > 1;
                settings.filterMode = array.filterMode;
                settings.wrapModeU = array.wrapModeU;
                settings.wrapModeV = array.wrapModeV;
                settings.wrapModeW = array.wrapModeW;
                settings.aniso = array.anisoLevel;
                settings.mipmapBias = array.mipMapBias;
                importer.SetTextureSettings(settings);
                int size = Mathf.Min(16384, Mathf.NextPowerOfTwo(Mathf.Max(array.width * flipbook.Columns, array.height * flipbook.Rows)));
                if (flipbook.Template != null)
                {
                    importer.maxTextureSize = Mathf.Max(flipbook.Template.maxTextureSize, size);
                    importer.textureCompression = flipbook.Template.textureCompression;
                    importer.compressionQuality = flipbook.Template.compressionQuality;
                    importer.crunchedCompression = flipbook.Template.crunchedCompression;
                    foreach (string platform in PlatformOverrides)
                    {
                        var platformSettings = flipbook.Template.GetPlatformTextureSettings(platform);
                        if (!platformSettings.overridden) continue;
                        platformSettings.maxTextureSize = Mathf.Max(platformSettings.maxTextureSize, size);
                        importer.SetPlatformTextureSettings(platformSettings);
                    }
                }
                else
                {
                    importer.maxTextureSize = size;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                }
                importer.SaveAndReimport();
            }
        }

        // Every export has its own head mesh, eye material and so on, and Unity's object pickers show names only.
        private string AssetName(string objectName) => Name + " " + objectName;

        private int SaveMeshes()
        {
            var saved = new Dictionary<Mesh, Mesh>();
            foreach (var renderer in Root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = renderer.sharedMesh;
                if (mesh == null) continue;
                if (!saved.TryGetValue(mesh, out var copy))
                {
                    copy = Object.Instantiate(mesh);
                    copy.name = AssetName(renderer.name);
                    copy.hideFlags = HideFlags.None;
                    if (_lookShapes.TryGetValue(mesh, out var lookShapes)) CharacterLook.AddExportShapes(copy, lookShapes);
                    // One object per file: Unity reimports files holding sub-assets inconsistently (a warning on every Reimport).
                    AssetDatabase.CreateAsset(copy, UniquePath(Folder + "/Meshes", copy.name + ".asset"));
                    saved.Add(mesh, copy);
                }
                var weights = new float[mesh.blendShapeCount];
                for (int channel = 0; channel < weights.Length; channel++) weights[channel] = renderer.GetBlendShapeWeight(channel);
                renderer.sharedMesh = copy;
                for (int channel = 0; channel < weights.Length; channel++) renderer.SetBlendShapeWeight(channel, weights[channel]);
            }
            return saved.Count;
        }

        // The rig's Avatar lives in the body model, which stays behind, so the copy gets its own; so do the Avatars
        // of item shells that animate their own bones (e.g. a physics skirt). The generator's own controller stays on the
        // root Animator for Export as Prefab (Character Idle drives it); a package for other projects leaves it out.
        private RuntimeAnimatorController _keptController;
        private IdleHands _keptHands;

        private void SaveAvatar()
        {
            var animators = Root.GetComponentsInChildren<Animator>(true);
            for (int index = 0; index < animators.Length; index++)
            {
                var animator = animators[index];
                bool maleRig = IdleHands.IsMaleRig(animator.avatar); // before the copy below renames it
                if (animator.avatar != null)
                {
                    var avatar = Object.Instantiate(animator.avatar);
                    avatar.name = index == 0 ? Name + " Avatar" : Name + " Avatar " + index;
                    AssetDatabase.CreateAsset(avatar, UniquePath(Folder, avatar.name + ".asset"));
                    animator.avatar = avatar;
                }
                if (index == 0 && _keepIdle && animator.runtimeAnimatorController == null && Source.Body.BodyController != null)
                    animator.runtimeAnimatorController = Source.Body.BodyController;
                if (index == 0 && _keepIdle && animator.runtimeAnimatorController == Source.Body.BodyController)
                {
                    _keptController = Source.Body.BodyController;
                    Notes.Add("The Animator uses the generator's Animator Controller, so Character Idle plays its idle.");
                    // The forearm twist of the idle's hand pose (its clips carry the angle; a hidden helper turns the
                    // forearm's twist bone by it, which a humanoid clip can't).
                    _keptHands = animator.gameObject.AddComponent<IdleHands>();
                    _keptHands.KeepBody(maleRig);
                }
                else if (animator.runtimeAnimatorController == Source.Body.BodyController)
                {
                    animator.runtimeAnimatorController = null;
                    if (index == 0) Notes.Add("The Animator has no Animator Controller: assign your own. The generator's demo controller isn't exported.");
                }
            }
        }

        private int SaveMaterials()
        {
            foreach (var renderer in Root.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                for (int index = 0; index < materials.Length; index++)
                {
                    var source = materials[index];
                    if (source == null) continue;
                    materials[index] = SaveMaterial(source, AssetName(materials.Length > 1 ? renderer.name + " " + index : renderer.name));
                }
                renderer.sharedMaterials = materials;
            }
            foreach (var material in _animationMaterials) SaveMaterial(material, AssetName(material.name));
            Notes.Add(_portable ? "Portable QFS Shader Graph materials require URP or HDRP; unsupported cross-pipeline settings fail export."
                : "Local materials preserve the active render pipeline. Use Export as Unity Package for cross-pipeline transfer.");
            return _savedMaterials.Count;
        }

        private Material SaveMaterial(Material source, string name)
        {
            if (_savedMaterials.TryGetValue(source, out var copy)) return copy;
            _bindings.TryGetValue(source, out var binding);
            copy = new Material(source) { name = name, shader = Shared(source.shader) };
            if (_portable && PipelineSurfaceTranslation.NeedsPreserveOffGraph(source))
                copy.shader = AssetDatabase.LoadAssetAtPath<Shader>(_preserveOffPaths[source.shader]);
            copy.shaderKeywords = source.shaderKeywords;
            _animation.ConfigureSkinMaterial(copy);
            copy.renderQueue = source.renderQueue;
            foreach (string property in source.GetTexturePropertyNames())
            {
                var texture = source.GetTexture(property);
                if (texture == null) continue;
                if (binding != null && binding.UsesTexturePages && property == CharacterApparelProgram.TableProperty)
                {
                    var table = new Texture2D(AppearanceRecord.TableWidth, AppearanceRecord.TableHeight, TextureFormat.RGBAFloat, false, true)
                        { name = name + " Table", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                    table.SetPixels(binding.CopyTable((role, address) => _pageSlices[role + ":" + address.Page].IndexOf(address.Slice)));
                    table.Apply(false, false);
                    AssetDatabase.CreateAsset(table, UniquePath(Folder + "/Materials", table.name + ".asset"));
                    copy.SetTexture(property, table);
                    continue;
                }
                // Hand-painted freckles live in memory: the character's copy becomes an asset of its own.
                if (property == FrecklePaintMap.TextureProperty && !IsUnderAssets(texture))
                {
                    var paint = UnityEngine.Object.Instantiate((Texture2D)texture);
                    paint.name = name + " Freckle Paint";
                    paint.hideFlags = HideFlags.None;
                    AssetDatabase.CreateAsset(paint, UniquePath(Folder + "/Materials", paint.name + ".asset"));
                    copy.SetTexture(property, paint);
                    continue;
                }
                object key = TextureKey(source, binding, property, texture);
                copy.SetTexture(property, key == null ? texture : _flipbooks.TryGetValue(key, out var flipbook) ? flipbook.Result : (Texture)_shared[(Texture)key]);
            }
            AssetDatabase.CreateAsset(copy, UniquePath(Folder + "/Materials", name + ".mat"));
            if (_portable)
            {
                PipelineSurfaceTranslation.Translate(source, copy, CharacterRenderPipeline.Kind);
                EditorUtility.SetDirty(copy);
            }
            _savedMaterials.Add(source, copy);
            return copy;
        }

        // Everything the prefab uses must be under the export root, in a package every URP project has, or come
        // with the script of a component another package (Magica Cloth) provides, like that script's icon.
        // Character Idle on the root, with the settings the character has (one the spawner would add counts, with its
        // defaults). Returns its script's path, the one package file the prefab may use; null when none was added.
        private string AddCharacterIdle()
        {
            if (!_keepIdle) return null;
            var owner = Source.Owner;
            var source = owner.GetComponentInParent<CharacterIdle>(true);
            if (source == null) source = owner.GetComponentInChildren<CharacterIdle>(true);
            var spawner = owner.GetComponentInParent<CharacterSpawner>(true);
            if (source == null && (spawner == null || !spawner.UseCharacterIdle)) return null;
            var idle = Root.AddComponent<CharacterIdle>();
            if (source != null) EditorUtility.CopySerialized(source, idle);
            // The glasses style's chin, as Character Look gives it to the live character, for a Character Look added to
            // the prefab later (it reads it from here, having no generator to ask).
            idle.GlassesChin = Source.Current != null ? GlassesPlacement.ChinDegrees(Source.Current, CharacterContent.LoadCatalog()) : 0f;
            Notes.Add("Character Idle is on the prefab's root with the character's settings. It drives the generator's Animator Controller (or a copy of it with your own states); with another controller it does nothing.");
            return AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(idle));
        }

        // Character Look on the root (Export as Prefab with its "Add Character Look" box ticked; never for packages made
        // for other projects): the character's own look settings when it has a Character Look (else its defaults, as the
        // spawner's Face And Gaze adds it), and the glasses style's chin as the live character has it. Look targets in
        // the scene can't go into a prefab, so they are left empty. Returns its script's path; null when none was added.
        private string AddCharacterLook()
        {
            if (!_addLook || _portable) return null;
            var owner = Source.Owner;
            var source = owner.GetComponentInParent<CharacterLook>(true);
            if (source == null) source = owner.GetComponentInChildren<CharacterLook>(true);
            var look = Root.AddComponent<CharacterLook>();
            if (source != null)
            {
                EditorUtility.CopySerialized(source, look);
                look.Player = null;
                look.PointsOfInterest = new List<Transform>();
                look.OnPlayerNoticed = new UnityEngine.Events.UnityEvent();
                look.OnPlayerLost = new UnityEngine.Events.UnityEvent();
                look.OnStartLookingAtPlayer = new UnityEngine.Events.UnityEvent();
                look.OnStopLookingAtPlayer = new UnityEngine.Events.UnityEvent();
            }
            look.enabled = true;
            float chin = Source.Current != null ? GlassesPlacement.ChinDegrees(Source.Current, CharacterContent.LoadCatalog()) : 0f;
            look.GlassesChin = chin;
            Notes.Add("Character Look is on the prefab's root with the character's look settings: "
                + (chin > 0f ? "gaze, blinks and the chin tilt for her low glasses (" + chin.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " degrees)" : "gaze and blinks")
                + ". Its Player and Points Of Interest are empty: set them in your scene.");
            return AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(look));
        }

        private static void CheckDependencies(string prefabPath, HashSet<string> allowed)
        {
            var dependencies = AssetDatabase.GetDependencies(prefabPath, true);
            var providedByPackages = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in dependencies)
            {
                var type = AssetDatabase.LoadAssetAtPath<MonoScript>(path)?.GetClass();
                if (type != null && !type.Assembly.GetName().Name.StartsWith("QFS", StringComparison.Ordinal))
                    providedByPackages.UnionWith(AssetDatabase.GetDependencies(path, true));
            }
            foreach (string path in dependencies)
                if (!path.StartsWith(CharacterPrefabExporter.ExportRoot + "/", StringComparison.Ordinal) && !path.StartsWith("Packages/", StringComparison.Ordinal)
                    && !providedByPackages.Contains(path) && !allowed.Contains(path))
                    throw new InvalidOperationException("The exported prefab still uses " + path + ", which isn't part of the export.");
        }

        private static bool IsUnderAssets(Object asset) => AssetDatabase.GetAssetPath(asset).StartsWith("Assets/", StringComparison.Ordinal);

        // In a package every URP project has, or built into Unity.
        private static bool IsPortable(Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return path.StartsWith("Packages/", StringComparison.Ordinal) || path.Length > 0 && !path.StartsWith("Assets/", StringComparison.Ordinal);
        }

        private string UniquePath(string folder, string fileName)
        {
            string subfolder = Path.GetDirectoryName(fileName).Replace('\\', '/');
            if (subfolder.Length > 0) folder += "/" + subfolder;
            CharacterCompilationSession.EnsureFolder(folder);
            string stem = Path.GetFileNameWithoutExtension(fileName), extension = Path.GetExtension(fileName);
            string path = folder + "/" + stem + extension;
            for (int suffix = 1; !_paths.Add(path) || File.Exists(path); suffix++) path = folder + "/" + stem + " " + suffix + extension;
            return path;
        }

        // Creates the folder and its missing parents, and owns the ones it created.
        private void EnsureOwnedFolder(string folder)
        {
            var missing = new List<string>();
            for (string current = folder; !Directory.Exists(current); current = Path.GetDirectoryName(current).Replace('\\', '/')) missing.Add(current);
            CharacterCompilationSession.EnsureFolder(folder);
            for (int index = missing.Count - 1; index >= 0; index--) _created.Add(missing[index]);
        }
    }
}
