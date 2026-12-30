using UnityEditor;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal sealed class SkinDetailTextureImporter : AssetPostprocessor
    {
        internal const string MapTag = "QFS.SkinDetail.Map.1";
        internal const string ChartTag = "QFS.SkinDetail.Chart.1";
        internal const string MaskTag = "QFS.SkinDetail.Mask.1";

        private void OnPreprocessTexture()
        {
            var importer = (TextureImporter)assetImporter;
            if (importer.userData == MapTag || importer.userData == ChartTag || importer.userData == MaskTag)
                Configure(importer, importer.userData);
        }

        internal static void Configure(TextureImporter importer, string tag)
        {
            importer.userData = tag;
            importer.textureType = TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.sRGBTexture = false;
            importer.alphaSource = tag == ChartTag ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.isReadable = false;
            importer.mipmapEnabled = true;
            importer.streamingMipmaps = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 1;
            importer.mipmapFilter = TextureImporterMipFilter.BoxFilter;
            importer.mipMapsPreserveCoverage = false;
            importer.maxTextureSize = 8192;
            bool chart = tag == ChartTag;
            importer.textureCompression = chart ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
            importer.crunchedCompression = false;
            importer.compressionQuality = 100;
            var platform = importer.GetDefaultPlatformTextureSettings();
            platform.format = chart ? TextureImporterFormat.RGBAHalf : TextureImporterFormat.Automatic;
            platform.textureCompression = importer.textureCompression;
            platform.maxTextureSize = importer.maxTextureSize;
            platform.compressionQuality = importer.compressionQuality;
            platform.crunchedCompression = false;
            importer.SetPlatformTextureSettings(platform);
            if (!chart)
            {
                var desktop = importer.GetPlatformTextureSettings("Standalone");
                desktop.name = "Standalone";
                desktop.overridden = true;
                desktop.format = TextureImporterFormat.BC7;
                desktop.textureCompression = TextureImporterCompression.CompressedHQ;
                desktop.maxTextureSize = importer.maxTextureSize;
                desktop.compressionQuality = 100;
                desktop.crunchedCompression = false;
                importer.SetPlatformTextureSettings(desktop);
            }
        }
    }
}
