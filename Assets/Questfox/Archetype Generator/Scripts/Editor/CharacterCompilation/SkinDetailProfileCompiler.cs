using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace QFS.CharacterCompilation
{
    internal static class SkinDetailProfileCompiler
    {
        internal static void Compile(CharacterCompilationSession session, CharacterCatalogSO catalog, IReadOnlyList<BodyDefinitionSO> bodies)
        {
            var addresses = new Dictionary<SkinDetailProfileSO, string>();
            using (session.BatchAssetWrites())
                for (int i = 0; i < bodies.Count; i++)
                {
                    var profile = bodies[i].SkinDetailProfile;
                    if (profile == null)
                    {
                        catalog.Bodies[i].SkinDetailProfileAddress = string.Empty;
                        continue;
                    }
                    if (!addresses.TryGetValue(profile, out string address))
                    {
                        var errors = Validate(profile);
                        foreach (string error in errors) session.Fail("skin detail:" + bodies[i].Id, error);
                        if (errors.Count != 0) continue;
                        string path = AssetDatabase.GetAssetPath(profile);
                        string identity = Hash128.Compute("1|" + AssetDatabase.AssetPathToGUID(path) + "|" + AssetDatabase.GetAssetDependencyHash(path)).ToString();
                        string name = "Profile_" + identity;
                        var compiled = UnityEngine.Object.Instantiate(profile);
                        session.SaveAsset(compiled, session.CreateStagingFolder("SkinDetail") + "/" + name + ".asset");
                        address = "QFSCompiled/SkinDetail/" + name;
                        addresses.Add(profile, address);
                    }
                    catalog.Bodies[i].SkinDetailProfileAddress = address;
                    catalog.Bodies[i].SkinAgeMorphs = profile.AgeMorphs;
                }
        }

        internal static List<string> Validate(SkinDetailProfileSO profile)
        {
            var errors = new List<string>();
            if (profile == null)
            {
                errors.Add("profile is missing");
                return errors;
            }
            var chart = profile.Chart;
            ValidateTexture(chart, "chart", true, errors);
            var maps = profile.Maps;
            var scales = profile.DecodeScale;
            var biases = profile.DecodeBias;
            if (maps.Length != SkinDetailProfileSO.MapCount) errors.Add("expected seven detail maps");
            if (scales.Length != SkinDetailProfileSO.MapCount || biases.Length != SkinDetailProfileSO.MapCount) errors.Add("expected seven decode scales and biases");
            for (int i = 0; i < maps.Length; i++)
            {
                var map = maps[i];
                ValidateTexture(map, "map " + i, false, errors);
                if (map == null) continue;
                if (maps[0] != null && (map.width != maps[0].width || map.height != maps[0].height || map.mipmapCount != maps[0].mipmapCount))
                    errors.Add("map " + i + " dimensions or mip chain do not match map 0");
                if (i > 0 && maps[0] != null && (map.filterMode != maps[0].filterMode || map.wrapModeU != maps[0].wrapModeU
                    || map.wrapModeV != maps[0].wrapModeV || map.anisoLevel != maps[0].anisoLevel || map.mipMapBias != maps[0].mipMapBias))
                    errors.Add("map " + i + " sampler differs from map 0");
            }
            for (int i = 0; i < scales.Length; i++)
                for (int channel = 0; channel < 4; channel++)
                    if (!Finite(scales[i][channel]) || scales[i][channel] <= 0f) errors.Add("decode scale " + i + " must be finite and positive");
            for (int i = 0; i < biases.Length; i++)
                for (int channel = 0; channel < 4; channel++)
                    if (!Finite(biases[i][channel])) errors.Add("decode bias " + i + " must be finite");
            var rect = profile.FaceRect;
            var mapScale = profile.MapUvScale;
            if (!Finite(mapScale.x) || !Finite(mapScale.y) || mapScale.x <= 0f || mapScale.y <= 0f || mapScale.x > 1f || mapScale.y > 1f)
                errors.Add("map UV scale must be finite and inside (0, 1]");
            if (!Finite(rect.x) || !Finite(rect.y) || !Finite(rect.z) || !Finite(rect.w)
                || rect.x < 0f || rect.y < 0f || rect.z <= 0f || rect.w <= 0f || rect.x + rect.z > 1.00001f || rect.y + rect.w > 1.00001f)
                errors.Add("face rectangle must lie inside normalized body UVs");
            if (profile.BodyMask != null) ValidateTexture(profile.BodyMask, "body mask", false, errors);
            if (profile.FreckleZoneMap != null) ValidateTexture(profile.FreckleZoneMap, "freckle zone map", false, errors);
            for (int i = 0; i < Math.Min(scales.Length, biases.Length); i++)
                for (int channel = 0; channel < 4; channel++)
                    if (!Finite(scales[i][channel] + biases[i][channel])) errors.Add("decoded map " + i + " exceeds finite storage");
            var morphNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var morph in profile.AgeMorphs)
                if (string.IsNullOrWhiteSpace(morph.Name) || !morphNames.Add(morph.Name) || !Finite(morph.Weight) || Mathf.Abs(morph.Weight) > 100f)
                    errors.Add("age morphs require unique names and finite weights between -100 and 100");
            var artist = profile.Artist;
            var handAxis = profile.HandBackAxis;
            if (!Finite(handAxis.x) || !Finite(handAxis.y) || !Finite(handAxis.z)) errors.Add("hand back axis must be finite");
            if (!InRange(artist.FreckleDensity, 2f) || !InRange(artist.AgePigment, 2f) || !InRange(artist.WrinkleRelief, 2f)
                || !InRange(artist.FormStrength, 3f) || !InRange(artist.ExpressionStrength, 2f)) errors.Add("artist controls are outside their authored ranges");
            return errors;
        }

        private static void ValidateTexture(Texture2D texture, string role, bool chart, List<string> errors)
        {
            if (texture == null)
            {
                errors.Add(role + " is missing");
                return;
            }
            string path = AssetDatabase.GetAssetPath(texture);
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
            {
                errors.Add(role + " must be a native imported image, not a baked texture asset");
                return;
            }
            if (importer.sRGBTexture || GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat)) errors.Add(role + " must be linear data");
            if (importer.textureType != TextureImporterType.Default || importer.textureShape != TextureImporterShape.Texture2D) errors.Add(role + " must import as a two-dimensional data texture");
            if (!TextureImporter.IsDefaultPlatformTextureFormatValid(importer.textureType, importer.GetDefaultPlatformTextureSettings().format))
                errors.Add(role + " default platform format is not valid for its texture type");
            if (importer.isReadable) errors.Add(role + " must release its CPU texture copy");
            if (!importer.mipmapEnabled || texture.mipmapCount <= 1 || importer.streamingMipmaps) errors.Add(role + " requires a resident mip chain");
            if (importer.npotScale != TextureImporterNPOTScale.None) errors.Add(role + " must preserve its authored non-power-of-two dimensions");
            if (chart && texture.format != TextureFormat.RGBAHalf) errors.Add(role + " must retain signed millimetre coordinates in portable RGBAHalf storage");
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool InRange(float value, float maximum) => Finite(value) && value >= 0f && value <= maximum;
    }
}
