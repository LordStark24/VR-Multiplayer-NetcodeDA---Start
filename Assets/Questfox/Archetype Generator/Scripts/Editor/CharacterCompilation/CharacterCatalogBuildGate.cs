using QFS.CharacterCompilation;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace QFS.Editor
{
    internal sealed class CharacterCatalogBuildGate : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1000;

        public void OnPreprocessBuild(BuildReport report)
        {
            CharacterRenderPipeline.RequireSupported();
            var active = CharacterRenderPipeline.Kind;
            string platform = UnityEditor.BuildPipeline.GetBuildTargetGroup(report.summary.platform).ToString();
            foreach (int level in UnityEngine.QualitySettings.GetActiveQualityLevelsForPlatform(platform))
            {
                var asset = UnityEngine.QualitySettings.GetRenderPipelineAssetAt(level) ?? UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
                if (CharacterRenderPipeline.Identify(asset) != active)
                    throw new BuildFailedException("Archetype Generator cannot build mixed render-pipeline kinds across enabled quality levels.");
            }
            var root = UnityEngine.Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            if (root == null) throw new BuildFailedException("ArchetypeGeneratorRoot not found in a Resources folder");

            var catalog = CharacterCatalogCompiler.CompileOnly();
            if (catalog == null) throw new BuildFailedException("Compiled character content is missing or stale and automatic compilation failed");
            var shader = catalog.OptimizedApparelShader;
            if (shader == null || UnityEditor.ShaderUtil.ShaderHasError(shader)) throw new BuildFailedException("Compiled Apparel shader has errors");
        }
    }
}
