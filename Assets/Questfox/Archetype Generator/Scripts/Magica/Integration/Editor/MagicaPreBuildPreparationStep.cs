using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace QFS.MagicaPreBuild
{
    internal sealed class MagicaPreBuildPreparationStep : IPreprocessBuildWithReport
    {
        public int callbackOrder => -999;

        public void OnPreprocessBuild(BuildReport report) => MagicaPreBuildCompiler.PrepareForBuild();
    }
}
