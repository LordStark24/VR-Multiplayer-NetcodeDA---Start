using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public sealed class TexturePageEntry
    {
        public string Guid;
        public string Name;
        public int Slice;
        public string ResourceAddress;
        public string SourceIdentity;
        [NonSerialized] private Texture2D _source;
        public Texture2D Source
        {
            get
            {
                if (_source != null) return _source;
                if (!string.IsNullOrEmpty(ResourceAddress)) return _source = Resources.Load<CompiledTextureSO>(ResourceAddress).Texture;
#if UNITY_EDITOR
                return _source = AuthoringSource();
#else
                return null;
#endif
            }
            set => _source = value;
        }

#if UNITY_EDITOR
        private Texture2D AuthoringSource()
        {
            string[] identity = Guid.Split(':');
            if (identity.Length != 2 || !long.TryParse(identity[1], out long localId)) return null;
            foreach (var asset in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(UnityEditor.AssetDatabase.GUIDToAssetPath(identity[0])))
                if (asset is Texture2D texture && UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string _, out long id) && id == localId)
                    return texture;
            return null;
        }
#endif
    }

    [Serializable]
    public sealed class TexturePage
    {
        public int PageId;
        public string Role;
        public string ResourceAddress;
        [NonSerialized] private Texture2DArray _array;
        [NonSerialized] private ResourceRequest _loading;
        public Texture2DArray Array
        {
            get => _array != null ? _array : (_array = Resources.Load<Texture2DArray>(ResourceAddress));
            set => _array = value;
        }
        internal bool TryAcquireArray()
        {
            if (_array != null) return true;
            if (_loading == null) { _loading = Resources.LoadAsync<Texture2DArray>(ResourceAddress); return false; }
            if (!_loading.isDone) return false;
            _array = _loading.asset as Texture2DArray;
            _loading = null;
            if (_array == null) throw new InvalidOperationException("Compiled texture page missing: " + ResourceAddress);
            return true;
        }
        public int Width;
        public int Height;
        public int Format;
        public string GraphicsFormat;
        public int MipCount = 1;
        public FilterMode FilterMode;
        public TextureWrapMode WrapMode;
        public TextureWrapMode WrapModeU;
        public TextureWrapMode WrapModeV;
        public TextureWrapMode WrapModeW;
        public int Aniso;
        public float MipBias;
        public long PayloadBytes;
        public string ContentHash;
        public string BucketKey;
        public int SliceCount;
        public IEnumerable<Texture2D> Slices { get { foreach (var entry in Entries) yield return entry.Source; } }
        [NonSerialized] public Dictionary<string, int> SliceToSourceGuid = new Dictionary<string, int>();
        public List<TexturePageEntry> Entries = new List<TexturePageEntry>();
    }

    internal sealed class TextureLibrarySO : ScriptableObject
    {
        public List<TexturePage> Pages = new List<TexturePage>();
        public List<TexturePlaceholder> PlaceholderPages = new List<TexturePlaceholder>();
        public List<CompiledRegisteredTexture> RegisteredTextures = new List<CompiledRegisteredTexture>();

        public bool TryFindAddressById(string id, out TextureAddress address)
        {
            if (id != null && id.StartsWith("qfscompiled:", StringComparison.Ordinal))
            {
                var components = id.Split(':');
                if (components.Length == 3 && int.TryParse(components[1], out int page) && int.TryParse(components[2], out int slice)
                    && page >= 0 && page < Pages.Count && Pages[page].Role == "base" && Pages[page].Entries.Exists(entry => entry.Slice == slice))
                { address = new TextureAddress(page, slice); return true; }
                address = TextureAddress.Invalid; return false;
            }
            foreach (var entry in RegisteredTextures)
                if (entry.Id == id) { address = entry.Address; return true; }
            address = TextureAddress.Invalid;
            return false;
        }

        // A page lists every source texture that went into it, and identical textures share a slice, so an
        // entry's position in the list is not its slice: look the slice up.
        public Texture2D SourceAt(TextureAddress address)
        {
            if (!address.IsValid || address.Page >= Pages.Count) return null;
            foreach (var entry in Pages[address.Page].Entries)
                if (entry.Slice == address.Slice && entry.Source != null) return entry.Source;
            return null;
        }

        public Texture2DArray GetPlaceholder(string role, int format)
        {
            foreach (var placeholder in PlaceholderPages)
                if (placeholder.Role == role && placeholder.Format == format) return placeholder.Array;
            return null;
        }

        public bool TryFindAddress(Texture source, out TextureAddress address, string role = "base")
        {
            if (source != null)
            {
                for (int p = 0; p < Pages.Count; p++)
                {
                    var page = Pages[p];
                    if (page.Role != role) continue;
                    for (int e = 0; e < page.Entries.Count; e++)
                    {
                        if (page.Entries[e].Name != source.name) continue;
                        if (page.Entries[e].Source == source)
                        {
                            address = new TextureAddress(p, page.Entries[e].Slice);
                            return true;
                        }
                    }
                }
            }
            address = TextureAddress.Invalid;
            return false;
        }

        public bool TryFindAddressByGuid(string guid, out TextureAddress address, string role = "base")
        {
            if (!string.IsNullOrEmpty(guid))
            {
                for (int p = 0; p < Pages.Count; p++)
                {
                    var page = Pages[p];
                    if (page.Role != role) continue;
                    for (int e = 0; e < page.Entries.Count; e++)
                    {
                        if (string.Equals(page.Entries[e].Guid, guid, StringComparison.Ordinal))
                        {
                            address = new TextureAddress(p, page.Entries[e].Slice);
                            return true;
                        }
                    }
                }
            }
            address = TextureAddress.Invalid;
            return false;
        }

        public Texture2DArray GetArray(TexturePageId page)
        {
            if (!page.IsValid || page.Value >= Pages.Count) return null;
            var array = Pages[page.Value].Array;
            if (array == null) throw new InvalidOperationException("Compiled texture page missing: " + Pages[page.Value].ResourceAddress);
            return array;
        }

        public long TotalPayloadBytes()
        {
            long total = 0;
            for (int i = 0; i < Pages.Count; i++)
                total += Pages[i].PayloadBytes;
            return total;
        }

        public string SamplerSignature(AppearanceRecord record)
        {
            var signature = new System.Text.StringBuilder();
            foreach (var address in new[] { record.BaseAddress, record.MaskAddress, record.NormalAddress })
            {
                if (!address.IsValid) { signature.Append("-;"); continue; }
                var page = Pages[address.Page];
                signature.Append((int)page.FilterMode).Append('|').Append((int)page.WrapModeU).Append('|')
                    .Append((int)page.WrapModeV).Append('|').Append((int)page.WrapModeW).Append('|').Append(page.Aniso).Append('|')
                    .Append(page.MipBias.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(';');
            }
            return signature.ToString();
        }

        public static long EstimatePayloadBytes(int width, int height, string format, int mips)
        {
            long bytesPerBlock = 8;
            if (format != null && (format.Contains("DXT5") || format.Contains("BC7") || format.Contains("DXT3")))
                bytesPerBlock = 16;
            else if (format != null && (format.Contains("RGBA32") || format.Contains("ARGB32") || format.Contains("RGBAHalf")))
                bytesPerBlock = width <= 0 ? 0 : (format.Contains("RGBAHalf") ? 8 : 4) * Math.Max(1, width);
            else if (format != null && format.Contains("RGBAFloat"))
                bytesPerBlock = width <= 0 ? 0 : 16 * Math.Max(1, width);

            bool uncompressed = format != null && (format.Contains("RGBA32") || format.Contains("ARGB32") || format.Contains("RGBAHalf") || format.Contains("RGBAFloat"));
            long pixelBytes = format != null && format.Contains("RGBAFloat") ? 16 : format != null && format.Contains("RGBAHalf") ? 8 : 4;
            long total = 0;
            for (int m = 0; m < Math.Max(1, mips); m++)
            {
                int w = Math.Max(1, width >> m);
                int h = Math.Max(1, height >> m);
                total += uncompressed ? w * (long)h * pixelBytes : Math.Max(1, (w + 3) / 4) * (long)Math.Max(1, (h + 3) / 4) * bytesPerBlock;
            }
            return total;
        }
    }

    [Serializable]
    public sealed class CompiledRegisteredTexture
    {
        public string Id;
        public TextureAddress Address;
    }

    [Serializable]
    public sealed class TexturePlaceholder
    {
        public string Role;
        public int Format;
        public Texture2DArray Array;
        /// <summary>True for the placeholder that carries an exact copy of Unity's builtin
        /// default normal texture — bound as the optimized program's _NormalDefault so an
        /// absent NormalMap reproduces the source graph's null-default sampling bitwise.</summary>
        public bool IsNormalDefault;
        /// <summary>True for the placeholder that carries an exact copy of Unity's builtin
        /// black texture — bound as _MaskDefault so an absent MaskMap reproduces the source
        /// graph's null-default sampling bitwise (Unity binds Texture2D.blackTexture).</summary>
        public bool IsMaskDefault;
    }
}
