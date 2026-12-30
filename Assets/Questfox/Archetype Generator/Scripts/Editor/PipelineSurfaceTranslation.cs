using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class PipelineSurfaceTranslation
    {
        internal static bool IsApparel(Material material) => material.shader.name.EndsWith("/Apparel", StringComparison.Ordinal)
            || material.shader.name.EndsWith("/CharacterApparel", StringComparison.Ordinal);

        internal static bool NeedsPreserveOffGraph(Material material) => IsApparel(material)
            && CharacterRenderPipeline.Kind == CharacterPipelineKind.Universal && Read(material, "_Surface", 0) != 0
            && Read(material, "_BlendModePreserveSpecular", 1) == 0;

        internal static void Translate(Material source, Material copy, CharacterPipelineKind author)
        {
            if (!IsApparel(source)) return;
            var controls = new Dictionary<string, float>(StringComparer.Ordinal);
            if (author == CharacterPipelineKind.Universal)
            {
                bool transparent = Read(source, "_Surface", 0) != 0;
                int blend = (int)Read(source, "_Blend", 0);
                bool preserve = Read(source, "_BlendModePreserveSpecular", 1) != 0;
                if (transparent && blend != 0 && blend != 2) Fail(source, "_Blend=" + blend);
                int cull = (int)Read(source, "_Cull", 0);
                float clip = Read(source, "_AlphaClip", 0);
                float depth = Read(source, "_ZWriteControl", 1);
                float ztest = Read(source, "_ZTest", 4);
                float offset = source.renderQueue - (transparent ? 3000 : clip != 0 ? 2450 : 2000);
                if (!transparent && (ztest != 4 || depth == 2 || offset != 0)) Fail(source, "opaque depth test/write or queue offset");
                if (Mathf.Abs(offset) > 100) Fail(source, "queue offset=" + offset);
                if (Read(source, "_CastShadows", 1) == 0 || Read(source, "_ReceiveShadows", 1) == 0) Fail(source, "material shadow overrides");
                controls["_SurfaceType"] = transparent ? 1 : 0;
                controls["_BlendMode"] = blend == 2 ? 1 : 0;
                controls["_EnableBlendModePreserveSpecularLighting"] = preserve ? 1 : 0;
                controls["_DoubleSidedEnable"] = cull == 0 ? 1 : 0;
                controls["_DoubleSidedNormalMode"] = 2;
                controls["_DoubleSidedGIMode"] = 2;
                controls["_OpaqueCullMode"] = cull == 0 ? 2 : cull;
                controls["_TransparentCullMode"] = cull == 0 ? 2 : cull;
                controls["_AlphaCutoffEnable"] = clip;
                controls["_TransparentZWrite"] = depth == 1 ? 1 : 0;
                controls["_ZTestTransparent"] = ztest;
                controls["_TransparentSortPriority"] = transparent ? offset : 0;
            }
            else if (author == CharacterPipelineKind.HighDefinition)
            {
                bool transparent = Read(source, "_SurfaceType", 0) != 0;
                int blend = (int)Read(source, "_BlendMode", 0);
                bool preserve = Read(source, "_EnableBlendModePreserveSpecularLighting", 1) != 0;
                if (transparent && (blend == 4 || blend != 0 && blend != 1 || blend == 1 && preserve)) Fail(source, "_BlendMode=" + blend + ", preserve=" + preserve);
                if (Read(source, "_RefractionModel", 0) != 0) Fail(source, "refraction");
                if (Read(source, "_DoubleSidedEnable", 0) != 0 && Read(source, "_DoubleSidedNormalMode", 2) != 2) Fail(source, "backface normal mode");
                float clip = Read(source, "_AlphaCutoffEnable", 0);
                float offset = transparent ? Read(source, "_TransparentSortPriority", 0) : 0;
                int expectedQueue = transparent ? 3000 + (int)offset : clip != 0 ? 2475 : 2225;
                if (source.renderQueue != expectedQueue) Fail(source, "render-pass category or custom queue=" + source.renderQueue);
                controls["_Surface"] = transparent ? 1 : 0;
                controls["_Blend"] = blend == 1 ? 2 : preserve ? 1 : 0;
                controls["_BlendModePreserveSpecular"] = preserve ? 1 : 0;
                controls["_Cull"] = Read(source, "_DoubleSidedEnable", 0) != 0 ? 0 : Read(source, transparent ? "_TransparentCullMode" : "_OpaqueCullMode", 2);
                controls["_AlphaClip"] = clip;
                controls["_ZWriteControl"] = !transparent || Read(source, "_TransparentZWrite", 0) != 0 ? 1 : 2;
                controls["_ZTest"] = transparent ? Read(source, "_ZTestTransparent", 4) : 4;
                controls["_QueueOffset"] = offset;
                controls["_QueueControl"] = 0;
                controls["_CastShadows"] = 1;
                controls["_ReceiveShadows"] = 1;
                if (!transparent) copy.renderQueue = clip != 0 ? 2450 : 2000;
            }
            else throw new InvalidOperationException("Surface translation requires URP or HDRP authoring.");
            using var serialized = new SerializedObject(copy);
            var values = serialized.FindProperty("m_SavedProperties.m_Floats");
            foreach (var pair in controls)
            {
                int index = 0;
                for (; index < values.arraySize; index++)
                    if (values.GetArrayElementAtIndex(index).FindPropertyRelative("first").stringValue == pair.Key) break;
                if (index == values.arraySize) values.InsertArrayElementAtIndex(index);
                var element = values.GetArrayElementAtIndex(index);
                element.FindPropertyRelative("first").stringValue = pair.Key;
                element.FindPropertyRelative("second").floatValue = pair.Value;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static float Read(Material material, string property, float fallback)
        {
            if (material.HasProperty(property)) return material.GetFloat(property);
            return fallback;
        }

        private static void Fail(Material material, string setting) => throw new InvalidOperationException(
            "Material '" + material.name + "' cannot be exported across pipelines: " + setting);
    }
}
