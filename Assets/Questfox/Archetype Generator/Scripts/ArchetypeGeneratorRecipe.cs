using System;
using UnityEngine;

namespace QFS
{
    // Drop this on any field (in any MonoBehaviour or plain serializable class) to get
    // a clickable recipe-picker field in the inspector, no custom Editor required —
    // see ArchetypeGeneratorRecipeDrawer. In code it just behaves like a TextAsset.
    [Serializable]
    public class ArchetypeGeneratorRecipe
    {
        [SerializeField] private TextAsset _asset;

        /// <summary>An empty recipe; choose one in the Inspector, or use the TextAsset constructor in code.</summary>
        public ArchetypeGeneratorRecipe() { }

        /// <summary>
        /// A recipe from a recipe .json file your code loaded, for example with Resources.Load or Addressables.
        /// Give it to CharacterSpawner.SpawnCharacter or CharacterSpawner.SetRecipe.
        /// </summary>
        public ArchetypeGeneratorRecipe(TextAsset asset) => _asset = asset;

        internal TextAsset Asset => _asset;

        public static implicit operator TextAsset(ArchetypeGeneratorRecipe recipe) => recipe?._asset;
    }
}
