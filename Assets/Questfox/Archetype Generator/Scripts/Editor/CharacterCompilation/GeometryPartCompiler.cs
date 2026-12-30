using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal sealed class GeometryPartCompiler
    {
        private readonly CharacterCompilationSession _session;
        private readonly CharacterCatalogSO _catalog;
        private readonly List<BodyDefinitionSO> _bodies;
        private readonly CharacterLodInputs _lodInputs;
        private readonly IReadOnlyDictionary<string, string> _unitKeys;
        private readonly CharacterCatalogSO _reuse;
        private readonly Dictionary<string, int> _reusedDefinitionByGuid = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _morphIndexByName = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly HashSet<string> _knownPartGuids = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _rendererCountByDefinition = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, FacePart> _faces = new Dictionary<string, FacePart>(StringComparer.Ordinal);
        private readonly HashSet<string> _publishedCapture = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, CompiledCapturePayloadSO> _payloadByPart = new Dictionary<string, CompiledCapturePayloadSO>(StringComparer.Ordinal);

        private sealed class FacePart
        {
            public CompiledPartSO Part;
            public CatalogPartEntry Entry;
        }

        private readonly struct SourceRig
        {
            internal readonly RuntimeAnimatorController Controller;
            internal readonly List<string> Bones;

            internal SourceRig(RuntimeAnimatorController controller, List<string> bones)
            {
                Controller = controller;
                Bones = bones;
            }
        }

        public readonly List<int> CompiledPartIndices = new List<int>();
        public int ImportedDefinitionCount { get; private set; }

        private int NextRendererIndex(string definitionId)
        {
            _rendererCountByDefinition.TryGetValue(definitionId, out int count);
            _rendererCountByDefinition[definitionId] = count + 1;
            return count;
        }

        public GeometryPartCompiler(CharacterCompilationSession session, CharacterCatalogSO catalog, List<BodyDefinitionSO> bodies,
            IReadOnlyDictionary<string, string> unitKeys, CharacterCatalogSO reuse)
        {
            _session = session;
            _catalog = catalog;
            _bodies = bodies;
            _unitKeys = unitKeys;
            _reuse = reuse;
            _lodInputs = new CharacterLodInputs(Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot").LodSources);
            _catalog.LodLayout = JsonUtility.FromJson<CharacterLodLayout>(JsonUtility.ToJson(_lodInputs.Layout));
            if (reuse != null)
                for (int index = 0; index < reuse.Definitions.Count; index++)
                    if (!string.IsNullOrEmpty(reuse.Definitions[index].SourceGuid)) _reusedDefinitionByGuid[reuse.Definitions[index].SourceGuid] = index;
        }

        public void CompileAll(List<DefinitionBaseSO> definitions, MaterialDescriptorCompiler descriptorCompiler)
        {
            foreach (var body in _bodies)
                CompileOrImport(body, body, descriptorCompiler, isBody: true);

            foreach (var definition in definitions.OrderBy(d => d.Id, StringComparer.Ordinal))
                CompileOrImport(definition, _bodies.FirstOrDefault(b => definition.IsCompatibleWithBody(b)) ?? _bodies[0], descriptorCompiler, isBody: false);
        }

        private void CompileOrImport(DefinitionBaseSO definition, BodyDefinitionSO body, MaterialDescriptorCompiler descriptorCompiler, bool isBody)
        {
            string guid = SourceGuid(definition);
            if (_reuse != null && _reuse.SchemaVersion == CharacterCatalogSO.CurrentSchemaVersion
                && _reusedDefinitionByGuid.TryGetValue(guid, out int previous) && _unitKeys.TryGetValue(guid, out string key)
                && _reuse.Definitions[previous].UnitKey == key && !HasInlineCapture(previous))
            {
                Import(previous, descriptorCompiler);
                ImportedDefinitionCount++;
                return;
            }
            CompileDefinition(definition, body, descriptorCompiler, isBody);
        }

        private bool HasInlineCapture(int previousIndex)
        {
            foreach (int partIndex in _reuse.Definitions[previousIndex].PartIndices)
            {
                var entry = _reuse.Parts[partIndex];
                if (entry.CaptureBearing && string.IsNullOrEmpty(entry.CaptureAddress)) return true;
            }
            return false;
        }

        private void Import(int previousIndex, MaterialDescriptorCompiler descriptorCompiler)
        {
            var previous = _reuse.Definitions[previousIndex];
            var entry = CharacterCompilationSession.Copy(previous);
            entry.PartIndices = new List<int>();
            int definitionIndex = _catalog.Definitions.Count;
            _catalog.Definitions.Add(entry);
            var partMap = new Dictionary<int, int>();
            bool foreign = false;
            foreach (int previousPart in previous.PartIndices)
            {
                var source = _reuse.Parts[previousPart];
                var part = CharacterCompilationSession.Copy(source);
                int partIndex = _catalog.Parts.Count;
                part.PartIndex = partIndex;
                part.PartAssetIndex = partIndex;
                part.DefinitionIndex = definitionIndex;
                part.PhysicsDefinitionIndex = -1;
                foreach (string name in part.MorphNames) EnsureMorph(name);
                foreach (var occurrence in part.Materials) occurrence.DescriptorIndex = descriptorCompiler.Import(_reuse.Materials[occurrence.DescriptorIndex]);
                foreach (var channel in part.StableChannels) channel.MorphIndex = _morphIndexByName[channel.Name];
                foreach (var channel in part.CaptureFactors) channel.MorphIndex = EnsureMorph(channel.Name);
                if (!_knownPartGuids.Add(part.PartGuid))
                {
                    _session.Fail(entry.DefinitionId, "duplicate part guid " + part.PartGuid);
                    continue;
                }
                _catalog.Parts.Add(part);
                var partAsset = _reuse.PartAssets[source.PartAssetIndex];
                if (part.FaceRole == (int)FaceRole.Head) _faces[entry.DefinitionId] = new FacePart { Part = partAsset, Entry = _catalog.Parts[partIndex] };
                foreach (var variant in partAsset.Variants)
                {
                    string meshPath = AssetDatabase.GetAssetPath(variant.SourceMesh);
                    if (_session.OwnsPublishedAsset(meshPath)) _session.Retain(meshPath);
                }
                if (!string.IsNullOrEmpty(part.CaptureAddress))
                {
                    _session.Retain(CharacterCompilationSession.PublishedAssetPath(part.CaptureAddress, ".asset"));
                    if (!_payloadByPart.ContainsKey(part.PartGuid))
                    {
                        var payload = UnityEditor.AssetDatabase.LoadAssetAtPath<CompiledCapturePayloadSO>(
                            CharacterCompilationSession.PublishedAssetPath(part.CaptureAddress, ".asset"));
                        if (payload != null) _payloadByPart[part.PartGuid] = payload;
                    }
                }
                string address = _reuse.PartAssets.AddressAt(source.PartAssetIndex);
                _catalog.PartAssets.AddAddress(address);
                _session.Retain(CharacterCompilationSession.PublishedAssetPath(address, ".asset"));
                entry.PartIndices.Add(partIndex);
                partMap.Add(previousPart, partIndex);
                foreign |= part.CarriesForeignComponents;
            }
            foreach (var collider in entry.PhysicsColliders) RemapMorphs(collider);
            for (int index = 0; index < _reuse.PhysicsDefinitions.Count; index++)
            {
                var source = _reuse.PhysicsDefinitions[index];
                if (source.DefinitionIndex != previousIndex) continue;
                var physics = CharacterCompilationSession.Copy(source);
                physics.DefinitionIndex = definitionIndex;
                physics.SourcePartIndices = source.SourcePartIndices.ConvertAll(part => partMap[part]);
                physics.CullingPartIndices = source.CullingPartIndices.ConvertAll(part => partMap[part]);
                if (source.OwningPartIndex >= 0) physics.OwningPartIndex = partMap[source.OwningPartIndex];
                foreach (var collider in physics.Colliders) RemapMorphs(collider);
                int physicsIndex = _catalog.PhysicsDefinitions.Count;
                _catalog.PhysicsDefinitions.Add(physics);
                foreach (int part in physics.SourcePartIndices) _catalog.Parts[part].PhysicsDefinitionIndex = physicsIndex;
            }
            if (foreign) _session.Retain(CharacterCompilationSession.PublishedRoot + "/ForeignShells/" + previous.SourceGuid + ".prefab");
        }

        private void RemapMorphs(PhysicsColliderDefinition collider)
        {
            foreach (var morph in collider.Morphs) morph.MorphIndex = _catalog.FindMorphIndex(_reuse.Morphs[morph.MorphIndex].Name);
        }

        private void CompileDefinition(DefinitionBaseSO definition, BodyDefinitionSO body, MaterialDescriptorCompiler descriptorCompiler, bool isBody)
        {
            int definitionIndex = EnsureDefinitionEntry(definition, isBody);
            if (definition.PrefabTemplate == null)
                return;

            var ownParts = _catalog.Definitions[definitionIndex].PartIndices;
            string identity = definition.Id + " (" + definition.name + ")";
            GameObject contents = PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(definition.PrefabTemplate));
            if (contents == null)
            {
                _session.Fail(identity, "prefab template cannot be loaded: " + AssetDatabase.GetAssetPath(definition.PrefabTemplate));
                return;
            }
            try
            {
                CharacterCompilationSources.Prepare(contents);
                var bodyAsset = _catalog.BodyAssets.FirstOrDefault(b => b.DefinitionId == body.Id);
                if (bodyAsset == null)
                {
                    _session.Fail(identity, "body rig shell missing for " + body.Id);
                    return;
                }
                var foreignRenderers = ForeignRenderers(contents, bodyAsset.BodyController, bodyAsset.BoneNames, isBody);
                var renderers = contents.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(renderer => !foreignRenderers.Contains(renderer)).ToArray();
                var categories = renderers.Select(renderer => (int)CategoryOf(definition)).ToArray();
                var rendererPaths = renderers.Select(renderer => RelativePath(contents.transform, renderer.transform)).ToArray();
                var roles = FaceCaptureCompiler.ResolveRoles(renderers, bodyAsset, isBody, categories, _session, identity,
                    rendererPaths, definition.FaceRoleOverrides);
                for (int index = 0; index < renderers.Length; index++)
                    CompileRenderer(definition, body, bodyAsset, renderers[index], rendererPaths[index], descriptorCompiler, isBody, roles[index]);
                bool foreign = !isBody && (foreignRenderers.Count > 0 || contents.GetComponentsInChildren<Component>(true).Any(IsForeignComponent)
                    || contents.GetComponentsInChildren<Animator>(true).Any(animator => animator.runtimeAnimatorController != null && animator.runtimeAnimatorController != bodyAsset.BodyController)
                    || ownParts.Any(index => _catalog.PartAssets[index].ProtectedByAnimation));
                if (!isBody && ownParts.Count == 0) EmitLogicalPart(definition);
                PhysicsDescriptorCompiler.Compile(definition, contents, _catalog, bodyAsset);
                if (foreign)
                {
                    var shell = CompileForeignShell(definition, contents, foreignRenderers.Select(renderer => RelativePath(contents.transform, renderer.transform)).ToHashSet());
                    foreach (int index in ownParts)
                    {
                        var part = _catalog.PartAssets[index];
                        part.CarriesForeignComponents = true;
                        part.ForeignShellPrefab = shell;
                        _catalog.Parts[index].CarriesForeignComponents = true;
                        EditorUtility.SetDirty(part);
                    }
                }
                if (isBody && body.EyesTemplate != null)
                {
                    var eyes = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(body.EyesTemplate));
                    if (eyes != null)
                        foreach (var renderer in eyes.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        {
                            int first = _catalog.PartAssets.Count;
                            CompileRenderer(definition, body, bodyAsset, renderer, RelativePath(eyes.transform, renderer.transform), descriptorCompiler, true, FaceRole.Eyes);
                            if (_catalog.PartAssets.Count > first)
                                _catalog.Parts[first].FaceRole = (int)FaceRole.Eyes;
                        }
                }
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
        }

        private void CompileRenderer(DefinitionBaseSO definition, BodyDefinitionSO body, CompiledBody bodyAsset, SkinnedMeshRenderer renderer, string rendererRootPath, MaterialDescriptorCompiler descriptorCompiler, bool isBody, FaceRole role)
        {
            Mesh mesh = renderer.sharedMesh;
            string identity = definition.Id + "/" + renderer.name;
            if (mesh == null)
            {
                _session.Fail(identity, "renderer has no mesh");
                return;
            }
            if (!mesh.isReadable)
            {
                _session.Fail(identity, "mesh not readable: " + mesh.name);
                return;
            }

            Transform sourceRoot = renderer.transform.root;
            string partGuid = CharacterLodInputs.Identity(definition, ChildIndexPath(sourceRoot, renderer.transform), mesh);

            var part = ScriptableObject.CreateInstance<CompiledPartSO>();
            part.PartGuid = partGuid;
            part.DefinitionId = definition.Id;
            part.SourceRendererName = renderer.name;
            part.SourceRendererPath = RelativePath(sourceRoot, renderer.transform);
            var mapping = _lodInputs.Resolve(partGuid, mesh);
            bool bodySkin = body.SkinDetailProfile != null && body.skinMaterial != null && renderer.sharedMaterials.Contains(body.skinMaterial)
                && BodySkinGeometryCompiler.IsBodySurface(mesh, renderer.bones);
            int bodySkinUvCode = bodySkin ? BodySkinGeometryCompiler.SelectChannels(mapping.Variants.Select(variant => variant.Mesh)) : 0;
            if (bodySkin && bodySkinUvCode == 0)
                _session.Fail(identity, "body skin needs two unused UV channels among UV1, UV2 and UV3 across all variants");
            using (var counts = mesh.GetBonesPerVertex())
            using (var influences = mesh.GetAllBoneWeights())
            {
                int influence = 0;
                for (int vertex = 0; vertex < counts.Length; vertex++)
                {
                    float sum = 0f;
                    for (int weight = 0; weight < counts[vertex]; weight++)
                    {
                        var value = influences[influence++];
                        if (!float.IsFinite(value.weight)) _session.Fail(identity, "nonfinite skin influence");
                        if (value.weight < 0f) part.UseSourceBounds = true;
                        sum += value.weight;
                    }
                    if (counts[vertex] > 0 && (!float.IsFinite(sum) || Mathf.Abs(sum - 1f) > 1e-4f)) part.UseSourceBounds = true;
                }
            }
            foreach (Vector3 vertex in mesh.vertices)
                if (!float.IsFinite(vertex.x) || !float.IsFinite(vertex.y) || !float.IsFinite(vertex.z)) _session.Fail(identity, "nonfinite source vertex");
            part.SourceToRig = sourceRoot.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            part.BodySkinUvCode = bodySkinUvCode;
            part.SourceBoneNames = renderer.bones.Select(b => b != null ? b.name : null).ToArray();
            part.SourceRootBoneName = renderer.rootBone != null ? renderer.rootBone.name : null;
            part.SourceBoneToRigBone = part.SourceBoneNames.Select(n => bodyAsset.BoneNames.IndexOf(n)).ToArray();
            foreach (var rig in _catalog.BodyAssets)
                part.BodyBoneMaps.Add(new CompiledPartBoneMap { BodyIndex = rig.BodyOrdinal, BoneIndices = part.SourceBoneNames.Select(rig.FindBone).ToArray() });
            var weightedBones = CollectWeightedBoneIndices(mesh);
            for (int b = 0; b < part.SourceBoneToRigBone.Length; b++)
                if (part.SourceBoneToRigBone[b] < 0 && weightedBones.Contains(b))
                    _session.Fail(identity, "missing body bone " + part.SourceBoneNames[b]);
            part.Category = (int)CategoryOf(definition);
            part.IsBodyPart = isBody;
            if (isBody)
                for (int anchor = 0; anchor < bodyAsset.AnchorPaths.Count; anchor++)
                    if (bodyAsset.AnchorPaths[anchor] == renderer.name || part.SourceRendererPath.Split('/').Contains(bodyAsset.AnchorPaths[anchor]))
                        part.BodyCutAnchorIndices.Add(anchor);
            part.AnchorPath = part.SourceRendererPath;
            part.Slot = (int)(definition.ReferenceSlot?.BodySlot ?? Slots.None);
            part.ShadowCastingMode = (int)renderer.shadowCastingMode;
            part.SkinQuality = (int)renderer.quality;
            part.CastShadows = renderer.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off;
            part.ReceiveShadows = renderer.receiveShadows;
            part.LightProbeUsage = (int)renderer.lightProbeUsage;
            part.ReflectionProbeUsage = (int)renderer.reflectionProbeUsage;
            part.UpdateWhenOffscreen = renderer.updateWhenOffscreen;
            var animator = renderer.GetComponentInParent<Animator>() ?? sourceRoot.GetComponentInChildren<Animator>(true);
            part.SourceAnimatorPath = animator != null ? RelativePath(sourceRoot, animator.transform) : null;
            part.RendererAnimationPath = animator != null ? RelativePath(animator.transform, renderer.transform) : null;
            part.AnimatorUsesForeignShell = !isBody;
            part.ProtectedByAnimation = animator != null && animator.runtimeAnimatorController != null
                && animator.runtimeAnimatorController.animationClips.Any(clip => AnimationUtility.GetCurveBindings(clip)
                    .Any(binding => binding.path == RelativePath(animator.transform, renderer.transform) && typeof(Renderer).IsAssignableFrom(binding.type))
                    || AnimationUtility.GetObjectReferenceCurveBindings(clip)
                        .Any(binding => binding.path == RelativePath(animator.transform, renderer.transform) && typeof(Renderer).IsAssignableFrom(binding.type)));

            part.PhysicsDefinitionIndex = -1;

            int partIndex = _catalog.Parts.Count;
            part.PartIndex = partIndex;
            var catalogEntry = new CatalogPartEntry
            {
                PartGuid = partGuid,
                DefinitionId = definition.Id,
                Category = part.Category,
                PartIndex = partIndex,
                RendererIndex = NextRendererIndex(definition.Id),
                SourceRendererName = renderer.name,
                PartAssetIndex = partIndex
            };
            foreach (var input in mapping.Variants)
            {
                var geometry = new CompiledPartGeometry { Key = input.Key, ContentDigest = input.OutputDigest,
                    SourceMesh = input.Mesh, SourceMeshBounds = renderer.localBounds };
                if (bodySkinUvCode != 0) BodySkinGeometryCompiler.Compile(geometry, part.SourceToRig, sourceRoot, renderer.bones, body.SkinDetailProfile.HandBackAxis);
                geometry.SourceMeshBounds.Encapsulate(input.Mesh.bounds);
                using (var influencesPerVertex = input.Mesh.GetBonesPerVertex())
                    for (int submesh = 0; submesh < input.Mesh.subMeshCount; submesh++)
                    {
                        var vertices = input.Mesh.GetIndices(submesh).Distinct().OrderBy(index => index).ToArray();
                        geometry.Submeshes.Add(new CompiledSubmesh { UniqueVertices = vertices,
                            InfluenceCount = influencesPerVertex.Length > 0 ? vertices.Sum(vertex => (int)influencesPerVertex[vertex]) : 0 });
                    }
                CompileChannels(geometry, input.Mesh, identity + "/" + input.Key, body.Id, bodyAsset.BodyOrdinal);
                var extents = new Vector3[input.Mesh.vertexCount];
                foreach (var channel in geometry.Channels)
                {
                    if (channel.IsCapture) continue;
                    var channelExtents = new Vector3[extents.Length];
                    foreach (var frame in channel.Frames)
                        for (int sample = 0; sample < frame.Count; sample++)
                        {
                            var delta = frame.DeltaPositions[sample];
                            channelExtents[frame.Vertices[sample]] = Vector3.Max(channelExtents[frame.Vertices[sample]], new Vector3(Mathf.Abs(delta.x), Mathf.Abs(delta.y), Mathf.Abs(delta.z)));
                        }
                    for (int vertex = 0; vertex < extents.Length; vertex++) extents[vertex] += channelExtents[vertex];
                }
                var positions = input.Mesh.vertices;
                for (int vertex = 0; vertex < positions.Length; vertex++)
                {
                    geometry.SourceMeshBounds.Encapsulate(positions[vertex] - extents[vertex]);
                    geometry.SourceMeshBounds.Encapsulate(positions[vertex] + extents[vertex]);
                }
                part.Variants.Add(geometry);
            }
            part.LevelVariants = mapping.LevelVariants.Select(key => part.Variants.FindIndex(variant => variant.Key == key)).ToArray();
            catalogEntry.LevelVariants = (int[])part.LevelVariants.Clone();
            catalogEntry.MorphNames = part.Variants.SelectMany(variant => variant.Channels).Where(channel => !channel.IsCapture).Select(channel => channel.Name).Distinct().ToList();
            if (role == FaceRole.None && FaceCaptureCompiler.HasCaptureChannels(part.Variants[part.LevelVariants[0]])) role = FaceRole.FaceDetail;
            FaceCaptureCompiler.Compile(part, catalogEntry, renderer, sourceRoot, bodyAsset, isBody, role, _session, identity, EnsureMorph);
            if (catalogEntry.FaceRole == (int)FaceRole.Head) _faces[body.Id] = new FacePart { Part = part, Entry = catalogEntry };
            else if (!isBody) CompileFollowers(definition, part, catalogEntry, identity);
            CompileMaterials(part, catalogEntry, renderer, descriptorCompiler, identity);
            part.ExpressionBearing = part.Variants.Any(variant => variant.Channels.Any(c => c.IsLive && c.HasNonEmptyFrame));
            part.HighestUsedUvSet = DetectHighestUv(mesh);
            part.RecordUvSet = bodySkinUvCode switch { 0 => FindRecordUv(mesh), 3 => 2, _ => 1 };
            part.UniformRecordOnly = part.RecordUvSet < 0 || part.HighestUsedUvSet >= 6
                || Enumerable.Range(0, mesh.subMeshCount).Any(s => mesh.GetTopology(s) != MeshTopology.Triangles);

            catalogEntry.ProtectedByAnimation = part.ProtectedByAnimation;
            catalogEntry.ExpressionBearing = part.ExpressionBearing;
            catalogEntry.UniformRecordOnly = part.UniformRecordOnly;
            catalogEntry.UseSourceBounds = part.UseSourceBounds;
            catalogEntry.CastShadows = part.CastShadows;
            catalogEntry.ReceiveShadows = part.ReceiveShadows;
            catalogEntry.UpdateWhenOffscreen = part.UpdateWhenOffscreen;
            catalogEntry.RecordUvSet = part.RecordUvSet;
            catalogEntry.BodySkinUvCode = part.BodySkinUvCode;
            catalogEntry.ShadowCastingMode = part.ShadowCastingMode;
            catalogEntry.LightProbeUsage = part.LightProbeUsage;
            catalogEntry.ReflectionProbeUsage = part.ReflectionProbeUsage;
            catalogEntry.SkinQuality = part.SkinQuality;
            foreach (var channel in part.Variants.SelectMany(variant => variant.Channels).GroupBy(channel => channel.Name).Select(channels => channels.FirstOrDefault(channel => channel.HasNonEmptyFrame) ?? channels.First()))
                if (!part.ProtectedByAnimation && channel.ChannelClass == (int)MorphChannelClass.Stable && channel.HasNonEmptyFrame)
                    catalogEntry.StableChannels.Add(new CatalogStableChannel { MorphIndex = channel.MorphIndex, Name = channel.Name });

            if (!_knownPartGuids.Add(partGuid))
            {
                _session.Fail(identity, "duplicate part guid " + partGuid);
                return;
            }

            _catalog.Parts.Add(catalogEntry);
            _catalog.PartAssets.Add(part);
            CompiledPartIndices.Add(partIndex);
            PublishCapture(part, catalogEntry);
            PublishSourceMeshes(part);
            foreach (var variant in part.Variants) catalogEntry.OrdinaryVariantKeys.Add(OrdinaryKey(part, variant));
            string partsFolder = _session.CreateStagingFolder("Parts");
            _session.SaveAsset(part, partsFolder + "/" + partGuid.Replace(':', '_').Replace(' ', '_') + ".asset");
            _catalog.PartAssets.SetAddress(partIndex, "QFSCompiled/Parts/" + partGuid.Replace(':', '_').Replace(' ', '_'));

            int definitionIndex = EnsureDefinitionEntry(definition, isBody);
            if (isBody)
            {
                // Body geometry is bound to one skeleton: it can never be worn on another body.
                var entry = _catalog.Definitions[definitionIndex];
                foreach (var other in _bodies)
                    if (other != null && !string.Equals(other.Id, definition.Id, StringComparison.Ordinal)
                        && !entry.IncompatibleWith.Contains(other.Id))
                        entry.IncompatibleWith.Add(other.Id);
            }
            _catalog.Definitions[definitionIndex].PartIndices.Add(partIndex);
            _catalog.Parts[partIndex].DefinitionIndex = definitionIndex;
        }

        private int EnsureDefinitionEntry(DefinitionBaseSO definition, bool isBody)
        {
            for (int i = 0; i < _catalog.Definitions.Count; i++)
            {
                if (string.Equals(_catalog.Definitions[i].DefinitionId, definition.Id, StringComparison.Ordinal))
                    return i;
            }
            string guid = SourceGuid(definition);
            _catalog.Definitions.Add(new CatalogDefinitionEntry
            {
                DefinitionId = definition.Id,
                SourceGuid = guid,
                UnitKey = _unitKeys.TryGetValue(guid, out string key) ? key : null,
                ReferenceAnchorNames = definition.ReferenceSlot?.SlotAnchorNames?.ToList() ?? new List<string>(),
                ReferenceTintMaterialName = definition.ReferenceTintSlot?.MaterialName,
                IgnoreHatAdaptations = definition is AccessoryDefinitionSO hat && hat.IgnoreHatAdaptions,
                TopLevelHairId = definition is HairDefinitionSO hair ? DefinitionsManager.Instance.GetTopLevelHair(hair).Id : null,
                Category = (int)CategoryOf(definition),
                Slot = (int)(definition.ReferenceSlot?.BodySlot ?? Slots.None),
                PhysicsDefinitionIndex = -1,
                SlotsToCut = (definition.SlotsToCut ?? Array.Empty<Slots>()).Select(s => ((int)s).ToString()).ToList(),
                IncompatibleWith = definition.IncompatibleWith.Where(d => d != null).Select(d => d.Id).ToList(),
                AdaptMorphNames = (definition.AdaptWornItems ?? Array.Empty<SlotBlendShape>()).Where(a => a != null && !string.IsNullOrEmpty(a.BlendShapeName)).Select(a => a.BlendShapeName).ToList(),
                AdaptMorphValues = (definition.AdaptWornItems ?? Array.Empty<SlotBlendShape>()).Where(a => a != null && !string.IsNullOrEmpty(a.BlendShapeName)).Select(a => a.Value).ToList(),
                AccessoryType = definition is AccessoryDefinitionSO accessory ? accessory.AccessoryType.ToString() : null,
                BodyExclusions = definition.ExcludeFromBody.Where(b => b != null).Select(b => b.Id).ToList(),
                TintSlots = definition.Slots.SelectMany(slot => slot.SlotTints.Select(tint => new CompiledTintSlot
                {
                    AnchorRendererName = tint.SlotAnchorName, MaterialName = tint.MaterialName,
                    BaseUsed = tint.BaseColorPreset != null, RUsed = tint.RUsed, GUsed = tint.GUsed, BUsed = tint.BUsed,
                    Base = ColorPreset(tint.BaseColorPreset), R = TintPreset(tint.RColorPreset, tint.BaseColorPreset),
                    G = TintPreset(tint.GColorPreset, tint.BaseColorPreset), B = TintPreset(tint.BColorPreset, tint.BaseColorPreset)
                })).ToList()
            });
            return _catalog.Definitions.Count - 1;
        }

        private static string SourceGuid(DefinitionBaseSO definition) => AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(definition));

        private int EnsureMorph(string channelName)
        {
            if (_morphIndexByName.TryGetValue(channelName, out int morphIndex)) return morphIndex;
            _catalog.Morphs.Add(new CatalogMorphEntry
            {
                Name = channelName,
                ChannelClass = (int)MorphSemantics.Classify(channelName),
                ExpressionSlot = ExpressionSlot(channelName)
            });
            morphIndex = _catalog.Morphs.Count - 1;
            _morphIndexByName[channelName] = morphIndex;
            return morphIndex;
        }

        private void CompileChannels(CompiledPartGeometry part, Mesh mesh, string identity, string bodyDefinitionId, int bodyOrdinal)
        {
            int channelCount = mesh.blendShapeCount;
            var deltas = new Vector3[mesh.vertexCount];
            var normals = new Vector3[mesh.vertexCount];
            var tangents = new Vector3[mesh.vertexCount];
            for (int i = 0; i < channelCount; i++)
            {
                string channelName = mesh.GetBlendShapeName(i);
                int frameCount = mesh.GetBlendShapeFrameCount(i);
                var channel = new PartMorphChannel
                {
                    MeshChannelIndex = i,
                    Name = channelName,
                    ChannelClass = (int)MorphSemantics.Classify(channelName),
                    HasNonEmptyFrame = false
                };

                var weights = new List<float>();
                for (int f = 0; f < frameCount; f++)
                {
                    float weight = mesh.GetBlendShapeFrameWeight(i, f);
                    if (!float.IsFinite(weight)) _session.Fail(identity + "/" + channelName + "/frame" + f, "nonfinite frame weight");
                    mesh.GetBlendShapeFrameVertices(i, f, deltas, normals, tangents);
                    for (int vertex = 0; vertex < deltas.Length; vertex++)
                        if (!Finite(deltas[vertex]) || !Finite(normals[vertex]) || !Finite(tangents[vertex]))
                        {
                            _session.Fail(identity + "/" + channelName + "/frame" + f + "/vertex" + vertex, "nonfinite morph delta");
                            break;
                        }
                    var frame = MeshSourceView.ExtractSparse(deltas, normals, tangents);
                    frame.FrameWeight = weight;
                    channel.Frames.Add(frame);
                    weights.Add(weight);
                    if (frame.Count > 0)
                    {
                        channel.HasNonEmptyFrame = true;
                        if (channel.FirstNonEmptyFrame < 0)
                            channel.FirstNonEmptyFrame = f;
                    }
                }

                channel.FrameWeights = weights.ToArray();
                part.Channels.Add(channel);
                channel.MorphIndex = channel.IsCapture ? -1 : EnsureMorph(channelName);
                if (channel.IsCapture)
                {
                    channel.BodyDefinitionId = bodyDefinitionId;
                    channel.BodyOrdinal = bodyOrdinal;
                }
            }
            bool Finite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }

        private static CompiledColorPreset ColorPreset(ColorPresetSO preset) => preset == null ? null : new CompiledColorPreset
        {
            Color = preset.Color, Metallic = preset.Metalic, Smoothness = preset.Smoothness,
            TextureGuid = preset.Texture != null ? TextureKey(preset.Texture) : null,
            TextureName = preset.Texture != null ? preset.Texture.name : null,
            IsDefaultWhite = preset == DefinitionsManager.Instance.GetColorPresetWithColor(Color.white)
        };

        private static CompiledColorPreset TintPreset(ColorPresetSO preset, ColorPresetSO basePreset)
        {
            var result = ColorPreset(preset);
            if (result != null)
            {
                result.TextureGuid = basePreset?.Texture != null ? TextureKey(basePreset.Texture) : null;
                result.TextureName = basePreset?.Texture != null ? basePreset.Texture.name : null;
            }
            return result;
        }

        internal static int ExpressionSlot(string channelName)
        {
            for (int i = 0; i < ExpressionBlendSpace.CornerNames.Length; i++)
            {
                if (channelName == ExpressionBlendSpace.CornerNames[i])
                    return i;
                // Ignores case: the male head and beards name their closed-mouth Sleepy shape EX_Sleepy_MCLosed.
                if (string.Equals(channelName, ExpressionBlendSpace.CornerNames[i] + "_MClosed", StringComparison.OrdinalIgnoreCase))
                    return i + 8;
            }
            return -1;
        }

        private static string TextureKey(Texture texture)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string guid, out long localId);
            return guid + ":" + localId;
        }

        private CompiledPartSO WithCapture(FacePart face, List<CompiledPartSO> owned)
        {
            if (string.IsNullOrEmpty(face.Entry.CaptureAddress)) return face.Part;
            var payload = _payloadByPart.TryGetValue(face.Part.PartGuid, out var published) ? published
                : Resources.Load<CompiledCapturePayloadSO>(face.Entry.CaptureAddress);
            if (payload == null) return face.Part;
            var copy = UnityEngine.Object.Instantiate(face.Part);
            owned.Add(copy);
            for (int index = 0; index < copy.Variants.Count && index < payload.Variants.Count; index++)
            {
                var held = payload.Variants[index];
                if (held.IsEmpty) continue;
                var geometry = copy.Variants[index];
                geometry.Channels.AddRange(held.Channels);
                geometry.CaptureOutputs = held.Outputs;
                geometry.LidInteractions = held.LidInteractions;
            }
            return copy;
        }

        private void PublishCapture(CompiledPartSO part, CatalogPartEntry entry)
        {
            bool bearing = part.Variants.Any(variant => variant.Channels.Any(channel => channel.IsCapture)
                || variant.CaptureOutputs.Count > 0 || variant.LidInteractions.Count > 0);
            if (!bearing) return;
            var payload = ScriptableObject.CreateInstance<CompiledCapturePayloadSO>();
            foreach (var variant in part.Variants) payload.Variants.Add(CompiledCapturePayloadVariant.Take(variant));
            string digest = payload.Digest();
            payload.ContentDigest = digest;
            if (_publishedCapture.Add(digest)) _session.SaveAsset(payload, _session.CreateStagingFolder("Capture") + "/" + digest + ".asset");
            _payloadByPart[part.PartGuid] = payload;
            entry.CaptureAddress = "QFSCompiled/Capture/" + digest;
        }

        private void PublishSourceMeshes(CompiledPartSO part)
        {
            foreach (var variant in part.Variants)
            {
                var source = variant.SourceMesh;
                if (!HasCaptureShapes(source)) continue;
                var stripped = CaptureFreeMesh(source);
                string key = SafeName(part.PartGuid) + "_" + SafeName(variant.Key) + "_" + MeshKey(stripped);
                string name = Hash128.Compute(key).ToString();
                stripped.name = name;
                var container = ScriptableObject.CreateInstance<CharacterLodMeshSO>();
                container.Mesh = stripped;
                _session.SaveContainer(container, stripped, _session.CreateStagingFolder("SourceMeshes") + "/" + name + ".asset");
                variant.SourceMesh = stripped;
            }
        }

        private static string SafeName(string value) => value.Replace(':', '_').Replace(' ', '_');

        internal static bool HasCaptureShapes(Mesh mesh)
        {
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                if (FaceCaptureShapes.IsCaptureChannelName(mesh.GetBlendShapeName(shape))) return true;
            return false;
        }

        internal static Mesh CaptureFreeMesh(Mesh source)
        {
            var mesh = UnityEngine.Object.Instantiate(source);
            mesh.ClearBlendShapes();
            int count = source.vertexCount;
            for (int shape = 0; shape < source.blendShapeCount; shape++)
            {
                string name = source.GetBlendShapeName(shape);
                if (FaceCaptureShapes.IsCaptureChannelName(name)) continue;
                int frames = source.GetBlendShapeFrameCount(shape);
                for (int frame = 0; frame < frames; frame++)
                {
                    var positions = new Vector3[count];
                    var normals = new Vector3[count];
                    var tangents = new Vector3[count];
                    source.GetBlendShapeFrameVertices(shape, frame, positions, normals, tangents);
                    mesh.AddBlendShapeFrame(name, source.GetBlendShapeFrameWeight(shape, frame), positions, normals, tangents);
                }
            }
            return mesh;
        }

        private static string MeshKey(Mesh mesh)
        {
            var hash = new OrdinaryHasher();
            hash.Add(mesh.vertexCount).Add(mesh.vertices).Add(mesh.normals).Add(mesh.tangents)
                .Add(mesh.colors).Add(mesh.bounds.center).Add(mesh.bounds.size).Add(mesh.subMeshCount);
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                hash.Add((int)mesh.GetTopology(submesh)).Add(mesh.GetIndices(submesh));
            var uvs = new List<Vector4>();
            for (int channel = 0; channel < 8; channel++)
            {
                var attribute = (UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + channel);
                hash.Add(mesh.HasVertexAttribute(attribute) ? mesh.GetVertexAttributeDimension(attribute) : 0);
                mesh.GetUVs(channel, uvs);
                hash.Add(uvs.ToArray());
            }
            hash.Add(mesh.bindposes.Length);
            foreach (var pose in mesh.bindposes)
                for (int row = 0; row < 4; row++)
                    for (int column = 0; column < 4; column++)
                        hash.Add(pose[row, column]);
            using (var bones = mesh.GetBonesPerVertex())
            {
                hash.Add(bones.Length);
                foreach (byte count in bones) hash.Add(count);
            }
            using (var weights = mesh.GetAllBoneWeights())
            {
                hash.Add(weights.Length);
                foreach (var weight in weights) hash.Add(weight.boneIndex).Add(weight.weight);
            }
            for (int shape = 0; shape < mesh.blendShapeCount; shape++)
            {
                hash.Add(mesh.GetBlendShapeName(shape));
                int frames = mesh.GetBlendShapeFrameCount(shape);
                hash.Add(frames);
                for (int frame = 0; frame < frames; frame++)
                {
                    hash.Add(mesh.GetBlendShapeFrameWeight(shape, frame));
                    var positions = new Vector3[mesh.vertexCount];
                    var normals = new Vector3[mesh.vertexCount];
                    var tangents = new Vector3[mesh.vertexCount];
                    mesh.GetBlendShapeFrameVertices(shape, frame, positions, normals, tangents);
                    hash.Add(positions).Add(normals).Add(tangents);
                }
            }
            return hash.Value();
        }

        private static string OrdinaryKey(CompiledPartSO part, CompiledPartGeometry geometry)
        {
            var hash = new OrdinaryHasher();
            var mesh = geometry.SourceMesh;
            hash.Add(part.DefinitionId).Add(part.PartGuid).Add(part.SourceRootBoneName);
            foreach (string bone in part.SourceBoneNames) hash.Add(bone);
            foreach (var map in part.BodyBoneMaps) hash.Add(map.BodyIndex).Add(map.BoneIndices);
            for (int row = 0; row < 4; row++)
                for (int column = 0; column < 4; column++)
                    hash.Add(part.SourceToRig[row, column]);
            hash.Add(MeshKey(mesh));
            foreach (var channel in geometry.Channels)
            {
                if (channel.IsCapture) continue;
                hash.Add(channel.Name).Add(channel.ChannelClass).Add(channel.BodyDefinitionId).Add(channel.FrameWeights.Length);
                foreach (float weight in channel.FrameWeights) hash.Add(weight);
                foreach (var frame in channel.Frames)
                    hash.Add(frame.FrameWeight).Add(frame.Count).Add(frame.Vertices)
                        .Add(frame.DeltaPositions).Add(frame.DeltaNormals).Add(frame.DeltaTangents);
            }
            foreach (var submesh in geometry.Submeshes) hash.Add(submesh.UniqueVertices).Add(submesh.InfluenceCount);
            hash.Add(geometry.SourceMeshBounds.center).Add(geometry.SourceMeshBounds.size);
            return hash.Value();
        }

        private sealed class OrdinaryHasher
        {
            private ulong _hash = 14695981039346656037UL;

            public OrdinaryHasher Add(ulong value)
            {
                _hash ^= value;
                _hash *= 1099511628211UL;
                return this;
            }

            public OrdinaryHasher Add(int value) => Add((ulong)(uint)value);

            public OrdinaryHasher Add(bool value) => Add(value ? 1UL : 0UL);

            public OrdinaryHasher Add(float value) => Add((ulong)(uint)BitConverter.SingleToInt32Bits(value));

            public OrdinaryHasher Add(string value)
            {
                if (value == null) return Add(0xffffUL);
                foreach (char character in value) Add((int)character);
                return Add(0xffffUL);
            }

            public OrdinaryHasher Add(Vector3 value) => Add(value.x).Add(value.y).Add(value.z);

            public OrdinaryHasher Add(Vector2[] values)
            {
                if (values == null) return Add(-1);
                Add(values.Length);
                foreach (var value in values) Add(value.x).Add(value.y);
                return this;
            }

            public OrdinaryHasher Add(Vector3[] values)
            {
                if (values == null) return Add(-1);
                Add(values.Length);
                foreach (var value in values) Add(value);
                return this;
            }

            public OrdinaryHasher Add(Vector4[] values)
            {
                if (values == null) return Add(-1);
                Add(values.Length);
                foreach (var value in values) Add(value.x).Add(value.y).Add(value.z).Add(value.w);
                return this;
            }

            public OrdinaryHasher Add(int[] values)
            {
                if (values == null) return Add(-1);
                Add(values.Length);
                foreach (int value in values) Add(value);
                return this;
            }

            public OrdinaryHasher Add(Color[] values)
            {
                if (values == null) return Add(-1);
                Add(values.Length);
                foreach (var value in values) Add(value.r).Add(value.g).Add(value.b).Add(value.a);
                return this;
            }

            public string Value() => _hash.ToString("x16");
        }

        private void CompileFollowers(DefinitionBaseSO definition, CompiledPartSO part, CatalogPartEntry entry, string identity)
        {
            var faces = new List<FaceCaptureFollowers.Face>();
            var copies = new List<CompiledPartSO>();
            try
            {
                foreach (var body in _bodies)
                {
                    if (!definition.IsCompatibleWithBody(body) || !_faces.TryGetValue(body.Id, out var face)) continue;
                    var asset = _catalog.BodyAssets.FirstOrDefault(candidate => candidate.DefinitionId == body.Id);
                    if (asset == null) continue;
                    faces.Add(new FaceCaptureFollowers.Face { Part = WithCapture(face, copies), BodyDefinitionId = body.Id, BodyOrdinal = asset.BodyOrdinal });
                }
                if (faces.Count == 0)
                {
                    if (FaceCaptureFollowers.Deforms(definition, part.Category)) _session.Fail(identity, "follower item has no body face");
                    return;
                }
                string common = faces.Count > 1 ? null : string.Empty;
                foreach (var face in faces) face.Suffix = common ?? "." + face.BodyDefinitionId;
                FaceCaptureFollowers.Compile(definition, part, entry, faces, EnsureMorph,
                    bodyDefinitionId => _session.Fail(identity, "follower item has no face for body " + bodyDefinitionId));
            }
            finally
            {
                foreach (var copy in copies) UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        private void CompileMaterials(CompiledPartSO part, CatalogPartEntry catalogEntry, SkinnedMeshRenderer renderer, MaterialDescriptorCompiler descriptorCompiler, string identity)
        {
            var materials = renderer.sharedMaterials;
            for (int submesh = 0; submesh < materials.Length; submesh++)
            {
                var material = materials[submesh];
                if (material == null)
                {
                    _session.Fail(identity, "submesh " + submesh + " has null material");
                    continue;
                }
                int descriptorIndex = descriptorCompiler.Compile(material, identity + "/mat" + submesh);
                var occurrence = new PartMaterialOccurrence
                {
                    DescriptorIndex = descriptorIndex,
                    SubmeshIndex = submesh,
                    SourceMaterialName = material.name,
                    SourceMaterialGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(material))
                };
                part.Materials.Add(occurrence);
                catalogEntry.Materials.Add(occurrence);
            }
        }

        private void EmitLogicalPart(DefinitionBaseSO definition)
        {
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(definition)) + ":shell";
            var part = ScriptableObject.CreateInstance<CompiledPartSO>();
            part.DefinitionId = definition.Id; part.PartGuid = guid; part.PartIndex = _catalog.Parts.Count;
            part.SourceRendererName = definition.name; part.SourceRendererPath = string.Empty; part.AnchorPath = string.Empty;
            part.SourceToRig = Matrix4x4.identity; part.Slot = (int)(definition.ReferenceSlot?.BodySlot ?? Slots.None);
            part.Category = (int)CategoryOf(definition); part.ShellOnly = true;
            int definitionIndex = _catalog.FindDefinitionIndex(definition.Id);
            _catalog.Parts.Add(new CatalogPartEntry { DefinitionId = definition.Id, DefinitionIndex = definitionIndex, PartGuid = guid, PartIndex = part.PartIndex,
                SourceRendererName = part.SourceRendererName, RendererIndex = NextRendererIndex(definition.Id), PartAssetIndex = part.PartIndex, Category = part.Category });
            _catalog.PartAssets.Add(part);
            CompiledPartIndices.Add(part.PartIndex);
            _catalog.Definitions[definitionIndex].PartIndices.Add(part.PartIndex);
            string name = guid.Replace(':', '_');
            _session.SaveAsset(part, _session.CreateStagingFolder("Parts") + "/" + name + ".asset");
            _catalog.PartAssets.SetAddress(part.PartIndex, "QFSCompiled/Parts/" + name);
        }

        private static int FindRecordUv(Mesh mesh)
        {
            for (int i = 1; i <= 3; i++)
                if (!mesh.HasVertexAttribute((UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + i)))
                    return i;
            return -1;
        }

        private static bool IsForeignComponent(Component component) => component != null && !(component is Transform)
            && !(component is SkinnedMeshRenderer) && !(component is Animator)
            && !(component is DefinitionBuilderBase) && !(component is ColorPresetBuilder)
            && !(component is RigDefinitionBuilder) && !(component is ClothPhysicsSetup) && !(component is ClothColliderSetup)
            && !(component is ColliderBlendShapeAdaptingController)
            && !(component is MonoBehaviour behaviour && behaviour.GetType().Assembly.GetName().Name == "MagicaClothV2");

        private GameObject CompileForeignShell(DefinitionBaseSO definition, GameObject source, HashSet<string> retainedRendererPaths)
        {
            var shell = UnityEngine.Object.Instantiate(source, source.transform, false);
            shell.transform.SetParent(null, false);
            try
            {
                shell.SetActive(false);
                foreach (var renderer in shell.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (!retainedRendererPaths.Contains(RelativePath(shell.transform, renderer.transform))) UnityEngine.Object.DestroyImmediate(renderer);
                foreach (var component in shell.GetComponentsInChildren<MonoBehaviour>(true))
                    if (component is DefinitionBuilderBase || component is ColorPresetBuilder || component is RigDefinitionBuilder || component is ClothPhysicsSetup || component is ClothColliderSetup
                        || component is ColliderBlendShapeAdaptingController
                        || component != null && component.GetType().Assembly.GetName().Name == "MagicaClothV2") UnityEngine.Object.DestroyImmediate(component);
                string path = _session.CreateStagingFolder("ForeignShells") + "/" + AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(definition)) + ".prefab";
                var prefab = _session.SavePrefab(shell, path, out bool saved);
                if (!saved) throw new InvalidOperationException("Cannot save foreign-component shell for " + definition.Id);
                return prefab;
            }
            finally { UnityEngine.Object.DestroyImmediate(shell); }
        }

        private static int DetectHighestUv(Mesh mesh)
        {
            int highest = 0;
            for (int i = 1; i <= 7; i++)
                if (mesh.HasVertexAttribute((UnityEngine.Rendering.VertexAttribute)((int)UnityEngine.Rendering.VertexAttribute.TexCoord0 + i)))
                    highest = i;
            return highest;
        }

        private static HashSet<int> CollectWeightedBoneIndices(Mesh mesh)
        {
            var weighted = new HashSet<int>();
            using var weights = mesh.GetAllBoneWeights();
            for (int i = 0; i < weights.Length; i++)
                if (weights[i].weight > 0f)
                    weighted.Add(weights[i].boneIndex);
            return weighted;
        }

        private static HashSet<SkinnedMeshRenderer> ForeignRenderers(GameObject contents, RuntimeAnimatorController bodyController, List<string> boneNames, bool isBody)
        {
            var foreign = new HashSet<SkinnedMeshRenderer>();
            if (isBody) return foreign;
            foreach (var renderer in contents.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var animator = renderer.GetComponentInParent<Animator>();
                bool knownProgram = renderer.sharedMaterials.Any(material => material != null
                    && (material.shader.name.EndsWith("/Apparel", StringComparison.Ordinal) || material.shader.name.EndsWith("/Eye", StringComparison.Ordinal)));
                if (!knownProgram && (animator != null && animator.runtimeAnimatorController != bodyController
                    || renderer.bones.Any(bone => bone != null && !boneNames.Contains(bone.name)))) foreign.Add(renderer);
            }
            return foreign;
        }


        internal static void VisitSourceRenderers(Action<DefinitionBaseSO, SkinnedMeshRenderer> visit)
        {
            var definitions = AssetDatabase.FindAssets("t:DefinitionBaseSO")
                .Select(guid => AssetDatabase.LoadAssetAtPath<DefinitionBaseSO>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(definition => definition != null).OrderBy(definition => definition.Id, StringComparer.Ordinal).ToList();
            var bodies = definitions.OfType<BodyDefinitionSO>().Where(body => body.PrefabTemplate != null).ToList();
            if (bodies.Count == 0) throw new InvalidOperationException("Stock LOD coverage requires body source definitions.");
            var rigs = new Dictionary<BodyDefinitionSO, SourceRig>();
            foreach (var body in bodies)
            {
                var contents = PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(body.PrefabTemplate));
                try
                {
                    var animator = contents.GetComponentInChildren<Animator>(true);
                    var rig = new SourceRig(animator != null ? animator.runtimeAnimatorController : null,
                        RigShellCompiler.SourceRigBones(contents).Select(bone => bone.name).ToList());
                    rigs.Add(body, rig);
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
            }
            foreach (var definition in definitions)
            {
                if (definition.PrefabTemplate == null) continue;
                var body = definition as BodyDefinitionSO ?? bodies.FirstOrDefault(candidate => definition.IsCompatibleWithBody(candidate)) ?? bodies[0];
                var rig = rigs[body];
                var contents = PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(definition.PrefabTemplate));
                try
                {
                    CharacterCompilationSources.Prepare(contents);
                    var foreign = ForeignRenderers(contents, rig.Controller, rig.Bones, definition is BodyDefinitionSO);
                    foreach (var renderer in contents.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (!foreign.Contains(renderer)) visit(definition, renderer);
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
                if (definition is BodyDefinitionSO sourceBody && sourceBody.EyesTemplate != null)
                {
                    var eyes = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(sourceBody.EyesTemplate));
                    foreach (var renderer in eyes.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        visit(definition, renderer);
                }
            }
        }

        internal static string ChildIndexPath(Transform root, Transform target)
        {
            var segments = new List<int>();
            Transform current = target;
            while (current != null && current != root)
            {
                segments.Add(current.GetSiblingIndex());
                current = current.parent;
            }
            segments.Reverse();
            return string.Join(".", segments);
        }

        private static string RelativePath(Transform root, Transform target)
        {
            var names = new List<string>();
            Transform current = target;
            while (current != null && current != root)
            {
                names.Add(current.name);
                current = current.parent;
            }
            names.Reverse();
            return string.Join("/", names);
        }

        private static PartCategory CategoryOf(DefinitionBaseSO definition)
        {
            switch (definition.ModelType)
            {
                case DefinitionModelType.Body: return PartCategory.Body;
                case DefinitionModelType.Hair: return PartCategory.Hair;
                case DefinitionModelType.Top: return PartCategory.Top;
                case DefinitionModelType.Bottom: return PartCategory.Bottom;
                case DefinitionModelType.Top_Bottom: return PartCategory.TopBottom;
                case DefinitionModelType.Feet: return PartCategory.Feet;
                case DefinitionModelType.Hands: return PartCategory.Hands;
                case DefinitionModelType.Accessory: return PartCategory.Accessory;
                case DefinitionModelType.FacialHair: return PartCategory.FacialHair;
                default: return PartCategory.Accessory;
            }
        }
    }
}
