using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static QFS.DefinitionBuilderBase;

namespace QFS
{
    internal sealed class ItemMaterialSetup
    {
        private readonly DefinitionBuilderBase _builder;
        private bool _expanded = true;

        internal ItemMaterialSetup(DefinitionBuilderBase builder)
        {
            _builder = builder;
        }

        internal bool Draw()
        {
            _expanded = EditorGUILayout.Foldout(_expanded, "MATERIAL SETUP", true);
            if (!_expanded) return false;
            var settings = _builder.MaterialSetup;
            Undo.RecordObject(_builder, "Edit Item Material Setup");
            EditorGUI.BeginChangeCheck();
            settings.Body = (BodyDefinitionSO)EditorGUILayout.ObjectField("Target Body", settings.Body, typeof(BodyDefinitionSO), false);
            settings.BaseMap = (Texture2D)EditorGUILayout.ObjectField("Clothing Base Map", settings.BaseMap, typeof(Texture2D), false);
            settings.MaskMap = (Texture2D)EditorGUILayout.ObjectField("Clothing Mask Map", settings.MaskMap, typeof(Texture2D), false);
            settings.NormalMap = (Texture2D)EditorGUILayout.ObjectField("Clothing Normal Map", settings.NormalMap, typeof(Texture2D), false);
            SynchronizeAssignments();
            foreach (var assignment in settings.Assignments)
            {
                string materialName = assignment.Renderer.sharedMaterials[assignment.Index]?.name ?? "Empty";
                assignment.Role = (ItemMaterialRole)EditorGUILayout.EnumPopup($"{assignment.Renderer.name} / {assignment.Index}: {materialName}", assignment.Role);
            }
            if (EditorGUI.EndChangeCheck())
                EditorUtility.SetDirty(_builder);
            bool needsBody = settings.Assignments.Any(value => value.Role == ItemMaterialRole.BodySkin);
            bool canApply = settings.Assignments.Any(value => value.Role != ItemMaterialRole.Keep)
                && (!needsBody || (settings.Body != null && settings.Body.skinMaterial != null));
            using (new EditorGUI.DisabledScope(!canApply))
            {
                if (GUILayout.Button("Apply Material Setup"))
                {
                    Apply();
                    return true;
                }
            }
            return false;
        }

        internal void SynchronizeAssignments()
        {
            var settings = _builder.MaterialSetup;
            var renderers = _builder.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            settings.Assignments.RemoveAll(value => value.Renderer == null || !renderers.Contains(value.Renderer)
                || value.Index >= value.Renderer.sharedMaterials.Length);
            foreach (var renderer in renderers)
                for (int index = 0; index < renderer.sharedMaterials.Length; index++)
                    if (!settings.Assignments.Any(value => value.Renderer == renderer && value.Index == index))
                        settings.Assignments.Add(new MaterialSlotAssignment { Renderer = renderer, Index = index });
        }

        internal void Apply()
        {
            var settings = _builder.MaterialSetup;
            bool usesClothing = settings.Assignments.Any(value => value.Role == ItemMaterialRole.Clothing);
            bool usesSkin = settings.Assignments.Any(value => value.Role == ItemMaterialRole.BodySkin);
            if (usesSkin && (settings.Body == null || settings.Body.skinMaterial == null))
                throw new InvalidOperationException("Choose a Target Body with a skin material.");

            Undo.RecordObject(_builder, "Apply Item Material Setup");
            Undo.RecordObject(_builder.DefinitionSO, "Apply Item Material Setup");
            if (usesClothing)
            {
                ConfigureTexture(settings.BaseMap, TextureImporterType.Default, true);
                ConfigureTexture(settings.MaskMap, TextureImporterType.Default, false);
                ConfigureTexture(settings.NormalMap, TextureImporterType.NormalMap, false);
                if (settings.ClothingMaterial == null || settings.ClothingDefinition != _builder.DefinitionSO)
                {
                    string shaderPath = PackagePaths.PathOf(PackagePaths.ApparelAuthoringShaderGuid);
                    var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
                    if (shader == null) throw new InvalidOperationException("The package's Apparel shader is missing.");
                    var material = new Material(shader);
                    string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(_builder.DefinitionSO));
                    string path = AssetDatabase.GenerateUniqueAssetPath((folder + "/" + _builder.DefinitionSO.name + "_Material.mat").Replace("\\", "/"));
                    AssetDatabase.CreateAsset(material, path);
                    Undo.RegisterCreatedObjectUndo(material, "Create Item Clothing Material");
                    settings.ClothingMaterial = AssetDatabase.LoadAssetAtPath<Material>(path);
                    settings.ClothingDefinition = _builder.DefinitionSO;
                }
                Undo.RecordObject(settings.ClothingMaterial, "Set Item Textures");
                settings.ClothingMaterial.SetTexture("_BaseMap", settings.BaseMap);
                settings.ClothingMaterial.SetTexture("_MaskMap", settings.MaskMap);
                settings.ClothingMaterial.SetTexture("_NormalMap", settings.NormalMap);
                EditorUtility.SetDirty(settings.ClothingMaterial);
            }

            foreach (var group in settings.Assignments.GroupBy(value => value.Renderer))
            {
                var renderer = group.Key;
                var materials = renderer.sharedMaterials;
                Undo.RecordObject(renderer, "Assign Item Materials");
                foreach (var assignment in group)
                    if (assignment.Role == ItemMaterialRole.Clothing)
                        materials[assignment.Index] = settings.ClothingMaterial;
                    else if (assignment.Role == ItemMaterialRole.BodySkin)
                        materials[assignment.Index] = settings.Body.skinMaterial;
                renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            }
            _builder.ScanAndPopulate();
            _builder.ValuesChanged = true;
            EditorUtility.SetDirty(_builder);
            EditorUtility.SetDirty(_builder.DefinitionSO);
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureTexture(Texture2D texture, TextureImporterType type, bool srgb)
        {
            if (texture == null) return;
            var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture)) as TextureImporter;
            if (importer == null) return;
            if (importer.textureType == type && importer.sRGBTexture == srgb
                && (srgb || type == TextureImporterType.NormalMap || importer.textureCompression == TextureImporterCompression.Uncompressed)) return;
            importer.textureType = type;
            importer.sRGBTexture = srgb;
            if (!srgb && type == TextureImporterType.Default)
                importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
    }
}
