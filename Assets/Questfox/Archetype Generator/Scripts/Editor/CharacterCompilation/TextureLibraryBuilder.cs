using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace QFS.CharacterCompilation
{
    internal static class TextureLibraryBuilder
    {
        private const int TexturePayloadSchema = 12;
        private const int MaxSlicesPerPage = 64;
        private const long SoftPayloadBudgetBytes = 16 * 1024 * 1024;

        private sealed class PagePlan
        {
            public TexturePage Page;
            public TexturePage Kept;
            public List<Texture2D> Sources = new List<Texture2D>();
            public List<PlacedSlice> Placed = new List<PlacedSlice>();
            public int LiveSlices;
        }

        private sealed class PlacedSlice
        {
            public Texture2D Texture;
            public int Slice;
        }

        private sealed class KeptSlice
        {
            public PagePlan Plan;
            public int Slice;
        }

        public static TextureLibrarySO Build(CharacterCompilationSession session, CharacterCatalogSO catalog, bool incremental)
        {
            var library = ScriptableObject.CreateInstance<TextureLibrarySO>();
            var buckets = new Dictionary<string, List<Texture2D>>();
            var textureSources = new Dictionary<Texture2D, string>();
            var sourcesNeededAtRuntime = DirectModeTextures(catalog);

            var publishedPages = new Dictionary<string, TexturePage>(StringComparer.Ordinal);
            var previousByBucket = new Dictionary<string, List<TexturePage>>(StringComparer.Ordinal);
            var publishedLibrary = AssetDatabase.LoadAssetAtPath<TextureLibrarySO>(
                CharacterCompilationSession.PublishedRoot + "/Pages/TextureLibrary.asset");
            if (publishedLibrary != null)
                foreach (var page in publishedLibrary.Pages)
                {
                    if (string.IsNullOrEmpty(page.ContentHash) || string.IsNullOrEmpty(page.ResourceAddress)) continue;
                    if (!publishedPages.ContainsKey(page.ContentHash)) publishedPages.Add(page.ContentHash, page);
                    if (!incremental || string.IsNullOrEmpty(page.BucketKey)) continue;
                    if (!previousByBucket.TryGetValue(page.BucketKey, out var pages)) previousByBucket.Add(page.BucketKey, pages = new List<TexturePage>());
                    pages.Add(page);
                }

            foreach (var descriptor in catalog.Materials)
                Collect(session, buckets, LoadTexture(descriptor.BaseTextureGuid), "base", descriptor);
            foreach (var descriptor in catalog.Materials)
                Collect(session, buckets, LoadTexture(descriptor.MaskTextureGuid), "mask", descriptor);
            foreach (var descriptor in catalog.Materials)
                Collect(session, buckets, LoadTexture(descriptor.NormalTextureGuid), "normal", descriptor);

            foreach (var rootGuid in AssetDatabase.FindAssets("t:ArchetypeGeneratorRootSO"))
            {
                var root = AssetDatabase.LoadAssetAtPath<ArchetypeGeneratorRootSO>(AssetDatabase.GUIDToAssetPath(rootGuid));
                if (root == null || root.SkinColorTextures == null)
                    continue;
                foreach (var entry in root.SkinColorTextures)
                    Collect(session, buckets, KeepSource(entry != null ? entry.Texture as Texture2D : null), "base", null);
            }
            foreach (var guid in AssetDatabase.FindAssets("t:ColorPresetSO"))
            {
                var preset = AssetDatabase.LoadAssetAtPath<ColorPresetSO>(AssetDatabase.GUIDToAssetPath(guid));
                foreach (var texture in preset.Textures) Collect(session, buckets, KeepSource(texture as Texture2D), "base", null);
            }
            foreach (string guid in AssetDatabase.FindAssets("t:CharacterRecipeSO"))
            {
                var recipe = AssetDatabase.LoadAssetAtPath<CharacterRecipeSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var serialized = new SerializedObject(recipe);
                var property = serialized.GetIterator();
                while (property.Next(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue is Texture2D texture)
                        Collect(session, buckets, KeepSource(texture), "base", null);
            }

            var plans = new List<PagePlan>();
            var aliases = new Dictionary<Texture2D, List<Texture2D>>();
            foreach (var pair in buckets.OrderBy(b => b.Key, StringComparer.Ordinal))
            {
                string[] parts = pair.Key.Split('|');
                string role = parts[0];
                var format = (GraphicsFormat)int.Parse(parts[1]);
                int width = int.Parse(parts[2]);
                int height = int.Parse(parts[3]);
                int mips = int.Parse(parts[4]);
                var filter = (FilterMode)int.Parse(parts[5]);
                var wrap = (TextureWrapMode)int.Parse(parts[6]);

                var all = pair.Value
                    .OrderBy(t => { AssetDatabase.TryGetGUIDAndLocalFileIdentifier(t, out string guid, out long localId); return guid; }, StringComparer.Ordinal)
                    .ThenBy(t => { AssetDatabase.TryGetGUIDAndLocalFileIdentifier(t, out string guid, out long localId); return localId; })
                    .ToList();

                var kept = previousByBucket.TryGetValue(pair.Key, out var previousPages) ? KeepPages(previousPages, all) : new List<PagePlan>();
                var placed = new HashSet<Texture2D>(kept.SelectMany(plan => plan.Placed.Select(item => item.Texture)));
                if (kept.Count > 0 && kept[kept.Count - 1].LiveSlices < MaxSlicesPerPage / 4 && all.Any(texture => !placed.Contains(texture)))
                {
                    foreach (var item in kept[kept.Count - 1].Placed) placed.Remove(item.Texture);
                    kept.RemoveAt(kept.Count - 1);
                }
                var keptSlices = new Dictionary<string, KeptSlice>(StringComparer.Ordinal);
                foreach (var plan in kept)
                    foreach (var item in plan.Placed) keptSlices.TryAdd(ContentKey(item.Texture), new KeptSlice { Plan = plan, Slice = item.Slice });
                var fresh = new List<Texture2D>();
                foreach (var texture in all)
                {
                    if (placed.Contains(texture)) continue;
                    if (keptSlices.TryGetValue(ContentKey(texture), out var target)) target.Plan.Placed.Add(new PlacedSlice { Texture = texture, Slice = target.Slice });
                    else fresh.Add(texture);
                }
                plans.AddRange(kept);

                // Many male/female items are separate imports of byte-identical art; they share one
                // slice and the duplicates resolve to it through alias entries.
                var ordered = new List<Texture2D>();
                foreach (var group in fresh.GroupBy(ContentKey))
                {
                    ordered.Add(group.First());
                    aliases[group.First()] = group.Skip(1).ToList();
                }

                int sliceStart = 0;
                while (sliceStart < ordered.Count)
                {
                    int sliceCount = Mathf.Min(Mathf.Min(MaxSlicesPerPage, SystemInfo.maxTextureArraySlices), ordered.Count - sliceStart);
                    long payload = EstimatePayload(ordered[sliceStart], sliceCount);
                    while (payload > SoftPayloadBudgetBytes && sliceCount > 1)
                    {
                        sliceCount = Mathf.Max(1, sliceCount / 2);
                        payload = EstimatePayload(ordered[sliceStart], sliceCount);
                    }

                    var page = new TexturePage
                    {
                        Role = role,
                        Width = width,
                        Height = height,
                        MipCount = mips,
                        Format = (int)format,
                        FilterMode = filter,
                        WrapMode = wrap,
                        WrapModeU = ordered[sliceStart].wrapModeU,
                        WrapModeV = ordered[sliceStart].wrapModeV,
                        WrapModeW = ordered[sliceStart].wrapModeW,
                        Aniso = ordered[sliceStart].anisoLevel,
                        MipBias = ordered[sliceStart].mipMapBias,
                        GraphicsFormat = format.ToString(),
                        PayloadBytes = payload,
                        BucketKey = pair.Key,
                        SliceCount = sliceCount
                    };

                    page.ContentHash = PageIdentity(role, width, height, mips, (int)format,
                        Enumerable.Range(sliceStart, sliceCount).Select(i => SourceIdentity(ordered[i]) + ":" + pair.Key).ToList());
                    plans.Add(new PagePlan { Page = page, Sources = ordered.GetRange(sliceStart, sliceCount) });
                    sliceStart += sliceCount;
                }
            }

            using var payloads = new TexturePayloadStaging();
            var requiredPayloads = new HashSet<Texture2D>();
            foreach (var plan in plans)
                if (plan.Kept == null && !publishedPages.ContainsKey(plan.Page.ContentHash))
                    foreach (var source in plan.Sources) requiredPayloads.Add(source);
            payloads.Prepare(requiredPayloads);
            using var writes = session.BatchAssetWrites();
            int pageOrdinal = 0;
            foreach (var plan in plans)
            {
                var page = plan.Kept != null ? RetainPage(session, plan.Kept) : plan.Page;
                page.PageId = pageOrdinal++;
                if (plan.Kept != null)
                {
                    foreach (var item in plan.Placed) AddEntry(page, item.Texture, item.Slice);
                    library.Pages.Add(page);
                    continue;
                }
                if (publishedPages.TryGetValue(page.ContentHash, out var reused))
                {
                    page.ResourceAddress = reused.ResourceAddress;
                    session.Retain(CharacterCompilationSession.PublishedAssetPath(reused.ResourceAddress, ".asset"));
                }
                else
                {
                    var array = CreatePageArray(page.Width, page.Height, plan.Sources.Count, (GraphicsFormat)page.Format, page.MipCount);
                    array.filterMode = page.FilterMode;
                    array.wrapModeU = page.WrapModeU;
                    array.wrapModeV = page.WrapModeV;
                    array.wrapModeW = page.WrapModeW;
                    array.anisoLevel = page.Aniso;
                    array.mipMapBias = page.MipBias;
                    // Content-addressed name: a changed page always publishes to a new path. In-place
                    // publication cannot rewrite a sub-asset Texture2DArray, so reusing a name for
                    // new content leaves the previous pixels behind.
                    array.name = "QFSPage_" + page.Role + "_" + Hash128.Compute(page.ContentHash);
                    for (int slice = 0; slice < plan.Sources.Count; slice++) payloads.Copy(plan.Sources[slice], array, slice);
                    // Submit before Unity's D3D12 scratch allocator can reclaim buffers still
                    // referenced by an unsubmitted upload command list.
                    array.Apply(false, true);
                    GL.Flush();
                    var container = ScriptableObject.CreateInstance<CompiledTexturePageSO>();
                    session.SaveAsset(container, session.CreateStagingFolder("TexturePages") + "/" + array.name + ".asset");
                    AssetDatabase.AddObjectToAsset(array, container);
                    container.Array = array;
                    EditorUtility.SetDirty(container);
                    page.Array = array;
                    page.ResourceAddress = "QFSCompiled/TexturePages/" + array.name;
                }
                for (int slice = 0; slice < plan.Sources.Count; slice++) AddEntry(page, plan.Sources[slice], slice);
                for (int slice = 0; slice < plan.Sources.Count; slice++)
                    foreach (var alias in aliases[plan.Sources[slice]]) AddEntry(page, alias, slice);
                library.Pages.Add(page);
            }

            BuildPlaceholders(session, library, ref pageOrdinal);
            AssignAddresses(catalog, library);
            foreach (string guid in AssetDatabase.FindAssets("t:ArchetypeGeneratorRootSO"))
            {
                var root = AssetDatabase.LoadAssetAtPath<ArchetypeGeneratorRootSO>(AssetDatabase.GUIDToAssetPath(guid));
                foreach (var entry in root.SkinColorTextures)
                    if (entry != null && entry.Texture != null)
                    {
                        if (!library.TryFindAddress(entry.Texture, out var address)) throw new InvalidOperationException("Uncompiled registered texture " + entry.Id);
                        library.RegisteredTextures.Add(new CompiledRegisteredTexture { Id = entry.Id, Address = address });
                    }
            }
            return library;

            Texture2D KeepSource(Texture2D texture)
            {
                if (texture != null) sourcesNeededAtRuntime.Add(texture);
                return texture;
            }

            void AddEntry(TexturePage page, Texture2D source, int slice)
            {
                string guid = TextureIdentity(source);
                page.SliceToSourceGuid[guid] = slice;
                page.Entries.Add(new TexturePageEntry { Guid = guid, Name = source.name, Slice = slice, Source = source,
                    ResourceAddress = SaveTextureSource(source), SourceIdentity = SourceIdentity(source) });
            }

            string SaveTextureSource(Texture2D source)
            {
                if (!sourcesNeededAtRuntime.Contains(source)) return null;
                if (textureSources.TryGetValue(source, out string address)) return address;
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId);
                string name = guid + "_" + localId;
                string published = CharacterCompilationSession.PublishedRoot + "/Textures/" + name + ".asset";
                var existing = AssetDatabase.LoadAssetAtPath<CompiledTextureSO>(published);
                if (existing != null && existing.Texture == source)
                    session.Retain(published);
                else
                {
                    var reference = ScriptableObject.CreateInstance<CompiledTextureSO>();
                    reference.Texture = source;
                    session.SaveAsset(reference, session.CreateStagingFolder("Textures") + "/" + name + ".asset");
                }
                address = "QFSCompiled/Textures/" + name;
                textureSources.Add(source, address);
                return address;
            }
        }

        private static HashSet<Texture2D> DirectModeTextures(CharacterCatalogSO catalog)
        {
            var directDescriptors = new HashSet<int>();
            for (int i = 0; i < catalog.Materials.Count; i++)
                if (catalog.Materials[i].ProgramKind != MaterialProgram.ApparelOptimized || catalog.Materials[i].IsBodyMaterial) directDescriptors.Add(i);

            var directParts = new HashSet<int>();
            foreach (var physics in catalog.PhysicsDefinitions)
                foreach (int partIndex in physics.SourcePartIndices) directParts.Add(partIndex);
            for (int i = 0; i < catalog.Parts.Count; i++)
                if (catalog.Parts[i].ProtectedByAnimation) directParts.Add(i);
            foreach (int partIndex in directParts)
                foreach (var occurrence in catalog.Parts[partIndex].Materials) directDescriptors.Add(occurrence.DescriptorIndex);

            var textures = new HashSet<Texture2D>();
            foreach (int index in directDescriptors)
            {
                var descriptor = catalog.Materials[index];
                var textureGuids = new[] { descriptor.BaseTextureGuid, descriptor.MaskTextureGuid, descriptor.NormalTextureGuid };
                foreach (string guid in textureGuids)
                {
                    var texture = LoadTexture(guid);
                    if (texture != null) textures.Add(texture);
                }
            }
            return textures;
        }

        private static List<PagePlan> KeepPages(List<TexturePage> previousPages, List<Texture2D> needed)
        {
            var byIdentity = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
            foreach (var texture in needed) byIdentity[TextureIdentity(texture)] = texture;
            var placed = new HashSet<Texture2D>();
            var kept = new List<PagePlan>();
            foreach (var page in previousPages)
            {
                var live = new List<PlacedSlice>();
                bool changed = false;
                foreach (var entry in page.Entries)
                {
                    if (!byIdentity.TryGetValue(entry.Guid, out var texture)) continue;
                    if (entry.SourceIdentity != SourceIdentity(texture)) { changed = true; break; }
                    if (placed.Add(texture)) live.Add(new PlacedSlice { Texture = texture, Slice = entry.Slice });
                }
                int liveSlices = live.Select(item => item.Slice).Distinct().Count();
                if (changed || liveSlices == 0 || liveSlices * 4 < page.SliceCount)
                {
                    foreach (var item in live) placed.Remove(item.Texture);
                    continue;
                }
                kept.Add(new PagePlan { Kept = page, Placed = live, LiveSlices = liveSlices });
            }
            return kept;
        }

        private static TexturePage RetainPage(CharacterCompilationSession session, TexturePage previous)
        {
            session.Retain(CharacterCompilationSession.PublishedAssetPath(previous.ResourceAddress, ".asset"));
            return new TexturePage
            {
                Role = previous.Role,
                ResourceAddress = previous.ResourceAddress,
                Width = previous.Width,
                Height = previous.Height,
                Format = previous.Format,
                GraphicsFormat = previous.GraphicsFormat,
                MipCount = previous.MipCount,
                FilterMode = previous.FilterMode,
                WrapMode = previous.WrapMode,
                WrapModeU = previous.WrapModeU,
                WrapModeV = previous.WrapModeV,
                WrapModeW = previous.WrapModeW,
                Aniso = previous.Aniso,
                MipBias = previous.MipBias,
                PayloadBytes = previous.PayloadBytes,
                ContentHash = previous.ContentHash,
                BucketKey = previous.BucketKey,
                SliceCount = previous.SliceCount
            };
        }

        private static string ContentKey(Texture2D texture) => texture.imageContentsHash.isValid ? texture.imageContentsHash.ToString() : TextureIdentity(texture);

        private static string SourceIdentity(Texture2D texture) => TextureIdentity(texture) + ":" + AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(texture));

        private static string PageIdentity(string role, int width, int height, int mips, int format, List<string> guids) =>
            TexturePayloadSchema + "|" + role + "|" + width + "|" + height + "|" + mips + "|" + format + "|" + string.Join(",", guids);

        private static string TextureIdentity(Texture2D texture)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string guid, out long localId);
            return guid + ":" + localId;
        }

        internal static Texture2D LoadTexture(string guid)
        {
            if (string.IsNullOrEmpty(guid))
                return null;
            var identity = guid.Split(':');
            string path = AssetDatabase.GUIDToAssetPath(identity[0]);
            if (identity.Length == 1) return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            long expected = long.Parse(identity[1], System.Globalization.CultureInfo.InvariantCulture);
            foreach (var texture in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture2D>())
            {
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string sourceGuid, out long localId);
                if (localId == expected) return texture;
            }
            throw new InvalidOperationException("Texture subasset missing: " + guid);
        }

        private static void Collect(CharacterCompilationSession session, Dictionary<string, List<Texture2D>> buckets, Texture2D texture, string role, MaterialDescriptor descriptor)
        {
            if (texture == null)
                return;
            string key = role + "|" + (int)texture.graphicsFormat + "|" + texture.width + "|" + texture.height + "|" + texture.mipmapCount + "|" + (int)texture.filterMode + "|" + (int)texture.wrapMode
                + "|" + (int)texture.wrapModeU + "|" + (int)texture.wrapModeV + "|" + (int)texture.wrapModeW + "|" + texture.anisoLevel
                + "|" + texture.mipMapBias.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            if (!buckets.TryGetValue(key, out var list))
            {
                list = new List<Texture2D>();
                buckets[key] = list;
            }
            if (!list.Contains(texture))
                list.Add(texture);
        }

        private static void BuildPlaceholders(CharacterCompilationSession session, TextureLibrarySO library, ref int pageOrdinal)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var page in library.Pages)
            {
                seen.Add(page.Role + "|" + page.Format);
            }
            foreach (var page in library.Pages.ToList())
            {
                string key = page.Role + "|" + page.Format;
                if (!seen.Add(key + "|placeholder"))
                    continue;
                var format = (GraphicsFormat)page.Format;
                int width = (int)GraphicsFormatUtility.GetBlockWidth(format);
                int height = (int)GraphicsFormatUtility.GetBlockHeight(format);
                bool builtinNormal = page.Role == "normal" && !GraphicsFormatUtility.IsCompressedFormat(format)
                    && format == Texture2D.normalTexture.graphicsFormat;
                if (builtinNormal) { width = Texture2D.normalTexture.width; height = Texture2D.normalTexture.height; }
                var placeholderArray = CreatePageArray(width, height, 1, format, 1);
                if (GraphicsFormatUtility.IsCompressedFormat((GraphicsFormat)page.Format))
                    placeholderArray.SetPixelData(new byte[(int)GraphicsFormatUtility.GetBlockSize((GraphicsFormat)page.Format)], 0, 0);
                else if (builtinNormal)
                    placeholderArray.SetPixels32(Texture2D.normalTexture.GetPixels32(), 0);
                else
                    placeholderArray.SetPixels(new[] { page.Role == "normal" ? new Color(0.5f, 0.5f, 1f, 1f) : Color.white }, 0);
                placeholderArray.Apply(false, false);
                placeholderArray.name = "QFSPlaceholder_" + page.Role + "_" + pageOrdinal;
                string folder = session.CreateStagingFolder("Pages");
                session.SaveAsset(placeholderArray, folder + "/" + placeholderArray.name + ".asset");
                library.PlaceholderPages.Add(new TexturePlaceholder { Role = page.Role, Format = page.Format, Array = placeholderArray, IsNormalDefault = builtinNormal });
                pageOrdinal++;
            }
            EnsureBuiltinNormalPlaceholder(session, library, ref pageOrdinal);
            EnsureBuiltinMaskPlaceholder(session, library, ref pageOrdinal);
        }

        /// <summary>Pages use the build target's format. When the editor GPU can't sample it (ASTC
        /// for Android on a Windows PC), the GraphicsFormat constructor refuses the texture; the
        /// TextureFormat constructor keeps the data on the CPU in that format, which is what gets saved.</summary>
        internal static Texture2DArray CreatePageArray(int width, int height, int depth, GraphicsFormat format, int mipCount)
        {
#if UNITY_6000_0_OR_NEWER
            bool sampleable = SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Sample);
#else
            bool sampleable = SystemInfo.IsFormatSupported(format, FormatUsage.Sample);
#endif
            if (sampleable)
                return new Texture2DArray(width, height, depth, format, mipCount > 1 ? TextureCreationFlags.MipChain : TextureCreationFlags.None, mipCount);
            return new Texture2DArray(width, height, depth, GraphicsFormatUtility.GetTextureFormat(format), mipCount, !GraphicsFormatUtility.IsSRGBFormat(format));
        }

        /// <summary>Mirror of the builtin default-normal copy: Unity binds Texture2D.blackTexture
        /// for a null mask, and it must exist regardless of page formats so a missing-mask record
        /// samples bitwise-identical default content through _MaskDefault.</summary>
        private static void EnsureBuiltinMaskPlaceholder(CharacterCompilationSession session, TextureLibrarySO library, ref int pageOrdinal)
        {
            var builtin = Texture2D.blackTexture;
            var format = builtin.graphicsFormat;
            foreach (var placeholder in library.PlaceholderPages)
                if (placeholder.Role == "mask" && placeholder.IsMaskDefault) return;
            var placeholderArray = new Texture2DArray(builtin.width, builtin.height, 1, format, TextureCreationFlags.None);
            placeholderArray.SetPixels32(builtin.GetPixels32(), 0);
            placeholderArray.Apply(false, false);
            placeholderArray.name = "QFSPlaceholder_mask_default_" + pageOrdinal;
            session.SaveAsset(placeholderArray, session.CreateStagingFolder("Pages") + "/" + placeholderArray.name + ".asset");
            library.PlaceholderPages.Add(new TexturePlaceholder { Role = "mask", Format = (int)format, Array = placeholderArray, IsMaskDefault = true });
            pageOrdinal++;
        }

        /// <summary>Stock normal maps import compressed, so their role placeholders are zero
        /// blocks. The builtin default-normal copy must always exist regardless of page formats:
        /// force one uncompressed placeholder carrying Texture2D.normalTexture's exact bytes.</summary>
        private static void EnsureBuiltinNormalPlaceholder(CharacterCompilationSession session, TextureLibrarySO library, ref int pageOrdinal)
        {
            var builtin = Texture2D.normalTexture;
            var format = builtin.graphicsFormat;
            foreach (var placeholder in library.PlaceholderPages)
                if (placeholder.Role == "normal" && placeholder.IsNormalDefault) return;
            var placeholderArray = new Texture2DArray(builtin.width, builtin.height, 1, format, TextureCreationFlags.None);
            placeholderArray.SetPixels32(builtin.GetPixels32(), 0);
            placeholderArray.Apply(false, false);
            placeholderArray.name = "QFSPlaceholder_normal_default_" + pageOrdinal;
            session.SaveAsset(placeholderArray, session.CreateStagingFolder("Pages") + "/" + placeholderArray.name + ".asset");
            library.PlaceholderPages.Add(new TexturePlaceholder { Role = "normal", Format = (int)format, Array = placeholderArray, IsNormalDefault = true });
            pageOrdinal++;
        }

        private static void AssignAddresses(CharacterCatalogSO catalog, TextureLibrarySO library)
        {
            foreach (var descriptor in catalog.Materials)
            {
                descriptor.BaseAddress = ResolveAddress(library, descriptor.BaseTextureGuid, "base");
                descriptor.MaskAddress = ResolveAddress(library, descriptor.MaskTextureGuid, "mask");
                descriptor.NormalAddress = ResolveAddress(library, descriptor.NormalTextureGuid, "normal");
            }
        }

        private static TextureAddress ResolveAddress(TextureLibrarySO library, string guid, string role)
        {
            if (library.TryFindAddressByGuid(guid, out TextureAddress address, role))
                return address;
            return TextureAddress.Invalid;
        }

        private static long EstimatePayload(Texture2D texture, int slices)
        {
            var format = texture.graphicsFormat;
            int blockWidth = (int)GraphicsFormatUtility.GetBlockWidth(format);
            int blockHeight = (int)GraphicsFormatUtility.GetBlockHeight(format);
            int bytesPerBlock = (int)GraphicsFormatUtility.GetBlockSize(format);

            long total = 0;
            int width = texture.width;
            int height = texture.height;
            for (int mip = 0; mip < texture.mipmapCount; mip++)
            {
                int blocksX = Mathf.Max(1, (width + blockWidth - 1) / blockWidth);
                int blocksY = Mathf.Max(1, (height + blockHeight - 1) / blockHeight);
                total += (long)blocksX * blocksY * bytesPerBlock;
                width = Mathf.Max(1, width / 2);
                height = Mathf.Max(1, height / 2);
            }
            return total * slices;
        }

        private sealed class TexturePayloadStaging : IDisposable
        {
            private readonly Dictionary<Texture2D, Texture2D> _readable = new Dictionary<Texture2D, Texture2D>();
            private readonly Dictionary<Texture2D, string> _copies = new Dictionary<Texture2D, string>();
            private readonly string _folder = CharacterCompilationSession.StagingRoot + "/TextureReads";

            public void Prepare(IEnumerable<Texture2D> sources)
            {
                foreach (var source in sources)
                {
                    if (source.isReadable) { _readable.Add(source, source); continue; }
                    string sourcePath = AssetDatabase.GetAssetPath(source);
                    if (!(AssetImporter.GetAtPath(sourcePath) is TextureImporter))
                        throw new InvalidOperationException(sourcePath + ": exact unreadable texture extraction requires an image TextureImporter");
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string guid, out long localId);
                    string copyPath = _folder + "/" + guid + "_" + localId + System.IO.Path.GetExtension(sourcePath);
                    CharacterCompilationSession.EnsureFolder(_folder);
                    System.IO.File.Copy(sourcePath, copyPath, true);
                    string metadata = System.IO.File.ReadAllText(sourcePath + ".meta");
                    var guidPattern = new System.Text.RegularExpressions.Regex(@"(?m)^guid: [^\r\n]+\r?$");
                    var readablePattern = new System.Text.RegularExpressions.Regex(@"(?m)^(\s*isReadable:) 0\r?$");
                    if (guidPattern.Matches(metadata).Count != 1 || readablePattern.Matches(metadata).Count != 1)
                        throw new InvalidOperationException(sourcePath + ": unreadable texture importer metadata is not supported");
                    metadata = guidPattern.Replace(metadata, "guid: " + GUID.Generate());
                    metadata = readablePattern.Replace(metadata, "$1 1");
                    System.IO.File.WriteAllText(copyPath + ".meta", metadata);
                    _copies.Add(source, copyPath);
                }
                if (_copies.Count > 0) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                foreach (var pair in _copies)
                {
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(pair.Key, out string guid, out long expectedId);
                    Texture2D readable = null;
                    foreach (var candidate in AssetDatabase.LoadAllAssetsAtPath(pair.Value).OfType<Texture2D>())
                    {
                        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(candidate, out string copyGuid, out long localId);
                        if (localId == expectedId) { readable = candidate; break; }
                    }
                    if (readable == null || !readable.isReadable || readable.graphicsFormat != pair.Key.graphicsFormat
                        || readable.width != pair.Key.width || readable.height != pair.Key.height || readable.mipmapCount != pair.Key.mipmapCount)
                        throw new InvalidOperationException(AssetDatabase.GetAssetPath(pair.Key) + ": readable staging changed imported texture identity/encoding/dimensions/mips");
                    _readable.Add(pair.Key, readable);
                    GL.Flush();
                }
            }

            public void Copy(Texture2D source, Texture2DArray target, int slice)
            {
                var readable = _readable[source];
                for (int mip = 0; mip < source.mipmapCount; mip++) target.SetPixelData(readable.GetPixelData<byte>(mip), mip, slice);
            }

            public void Dispose()
            {
                if (AssetDatabase.IsValidFolder(_folder)) AssetDatabase.DeleteAsset(_folder);
            }
        }
    }
}
