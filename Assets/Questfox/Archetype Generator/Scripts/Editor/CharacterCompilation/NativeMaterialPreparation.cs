using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace QFS.CharacterCompilation
{
    internal static class NativeMaterialPreparation
    {
        internal static void Validate(Material material)
        {
            CharacterRenderPipeline.RequireSupported();
#if QFS_HDRP
            if (CharacterRenderPipeline.Kind == CharacterPipelineKind.HighDefinition)
            {
                if (!UnityEngine.Rendering.HighDefinition.HDMaterial.ValidateMaterial(material))
                    throw new InvalidOperationException(material.name + ": HDRP does not manage this shader");
                return;
            }
#endif
#if QFS_URP
            if (CharacterRenderPipeline.Kind == CharacterPipelineKind.Universal)
            {
                var editor = (MaterialEditor)UnityEditor.Editor.CreateEditor(material);
                try
                {
                    var gui = editor.customShaderGUI;
                    if (gui == null || gui.GetType().Assembly.GetName().Name != "Unity.RenderPipelines.Universal.Editor")
                        throw new InvalidOperationException(material.name + ": active URP material validator was not selected");
                    gui.ValidateMaterial(material);
                }
                finally { UnityEngine.Object.DestroyImmediate(editor); }
            }
#endif
        }

        internal static Material Prepare(Material source, Shader shader)
        {
            var material = new Material(source) { shader = shader };
            try
            {
                material.shaderKeywords = material.shaderKeywords.Where(keyword => !keyword.StartsWith("_NUMBEROFLAYERS_", StringComparison.Ordinal)).ToArray();
                Validate(material);
                material.renderQueue = source.renderQueue;
                foreach (string property in material.GetTexturePropertyNames()) material.SetTexture(property, null);
                return material;
            }
            catch { UnityEngine.Object.DestroyImmediate(material); throw; }
        }

        internal static bool Transparent(Material material)
        {
            string property = CharacterRenderPipeline.Kind == CharacterPipelineKind.HighDefinition ? "_SurfaceType" : "_Surface";
            bool transparent = material.HasProperty(property) && material.GetFloat(property) != 0f;
            string tag = material.GetTag("RenderType", false);
            if (transparent != (tag == "Transparent") || transparent != material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")
                || transparent != (material.renderQueue > (int)RenderQueue.GeometryLast))
                throw new InvalidOperationException(material.name + ": inconsistent native surface, keyword, queue or RenderType");
            return transparent;
        }

        internal static MaterialRenderState Capture(Material material)
        {
            var members = new List<MaterialRenderState.Member>();
            var shader = material.shader;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string name = shader.GetPropertyName(i);
                if (Appearance(name) || name == "_DoubleSidedGIMode") continue;
                var type = shader.GetPropertyType(i);
                var member = new MaterialRenderState.Member { Name = "property:" + name, Type = (int)type };
                switch (type)
                {
                    case ShaderPropertyType.Color: member.Value = material.GetColor(name); break;
                    case ShaderPropertyType.Vector: member.Value = material.GetVector(name); break;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range: member.Value.x = material.GetFloat(name); break;
                    case ShaderPropertyType.Int: member.Value.x = material.GetInteger(name); break;
                    case ShaderPropertyType.Texture:
                        var texture = material.GetTexture(name);
                        member.Text = texture == null ? string.Empty : GlobalObjectId.GetGlobalObjectIdSlow(texture).ToString();
                        var scale = material.GetTextureScale(name); var offset = material.GetTextureOffset(name);
                        member.Value = new Vector4(scale.x, scale.y, offset.x, offset.y);
                        break;
                }
                members.Add(member);
            }
            members.Add(new MaterialRenderState.Member { Name = "queue", Value = new Vector4(material.renderQueue, 0, 0, 0) });
            foreach (string keyword in material.shaderKeywords.Where(keyword => !keyword.StartsWith("_NUMBEROFLAYERS_", StringComparison.Ordinal)))
                members.Add(new MaterialRenderState.Member { Name = "keyword:" + keyword });
            for (int i = 0; i < material.passCount; i++)
            {
                string name = material.GetPassName(i);
                members.Add(new MaterialRenderState.Member { Name = "pass:" + name, Value = new Vector4(material.GetShaderPassEnabled(name) ? 1 : 0, 0, 0, 0) });
            }
            using var serialized = new SerializedObject(material);
            var tags = serialized.FindProperty("stringTagMap");
            for (int i = 0; i < tags.arraySize; i++)
            {
                var tag = tags.GetArrayElementAtIndex(i);
                members.Add(new MaterialRenderState.Member { Name = "tag:" + tag.FindPropertyRelative("first").stringValue, Text = tag.FindPropertyRelative("second").stringValue });
            }
            return new MaterialRenderState(members.OrderBy(member => member.Name, StringComparer.Ordinal).ToArray(), material.doubleSidedGI);
        }

        private static bool Appearance(string name)
        {
            if (name == "_NUMBEROFLAYERS" || name == "_BaseMap" || name == "_MaskMap" || name == "_NormalMap"
                || name == "_TableTex" || name == "_RecordId" || name == "_RecordChannel"
                || name == "_NormalDefault" || name == "_MaskDefault") return true;
            foreach (string prefix in new[] { "_Base", "_L1", "_L2", "_L3", "_L4" })
                if (name == prefix + "Tint" || name == prefix + "Metallic" || name == prefix + "Smoothness") return true;
            foreach (string prefix in new[] { "_Base", "_Mask", "_Normal" })
                for (int i = 0; i < 4; i++) if (name == prefix + i) return true;
            return false;
        }
    }
}
