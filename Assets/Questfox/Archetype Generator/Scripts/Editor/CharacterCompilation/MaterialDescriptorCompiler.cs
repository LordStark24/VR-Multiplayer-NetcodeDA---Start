using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace QFS.CharacterCompilation
{
    internal sealed class MaterialDescriptorCompiler
    {
        private readonly CharacterCompilationSession _session;
        private readonly CharacterCatalogSO _catalog;
        private readonly HashSet<Material> _skinMaterials;
        private readonly Dictionary<string, int> _descriptorByMaterial = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<MaterialDescriptor> _staged = new List<MaterialDescriptor>();

        public MaterialDescriptorCompiler(CharacterCompilationSession session, CharacterCatalogSO catalog, IReadOnlyList<BodyDefinitionSO> bodies)
        {
            _session = session;
            _catalog = catalog;
            _skinMaterials = new HashSet<Material>(bodies.Select(body => body.skinMaterial).Where(material => material != null));
        }

        public int Compile(Material material, string identity)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material, out string materialGuid, out long materialLocalId);
            string materialName = materialGuid + "_" + materialLocalId;
            if (_descriptorByMaterial.TryGetValue(materialName, out int existing))
                return existing;

            var descriptor = new MaterialDescriptor
            {
                SourceMaterialName = material.name,
                SourceShaderName = material.shader != null ? material.shader.name : string.Empty,
                ShaderGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(material.shader)),
                SourceMaterial = material,
                SourceMaterialGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(material)),
                IsBodyMaterial = _skinMaterials.Contains(material),
                LayerCount = ReadLayerCount(material),
                Queue = material.renderQueue
            };
            descriptor.Program = (int)ClassifyProgram(descriptor.SourceShaderName);

            descriptor.BaseTint = material.HasProperty("_BaseTint") ? material.GetColor("_BaseTint") : Color.white;
            descriptor.RTint = material.HasProperty("_L1Tint") ? material.GetColor("_L1Tint") : Color.white;
            descriptor.GTint = material.HasProperty("_L2Tint") ? material.GetColor("_L2Tint") : Color.white;
            descriptor.BTint = material.HasProperty("_L3Tint") ? material.GetColor("_L3Tint") : Color.white;
            descriptor.ATint = material.HasProperty("_L4Tint") ? material.GetColor("_L4Tint") : Color.white;
            descriptor.BaseMetallic = material.HasProperty("_BaseMetallic") ? material.GetFloat("_BaseMetallic") : 0f;
            descriptor.BaseSmoothness = material.HasProperty("_BaseSmoothness") ? material.GetFloat("_BaseSmoothness") : 0.5f;
            descriptor.RMetallic = ReadFloat(material, "_L1Metallic", 0f);
            descriptor.GMetallic = ReadFloat(material, "_L2Metallic", 0f);
            descriptor.BMetallic = ReadFloat(material, "_L3Metallic", 0f);
            descriptor.AMetallic = ReadFloat(material, "_L4Metallic", 0f);
            descriptor.RSmoothness = ReadFloat(material, "_L1Smoothness", 0.5f);
            descriptor.GSmoothness = ReadFloat(material, "_L2Smoothness", 0.5f);
            descriptor.BSmoothness = ReadFloat(material, "_L3Smoothness", 0.5f);
            descriptor.ASmoothness = ReadFloat(material, "_L4Smoothness", 0.5f);

            descriptor.BaseTextureGuid = TextureGuid(material, "_BaseMap");
            descriptor.MaskTextureGuid = TextureGuid(material, "_MaskMap");
            descriptor.NormalTextureGuid = TextureGuid(material, "_NormalMap");
            if (!string.IsNullOrEmpty(descriptor.NormalTextureGuid))
            {
                var normalTexture = material.GetTexture("_NormalMap") as Texture2D;
                descriptor.NormalGraphicsFormat = normalTexture.graphicsFormat.ToString();
                descriptor.NormalUnpackNormal = IsNormalMapFormat(normalTexture);
            }

            descriptor.SurfaceTransparent = material.renderQueue > (int)RenderQueue.GeometryLast;
            descriptor.CastShadows = true;
            descriptor.ReceiveShadows = true;
            descriptor.SamplerSignature = BuildSamplerSignature(material);
            descriptor.KeywordSignature = string.Join(";", material.shaderKeywords.Where(keyword => !keyword.StartsWith("_NUMBEROFLAYERS_", StringComparison.Ordinal)).OrderBy(keyword => keyword, StringComparer.Ordinal));

            if (descriptor.ProgramKind == MaterialProgram.ApparelOptimized && string.IsNullOrEmpty(descriptor.BaseTextureGuid))
            {
                _session.Warn(identity, "apparel material without base map: " + material.name);
            }

            int index = _catalog.Materials.Count;
            string materialPath = _session.CreateStagingFolder("Materials") + "/" + materialName + ".mat";
            var compiledMaterial = UnityEngine.Object.Instantiate(material);
            // Optimized apparel samples the texture pages; its compiled material is read only for
            // keywords and render state. Keeping the source maps would make every load of it pull
            // all of its full-resolution source textures into memory.
            if (descriptor.ProgramKind == MaterialProgram.ApparelOptimized)
                foreach (string property in compiledMaterial.GetTexturePropertyNames())
                    compiledMaterial.SetTexture(property, null);
            _session.SaveAsset(compiledMaterial, materialPath);
            descriptor.MaterialResourceAddress = "QFSCompiled/Materials/" + materialName;
            if (descriptor.ProgramKind == MaterialProgram.ApparelOptimized)
            {
                var optimized = NativeMaterialPreparation.Prepare(material, _catalog.OptimizedApparelShader);
                _session.SaveAsset(optimized, _session.CreateStagingFolder("Materials") + "/" + materialName + "_optimized.mat");
                descriptor.OptimizedMaterialResourceAddress = "QFSCompiled/Materials/" + materialName + "_optimized";
            }
            if (descriptor.IsBodyMaterial)
            {
                var skinMaterial = UnityEngine.Object.Instantiate(compiledMaterial);
                skinMaterial.shader = _catalog.DirectSkinShader;
                OriginalMaterialProgram.SetLayerCount(skinMaterial, descriptor.LayerCount);
                _session.SaveAsset(skinMaterial, _session.CreateStagingFolder("Materials") + "/" + materialName + "_skin.mat");
                descriptor.DirectSkinMaterialResourceAddress = "QFSCompiled/Materials/" + materialName + "_skin";
            }
            _catalog.Materials.Add(descriptor);
            _staged.Add(descriptor);
            _descriptorByMaterial[materialName] = index;
            return index;
        }

        public int Import(MaterialDescriptor source)
        {
            string materialName = System.IO.Path.GetFileName(source.MaterialResourceAddress);
            if (_descriptorByMaterial.TryGetValue(materialName, out int existing))
                return existing;
            var descriptor = CharacterCompilationSession.Copy(source);
            _session.Retain(CharacterCompilationSession.PublishedAssetPath(descriptor.MaterialResourceAddress, ".mat"));
            if (!string.IsNullOrEmpty(descriptor.OptimizedMaterialResourceAddress))
                _session.Retain(CharacterCompilationSession.PublishedAssetPath(descriptor.OptimizedMaterialResourceAddress, ".mat"));
            if (!string.IsNullOrEmpty(descriptor.DirectSkinMaterialResourceAddress))
                _session.Retain(CharacterCompilationSession.PublishedAssetPath(descriptor.DirectSkinMaterialResourceAddress, ".mat"));
            int index = _catalog.Materials.Count;
            _catalog.Materials.Add(descriptor);
            _descriptorByMaterial[materialName] = index;
            return index;
        }

        private static MaterialProgram ClassifyProgram(string shaderName)
        {
            if (shaderName.EndsWith("/Apparel", StringComparison.Ordinal) || shaderName.EndsWith("/CharacterSkin", StringComparison.Ordinal))
                return MaterialProgram.ApparelOptimized;
            if (shaderName.EndsWith("/Eye", StringComparison.Ordinal))
                return MaterialProgram.Eye;
            return MaterialProgram.Direct;
        }

        internal void FinalizeMaterials()
        {
            if (_staged.Count == 0) return;
            AssetDatabase.SaveAssets();
            foreach (var descriptor in _staged)
            {
                string address = descriptor.ProgramKind == MaterialProgram.ApparelOptimized
                    ? descriptor.OptimizedMaterialResourceAddress : descriptor.MaterialResourceAddress;
                string path = CharacterCompilationSession.StagingRoot + "/Materials/" + System.IO.Path.GetFileName(address) + ".mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null) throw new InvalidOperationException("Prepared material was not imported: " + path);
                if (descriptor.ProgramKind != MaterialProgram.Direct)
                    descriptor.SurfaceTransparent = NativeMaterialPreparation.Transparent(material);
                descriptor.Queue = material.renderQueue;
                descriptor.RenderState = NativeMaterialPreparation.Capture(material);
                descriptor.CaptureLegacyRenderState();
                descriptor.KeywordSignature = string.Join(";", material.shaderKeywords.Where(keyword => !keyword.StartsWith("_NUMBEROFLAYERS_", StringComparison.Ordinal)).OrderBy(keyword => keyword, StringComparer.Ordinal));
            }
        }

        private static string TextureGuid(Material material, string property)
        {
            if (!material.HasProperty(property) || !(material.GetTexture(property) is Texture2D texture))
                return null;
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string guid, out long localId);
            return guid + ":" + localId;
        }

        private static int ReadLayerCount(Material material)
        {
            foreach (string keyword in material.shaderKeywords)
            {
                int index = keyword.IndexOf("_NUMBEROFLAYERS_", StringComparison.Ordinal);
                if (index < 0)
                    continue;
                string suffix = keyword.Substring(index + "_NUMBEROFLAYERS_".Length);
                switch (suffix)
                {
                    case "ZERO": return 0;
                    case "ONE": return 1;
                    case "TWO": return 2;
                    case "THREE": return 3;
                    case "FOUR": return 4;
                }
            }
            return 0;
        }

        private static float ReadFloat(Material material, string property, float defaultValue) =>
            material.HasProperty(property) ? material.GetFloat(property) : defaultValue;

        private static bool IsNormalMapFormat(Texture2D texture)
        {
            string name = texture.graphicsFormat.ToString();
            return name.Contains("DXT5") || name.Contains("BC5");
        }

        private static string BuildSamplerSignature(Material material)
        {
            var builder = new System.Text.StringBuilder();
            Append(builder, "b", "_BaseMap");
            Append(builder, "m", "_MaskMap");
            Append(builder, "n", "_NormalMap");
            return builder.ToString();

            void Append(System.Text.StringBuilder b, string role, string property)
            {
                b.Append(role);
                var texture = material.HasProperty(property) ? material.GetTexture(property) as Texture2D : null;
                if (texture == null)
                {
                    b.Append("|-;");
                    return;
                }
                b.Append('|').Append((int)texture.filterMode)
                    .Append('|').Append((int)texture.wrapModeU).Append('|').Append((int)texture.wrapModeV).Append('|').Append((int)texture.wrapModeW)
                    .Append('|').Append(texture.anisoLevel).Append('|').Append(texture.mipMapBias.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(';');
            }
        }
    }
}
