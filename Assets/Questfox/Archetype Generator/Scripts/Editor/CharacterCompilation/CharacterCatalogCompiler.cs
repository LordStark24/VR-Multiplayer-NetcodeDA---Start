using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal static class CharacterCatalogCompiler
    {
        public const int SchemaVersion = CharacterCatalogSO.CurrentSchemaVersion;
        public const long SlowCompileWarningMs = 120000;

        internal static Func<IDisposable> SuspendPreviews;

        [MenuItem("Tools/Archetype Generator/Compile Character Catalog")]
        public static void CompileMenu()
        {
            // An edit-mode character still building (an async spawn, for example) would lose its content to the publish:
            // the compile starts once it is done, as the automatic compile does.
            if (!EditorApplication.isPlayingOrWillChangePlaymode && CharacterRuntimeHost.Exists && CharacterRuntimeHost.Instance.HasWorkInFlight)
            {
                Debug.Log("[CharacterCompilation] A character is still building: the catalog compiles as soon as it is done.");
                EditorApplication.CallbackFunction wait = null;
                wait = () =>
                {
                    if (EditorApplication.isCompiling || EditorApplication.isUpdating
                        || (CharacterRuntimeHost.Exists && CharacterRuntimeHost.Instance.HasWorkInFlight)) return;
                    EditorApplication.update -= wait;
                    if (!EditorApplication.isPlayingOrWillChangePlaymode) Compile();
                };
                EditorApplication.update += wait;
                return;
            }
            Compile();
        }

        public static CharacterCatalogSO CompileOnly()
        {
            if (CharacterRenderPipeline.Kind == CharacterPipelineKind.Unsupported) return null;
            if (!EditorApplication.isPlayingOrWillChangePlaymode) RefreshAuthoringReferences();
            CharacterCompilationSession.AdoptOutputsFromDefaultFolder();
            var existing = LoadPublished();
            var inputs = CharacterCatalogInputs.Collect();
            if (IsReusable(existing) && inputs.Matches(existing))
            {
                CharacterCatalogPostprocessor.CompilationCompleted(true);
                return existing;
            }
            if (!Compile(existing, inputs))
                return null;
            return LoadPublished();
        }

        public static bool Compile() => Compile(null, null);

        internal static List<string> CollectSourcePaths() => CharacterCatalogInputs.Collect().DependencyPaths;

        internal static string ComputeSourceDependencyHash(IReadOnlyList<string> paths)
        {
            var builder = new System.Text.StringBuilder();
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            var package = pipeline == null ? null : UnityEditor.PackageManager.PackageInfo.FindForAssembly(pipeline.GetType().Assembly);
            builder.Append(CharacterRenderPipeline.Kind).Append('|').Append(package?.version).Append('\n');
            builder.Append(SchemaVersion).Append('|').Append(Application.unityVersion).Append('|')
                .Append(EditorUserBuildSettings.activeBuildTarget).Append('|').Append(PlayerSettings.colorSpace).Append('|')
                .Append(string.Join(",", PlayerSettings.GetGraphicsAPIs(EditorUserBuildSettings.activeBuildTarget))).Append('\n');
            foreach (string path in paths)
            {
                builder.Append(path).Append('|').Append(AssetDatabase.AssetPathToGUID(path)).Append('|')
                    .Append(AssetDatabase.GetAssetDependencyHash(path)).Append('\n');
            }
            return Hash128.Compute(builder.ToString()).ToString();
        }

        private static CharacterCatalogSO LoadPublished() => AssetDatabase.LoadAssetAtPath<CharacterCatalogSO>(CharacterCompilationSession.CatalogPath);

        // A catalog without its apparel shader is never current: up to 1.1.1 a renamed package folder
        // published one without any error, and every optimized material then fails to bind at spawn.
        private static bool IsReusable(CharacterCatalogSO catalog) =>
            catalog != null && catalog.SchemaVersion == SchemaVersion && catalog.PipelineKind == CharacterRenderPipeline.Kind
            && catalog.OptimizedApparelShader != null && catalog.DirectSkinShader != null;

        public static string ValidateDuplicateIds(out System.Collections.Generic.List<string> duplicates)
        {
            duplicates = new System.Collections.Generic.List<string>();
            var counts = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var guid in AssetDatabase.FindAssets("t:DefinitionBaseSO"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var definition = AssetDatabase.LoadAssetAtPath<QFS.DefinitionBaseSO>(path);
                if (definition == null || string.IsNullOrEmpty(definition.Id))
                    continue;
                counts.TryGetValue(definition.Id, out int count);
                counts[definition.Id] = count + 1;
            }
            foreach (var pair in counts)
            {
                if (pair.Value > 1)
                    duplicates.Add(pair.Key);
            }
            return duplicates.Count == 0
                ? null
                : "duplicate definition ids: " + string.Join(", ", duplicates);
        }

        private static bool Compile(CharacterCatalogSO previous, CharacterCatalogInputs collected)
        {
            CharacterRenderPipeline.RequireSupported();
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[CharacterCompilation] refusing to compile during play mode");
                return false;
            }

            CharacterCompilationSession.AdoptOutputsFromDefaultFolder();
            var session = new CharacterCompilationSession();
            var roots = CompilationRoots.Create();
            string previousShaderPipeline = Shader.globalRenderPipeline;
            try
            {
                RefreshAuthoringReferences();
                if (CaptureShapeImport.RestoreMissing()) collected = null;
                // CI may never render a camera; native validators still need the assigned pipeline's SubShader.
                Shader.globalRenderPipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.renderPipelineShaderTag;
                if (AssetDatabase.IsValidFolder(CharacterCompilationSession.StagingRoot))
                    AssetDatabase.DeleteAsset(CharacterCompilationSession.StagingRoot);

                var total = System.Diagnostics.Stopwatch.StartNew();
                var definitions = CollectDefinitions(session);
                var bodies = CollectBodies(session);
                roots.Hold(definitions);
                roots.Hold(bodies);
                ValidateDuplicateIds(out var duplicateIds);
                foreach (string duplicate in duplicateIds) session.Fail("definitions", "duplicate Id '" + duplicate + "'");
                foreach (var definition in definitions)
                    if (definition.PrefabTemplate != null && definition.ReferenceSlot == null) session.Fail(definition.Id, "visible definition has no reference slot");
                // Without the apparel shader no optimized material can bind, so publishing would leave a
                // catalog that only fails later, at spawn. Stop here instead; importing the shader queues
                // another compile (CharacterCatalogPostprocessor).
                var apparelShader = AssetDatabase.LoadAssetAtPath<Shader>(PackagePaths.PathOf(PackagePaths.ApparelShaderGuid));
                var skinShader = AssetDatabase.LoadAssetAtPath<Shader>(PackagePaths.PathOf(PackagePaths.SkinShaderGuid));
                var thumbnailShader = AssetDatabase.LoadAssetAtPath<Shader>(PackagePaths.PathOf(PackagePaths.ThumbnailShaderGuid));
                if (apparelShader == null)
                    session.Fail("CharacterApparel.shadergraph", "shader not found (GUID " + PackagePaths.ApparelShaderGuid + "); it may be missing or not imported yet");
                if (skinShader == null)
                    session.Fail("CharacterSkin.shadergraph", "shader not found (GUID " + PackagePaths.SkinShaderGuid + "); it may be missing or not imported yet");
                if (thumbnailShader == null)
                    session.Warn("ThumbnailSilhouette.shader", "shader not found (GUID " + PackagePaths.ThumbnailShaderGuid + ")");
                if (session.HasErrors)
                {
                    ReportFailure(session);
                    return false;
                }

                var inputs = collected ?? CharacterCatalogInputs.Collect(definitions, bodies);
                var reuse = IsReusable(previous) && previous.GlobalKey == inputs.GlobalKey ? previous : null;
                var catalog = ScriptableObject.CreateInstance<CharacterCatalogSO>();
                roots.Hold(catalog);
                catalog.SchemaVersion = SchemaVersion;
                catalog.PipelineKind = CharacterRenderPipeline.Kind;
                var translations = AssetDatabase.FindAssets("t:BlendShapeTranslationSO");
                if (translations.Length != 1) throw new InvalidOperationException("Expected exactly one blend-shape translation asset");
                catalog.BlendShapeTranslations = AssetDatabase.LoadAssetAtPath<BlendShapeTranslationSO>(AssetDatabase.GUIDToAssetPath(translations[0]));
                catalog.OptimizedApparelShader = apparelShader;
                catalog.DirectSkinShader = skinShader;
                catalog.ThumbnailSilhouetteShader = thumbnailShader;
                catalog.GlobalKey = inputs.GlobalKey;
                catalog.LinkKey = inputs.LinkKey;
                catalog.SourceDependencyPaths = inputs.DependencyPaths;

                CompileBodies(session, catalog, bodies);
                SkinDetailProfileCompiler.Compile(session, catalog, bodies);
                var descriptorCompiler = new MaterialDescriptorCompiler(session, catalog, bodies);
                var partCompiler = new GeometryPartCompiler(session, catalog, bodies, inputs.UnitKeys, reuse);
                using (session.BatchAssetWrites()) partCompiler.CompileAll(definitions, descriptorCompiler);
                descriptorCompiler.FinalizeMaterials();

                var library = TextureLibraryBuilder.Build(session, catalog, reuse != null);
                catalog.TextureLibrary = library;
                if (catalog.TextureLibrary != null)
                    session.SaveAsset(catalog.TextureLibrary, session.CreateStagingFolder("Pages") + "/TextureLibrary.asset");

                catalog.RecipeRules = CompiledRecipeRulesCompiler.Compile(session, bodies, definitions);
                catalog.BindingHash = ComputeBindingHash(catalog);
                catalog.CatalogHash = ComputeHash(catalog);

                Validate(session, catalog, partCompiler.CompiledPartIndices);
                if (session.HasErrors)
                {
                    ReportFailure(session);
                    return false;
                }

                session.SaveAsset(catalog, CharacterCompilationSession.StagingRoot + "/CharacterCatalog.asset");
                int pageCount = library != null ? library.Pages.Count : 0;
                using (SuspendPreviews?.Invoke()) session.PublishStaging();
                WarnIfSlow(total.ElapsedMilliseconds);
                CharacterCatalogPostprocessor.CompilationCompleted(true);
                CharacterCompilationSources.Published();
                Debug.Log("[CharacterCompilation] published catalog " + catalog.CatalogHash
                    + " bodies=" + catalog.Bodies.Count
                    + " parts=" + catalog.Parts.Count
                    + " materials=" + catalog.Materials.Count
                    + " physics=" + catalog.PhysicsDefinitions.Count
                    + " pages=" + pageCount
                    + " reused=" + partCompiler.ImportedDefinitionCount + "/" + catalog.Definitions.Count
                    + " ms=" + total.ElapsedMilliseconds
                    + (session.Warnings.Count > 0 ? " warnings=" + session.Warnings.Count : string.Empty));
                return true;
            }
            catch (Exception failure)
            {
                session.Fail("compiler", failure.ToString());
                ReportFailure(session);
                return false;
            }
            finally
            {
                Shader.globalRenderPipeline = previousShaderPipeline;
                UnityEngine.Object.DestroyImmediate(roots);
                if (session.HasErrors)
                    session.DiscardStaging();
            }
        }

        internal static void WarnIfSlow(long elapsedMilliseconds)
        {
            if (elapsedMilliseconds > SlowCompileWarningMs)
                Debug.LogWarning("[CharacterCompilation] catalog compilation took " + elapsedMilliseconds
                    + "ms (warning threshold " + SlowCompileWarningMs + "ms); completed and published successfully");
        }

        private static void RefreshAuthoringReferences()
        {
            AssetDatabase.SaveAssets();
            var root = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            if (root != null) root.UpdateReferences();
        }

        private static void ReportFailure(CharacterCompilationSession session)
        {
            CharacterCatalogPostprocessor.CompilationCompleted(false);
            session.DiscardStaging();
            foreach (string error in session.Errors)
                Debug.LogError("[CharacterCompilation] " + error);
            foreach (string warning in session.Warnings)
                Debug.LogWarning("[CharacterCompilation] " + warning);
            Debug.LogError("[CharacterCompilation] FAILED with " + session.Errors.Count + " error(s); previous published catalog (if any) remains authoritative");
        }

        private static List<DefinitionBaseSO> CollectDefinitions(CharacterCompilationSession session)
        {
            var definitions = new List<DefinitionBaseSO>();
            foreach (string guid in AssetDatabase.FindAssets("t:DefinitionBaseSO"))            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var definition = AssetDatabase.LoadAssetAtPath<DefinitionBaseSO>(path);
                if (definition == null)
                    continue;
                if (definition is BodyDefinitionSO)
                    continue;
                definitions.Add(definition);
            }

            definitions.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var duplicate = definitions.GroupBy(d => d.Id).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
                session.Fail("definitions", "duplicate Id '" + duplicate.Key + "'");
            return definitions;
        }

        private static List<BodyDefinitionSO> CollectBodies(CharacterCompilationSession session)
        {
            var bodies = new List<BodyDefinitionSO>();
            foreach (string guid in AssetDatabase.FindAssets("t:BodyDefinitionSO"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var body = AssetDatabase.LoadAssetAtPath<BodyDefinitionSO>(path);
                if (body == null || body.PrefabTemplate == null)
                {
                    session.Fail("body:" + path, "missing PrefabTemplate");
                    continue;
                }
                if (body.SkinDetailProfile != null && (body.skinMaterial == null
                    || !body.PrefabTemplate.GetComponentsInChildren<Renderer>(true).Any(renderer => renderer.sharedMaterials.Contains(body.skinMaterial))))
                {
                    session.Fail("body:" + path, "skin detail profile requires a declared skin material used by the body prefab");
                    continue;
                }
                bodies.Add(body);
            }
            bodies.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.Ordinal));
            if (bodies.Count == 0)
                session.Fail("bodies", "no body definitions with prefabs found");
            return bodies;
        }

        private static void CompileBodies(CharacterCompilationSession session, CharacterCatalogSO catalog, List<BodyDefinitionSO> bodies)
        {
            int bodyOrdinal = 0;
            foreach (var body in bodies)
            {
                var compiled = RigShellCompiler.Compile(session, catalog, body, bodyOrdinal);
                catalog.Bodies.Add(new CatalogBodyEntry
                {
                    DefinitionId = body.Id,
                    BodyOrdinal = bodyOrdinal
                });
                catalog.BodyAssets.Add(compiled);
                string rigFolder = session.CreateStagingFolder("RigShells");
                session.SaveAsset(compiled, rigFolder + "/Body_" + bodyOrdinal + "_" + body.Id.Replace(' ', '_') + ".asset");
                catalog.BodyAssets.SetAddress(bodyOrdinal, "QFSCompiled/RigShells/Body_" + bodyOrdinal + "_" + body.Id.Replace(' ', '_'));
                bodyOrdinal++;
            }
        }

        private static string ComputeHash(CharacterCatalogSO catalog)
        {
            var builder = new System.Text.StringBuilder();
            builder.Append("schema:").Append(SchemaVersion).Append('\n');
            builder.Append(catalog.GlobalKey).Append('\n').Append(catalog.LinkKey).Append('\n');
            foreach (var body in catalog.Bodies)
                builder.Append("body:").Append(body.DefinitionId).Append(':').Append(body.SkinDetailProfileAddress).Append('\n');
            foreach (var definition in catalog.Definitions)
                builder.Append("def:").Append(definition.DefinitionId).Append(':').Append(definition.UnitKey).Append('\n');
            foreach (var part in catalog.Parts)
            {
                builder.Append("part:").Append(part.PartGuid)
                    .Append(':').Append(part.DefinitionId)
                    .Append(':').Append(part.Category)
                    .Append('\n');
            }
            foreach (var material in catalog.Materials)
                builder.Append("mat:").Append(material.ShaderGuid).Append(':').Append(material.SourceMaterialName).Append('\n');
            foreach (var morph in catalog.Morphs)
                builder.Append("morph:").Append(morph.Name).Append(':').Append(morph.ChannelClass).Append('\n');
            foreach (var physics in catalog.PhysicsDefinitions)
                builder.Append("phys:").Append(physics.SourcePartGuid).Append(':').Append(physics.Variance).Append('\n');
            var bytes = System.Text.Encoding.UTF8.GetBytes(builder.ToString());
            using var sha = System.Security.Cryptography.SHA256.Create();
            byte[] hash = sha.ComputeHash(bytes);
            return Convert.ToBase64String(hash)[..16];
        }

        private static string ComputeBindingHash(CharacterCatalogSO catalog)
        {
            var builder = new System.Text.StringBuilder();
            builder.Append("schema:").Append(SchemaVersion).Append('\n');
            builder.Append("pipeline:").Append((int)catalog.PipelineKind).Append('\n');
            builder.Append("lod:").Append(JsonUtility.ToJson(catalog.LodLayout)).Append('\n');
            foreach (var morph in catalog.Morphs)
                builder.Append("morph:").Append(morph.Name).Append(':').Append(morph.ChannelClass).Append(':').Append(morph.ExpressionSlot).Append('\n');
            foreach (var body in catalog.Bodies)
                builder.Append("body:").Append(body.DefinitionId).Append(':').Append(body.BodyOrdinal).Append('\n');
            foreach (var definition in catalog.Definitions)
            {
                builder.Append("def:").Append(definition.DefinitionId).Append(':').Append(definition.Category).Append(':').Append(definition.Slot);
                foreach (int part in definition.PartIndices) builder.Append(":p").Append(part);
                foreach (string body in definition.IncompatibleWith) builder.Append(":x").Append(body);
                foreach (string body in definition.BodyExclusions) builder.Append(":e").Append(body);
                foreach (string slot in definition.SlotsToCut) builder.Append(":c").Append(slot);
                builder.Append('\n');
            }
            foreach (var part in catalog.Parts)
            {
                builder.Append("part:").Append(part.PartIndex).Append(':').Append(part.DefinitionIndex).Append(':').Append(part.PartAssetIndex)
                    .Append(':').Append(part.DefinitionId).Append(':').Append(part.PartGuid).Append(':').Append(part.Category)
                    .Append(':').Append(part.RendererIndex).Append(':').Append(part.PhysicsDefinitionIndex)
                    .Append(':').Append(part.ProtectedByAnimation ? 1 : 0).Append(part.CastShadows ? 1 : 0)
                    .Append(part.ReceiveShadows ? 1 : 0).Append(part.UpdateWhenOffscreen ? 1 : 0)
                    .Append(':').Append(part.RecordUvSet).Append(':').Append(part.BodySkinUvCode)
                    .Append(':').Append(part.ShadowCastingMode).Append(':').Append(part.SkinQuality);
                foreach (int level in part.LevelVariants) builder.Append(":l").Append(level);
                foreach (string name in part.MorphNames) builder.Append(":m").Append(name);
                foreach (var channel in part.StableChannels) builder.Append(":s").Append(channel.Name).Append('=').Append(channel.MorphIndex);
                foreach (var material in part.Materials) builder.Append(":t").Append(material.DescriptorIndex).Append('@').Append(material.SubmeshIndex);
                builder.Append('\n');
            }
            foreach (var material in catalog.Materials)
                builder.Append("mat:").Append(material.ShaderGuid).Append(':').Append(material.SourceMaterialName).Append('\n');
            var bytes = System.Text.Encoding.UTF8.GetBytes(builder.ToString());
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(bytes))[..16];
        }

        private static void Validate(CharacterCompilationSession session, CharacterCatalogSO catalog, IReadOnlyList<int> compiledParts)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var definition in catalog.Definitions)
            {
                if (!ids.Add(definition.DefinitionId))
                    session.Fail("definitions", "duplicate compiled definition id " + definition.DefinitionId);
            }
            foreach (int index in compiledParts)
            {
                var part = catalog.Parts[index];
                var asset = catalog.PartAssets[part.PartAssetIndex];
                if (!asset.ShellOnly && asset.LevelVariants.Length != catalog.LodLayout.Levels.Count)
                    session.Fail("part:" + part.PartGuid, "incomplete LOD coverage");
                foreach (var variant in asset.Variants)
                    if (variant.SourceMesh == null || !variant.SourceMesh.isReadable)
                        session.Fail("part:" + part.PartGuid + "/" + variant.Key, "missing or unreadable geometry");
            }
            if (catalog.TextureLibrary == null)
                session.Fail("textures", "texture library missing");
        }
    }
}
