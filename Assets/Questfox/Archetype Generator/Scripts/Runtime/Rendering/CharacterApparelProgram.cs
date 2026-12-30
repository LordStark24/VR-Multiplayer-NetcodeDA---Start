using UnityEngine;
using UnityEngine.Rendering;

namespace QFS
{
    internal sealed class CharacterApparelProgram
    {
        public const string ShaderName = "Shader Graphs/CharacterApparel";
        public const string TableProperty = "_TableTex";
        public const string RecordIdProperty = "_RecordId";
        public const string RecordChannelProperty = "_RecordChannel";
        public const string BaseBindingPrefix = "_Base";
        public const string MaskBindingPrefix = "_Mask";
        public const string NormalBindingPrefix = "_Normal";
        public const int BindingSlots = 4;

        public const string BaseMapProperty = "_BaseMap";
        public const string MaskMapProperty = "_MaskMap";
        public const string NormalMapProperty = "_NormalMap";

        public static Shader FindShader()
        {
            var catalog = CharacterContent.LoadCatalog();
            return catalog != null && catalog.SchemaVersion == CharacterCatalogSO.CurrentSchemaVersion ? catalog.OptimizedApparelShader : null;
        }

        public static bool IsAvailable => SystemInfo.supports2DArrayTextures && FindShader() != null;

        private static bool SkinDetailFitsTextureUnits => SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLES3;

        public static bool Renders(MaterialDescriptor descriptor) => descriptor.ProgramKind == MaterialProgram.ApparelOptimized
            && SystemInfo.supports2DArrayTextures && (!descriptor.IsBodyMaterial || SkinDetailFitsTextureUnits);

        // Browsers and OpenGL ES 3 allow 16 textures in one shader, lights and shadows included, so a group of clothes uses two
        // pages of each kind there. In the editor the WebGL build target counts too, so exported prefabs fit a browser game.
        public static int PagesPerRole
        {
            get
            {
#if UNITY_WEBGL
                return 2;
#else
                return SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3 ? 2 : BindingSlots;
#endif
            }
        }

        public static string BindingProperty(string prefix, int slot)
        {
            return prefix + slot;
        }

        public static void BindArrays(Material material, TextureLibrarySO library, int[] basePages, int[] maskPages, int[] normalPages)
        {
            for (int i = 0; i < BindingSlots; i++)
            {
                Texture2DArray baseArray = ResolvePageArray(library, basePages, i, "base");
                Texture2DArray maskArray = ResolvePageArray(library, maskPages, i, "mask");
                Texture2DArray normalArray = ResolvePageArray(library, normalPages, i, "normal");
                material.SetTexture(BindingProperty(BaseBindingPrefix, i), baseArray);
                material.SetTexture(BindingProperty(MaskBindingPrefix, i), maskArray);
                material.SetTexture(BindingProperty(NormalBindingPrefix, i), normalArray);
            }
            Texture2DArray normalDefault = null;
            Texture2DArray anyNormal = null;
            foreach (var placeholder in library.PlaceholderPages)
            {
                if (placeholder.Role != "normal") continue;
                if (placeholder.IsNormalDefault) { normalDefault = placeholder.Array; break; }
                if (anyNormal == null) anyNormal = placeholder.Array;
            }
            material.SetTexture("_NormalDefault", normalDefault != null ? normalDefault : anyNormal);
            Texture2DArray maskDefault = null;
            Texture2DArray anyMask = null;
            foreach (var placeholder in library.PlaceholderPages)
            {
                if (placeholder.Role != "mask") continue;
                if (placeholder.IsMaskDefault) { maskDefault = placeholder.Array; break; }
                if (anyMask == null) anyMask = placeholder.Array;
            }
            material.SetTexture("_MaskDefault", maskDefault != null ? maskDefault : anyMask);
        }

        private static Texture2DArray ResolvePageArray(TextureLibrarySO library, int[] pages, int slot, string role)
        {
            if (pages[slot] >= 0) return library.GetArray(new TexturePageId(pages[slot]));
            foreach (int page in pages)
                if (page >= 0) return library.GetPlaceholder(role, library.Pages[page].Format);
            foreach (var placeholder in library.PlaceholderPages)
                if (placeholder.Role == role) return placeholder.Array;
            throw new System.InvalidOperationException("Compiled texture library has no placeholder for " + role);
        }
    }
}
