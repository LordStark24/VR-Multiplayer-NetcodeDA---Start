using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace QFS
{
    // Freckles painted on or erased by hand: one byte per texel over the face rect of the body UVs (the space of the face
    // chart and the freckle zone map, which has no seam across the face). 128 is untouched, 255 painted on fully, 0
    // erased fully (erased skin stays clean of every freckle, generated or painted, whatever the sliders do later). A recipe keeps it as a grey PNG in base64 (SkinDetailSettings.FrecklePaint); untouched texels
    // compress to almost nothing, so a painted face adds a few kilobytes to a save.
    // Decoded textures are shared by every material that shows the same painting and freed with the last of them.
    internal static class FrecklePaintMap
    {
        internal const int Size = 256;
        internal const byte Neutral = 128;
        internal const string TextureProperty = "_SkinFrecklePaint";
        // What a painting holds, as the shader reads it (_SkinMapScale.w): painted freckles, erasing, or both.
        internal const int HasPainted = 1, HasErased = 2;

        private sealed class Entry
        {
            public Texture2D Texture;
            public int References;
            public bool Owned;
            public bool Live;
            public int Content = HasPainted | HasErased;
        }

        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private static bool _warned;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Entries.Clear();
            _warned = false;
        }

        internal static Texture2D CreateTexture(string name) => new Texture2D(Size, Size, TextureFormat.R8, false, true)
        {
            name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave
        };

        internal static byte[] NewValues()
        {
            var values = new byte[Size * Size];
            for (int i = 0; i < values.Length; i++) values[i] = Neutral;
            return values;
        }

        // Null when nothing is painted.
        internal static string Encode(byte[] values)
        {
            if (values == null || values.Length != Size * Size) throw new ArgumentException("Freckle paint needs " + Size + " x " + Size + " values", nameof(values));
            bool any = false;
            for (int i = 0; i < values.Length && !any; i++) any = values[i] != Neutral;
            if (!any) return null;
            return Convert.ToBase64String(ImageConversion.EncodeArrayToPNG(values, GraphicsFormat.R8_UNorm, Size, Size));
        }

        internal static bool TryDecode(string data, byte[] values)
        {
            if (string.IsNullOrEmpty(data) || values == null || values.Length != Size * Size) return false;
            Texture2D image = null;
            try
            {
                image = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!image.LoadImage(Convert.FromBase64String(data), false) || image.width != Size || image.height != Size) return false;
                var pixels = image.GetPixels32();
                for (int i = 0; i < values.Length; i++) values[i] = pixels[i].r;
                return true;
            }
            catch (FormatException) { return false; }
            finally { if (image != null) RuntimeObjects.Destroy(image); }
        }

        // The texture for a painting, decoded once and shared; null if the data can't be read (the face then shows
        // only its generated freckles). Each call is one reference, returned through Release.
        internal static Texture2D Acquire(string data)
        {
            if (string.IsNullOrEmpty(data)) return null;
            if (Entries.TryGetValue(data, out var entry))
            {
                entry.References++;
                return entry.Texture;
            }
            var values = new byte[Size * Size];
            if (!TryDecode(data, values))
            {
                if (!_warned) Debug.LogWarning("Archetype Generator: a character's painted freckles could not be read; the face shows its generated freckles only.");
                _warned = true;
                return null;
            }
            var texture = CreateTexture("FrecklePaint");
            texture.SetPixelData(values, 0);
            texture.Apply(false, false);
            Entries.Add(data, new Entry { Texture = texture, References = 1, Owned = true, Content = ContentOf(values) });
            return texture;
        }

        // HasPainted and HasErased for a painting acquired (a painting in progress holds both); 0 if unknown.
        internal static int Content(string data) => !string.IsNullOrEmpty(data) && Entries.TryGetValue(data, out var entry) ? entry.Content : 0;

        internal static int ContentOf(byte[] values)
        {
            int content = 0;
            foreach (byte v in values)
            {
                if (v > Neutral) content |= HasPainted;
                else if (v < Neutral) content |= HasErased;
                if (content == (HasPainted | HasErased)) break;
            }
            return content;
        }

        internal static void Release(string data)
        {
            if (string.IsNullOrEmpty(data) || !Entries.TryGetValue(data, out var entry)) return;
            if (--entry.References > 0 || entry.Live) return;
            Entries.Remove(data);
            if (entry.Owned && entry.Texture != null) RuntimeObjects.Destroy(entry.Texture);
        }

        // A painting in progress: the painter's own texture, shown under a key of its own until the stroke is stored.
        // The painter keeps the texture; materials still showing it let go of the key when they rebind.
        internal static void SetLive(string key, Texture2D texture)
        {
            if (Entries.TryGetValue(key, out var entry)) { entry.Texture = texture; entry.Owned = false; entry.Live = true; entry.Content = HasPainted | HasErased; }
            else Entries.Add(key, new Entry { Texture = texture, Owned = false, Live = true });
        }

        internal static void ClearLive(string key)
        {
            if (!Entries.TryGetValue(key, out var entry)) return;
            entry.Live = false;
            if (entry.References <= 0) Entries.Remove(key);
        }
    }
}
