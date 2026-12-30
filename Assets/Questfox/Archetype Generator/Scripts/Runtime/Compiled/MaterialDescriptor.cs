using System;
using UnityEngine;

namespace QFS
{
    public enum MaterialProgram
    {
        ApparelOptimized = 0,
        Eye = 1,
        Direct = 2
    }

    [Serializable]
    public sealed class MaterialDescriptor
    {
        public int Program;
        public string SourceShaderName;
        public string SourceMaterialName;
        public string ShaderGuid;
        public string SourceMaterialGuid;
        public string MaterialResourceAddress;
        public string OptimizedMaterialResourceAddress;
        public string DirectSkinMaterialResourceAddress;
        public Material DirectSkinMaterial
        {
            get
            {
                var material = Resources.Load<Material>(DirectSkinMaterialResourceAddress);
                if (material == null) throw new InvalidOperationException("Compiled direct skin material missing: " + DirectSkinMaterialResourceAddress);
                return material;
            }
        }
        [NonSerialized] private Material _optimizedMaterial;
        [NonSerialized] private ResourceRequest _optimizedLoading;
        public Material OptimizedMaterial
        {
            get
            {
                if (_optimizedMaterial != null) return _optimizedMaterial;
                _optimizedMaterial = Resources.Load<Material>(OptimizedMaterialResourceAddress);
                if (_optimizedMaterial == null) throw new InvalidOperationException("Compiled optimized material missing: " + OptimizedMaterialResourceAddress);
                return _optimizedMaterial;
            }
            set => _optimizedMaterial = value;
        }
        internal bool TryAcquireOptimizedMaterial()
        {
            if (_optimizedMaterial != null) return true;
            if (_optimizedLoading == null) { _optimizedLoading = Resources.LoadAsync<Material>(OptimizedMaterialResourceAddress); return false; }
            if (!_optimizedLoading.isDone) return false;
            _optimizedMaterial = _optimizedLoading.asset as Material;
            _optimizedLoading = null;
            if (_optimizedMaterial == null) throw new InvalidOperationException("Compiled optimized material missing: " + OptimizedMaterialResourceAddress);
            return true;
        }
        [NonSerialized] private Material _sourceMaterial;
        [NonSerialized] private ResourceRequest _loading;
        public Material SourceMaterial
        {
            get
            {
                if (_sourceMaterial != null) return _sourceMaterial;
                _sourceMaterial = Resources.Load<Material>(MaterialResourceAddress);
                if (_sourceMaterial == null) throw new InvalidOperationException("Compiled material missing: " + MaterialResourceAddress);
                return _sourceMaterial;
            }
            set => _sourceMaterial = value;
        }
        internal bool TryAcquireMaterial()
        {
            if (_sourceMaterial != null) return true;
            if (_loading == null) { _loading = Resources.LoadAsync<Material>(MaterialResourceAddress); return false; }
            if (!_loading.isDone) return false;
            _sourceMaterial = _loading.asset as Material;
            _loading = null;
            if (_sourceMaterial == null) throw new InvalidOperationException("Compiled material missing: " + MaterialResourceAddress);
            return true;
        }

        public bool IsBodyMaterial;
        public int LayerCount;

        public Color BaseTint = Color.white;
        public Color RTint = Color.white;
        public Color GTint = Color.white;
        public Color BTint = Color.white;
        public Color ATint = Color.white;
        public float BaseMetallic;
        public float RMetallic;
        public float GMetallic;
        public float BMetallic;
        public float AMetallic;
        public float BaseSmoothness = 0.5f;
        public float RSmoothness = 0.5f;
        public float GSmoothness = 0.5f;
        public float BSmoothness = 0.5f;
        public float ASmoothness = 0.5f;

        public TextureAddress BaseAddress = TextureAddress.Invalid;
        public TextureAddress MaskAddress = TextureAddress.Invalid;
        public TextureAddress NormalAddress = TextureAddress.Invalid;
        public string BaseTextureGuid;
        public string MaskTextureGuid;
        public string NormalTextureGuid;
        public string NormalGraphicsFormat;
        public bool NormalUnpackNormal;

        public int Queue;
        public int CullMode = 2;
        public bool ZWrite = true;
        public int ZTest = 4;
        public int BlendSrc = 1;
        public int BlendDst = 10;
        public bool AlphaClip;
        public MaterialRenderState RenderState;
        public bool SurfaceTransparent;
        public bool DoubleSided;
        public bool CastShadows = true;
        public bool ReceiveShadows = true;
        public int LightProbeUsage;
        public int ReflectionProbeUsage;
        public string SamplerSignature;
        public string KeywordSignature;

        public MaterialProgram ProgramKind => (MaterialProgram)Program;

        internal void CaptureLegacyRenderState()
        {
            CullMode = RenderState.CullMode;
            ZWrite = RenderState.ZWrite;
            ZTest = RenderState.ZTest;
            BlendSrc = RenderState.BlendSrc;
            BlendDst = RenderState.BlendDst;
            AlphaClip = RenderState.AlphaClip;
            DoubleSided = RenderState.DoubleSided;
        }

        internal void ApplyLegacyRenderState(Material material)
        {
            material.renderQueue = Queue;
            Apply("_Cull", "_CullMode", CullMode);
            if (material.HasProperty("_CullModeForward") && CullMode != (RenderState?.CullMode ?? 2)) material.SetFloat("_CullModeForward", CullMode);
            Apply("_ZWrite", null, ZWrite ? 1 : 0);
            Apply("_ZTest", "_ZTestTransparent", ZTest);
            Apply("_SrcBlend", null, BlendSrc);
            Apply("_DstBlend", null, BlendDst);
            material.doubleSidedGI = DoubleSided;
            if (AlphaClip != (RenderState?.AlphaClip ?? material.IsKeywordEnabled("_ALPHATEST_ON")))
            {
                Apply("_AlphaClip", "_AlphaCutoffEnable", AlphaClip ? 1 : 0);
                if (AlphaClip) material.EnableKeyword("_ALPHATEST_ON");
                else material.DisableKeyword("_ALPHATEST_ON");
            }

            void Apply(string property, string alternate, float value)
            {
                if (!material.HasProperty(property)) property = alternate;
                if (property != null && material.HasProperty(property) && material.GetFloat(property) != value)
                    material.SetFloat(property, value);
            }
        }
    }
}
