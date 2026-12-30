using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal static class CharacterCatalogPostprocessor
    {
        private static string CatalogPath => CharacterCompilationSession.CatalogPath;
        private static string GeneratedRoot => CharacterCompilationSession.GeneratedRoot;

        private static double _queuedCompileTime = -1.0;
        private static bool _compiling;
        private static CharacterPipelineKind _pipeline;

        internal static bool HasPendingCompilation => _compiling || _queuedCompileTime >= 0;
        internal static bool CompilationFailed { get; private set; }

        internal static void CompilationCompleted(bool succeeded) => CompilationFailed = !succeeded;

        [InitializeOnLoadMethod]
        private static void Register()
        {
            CharacterCatalogPostprocessorInstance.QueueCompile = QueueCompile;
            _pipeline = CharacterRenderPipeline.Kind;
            UnityEngine.Rendering.RenderPipelineManager.activeRenderPipelineTypeChanged += PipelineChanged;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredEditMode) return;
                PipelineChanged();
            };
            QueueCompile();
        }

        internal static void QueueCompile()
        {
            _queuedCompileTime = EditorApplication.timeSinceStartup;
            EditorApplication.update -= DrainQueuedCompile;
            EditorApplication.update += DrainQueuedCompile;
        }

        private static void PipelineChanged()
        {
            var kind = CharacterRenderPipeline.Kind;
            if (kind == _pipeline || EditorApplication.isPlayingOrWillChangePlaymode) return;
            _pipeline = kind;
            CharacterRuntimeHost.ReleaseForDomainReload();
            ThumbnailStudio.ReleaseShared();
            QueueCompile();
        }

        private static void DrainQueuedCompile()
        {
            if (_compiling)
                return;
            if (_queuedCompileTime < 0.0)
            {
                EditorApplication.update -= DrainQueuedCompile;
                return;
            }
            if (EditorApplication.timeSinceStartup - _queuedCompileTime < 0.5)
                return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            // A character still building (an edit-mode async spawn, for example) would lose its content to the publish:
            // the compile stays queued until it is done.
            if (CharacterRuntimeHost.Exists && CharacterRuntimeHost.Instance.HasWorkInFlight)
                return;

            EditorApplication.update -= DrainQueuedCompile;
            _queuedCompileTime = -1.0;
            _compiling = true;
            try
            {
                CompilationFailed = CharacterCatalogCompiler.CompileOnly() == null;
            }
            catch
            {
                CompilationFailed = true;
                throw;
            }
            finally
            {
                _compiling = false;
            }
        }

        private class CharacterCatalogPostprocessorInstance : AssetPostprocessor
        {
            internal static System.Action QueueCompile;

            private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
            {
                if (QueueCompile == null)
                    return;
                bool affects = false;
                foreach (string path in imported)
                    if (AffectsCatalog(path)) { affects = true; break; }
                if (!affects)
                    foreach (string path in deleted)
                        if (AffectsCatalog(path)) { affects = true; break; }
                if (!affects)
                    foreach (string path in moved)
                        if (AffectsCatalog(path)) { affects = true; break; }
                if (!affects)
                    foreach (string path in movedFrom)
                        if (AffectsCatalog(path)) { affects = true; break; }
                if (!affects)
                    return;
                QueueCompile.Invoke();
            }
        }

        internal static bool AffectsCatalog(string path)
        {
            if (path.StartsWith(GeneratedRoot, System.StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("Assets/QFS Local Generated/", System.StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("Assets/QFS Internal Tools", System.StringComparison.OrdinalIgnoreCase)) return false;
            // Wherever the package sits now: buyers rename or move its folder, and renaming it is itself a
            // change the catalog must follow.
            if (path.StartsWith(PackagePaths.Root, System.StringComparison.OrdinalIgnoreCase)) return true;
            var catalog = AssetDatabase.LoadAssetAtPath<CharacterCatalogSO>(CatalogPath);
            if (catalog != null && catalog.SourceDependencyPaths.Contains(path)) return true;
            var type = AssetDatabase.GetMainAssetTypeAtPath(path);
            return type != null && (typeof(DefinitionBaseSO).IsAssignableFrom(type) || typeof(ColorPresetSO).IsAssignableFrom(type)
                || type == typeof(ArchetypeGeneratorRootSO) || type == typeof(CharacterRecipeSO) || type == typeof(BlendShapeTranslationSO)
                || type == typeof(CharacterLodSourceSO) || type == typeof(BodyCollectionSO) || type == typeof(FaceCollectionSO)
                || type == typeof(ClothingCollectionSO) || type == typeof(ArchetypeSO) || type == typeof(BlendShapeListSO));
        }
    }
}
