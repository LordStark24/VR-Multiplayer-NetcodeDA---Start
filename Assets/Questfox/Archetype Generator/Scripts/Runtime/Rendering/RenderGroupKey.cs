using System;

namespace QFS
{
    public readonly struct RenderGroupKey : IEquatable<RenderGroupKey>
    {
        public readonly int Program;
        public readonly bool Transparent;
        public readonly bool AlphaClip;
        public readonly int Queue;
        public readonly int CullMode;
        public readonly bool ZWrite;
        public readonly int ZTest;
        public readonly int BlendSrc;
        public readonly int BlendDst;
        public readonly bool DoubleSided;
        public readonly MaterialRenderState RenderState;
        public readonly bool CastShadows;
        public readonly bool ReceiveShadows;
        public readonly int LightProbeUsage;
        public readonly int ReflectionProbeUsage;
        public readonly string SamplerSignature;
        public readonly string KeywordSignature;
        public readonly int RecordUvSet;
        public readonly int ShadowCastingMode;
        public readonly bool UpdateWhenOffscreen;
        public readonly int SkinQuality;

        public RenderGroupKey(int program, bool transparent, int queue, MaterialRenderState renderState,
            bool castShadows, bool receiveShadows, int lightProbeUsage, int reflectionProbeUsage,
            string samplerSignature, int recordUvSet = 1, int shadowCastingMode = -1,
            bool updateWhenOffscreen = false, int skinQuality = 0, string keywordSignature = null)
            : this(program, transparent, renderState?.AlphaClip ?? false, queue, renderState?.CullMode ?? 2,
                renderState?.ZWrite ?? true, renderState?.ZTest ?? 4, renderState?.BlendSrc ?? 1, renderState?.BlendDst ?? 10,
                renderState?.DoubleSided ?? false, castShadows, receiveShadows, lightProbeUsage, reflectionProbeUsage,
                samplerSignature, recordUvSet, shadowCastingMode, updateWhenOffscreen, skinQuality, keywordSignature, renderState)
        {
        }

        public RenderGroupKey(int program, bool transparent, bool alphaClip, int queue, int cullMode, bool zWrite,
            int zTest, int blendSrc, int blendDst, bool doubleSided, bool castShadows, bool receiveShadows,
            int lightProbeUsage, int reflectionProbeUsage, string samplerSignature, int recordUvSet = 1,
            int shadowCastingMode = -1, bool updateWhenOffscreen = false, int skinQuality = 0, string keywordSignature = null)
            : this(program, transparent, alphaClip, queue, cullMode, zWrite, zTest, blendSrc, blendDst, doubleSided,
                castShadows, receiveShadows, lightProbeUsage, reflectionProbeUsage, samplerSignature, recordUvSet,
                shadowCastingMode, updateWhenOffscreen, skinQuality, keywordSignature, null)
        {
        }

        private RenderGroupKey(int program, bool transparent, bool alphaClip, int queue, int cullMode, bool zWrite,
            int zTest, int blendSrc, int blendDst, bool doubleSided, bool castShadows, bool receiveShadows,
            int lightProbeUsage, int reflectionProbeUsage, string samplerSignature, int recordUvSet,
            int shadowCastingMode, bool updateWhenOffscreen, int skinQuality, string keywordSignature, MaterialRenderState renderState)
        {
            Program = program; Transparent = transparent; Queue = queue; RenderState = renderState;
            AlphaClip = alphaClip; CullMode = cullMode; ZWrite = zWrite; ZTest = zTest;
            BlendSrc = blendSrc; BlendDst = blendDst; DoubleSided = doubleSided;
            CastShadows = castShadows; ReceiveShadows = receiveShadows; LightProbeUsage = lightProbeUsage;
            ReflectionProbeUsage = reflectionProbeUsage; SamplerSignature = samplerSignature; RecordUvSet = recordUvSet;
            ShadowCastingMode = shadowCastingMode < 0 ? (castShadows ? 1 : 0) : shadowCastingMode;
            UpdateWhenOffscreen = updateWhenOffscreen; SkinQuality = skinQuality; KeywordSignature = keywordSignature;
        }

        public static RenderGroupKey FromDescriptor(MaterialDescriptor descriptor) => FromDescriptor(descriptor, (CompiledPartSO)null);
        internal static RenderGroupKey FromDescriptor(MaterialDescriptor descriptor, CompiledPartSO part, string samplerSignature = null) =>
            new RenderGroupKey(descriptor.Program, descriptor.SurfaceTransparent, descriptor.AlphaClip, descriptor.Queue,
                descriptor.CullMode, descriptor.ZWrite, descriptor.ZTest, descriptor.BlendSrc, descriptor.BlendDst, descriptor.DoubleSided,
                part?.CastShadows ?? descriptor.CastShadows, part?.ReceiveShadows ?? descriptor.ReceiveShadows,
                part?.LightProbeUsage ?? descriptor.LightProbeUsage, part?.ReflectionProbeUsage ?? descriptor.ReflectionProbeUsage,
                samplerSignature ?? descriptor.SamplerSignature, part?.RecordUvSet ?? 1, part?.ShadowCastingMode ?? -1,
                part?.UpdateWhenOffscreen ?? false, part?.SkinQuality ?? 0, descriptor.KeywordSignature, descriptor.RenderState);
        internal static RenderGroupKey FromDescriptor(MaterialDescriptor descriptor, CatalogPartEntry part, string samplerSignature = null) =>
            new RenderGroupKey(descriptor.Program, descriptor.SurfaceTransparent, descriptor.AlphaClip, descriptor.Queue,
                descriptor.CullMode, descriptor.ZWrite, descriptor.ZTest, descriptor.BlendSrc, descriptor.BlendDst, descriptor.DoubleSided,
                part.CastShadows, part.ReceiveShadows, part.LightProbeUsage, part.ReflectionProbeUsage,
                samplerSignature ?? descriptor.SamplerSignature, part.RecordUvSet, part.ShadowCastingMode,
                part.UpdateWhenOffscreen, part.SkinQuality, descriptor.KeywordSignature, descriptor.RenderState);

        // A role a record does not sample ('-') constrains no sampler state: every record selects its own page per role,
        // so sources without a mask or normal map can share a material with sources that have one.
        internal bool TryMergeSamplers(RenderGroupKey other, out RenderGroupKey merged)
        {
            merged = this;
            string signature = MergeSamplerSignatures(SamplerSignature, other.SamplerSignature);
            if (signature == null || !WithSamplerSignature(signature).Equals(other.WithSamplerSignature(signature))) return false;
            merged = WithSamplerSignature(signature);
            return true;
        }

        private RenderGroupKey WithSamplerSignature(string signature) => new RenderGroupKey(Program, Transparent, AlphaClip, Queue, CullMode, ZWrite,
            ZTest, BlendSrc, BlendDst, DoubleSided, CastShadows, ReceiveShadows, LightProbeUsage, ReflectionProbeUsage, signature, RecordUvSet,
            ShadowCastingMode, UpdateWhenOffscreen, SkinQuality, KeywordSignature, RenderState);

        private static string MergeSamplerSignatures(string left, string right)
        {
            if (left == right) return left;
            if (left == null || right == null) return null;
            var a = left.Split(';'); var b = right.Split(';');
            if (a.Length != b.Length) return null;
            for (int role = 0; role < a.Length; role++)
            {
                if (a[role] == b[role] || b[role] == "-") continue;
                if (a[role] != "-") return null;
                a[role] = b[role];
            }
            return string.Join(";", a);
        }

        public bool Equals(RenderGroupKey other) => Program == other.Program && Transparent == other.Transparent
            && Queue == other.Queue && Equals(RenderState, other.RenderState) && CastShadows == other.CastShadows
            && AlphaClip == other.AlphaClip && CullMode == other.CullMode && ZWrite == other.ZWrite && ZTest == other.ZTest
            && BlendSrc == other.BlendSrc && BlendDst == other.BlendDst && DoubleSided == other.DoubleSided
            && ReceiveShadows == other.ReceiveShadows && LightProbeUsage == other.LightProbeUsage
            && ReflectionProbeUsage == other.ReflectionProbeUsage && SamplerSignature == other.SamplerSignature
            && KeywordSignature == other.KeywordSignature && RecordUvSet == other.RecordUvSet
            && ShadowCastingMode == other.ShadowCastingMode && UpdateWhenOffscreen == other.UpdateWhenOffscreen && SkinQuality == other.SkinQuality;
        public override bool Equals(object obj) => obj is RenderGroupKey other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Program;
                hash = hash * 397 ^ Transparent.GetHashCode();
                hash = hash * 397 ^ Queue;
                hash = hash * 397 ^ AlphaClip.GetHashCode();
                hash = hash * 397 ^ CullMode;
                hash = hash * 397 ^ ZWrite.GetHashCode();
                hash = hash * 397 ^ ZTest;
                hash = hash * 397 ^ BlendSrc;
                hash = hash * 397 ^ BlendDst;
                hash = hash * 397 ^ DoubleSided.GetHashCode();
                hash = hash * 397 ^ (RenderState?.GetHashCode() ?? 0);
                hash = hash * 397 ^ CastShadows.GetHashCode();
                hash = hash * 397 ^ ReceiveShadows.GetHashCode();
                hash = hash * 397 ^ LightProbeUsage;
                hash = hash * 397 ^ ReflectionProbeUsage;
                hash = hash * 397 ^ (SamplerSignature?.GetHashCode() ?? 0);
                hash = hash * 397 ^ (KeywordSignature?.GetHashCode() ?? 0);
                hash = hash * 397 ^ RecordUvSet;
                hash = hash * 397 ^ ShadowCastingMode;
                hash = hash * 397 ^ UpdateWhenOffscreen.GetHashCode();
                return hash * 397 ^ SkinQuality;
            }
        }
        public static bool operator ==(RenderGroupKey left, RenderGroupKey right) => left.Equals(right);
        public static bool operator !=(RenderGroupKey left, RenderGroupKey right) => !left.Equals(right);
    }
}
