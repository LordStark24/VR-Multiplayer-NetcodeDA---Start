#if UNITY_EDITOR
using System;
using UnityEngine;

namespace QFS
{
    internal sealed class ThumbnailRig : IDisposable
    {
        public GameObject Root { get; }
        private readonly CharacterRecipeSO _recipe;

        internal ThumbnailRig(GameObject root, CharacterRecipeSO recipe)
        {
            Root = root;
            _recipe = recipe;
        }

        public void Dispose()
        {
            if (Root != null)
            {
                foreach (var spawner in Root.GetComponentsInChildren<CharacterSpawner>(true))
                    spawner.DeleteCharacter();
                UnityEngine.Object.DestroyImmediate(Root);
            }
            if (_recipe != null) RuntimeObjects.Destroy(_recipe);
        }
    }
}
#endif
