#if QFS_HDRP
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace QFS
{
    [InitializeOnLoad]
    internal sealed class CharacterPreviewAlphaSetup : IProcessSceneWithReport
    {
        private const string DemoGuid = "1f9d7f5d5a5a83e4285997fa13deefd3";
        public int callbackOrder => -1100;

        static CharacterPreviewAlphaSetup()
        {
            EditorSceneManager.sceneOpened += (scene, mode) => Check(scene);
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.ExitingEditMode) return;
                for (int i = 0; i < SceneManager.sceneCount; i++) Check(SceneManager.GetSceneAt(i));
            };
        }

        private static void Check(Scene scene)
        {
            if (AssetDatabase.AssetPathToGUID(scene.path) != DemoGuid || CharacterRenderPipeline.HasPreviewAlpha
                || CharacterRenderPipeline.Kind != CharacterPipelineKind.HighDefinition) return;
            bool ownsPreview = false;
            foreach (var root in scene.GetRootGameObjects())
                if (root.GetComponentInChildren<CharacterRenderTextureManager>(true) != null) ownsPreview = true;
            if (!ownsPreview) return;
            var asset = (HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            string key = "QFS.PreviewAlpha.Cancelled." + UnityObjectId.Of(asset);
            if (SessionState.GetBool(key, false)) return;
            // On Windows, Unity cuts a dialog's message off after about 450 characters, so the dialog only says what's
            // wrong and what each button does; the full explanation goes to the Console first.
            Debug.Log(FullExplanation(asset.name));
            if (!EditorUtility.DisplayDialog("Archetype Generator: HDRP setting for live previews",
                "The live character previews in this demo scene need an alpha channel. Your HDRP asset '" + asset.name
                + "' renders without one, so they stay hidden.\n\n"
                + "Enable Alpha: sets the asset's Color Buffer Format to R16G16B16A16 (uses more GPU memory).\n"
                + "Not Now: changes nothing. The full explanation is in the Console.",
                "Enable Alpha", "Not Now"))
            {
                SessionState.SetBool(key, true);
                return;
            }
            Apply(asset);
        }

        private static string FullExplanation(string assetName) =>
            "Archetype Generator: HDRP setting for live previews.\n"
            + "The character previews in this demo scene (the designer view and the archetype grid) are drawn with a transparent "
            + "background. Your HDRP asset '" + assetName + "' uses a color buffer without an alpha channel, so these previews "
            + "cannot be shown.\n\n"
            + "Enable Alpha: sets Rendering > Color Buffer Format to R16G16B16A16 on '" + assetName + "' and saves the asset. "
            + "Every camera that uses this asset then renders with an alpha channel, which costs more GPU memory and bandwidth. "
            + "Undo with Edit > Undo, or change the setting back on the asset at any time.\n\n"
            + "Not Now: nothing is changed. The previews stay hidden and the Console reports it once. You will be asked again "
            + "the next time the editor starts.\n\n"
            + "Saved character thumbnails, item thumbnails and characters spawned from your own scripts work without this setting.";

        internal static void Apply(HDRenderPipelineAsset asset)
        {
            Undo.RecordObject(asset, "Enable HDRP preview alpha");
            if (GraphicsSettings.currentRenderPipeline == asset)
            {
                System.Action created = null;
                created = () =>
                {
                    RenderPipelineManager.activeRenderPipelineCreated -= created;
                    if (GraphicsSettings.currentRenderPipeline == asset && !CharacterRenderPipeline.HasPreviewAlpha)
                        Debug.LogError("HDRP did not apply the alpha-capable buffer setting for Archetype Generator previews.");
                };
                RenderPipelineManager.activeRenderPipelineCreated += created;
            }
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.colorBufferFormat = RenderPipelineSettings.ColorBufferFormat.R16G16B16A16;
            asset.currentPlatformRenderPipelineSettings = settings;
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report != null) ValidateBuildScene(scene.path, report.summary.platform);
        }

        internal static void ValidateBuildScene(string scenePath, BuildTarget target)
        {
            if (AssetDatabase.AssetPathToGUID(scenePath) != DemoGuid) return;
            string platform = BuildPipeline.GetBuildTargetGroup(target).ToString();
            foreach (int level in QualitySettings.GetActiveQualityLevelsForPlatform(platform))
            {
                var asset = QualitySettings.GetRenderPipelineAssetAt(level) ?? GraphicsSettings.defaultRenderPipeline;
                if (asset is HDRenderPipelineAsset hd && hd.currentPlatformRenderPipelineSettings.colorBufferFormat != RenderPipelineSettings.ColorBufferFormat.R16G16B16A16)
                    throw new BuildFailedException("The Archetype Generator demo scene's live character previews need an alpha channel, but HDRP asset '"
                        + asset.name + "' (quality level " + QualitySettings.names[level] + ") renders without one. Select '" + asset.name
                        + "' and set Rendering > Color Buffer Format to R16G16B16A16, or remove the demo scene from this build.");
            }
        }
    }
}
#endif
