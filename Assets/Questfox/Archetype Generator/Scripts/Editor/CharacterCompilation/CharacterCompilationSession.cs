using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal sealed class CharacterCompilationSession
    {
        // Inside the package folder wherever it sits: a fixed path outside it gives a renamed or moved
        // package a second published catalog in another Resources folder, and Resources.Load picks either.
        public static string GeneratedRoot => PackagePaths.Root + "/Generated";
        public static string StagingRoot => GeneratedRoot + "/Staging";
        public static string PublishedRoot => GeneratedRoot + "/Resources/QFSCompiled";
        public static string RigShellsFolder => PublishedRoot + "/RigShells";
        public static string PartsFolder => PublishedRoot + "/Parts";
        public static string PagesFolder => PublishedRoot + "/Pages";
        public static string CatalogPath => PublishedRoot + "/CharacterCatalog.asset";
        public static string ManifestPath => GeneratedRoot + "/CharacterCompilationManifest.asset";

        /// <summary>Up to 1.1.1 the outputs always went to the default folder, so a project whose package
        /// folder was renamed or moved can hold them there, outside the package. Moves them into the package,
        /// or drops them when the package already has its own; either way they are rebuilt if out of date.</summary>
        public static void AdoptOutputsFromDefaultFolder()
        {
            string stray = PackagePaths.DefaultRoot + "/Generated";
            string own = GeneratedRoot;
            if (own == stray || EditorApplication.isPlayingOrWillChangePlaymode || !AssetDatabase.IsValidFolder(stray)
                || File.Exists(PackagePaths.DefaultRoot + "/Shaders/CharacterApparel.shadergraph")) // a package of its own there
                return;
            if (!File.Exists(stray + "/CharacterCompilationManifest.asset") && !File.Exists(stray + "/Resources/QFSCompiled/CharacterCatalog.asset"))
                return; // not written by this compiler
            if (!AssetDatabase.IsValidFolder(own))
            {
                string error = AssetDatabase.MoveAsset(stray, own);
                if (!string.IsNullOrEmpty(error)) { Debug.LogWarning("[CharacterCompilation] could not move " + stray + " to " + own + ": " + error); return; }
                Debug.Log("[CharacterCompilation] moved the generated character data from " + stray + " into the package folder (" + own + ")");
            }
            else
            {
                if (!AssetDatabase.DeleteAsset(stray)) { Debug.LogWarning("[CharacterCompilation] could not remove the old generated character data in " + stray); return; }
                Debug.Log("[CharacterCompilation] removed old generated character data from " + stray + "; the package keeps its own in " + own);
            }
            // The folders the old compiler created around it, if nothing else is in them.
            foreach (string folder in new[] { PackagePaths.DefaultRoot, Path.GetDirectoryName(PackagePaths.DefaultRoot).Replace('\\', '/') })
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                    AssetDatabase.DeleteAsset(folder);
        }

        private readonly string _ownedRoot;
        private readonly string _stagingRoot;
        private readonly string _publishedRoot;
        private readonly string _manifestPath;
        private readonly string _catalogPath;

        public CharacterCompilationSession()
        {
            _ownedRoot = GeneratedRoot; _stagingRoot = StagingRoot; _publishedRoot = PublishedRoot; _manifestPath = ManifestPath; _catalogPath = CatalogPath;
        }

        internal CharacterCompilationSession(string ownedRoot, string stagingRoot, string publishedRoot, string manifestPath, string catalogPath)
        {
            _ownedRoot = ownedRoot; _stagingRoot = stagingRoot; _publishedRoot = publishedRoot; _manifestPath = manifestPath; _catalogPath = catalogPath;
        }

        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();

        /// <summary>Published outputs this compilation keeps without restaging them (reused
        /// page arrays). They belong in the manifest so publication does not treat them as
        /// obsolete and delete assets the freshly published library still references.</summary>
        public readonly List<string> RetainedOutputPaths = new List<string>();
        private readonly HashSet<string> _retained = new HashSet<string>(StringComparer.Ordinal);

        public bool HasErrors => Errors.Count > 0;

        public void Retain(string publishedPath)
        {
            if (_retained.Add(publishedPath)) RetainedOutputPaths.Add(publishedPath);
        }

        internal bool OwnsPublishedAsset(string path) => path.StartsWith(_publishedRoot + "/", StringComparison.Ordinal);

        public string CreateStagingFolder(string name)
        {
            string path = _stagingRoot + "/" + name;
            EnsureFolder(path);
            return path;
        }

        public static void EnsureFolder(string path)
        {
            // AssetDatabase does not see folders created earlier in an asset-editing batch.
            if (Directory.Exists(path))
                return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            string leaf = Path.GetFileName(path);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        public void Fail(string identity, string reason)
        {
            Errors.Add(identity + ": " + reason);
        }

        public void Warn(string identity, string reason)
        {
            Warnings.Add(identity + ": " + reason);
        }

        public void SaveAsset(UnityEngine.Object asset, string path)
        {
            asset.name = Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(asset, path);
        }

        public void SaveContainer(UnityEngine.Object container, UnityEngine.Object content, string path)
        {
            bool batching = _batchingWrites;
            if (batching) AssetDatabase.StopAssetEditing();
            try
            {
                SaveAsset(container, path);
                AssetDatabase.AddObjectToAsset(content, container);
                UnityEditor.EditorUtility.SetDirty(container);
            }
            finally
            {
                if (batching) AssetDatabase.StartAssetEditing();
            }
        }

        private bool _batchingWrites;

        /// <summary>Defers the imports of staged writes to one pass when the scope ends. Unbatched,
        /// every CreateAsset is its own full refresh, and a compile stages over a thousand assets.
        /// Assets created inside the scope are persistent and loadable immediately.</summary>
        public IDisposable BatchAssetWrites()
        {
            AssetDatabase.StartAssetEditing();
            _batchingWrites = true;
            return new AssetWriteBatch(this);
        }

        public GameObject SavePrefab(GameObject root, string path, out bool saved)
        {
            // SaveAsPrefabAsset writes the file but returns null while asset editing is active.
            if (_batchingWrites) AssetDatabase.StopAssetEditing();
            try { return PrefabUtility.SaveAsPrefabAsset(root, path, out saved); }
            finally { if (_batchingWrites) AssetDatabase.StartAssetEditing(); }
        }

        private sealed class AssetWriteBatch : IDisposable
        {
            private readonly CharacterCompilationSession _session;
            public AssetWriteBatch(CharacterCompilationSession session) { _session = session; }

            public void Dispose()
            {
                _session._batchingWrites = false;
                AssetDatabase.StopAssetEditing();
            }
        }

        private readonly struct AssetMove
        {
            internal readonly string Source;
            internal readonly string Target;

            internal AssetMove(string source, string target)
            {
                Source = source;
                Target = target;
            }
        }

        public void PublishStaging()
        {
            if (HasErrors)
                throw new InvalidOperationException("Cannot publish a failed compilation");
            AssetDatabase.SaveAssets();
            EnsureFolder(_publishedRoot);
            var previous = AssetDatabase.LoadAssetAtPath<CharacterCompilationManifestSO>(_manifestPath);
            var previousPaths = previous != null ? RebasedPaths(previous.Paths)
                : AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith(_publishedRoot + "/", StringComparison.Ordinal)
                    && !p.StartsWith(_stagingRoot + "/", StringComparison.Ordinal) && !AssetDatabase.IsValidFolder(p)).ToArray();
            var paths = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith(_stagingRoot + "/", StringComparison.Ordinal)
                && !AssetDatabase.IsValidFolder(p)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            var manifest = ScriptableObject.CreateInstance<CharacterCompilationManifestSO>();
            manifest.Paths.AddRange(paths.Select(PublishedPath));
            manifest.Paths.AddRange(RetainedOutputPaths);
            manifest.Paths.Add(_manifestPath);
            SaveAsset(manifest, _stagingRoot + "/" + Path.GetFileName(_manifestPath));
            paths = paths.Append(_stagingRoot + "/" + Path.GetFileName(_manifestPath)).ToArray();

            var staged = paths.ToDictionary(p => p, AssetDatabase.LoadMainAssetAtPath);
            var replacements = new Dictionary<UnityEngine.Object, UnityEngine.Object>();
            var nativeContainers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var pair in staged)
            {
                var existing = AssetDatabase.LoadMainAssetAtPath(PublishedPath(pair.Key));
                if (existing != null)
                {
                    replacements.Add(pair.Value, existing);
                    if (pair.Value is GameObject sourcePrefab && existing is GameObject targetPrefab)
                        MapPrefabReferences(sourcePrefab.transform, targetPrefab.transform, replacements);
                    else if (MapSubAssetReferences(pair.Key, PublishedPath(pair.Key), replacements)) nativeContainers.Add(pair.Key);
                }
            }

            // Diff BEFORE any mutation: staged content byte-equal to the published asset means
            // this bake did not change that output — no backup, no write, no reimport, no
            // content churn for the 2+ GiB page library on no-op/incremental runs. Cross-
            // referencing assets (catalog/library/manifest) serialize staging GUIDs and never
            // compare byte-equal, so they always republish; leaf data assets are the big win.
            var toCopy = new List<string>();
            foreach (string source in paths)
                if (replacements.ContainsKey(staged[source]))
                {
                    var existing = replacements[staged[source]];
                    if (existing is GameObject || !FileEquals(source, PublishedPath(source))) toCopy.Add(source);
                }
            var currentPaths = new HashSet<string>(manifest.Paths, StringComparer.Ordinal);
            var toDelete = previousPaths.Where(p => p.StartsWith(_ownedRoot + "/", StringComparison.Ordinal) && !currentPaths.Contains(p)).ToList();

            var backups = new Dictionary<string, string>(StringComparer.Ordinal);
            var created = new List<string>();
            string rollbackRoot = Path.Combine(Path.GetFullPath("Temp"), "QFSPublishRollback", _ownedRoot);
            if (Directory.Exists(rollbackRoot)) Directory.Delete(rollbackRoot, true);
            var originalMetadata = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string published in toCopy.Select(PublishedPath).Concat(toDelete).Distinct())
            {
                if (AssetDatabase.LoadMainAssetAtPath(published) == null) continue;
                string backup = Path.Combine(rollbackRoot, published.Substring(_ownedRoot.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                // Raw file backup outside Assets: AssetDatabase.CopyAsset, or any file under
                // Assets, is imported by the next refresh (one full import pass per asset). The
                // backup exists only for rollback, so it never needs to be part of the asset
                // database, and it is only taken for outputs this bake actually changes or removes.
                File.Copy(published, backup, true);
                File.Copy(published + ".meta", backup + ".meta", true);
                backups.Add(published, backup);
                originalMetadata.Add(published, File.ReadAllText(published + ".meta"));
            }
            // Only staged assets with a published counterpart are replaced, so a staged asset that
            // depends on none of them has nothing to remap: it is neither rewritten nor walked
            // (walking every property of large data assets dominated publication).
            var replacedPaths = new HashSet<string>(staged.Where(pair => replacements.ContainsKey(pair.Value)).Select(pair => pair.Key), StringComparer.Ordinal);
            bool DependsOnReplaced(string path) => AssetDatabase.GetDependencies(path, false).Any(replacedPaths.Contains);
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var pair in staged)
                    if (pair.Value is GameObject && DependsOnReplaced(pair.Key))
                    {
                        var contents = PrefabUtility.LoadPrefabContents(pair.Key);
                        try
                        {
                            foreach (var component in contents.GetComponentsInChildren<Component>(true))
                                if (component != null) ReplaceReferences(component, replacements);
                            PrefabUtility.SaveAsPrefabAsset(contents, pair.Key, out bool success);
                            if (!success) throw new InvalidOperationException("Cannot remap staged prefab " + pair.Key);
                        }
                        finally { PrefabUtility.UnloadPrefabContents(contents); }
                    }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            var moves = new List<AssetMove>();
            try
            {
                bool prefabsPublished = false;
                foreach (string source in paths.OrderByDescending(path => staged[path] is GameObject)
                    .ThenBy(path => PublishedPath(path) == _catalogPath))
                {
                    if (!prefabsPublished && !(staged[source] is GameObject))
                    {
                        foreach (var pair in staged)
                            if (pair.Value is GameObject prefab && replacements.ContainsKey(prefab))
                                MapPrefabReferences(prefab.transform, AssetDatabase.LoadAssetAtPath<GameObject>(PublishedPath(pair.Key)).transform, replacements);
                        foreach (var pair in staged)
                            if (pair.Value is ScriptableObject && (nativeContainers.Contains(pair.Key) || DependsOnReplaced(pair.Key))) ReplaceReferences(pair.Value, replacements);
                        prefabsPublished = true;
                    }
                    if (replacements.TryGetValue(staged[source], out var existing))
                    {
                        if (!toCopy.Contains(source)) continue; // byte-identical, already diffed
                        CopyAssetContents(source, existing);
                    }
                    else
                    {
                        var move = new AssetMove(source, PublishedPath(source));
                        moves.Add(move);
                    }
                }
                // Unbatched, every move and delete is its own full refresh pass over the project.
                // Nothing inside the batch loads the moved or deleted paths.
                // MoveAsset rejects a parent folder created in the same batch, so folders get their own.
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var move in moves) EnsureFolder(Path.GetDirectoryName(move.Target).Replace('\\', '/'));
                }
                finally { AssetDatabase.StopAssetEditing(); }
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var move in moves)
                    {
                        string error = AssetDatabase.MoveAsset(move.Source, move.Target);
                        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(move.Source + " -> " + move.Target + ": " + error);
                        created.Add(move.Target);
                    }
                    foreach (string obsolete in toDelete)
                        if (!AssetDatabase.DeleteAsset(obsolete))
                            throw new InvalidOperationException("Cannot remove obsolete generated artifact " + obsolete);
                }
                finally { AssetDatabase.StopAssetEditing(); }
                AssetDatabase.SaveAssets();
            }
            catch
            {
                foreach (string path in created) AssetDatabase.DeleteAsset(path);
                foreach (var pair in backups)
                {
                    // Rollback is a raw file restore + forced reimport: the backups were never
                    // imported, so both the existing-asset and deleted-file cases restore the
                    // exact original file bytes and metadata.
                    File.Copy(pair.Value, pair.Key, true);
                    File.WriteAllText(pair.Key + ".meta", originalMetadata[pair.Key]);
                    AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate);
                }
                AssetDatabase.SaveAssets();
                if (Directory.Exists(rollbackRoot)) Directory.Delete(rollbackRoot, true);
                throw;
            }
            DiscardStaging();
            if (Directory.Exists(rollbackRoot)) Directory.Delete(rollbackRoot, true);
            RemoveEmptyPublishedFolders();
        }

        // The manifest holds project paths, and the outputs move with the package folder when buyers
        // rename or move it; paths recorded under the old folder are the same outputs here. Unmapped,
        // they read as obsolete files that no longer exist, and removing them fails the publication.
        private string[] RebasedPaths(List<string> recorded)
        {
            string manifestName = "/" + Path.GetFileName(_manifestPath);
            string recordedManifest = recorded.LastOrDefault(p => p.EndsWith(manifestName, StringComparison.Ordinal));
            if (recordedManifest == null || recordedManifest == _manifestPath)
                return recorded.ToArray();
            string from = recordedManifest.Substring(0, recordedManifest.Length - manifestName.Length) + "/";
            string to = _manifestPath.Substring(0, _manifestPath.Length - manifestName.Length) + "/";
            return recorded.Select(p => p.StartsWith(from, StringComparison.Ordinal) ? to + p.Substring(from.Length) : p).ToArray();
        }

        private void RemoveEmptyPublishedFolders()
        {
            var folders = Directory.GetDirectories(_publishedRoot, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length).ToArray();
            if (!folders.Any(path => !Directory.EnumerateFileSystemEntries(path).Any())) return;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string folder in folders)
                    if (!Directory.EnumerateFileSystemEntries(folder).Any() && !AssetDatabase.DeleteAsset(folder.Replace('\\', '/')))
                        Debug.LogWarning("[CharacterCompilation] could not remove empty generated folder " + folder);
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        private static bool FileEquals(string left, string right)
        {
            var a = new FileInfo(left);
            var b = new FileInfo(right);
            if (!a.Exists || !b.Exists || a.Length != b.Length)
                return false;
            // Streamed byte compare (first difference aborts early); hashing both files was
            // itself a full crypto pass over the 2+ GiB library on every publish.
            const int chunk = 64 * 1024;
            var leftBuffer = new byte[chunk];
            var rightBuffer = new byte[chunk];
            using var leftStream = File.OpenRead(left);
            using var rightStream = File.OpenRead(right);
            int read;
            while ((read = leftStream.Read(leftBuffer, 0, chunk)) > 0)
            {
                if (rightStream.Read(rightBuffer, 0, read) != read)
                    return false;
                if (!leftBuffer.AsSpan(0, read).SequenceEqual(rightBuffer.AsSpan(0, read)))
                    return false;
            }
            return true;
        }

        private string PublishedPath(string staged) => staged == _stagingRoot + "/" + Path.GetFileName(_manifestPath)
            ? _manifestPath : _publishedRoot + staged.Substring(_stagingRoot.Length);

        private static bool MapSubAssetReferences(string sourcePath, string targetPath, Dictionary<UnityEngine.Object, UnityEngine.Object> replacements)
        {
            var targets = AssetDatabase.LoadAllAssetsAtPath(targetPath).Where(AssetDatabase.IsSubAsset).ToList();
            bool found = false;
            foreach (var source in AssetDatabase.LoadAllAssetsAtPath(sourcePath))
            {
                if (!AssetDatabase.IsSubAsset(source)) continue;
                int index = targets.FindIndex(target => target.GetType() == source.GetType());
                if (index < 0) throw new InvalidOperationException("A generated sub-asset changed without a new content address: " + sourcePath);
                replacements.Add(source, targets[index]);
                targets.RemoveAt(index);
                found = true;
            }
            if (targets.Count != 0) throw new InvalidOperationException("A generated sub-asset was removed without a new content address: " + sourcePath);
            return found;
        }

        private static void MapPrefabReferences(Transform source, Transform target, Dictionary<UnityEngine.Object, UnityEngine.Object> replacements)
        {
            replacements[source.gameObject] = target.gameObject;
            var sourceComponents = source.GetComponents<Component>();
            var targetComponents = target.GetComponents<Component>();
            var ordinals = new Dictionary<Type, int>();
            foreach (var component in sourceComponents)
            {
                if (component == null) continue;
                Type type = component.GetType();
                ordinals.TryGetValue(type, out int ordinal); ordinals[type] = ordinal + 1;
                int matched = 0;
                foreach (var candidate in targetComponents)
                    if (candidate != null && candidate.GetType() == type && matched++ == ordinal)
                    { replacements[component] = candidate; break; }
            }
            for (int child = 0; child < source.childCount && child < target.childCount; child++)
                if (source.GetChild(child).name == target.GetChild(child).name) MapPrefabReferences(source.GetChild(child), target.GetChild(child), replacements);
        }

        // Serialized element types that cannot hold an object reference. Walking their arrays one
        // element at a time was most of publication time for the multi-megabyte catalog.
        private static readonly HashSet<string> ReferenceFreeElementTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "int", "unsigned int", "float", "double", "bool", "char", "UInt8", "SInt8", "UInt16", "SInt16", "SInt64", "UInt64",
            "string", "Vector2", "Vector3", "Vector4", "Vector2f", "Vector3f", "Vector4f", "Vector2Int", "Vector3Int",
            "Quaternion", "Quaternionf", "Color", "ColorRGBA", "Matrix4x4", "Matrix4x4f", "Rectf", "AABB", "Bounds", "Hash128",
        };

        private static void ReplaceReferences(UnityEngine.Object asset, Dictionary<UnityEngine.Object, UnityEngine.Object> replacements)
        {
            using var serialized = new SerializedObject(asset);
            var property = serialized.GetIterator();
            bool enterChildren = true;
            while (property.Next(enterChildren))
            {
                enterChildren = (property.propertyType == SerializedPropertyType.Generic || property.propertyType == SerializedPropertyType.ManagedReference)
                    && !(property.isArray && ReferenceFreeElementTypes.Contains(property.arrayElementType));
                if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue != null
                    && replacements.TryGetValue(property.objectReferenceValue, out var replacement)) property.objectReferenceValue = replacement;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void CopyAssetContents(string source, UnityEngine.Object destination)
        {
            if (destination is GameObject)
            {
                var contents = PrefabUtility.LoadPrefabContents(source);
                try
                {
                    PrefabUtility.SaveAsPrefabAsset(contents, AssetDatabase.GetAssetPath(destination), out bool success);
                    if (!success) throw new InvalidOperationException("Cannot publish prefab " + AssetDatabase.GetAssetPath(destination));
                }
                finally { PrefabUtility.UnloadPrefabContents(contents); }
            }
            else
            {
                EditorUtility.CopySerialized(AssetDatabase.LoadMainAssetAtPath(source), destination);
                if (destination is CharacterCatalogSO catalog) catalog.InvalidateLoadedAssets();
                EditorUtility.SetDirty(destination);
            }
        }

        public void DiscardStaging()
        {
            if (AssetDatabase.IsValidFolder(_stagingRoot))
                AssetDatabase.DeleteAsset(_stagingRoot);
        }

        public static string PublishedAssetPath(string resourceAddress, string extension) =>
            PublishedRoot + resourceAddress.Substring("QFSCompiled".Length) + extension;

        public static T Copy<T>(T source) => JsonUtility.FromJson<T>(JsonUtility.ToJson(source));
    }
}
