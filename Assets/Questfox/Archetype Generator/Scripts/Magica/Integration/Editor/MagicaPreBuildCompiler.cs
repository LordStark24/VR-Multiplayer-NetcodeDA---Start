using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MagicaCloth2;
using QFS.CharacterCompilation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace QFS.MagicaPreBuild
{
    internal sealed class MagicaPreBuildBuildGate : IPreprocessBuildWithReport
    {
        public int callbackOrder => -998;

        public void OnPreprocessBuild(BuildReport report)
        {
            var compiled = CharacterContent.LoadCatalog();
            var local = Resources.Load<MagicaPreBuildCatalogSO>("QFSMagica/MagicaPreBuildCatalog");
            if (compiled == null || local == null || !MagicaPreBuildCompiler.IsCurrent(local, compiled))
                throw new BuildFailedException("Automatic Magica preparation is incomplete. Let the editor finish automatic character preparation, then retry the build.");
        }
    }

    [InitializeOnLoad]
    internal static class MagicaPreBuildCompiler
    {
        private const string LocalRoot = "Assets/QFS Local Generated/Magica";
        private const string CatalogPath = LocalRoot + "/Resources/QFSMagica/MagicaPreBuildCatalog.asset";

        private sealed class WorkItem
        {
            public RecipeSnapshot Snapshot;
            public int PhysicsDefinitionIndex;
            public string BodyDefinitionId;
            public string OwningPartGuid;
            public List<string> InputDefinitionIds;
            public string InputKey;
        }
        private static AutomaticBake _automatic;
        // Preparing the templates can make the editor unload unused assets, which frees a staged catalog no field holds yet.
        private static MagicaPreBuildCatalogSO _staged;
        private const string ResumePlayKey = "QFS.MagicaPreBuild.ResumePlay";
        private static bool _pending = true;
        private static bool _draining;
        private static bool _resumePlay;
        private const string StagingRoot = LocalRoot + "/Staging";
        private const string ManifestPath = LocalRoot + "/MagicaCompilationManifest.asset";

        private sealed class AutomaticBake : IDisposable
        {
            private readonly CharacterCatalogSO _compiled;
            private readonly CharacterCompilationSession _session;
            private readonly MagicaPreBuildCatalogSO _local;
            private readonly Queue<WorkItem> _work;
            private bool _advancing;
            private bool _cancelled;
            private bool _finished;
            public readonly string TargetHash;

            public AutomaticBake(MagicaPreBuildCatalogSO published, CharacterCatalogSO compiled)
            {
                _compiled = compiled;
                TargetHash = compiled.CatalogHash;
                _session = BeginStaging(published, out _local);
                try
                {
                    PrepareRuntimeTemplates(_session, _local, compiled);
                    _work = new Queue<WorkItem>(PendingWork(_local, compiled));
                }
                catch { Dispose(); throw; }
            }

            public bool Advance()
            {
                if (_advancing || _finished) return false;
                _advancing = true;
                try
                {
                    if (_work.Count > 0)
                    {
                        Bake(_local, _compiled, _work.Dequeue());
                        return false;
                    }
                    Publish(_session, _local, _compiled);
                    _finished = true;
                    return true;
                }
                finally
                {
                    _advancing = false;
                    if (_cancelled) Dispose();
                }
            }

            public void Dispose()
            {
                _cancelled = true;
                if (_advancing) return;
                if (!_finished) _session.DiscardStaging();
                if (_local != null && !EditorUtility.IsPersistent(_local)) UnityEngine.Object.DestroyImmediate(_local);
                _finished = true;
            }
        }

        static MagicaPreBuildCompiler()
        {
            _resumePlay = SessionState.GetBool(ResumePlayKey, false);
            CharacterCompilationSources.CatalogPublished += ReportStale;
            AssemblyReloadEvents.beforeAssemblyReload += CancelAutomatic;
            EditorApplication.playModeStateChanged += PlayModeChanged;
            EditorApplication.update += DrainAutomatic;
        }

        public static bool IsReady => !CharacterCatalogPostprocessor.HasPendingCompilation
            && !CharacterCatalogPostprocessor.CompilationFailed && !_pending && _automatic == null
            && IsPrepared();

        private static void ReportStale() => _pending = true;

        private static void PlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                _pending = true;
                return;
            }
            if (state != PlayModeStateChange.ExitingEditMode) return;
            if (_resumePlay)
            {
                SetResumePlay(false);
                EditorApplication.isPlaying = false;
                Debug.Log("[MagicaPreBuild] Cancelled deferred Play request.");
                return;
            }
            if (IsReady) return;
            SetResumePlay(true);
            _pending = true;
            EditorApplication.isPlaying = false;
            Debug.Log("[MagicaPreBuild] Preparing character content before Play. Press Play again to cancel the pending request.");
            if (LoadCompiled() == null || CharacterCatalogPostprocessor.CompilationFailed)
                CharacterCatalogPostprocessor.QueueCompile();
        }

        private static void SetResumePlay(bool resume)
        {
            _resumePlay = resume;
            SessionState.SetBool(ResumePlayKey, resume);
        }

        private static void ReconcileAutomatic()
        {
            var compiled = LoadCompiled();
            if (compiled == null)
            {
                CharacterCatalogPostprocessor.QueueCompile();
                _pending = true;
                return;
            }
            var published = LoadCatalog();
            if (published != null && IsCurrent(published, compiled))
            {
                CancelAutomatic();
                return;
            }
            if (_automatic != null && _automatic.TargetHash == compiled.CatalogHash) return;
            CancelAutomatic();
            _automatic = new AutomaticBake(published, compiled);
        }

        internal static bool IsCurrent(MagicaPreBuildCatalogSO local, CharacterCatalogSO compiled)
        {
            if (local.SchemaVersion != MagicaPreBuildCatalogSO.CurrentSchemaVersion || local.RuntimeTemplates.Count != compiled.PhysicsDefinitions.Count) return false;
            foreach (var definition in compiled.PhysicsDefinitions)
                if (local.RuntimeTemplateFor(compiled, definition) == null) return false;
            foreach (var entry in local.Entries)
                if (!IsValid(entry, compiled)) return false;
            return BuildWorkList(compiled).All(item => IsSatisfied(local, item));
        }

        internal static bool IsPrepared()
        {
            if (_automatic != null) return false;
            var compiled = LoadCompiled();
            var published = LoadCatalog();
            return compiled != null && published != null && IsCurrent(published, compiled);
        }

        private static void CancelAutomatic()
        {
            var automatic = _automatic;
            _automatic = null;
            automatic?.Dispose();
        }

        private static CharacterCompilationSession BeginStaging(MagicaPreBuildCatalogSO published, out MagicaPreBuildCatalogSO local)
        {
            var session = new CharacterCompilationSession(LocalRoot, StagingRoot, LocalRoot, ManifestPath, CatalogPath);
            session.DiscardStaging();
            local = published != null && published.SchemaVersion == MagicaPreBuildCatalogSO.CurrentSchemaVersion
                ? UnityEngine.Object.Instantiate(published) : ScriptableObject.CreateInstance<MagicaPreBuildCatalogSO>();
            local.RuntimeTemplates.Clear(); local.SchemaVersion = MagicaPreBuildCatalogSO.CurrentSchemaVersion;
            _staged = local;
            session.SaveAsset(local, session.CreateStagingFolder("Resources/QFSMagica") + "/MagicaPreBuildCatalog.asset");
            return session;
        }

        private static void Publish(CharacterCompilationSession session, MagicaPreBuildCatalogSO local, CharacterCatalogSO compiled)
        {
            local.Entries.RemoveAll(entry => !IsValid(entry, compiled));
            foreach (var entry in local.Entries)
            {
                if (!entry.TemplatePath.StartsWith(StagingRoot + "/", StringComparison.Ordinal))
                {
                    string directory = Path.GetDirectoryName(entry.TemplatePath).Replace('\\', '/');
                    session.RetainedOutputPaths.AddRange(AssetDatabase.GetAllAssetPaths().Where(path => path.StartsWith(directory + "/", StringComparison.Ordinal) && !AssetDatabase.IsValidFolder(path)));
                }
                entry.TemplatePath = entry.TemplatePath.Replace(StagingRoot + "/", LocalRoot + "/");
                entry.SharedDataPath = entry.SharedDataPath.Replace(StagingRoot + "/", LocalRoot + "/");
            }
            EditorUtility.SetDirty(local);
            AssetDatabase.SaveAssetIfDirty(local);
            session.PublishStaging();
        }

        private static void DrainAutomatic()
        {
            if (_draining || EditorApplication.isCompiling || EditorApplication.isUpdating
                || EditorApplication.isPlayingOrWillChangePlaymode || CharacterCatalogPostprocessor.HasPendingCompilation) return;
            if (!_pending && _automatic == null && !_resumePlay) return;
            _draining = true;
            try
            {
                if (CharacterCatalogPostprocessor.CompilationFailed)
                {
                    _pending = false;
                    SetResumePlay(false);
                    return;
                }
                if (_pending)
                {
                    _pending = false;
                    ReconcileAutomatic();
                }
                AdvanceAutomatic();
                if (_resumePlay && IsReady)
                {
                    SetResumePlay(false);
                    EditorApplication.isPlaying = true;
                }
            }
            catch (Exception failure)
            {
                CancelAutomatic();
                _pending = false;
                SetResumePlay(false);
                Debug.LogException(failure);
            }
            finally { _draining = false; }
        }

        private static void AdvanceAutomatic()
        {
            var automatic = _automatic;
            if (automatic != null && automatic.Advance() && ReferenceEquals(_automatic, automatic)) CancelAutomatic();
        }

        internal static void PrepareForBuild()
        {
            if (_draining) throw new InvalidOperationException("A player build cannot interrupt an advancing Magica preparation step");
            _draining = true;
            try
            {
                _pending = false;
                ReconcileAutomatic();
                while (_automatic != null) AdvanceAutomatic();
            }
            catch
            {
                CancelAutomatic();
                SetResumePlay(false);
                throw;
            }
            finally { _draining = false; }
        }

        // Content-addressed by everything the prepared prefab is built from, so a catalog change
        // reuses the published templates of unchanged physics definitions instead of resaving all.
        // The schema version is part of the key: bump it when the preparation below changes.
        private static string RuntimeTemplateKey(PhysicsDefinition definition)
        {
            string sourcePath = AssetDatabase.GetAssetPath(definition.SourcePrefab);
            var hash = new Hash128();
            hash.Append(MagicaPreBuildCatalogSO.CurrentSchemaVersion);
            hash.Append(sourcePath);
            foreach (string dependency in AssetDatabase.GetDependencies(sourcePath, true))
                hash.Append(dependency + "=" + AssetDatabase.GetAssetDependencyHash(dependency));
            hash.Append(definition.ClothPath ?? string.Empty);
            hash.Append(definition.ParametersJson ?? string.Empty);
            hash.Append(definition.SelectionPositions);
            hash.Append(definition.SelectionAttributes);
            hash.Append(definition.SelectionMaxConnectionDistance);
            hash.Append(definition.SelectionUserEdit ? 1 : 0);
            return hash.ToString();
        }

        private static void PrepareRuntimeTemplates(CharacterCompilationSession session, MagicaPreBuildCatalogSO local, CharacterCatalogSO compiled)
        {
            var prepared = new List<MagicaPreBuildCatalogSO.RuntimeEntry>();
            foreach (var definition in compiled.PhysicsDefinitions)
            {
                string name = "/Runtime/" + RuntimeTemplateKey(definition) + ".prefab";
                string path = StagingRoot + name;
                var existing = AssetDatabase.LoadAssetAtPath<GameObject>(LocalRoot + name);
                if (existing != null) session.Retain(LocalRoot + name);
                else existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (existing == null)
                {
                    CharacterCompilationSession.EnsureFolder(StagingRoot + "/Runtime");
                    var contents = PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(definition.SourcePrefab));
                    try
                    {
                        var node = string.IsNullOrEmpty(definition.ClothPath) ? contents.transform : contents.transform.Find(definition.ClothPath);
                        var cloth = node.GetComponent<MagicaCloth>();
                        if (cloth == null) cloth = node.gameObject.AddComponent<MagicaCloth>();
                        JsonUtility.FromJsonOverwrite(definition.ParametersJson, cloth.SerializeData);
                        var hidden = cloth.GetSerializeData2();
                        hidden.initData = new ClothInitSerializeData();
                        hidden.preBuildData.enabled = false;
                        hidden.selectionData = new SelectionData(definition.SelectionPositions.Length);
                        for (int vertex = 0; vertex < definition.SelectionPositions.Length; vertex++)
                        {
                            hidden.selectionData.positions[vertex] = definition.SelectionPositions[vertex];
                            hidden.selectionData.attributes[vertex] = new MagicaCloth2.VertexAttribute(definition.SelectionAttributes[vertex]);
                        }
                        hidden.selectionData.maxConnectionDistance = definition.SelectionMaxConnectionDistance;
                        hidden.selectionData.userEdit = definition.SelectionUserEdit;
                        foreach (var other in contents.GetComponentsInChildren<MagicaCloth>(true)) if (other != cloth) UnityEngine.Object.DestroyImmediate(other);
                        foreach (var collider in contents.GetComponentsInChildren<ColliderComponent>(true)) UnityEngine.Object.DestroyImmediate(collider);
                        foreach (var renderer in contents.GetComponentsInChildren<Renderer>(true)) UnityEngine.Object.DestroyImmediate(renderer);
                        foreach (var animator in contents.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.DestroyImmediate(animator);
                        foreach (var component in contents.GetComponentsInChildren<MonoBehaviour>(true))
                            if (component != cloth && !(component is ClothInitCleaning)) UnityEngine.Object.DestroyImmediate(component);
                        contents.SetActive(false);
                        existing = PrefabUtility.SaveAsPrefabAsset(contents, path, out bool success);
                        if (!success) throw new InvalidOperationException("Cannot publish prepared stock input " + path);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(contents); }
                }
                prepared.Add(new MagicaPreBuildCatalogSO.RuntimeEntry { OwningPartGuid = definition.OwningPartGuid, SourceKey = MagicaPreBuildCatalogSO.SourceKeyOf(compiled, definition),
                    Template = existing, PreparedCloth = (string.IsNullOrEmpty(definition.ClothPath) ? existing.transform : existing.transform.Find(definition.ClothPath)).GetComponent<MagicaCloth>() });
            }
            local.RuntimeTemplates = prepared;
            EditorUtility.SetDirty(local);
            AssetDatabase.SaveAssets();
        }

        public static string BakeTier1(long deadlineMs)
        {
            CancelAutomatic();
            var compiled = LoadCompiled();
            if (compiled == null) throw new InvalidOperationException("Compiled content is required for local PreBuild baking");
            var session = BeginStaging(LoadCatalog(), out var local);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                PrepareRuntimeTemplates(session, local, compiled);
                var work = PendingWork(local, compiled);
                foreach (var item in work)
                {
                    if (watch.ElapsedMilliseconds > deadlineMs) throw new TimeoutException("Local PreBuild deadline exceeded: " + deadlineMs + "ms");
                    Bake(local, compiled, item);
                }
                AssetDatabase.SaveAssets();
                Publish(session, local, compiled);
                return "baked=" + work.Count + " complete";
            }
            catch { session.DiscardStaging(); if (local != null && !EditorUtility.IsPersistent(local)) UnityEngine.Object.DestroyImmediate(local); throw; }
        }

        public static void BakeIfStale() => ReportStale();

        private static List<WorkItem> PendingWork(MagicaPreBuildCatalogSO local, CharacterCatalogSO compiled) =>
            BuildWorkList(compiled).Where(item => !IsSatisfied(local, item)).ToList();

        private static List<WorkItem> BuildWorkList(CharacterCatalogSO compiled)
        {
            var work = new List<WorkItem>();
            for (int body = 0; body < compiled.Bodies.Count; body++)
                for (int index = 0; index < compiled.PhysicsDefinitions.Count; index++)
                {
                    var definition = compiled.PhysicsDefinitions[index];
                    if (definition.MorphVariance != 0) continue;
                    string selectedId = compiled.Definitions[definition.DefinitionIndex].DefinitionId;
                    var pool = compiled.RecipeRules.BodyPools.Find(p => p.BodyDefinitionId == compiled.Bodies[body].DefinitionId);
                    if (pool == null) continue;
                    if (selectedId != pool.BodyDefinitionId && !pool.Slots.Any(slot => slot.Main.Concat(slot.Support).Any(choice => choice.DefinitionId == selectedId))
                        && !pool.Accessories.Any(accessory => accessory.Choices.Any(choice => choice.DefinitionId == selectedId))) continue;
                    var snapshot = CaptureNeutralInput(compiled, body, index);
                    work.Add(CreateWorkItem(compiled, snapshot, index));
                }
            return work;
        }

        private static WorkItem CreateWorkItem(CharacterCatalogSO compiled, RecipeSnapshot snapshot, int physicsIndex)
        {
            var definition = compiled.PhysicsDefinitions[physicsIndex];
            var inputs = InputDefinitionIds(snapshot, definition);
            return new WorkItem
            {
                Snapshot = snapshot,
                PhysicsDefinitionIndex = physicsIndex,
                BodyDefinitionId = snapshot.BodyDefinitionId,
                OwningPartGuid = definition.OwningPartGuid,
                InputDefinitionIds = inputs,
                InputKey = InputKey(compiled, snapshot.BodyDefinitionId, inputs)
            };
        }

        private static List<string> InputDefinitionIds(RecipeSnapshot snapshot, PhysicsDefinition definition) =>
            snapshot.Selections.SelectMany(selection => selection.OptionIds).Append(definition.DefinitionId)
                .Where(id => !string.IsNullOrEmpty(id)).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();

        private static string InputKey(CharacterCatalogSO compiled, string bodyDefinitionId, IEnumerable<string> definitionIds)
        {
            var hash = new Hash128();
            hash.Append(MagicaPreBuildCatalogSO.CurrentSchemaVersion);
            hash.Append(typeof(MagicaCloth).Assembly.GetName().Version.ToString());
            hash.Append(compiled.GlobalKey ?? string.Empty);
            hash.Append(CompilerCodeKey.For("magica", MagicaCode));
            foreach (string id in definitionIds.Prepend(bodyDefinitionId).Distinct().OrderBy(id => id, StringComparer.Ordinal))
            {
                int index = compiled.FindDefinitionIndex(id);
                if (index < 0) return null;
                hash.Append(id);
                hash.Append(compiled.Definitions[index].UnitKey ?? string.Empty);
            }
            return hash.ToString();
        }

        private static IEnumerable<Type> MagicaCode() =>
            typeof(MagicaPreBuildCompiler).Assembly.GetTypes().Where(type => type.Namespace == typeof(MagicaPreBuildCompiler).Namespace);

        private static bool IsValid(MagicaPreBuildCatalogSO.PreBuildEntry entry, CharacterCatalogSO compiled) =>
            !string.IsNullOrEmpty(entry.InputKey) && entry.PhysicsIndexIn(compiled) >= 0
            && entry.InputKey == InputKey(compiled, entry.BodyDefinitionId, entry.InputDefinitionIds);

        private static bool IsSatisfied(MagicaPreBuildCatalogSO local, WorkItem item) =>
            local.Entries.Exists(entry => entry.BodyDefinitionId == item.BodyDefinitionId && entry.OwningPartGuid == item.OwningPartGuid && entry.InputKey == item.InputKey);

        internal static RecipeSnapshot CaptureNeutralInput(CharacterCatalogSO compiled, int bodyIndex, int physicsIndex)
        {
            // (HatHairReaction): the stock cloth is prepared for the stock hair, whatever the switch says.
            using var stock = HatHairReaction.Suspend();
            var physics = compiled.PhysicsDefinitions[physicsIndex];
            var definition = compiled.Definitions[physics.DefinitionIndex];
            var pool = compiled.RecipeRules.BodyPools.Find(body => body.BodyDefinitionId == compiled.Bodies[bodyIndex].DefinitionId);
            var snapshot = new RecipeSnapshot { BodyDefinitionId = pool.BodyDefinitionId, PhysicsMode = (int)CharacterPhysicsMode.Authored, ClothingPhysicsEnabled = true };
            string selectedId = string.IsNullOrEmpty(definition.TopLevelHairId) ? definition.DefinitionId : definition.TopLevelHairId;
            if (selectedId != snapshot.BodyDefinitionId)
                snapshot.Selections.Add(new SnapshotSelection { Slot = definition.Slot,
                    Role = pool.Slots.Any(slot => slot.Support.Any(choice => choice.DefinitionId == selectedId)) ? (int)PartRole.Support : (int)PartRole.Main,
                    OptionIds = new List<string> { selectedId } });
            var resolver = new RecipeResolver(compiled, compiled.TextureLibrary);
            bool SelectsInput(RecipeSnapshot candidate)
            {
                if (!resolver.TryResolve(candidate, CharacterPhysicsMode.Authored, out var resolved, out string error)) throw new InvalidOperationException(error);
                return resolved.PhysicsDefinitionIndices.Contains(physicsIndex)
                    && physics.SourcePartIndices.All(part => resolved.Parts.Any(selected => selected.PartIndex == part));
            }
            if (SelectsInput(snapshot)) return snapshot;
            var hats = pool.Accessories.Find(accessory => accessory.AccessoryType == "Hat");
            if (hats != null)
                foreach (var hat in hats.Choices)
                {
                    if (hat.IsEmptyChoice) continue;
                    var candidate = snapshot.Clone();
                    candidate.Selections.Add(new SnapshotSelection { Role = (int)PartRole.AccessoryItem, AccessoryType = "Hat",
                        Slot = compiled.Definitions[compiled.FindDefinitionIndex(hat.DefinitionId)].Slot, OptionIds = new List<string> { hat.DefinitionId } });
                    if (SelectsInput(candidate)) return candidate;
                }
            throw new InvalidOperationException("No body-compatible neutral selection reaches physics descriptor " + physics.DefinitionId + " on " + pool.BodyDefinitionId);
        }

        [MenuItem("Tools/Archetype Generator/Magica/Scan My Recipes For PreBuild Signatures")]
        public static void ScanRecipes()
        {
            var recipes = AssetDatabase.FindAssets("t:CharacterRecipeSO").Select(guid => AssetDatabase.LoadAssetAtPath<CharacterRecipeSO>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(recipe => !recipe.IsArchetype).ToArray();
            MagicaRecipeSelectionWindow.ShowRecipes(recipes);
        }

        public static void PrewarmRecipes(IEnumerable<CharacterRecipeSO> recipes)
        {
            using var stock = HatHairReaction.Suspend();
            var compiled = CharacterCatalogCompiler.CompileOnly();
            CancelAutomatic();
            var session = BeginStaging(LoadCatalog(), out var local);
            try
            {
                PrepareRuntimeTemplates(session, local, compiled);
                foreach (var recipe in recipes)
                {
                    var snapshot = RecipeSampler.CaptureConcrete(recipe); snapshot.PhysicsMode = (int)CharacterPhysicsMode.Authored; snapshot.ClothingPhysicsEnabled = true;
                    var resolver = new RecipeResolver(compiled, compiled.TextureLibrary);
                    if (!resolver.TryResolve(snapshot, CharacterPhysicsMode.Authored, out var resolved, out string error)) throw new InvalidOperationException(error);
                    foreach (int index in resolved.PhysicsDefinitionIndices)
                    {
                        var item = CreateWorkItem(compiled, snapshot, index);
                        Bake(local, compiled, item);
                    }
                }
                AssetDatabase.SaveAssets();
                Publish(session, local, compiled);
            }
            catch { session.DiscardStaging(); if (local != null && !EditorUtility.IsPersistent(local)) UnityEngine.Object.DestroyImmediate(local); throw; }
        }

        internal static string DescribeRecipeSignatures(CharacterRecipeSO recipe)
        {
            var actor = new GameObject("RecipeSignatureInspection");
            try
            {
                var manager = actor.AddComponent<GeneratorManager>();
                var snapshot = RecipeSampler.CaptureConcrete(recipe); snapshot.ClothingPhysicsEnabled = true;
                manager.ApplySpawnRequest(snapshot, null, CharacterPhysicsMode.Authored, true);
                var assembly = manager.Assembly;
                var request = assembly.CreatePhysicsRequest();
                var catalog = LoadCompiled();
                return string.Join("\n", assembly.Current.PhysicsDefinitionIndices.Select(index => catalog.PhysicsDefinitions[index].DefinitionId + ": " + MagicaInputSignature.Build(request, catalog.PhysicsDefinitions[index])));
            }
            finally { actor.GetComponent<GeneratorManager>().DeleteActiveCharacter(); UnityEngine.Object.DestroyImmediate(actor); }
        }

        private static RenderGroupInstance FindGroupByRendererName(CharacterAssembly assembly, string rendererName)
        {
            var groups = assembly.RenderSet.Groups;
            for (int i = 0; i < groups.Count; i++)
                if (groups[i].Renderer != null && groups[i].Renderer.name == rendererName)
                    return groups[i];
            return null;
        }

        private static string SafeName(string value) => string.Concat(value.Select(character => char.IsLetterOrDigit(character) ? character : '_'));

        private static void Bake(MagicaPreBuildCatalogSO local, CharacterCatalogSO compiled, WorkItem item)
        {
            using var stock = HatHairReaction.Suspend();
            var actor = new GameObject("StockTemplateActor");
            var manager = actor.AddComponent<GeneratorManager>();
            GameObject clone = null;
            GameObject source = null;
            bool batchingWrites = false;
            try
            {
                manager.ApplySpawnRequest(item.Snapshot, null, CharacterPhysicsMode.Authored, immediate: true);
                var assembly = manager.Assembly;
                var definition = compiled.PhysicsDefinitions[item.PhysicsDefinitionIndex];
                var request = assembly.CreatePhysicsRequest();
                var exact = MagicaInputSignature.Build(request, definition);
                string signature = exact.ToString();
                string bodyId = compiled.Bodies[request.BodyIndex].DefinitionId;
                var unchanged = local.FindExact(bodyId, definition.OwningPartGuid, exact);
                if (unchanged != null)
                {
                    unchanged.InputDefinitionIds = item.InputDefinitionIds;
                    unchanged.InputKey = item.InputKey;
                    return;
                }
                // One import pass for the item's folder, meshes, SharedData and the two Refresh
                // calls inside CreatePreBuildData. The prefab save below must run unbatched: it
                // returns null while asset editing is active.
                AssetDatabase.StartAssetEditing();
                batchingWrites = true;
                string folder = StagingRoot + "/Templates/" + SafeName(bodyId) + "_" + Hash128.Compute(definition.OwningPartGuid) + "_" + signature;
                CharacterCompilationSession.EnsureFolder(folder);
                source = PrefabUtility.LoadPrefabContents(AssetDatabase.GUIDToAssetPath(definition.SourcePrefabGuid));
                var sourceClone = UnityEngine.Object.Instantiate(source, actor.transform);
                var target = string.IsNullOrEmpty(definition.ClothPath) ? sourceClone.transform : sourceClone.transform.Find(definition.ClothPath);
                var cloth = target.GetComponent<MagicaCloth>();
                if (cloth == null) cloth = target.gameObject.AddComponent<MagicaCloth>();
                foreach (var other in sourceClone.GetComponentsInChildren<MagicaCloth>(true)) if (other != cloth) UnityEngine.Object.DestroyImmediate(other);
                foreach (var collider in sourceClone.GetComponentsInChildren<ColliderComponent>(true)) UnityEngine.Object.DestroyImmediate(collider);
                var hidden = cloth.GetSerializeData2();
                hidden.initData = new ClothInitSerializeData();
                hidden.preBuildData.enabled = false;
                hidden.preBuildData.buildId = signature;
                hidden.selectionData = new SelectionData(definition.SelectionPositions.Length);
                for (int i = 0; i < definition.SelectionPositions.Length; i++)
                {
                    hidden.selectionData.positions[i] = definition.SelectionPositions[i];
                    hidden.selectionData.attributes[i] = new MagicaCloth2.VertexAttribute(definition.SelectionAttributes[i]);
                }
                hidden.selectionData.maxConnectionDistance = definition.SelectionMaxConnectionDistance;
                hidden.selectionData.userEdit = definition.SelectionUserEdit;
                MagicaCharacterPhysicsBackend.Configure(cloth, request, definition, new List<ColliderComponent>(), compiled);
                MagicaCharacterPhysicsBackend.PositionInput(cloth.transform, request, definition);
                foreach (var renderer in sourceClone.GetComponentsInChildren<Renderer>(true)) UnityEngine.Object.DestroyImmediate(renderer);
                foreach (var animator in sourceClone.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.DestroyImmediate(animator);
                clone = UnityEngine.Object.Instantiate(actor);
                UnityEngine.Object.DestroyImmediate(clone.GetComponent<GeneratorManager>());
                var clonedLod = clone.GetComponent<LODGroup>();
                if (clonedLod != null) UnityEngine.Object.DestroyImmediate(clonedLod);
                var clonedCloth = clone.GetComponentInChildren<MagicaCloth>(true);
                foreach (var node in clone.GetComponentsInChildren<Transform>(true))
                {
                    node.gameObject.hideFlags = HideFlags.None;
                    node.hideFlags = HideFlags.None;
                }
                foreach (var animator in clone.GetComponentsInChildren<Animator>(true)) UnityEngine.Object.DestroyImmediate(animator);
                foreach (var component in clone.GetComponentsInChildren<MonoBehaviour>(true))
                    if (component != clonedCloth && !(component is ClothInitCleaning)) UnityEngine.Object.DestroyImmediate(component);
                foreach (var renderer in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (!clonedCloth.SerializeData.sourceRenderers.Contains(renderer))
                    {
                        UnityEngine.Object.DestroyImmediate(renderer);
                        continue;
                    }
                    var group = FindGroupByRendererName(assembly, renderer.name);
                    if (group.Plan.Kind == SegmentKind.PhysicsOwnedSegment && group.Plan.LevelIndex == 0)
                        renderer.name = compiled.PartAssets[group.Plan.Sources[0].PartIndex].SourceRendererName;
                    string meshPath = folder + "/Mesh_" + renderer.name + ".asset";
                    var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                    if (mesh == null) { mesh = UnityEngine.Object.Instantiate(renderer.sharedMesh); mesh.hideFlags = HideFlags.None; AssetDatabase.CreateAsset(mesh, meshPath); }
                    else EditorUtility.CopySerialized(renderer.sharedMesh, mesh);
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = group.Plan.Sources.Select(s => compiled.Materials[s.DescriptorIndex].SourceMaterial).ToArray();
                }
                string sharedPath = folder + "/SharedData.asset";
                var data = AssetDatabase.LoadAssetAtPath<PreBuildScriptableObject>(sharedPath);
                if (data == null) { data = ScriptableObject.CreateInstance<PreBuildScriptableObject>(); AssetDatabase.CreateAsset(data, sharedPath); }
                clonedCloth.GetSerializeData2().preBuildData.preBuildScriptableObject = data;
                var result = PreBuildDataCreation.CreatePreBuildData(clonedCloth, useNewSaveDialog: false);
                if (result.Result != Define.Result.Success) throw new InvalidOperationException("Stock PreBuild failed: " + result.GetResultString());
                clonedCloth.GetSerializeData2().preBuildData.enabled = true;
                AssetDatabase.SaveAssets();
                batchingWrites = false;
                AssetDatabase.StopAssetEditing();
                clone.SetActive(false);
                string path = folder + "/Template.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(clone, path, out bool success);
                if (!success) throw new InvalidOperationException("Cannot save buyer-local template " + path);
                local.Entries.Add(new MagicaPreBuildCatalogSO.PreBuildEntry
                {
                    BodyDefinitionId = bodyId, OwningPartGuid = definition.OwningPartGuid, InputDefinitionIds = item.InputDefinitionIds, InputKey = item.InputKey,
                    MorphVariance = definition.MorphVariance, SignatureHash = signature, SignatureCanonical = exact.Canonical,
                    Template = prefab, TemplatePath = path, SharedData = data, SharedDataPath = sharedPath, PreparedCloth = prefab.GetComponentInChildren<MagicaCloth>(true),
                    PreparedClothPath = AnimationUtility.CalculateTransformPath(clonedCloth.transform, clone.transform)
                });
            }
            finally
            {
                if (batchingWrites) AssetDatabase.StopAssetEditing();
                if (source != null) PrefabUtility.UnloadPrefabContents(source);
                if (clone != null) UnityEngine.Object.DestroyImmediate(clone);
                manager.DeleteActiveCharacter();
                UnityEngine.Object.DestroyImmediate(actor);
            }
        }

        private static CharacterCatalogSO LoadCompiled() =>
            AssetDatabase.LoadAssetAtPath<CharacterCatalogSO>(CharacterCompilationSession.CatalogPath);

        private static MagicaPreBuildCatalogSO LoadCatalog()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<MagicaPreBuildCatalogSO>(CatalogPath);
            return catalog;
        }
    }
}
