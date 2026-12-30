using System;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace QFS.CharacterCompilation
{
    // Fails a build (and Play entry) on exactly the LOD settings a spawn would reject.
    internal sealed class CharacterLodSceneGate : IProcessSceneWithReport
    {
        public int callbackOrder => 0;
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            CharacterCatalogSO catalog = null;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var owner in root.GetComponentsInChildren<GeneratorManager>(true))
                {
                    if (!owner.TryGetComponent(out LODGroup group)) continue;
                    catalog ??= CharacterContent.LoadCatalog() ?? throw new BuildFailedException("Character LOD catalog is missing.");
                    var layout = catalog.LodLayout;
                    try { owner.LodState.Prepare(group, layout, CharacterAssembly.LodLevelCount(layout, owner.LodLevelLimit)); }
                    catch (InvalidOperationException failure) { throw new BuildFailedException(owner.name + ": " + failure.Message); }
                }
        }
    }
}
