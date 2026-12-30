using UnityEngine;

namespace QFS
{
    // Force Text projects rewrite a bare Mesh file as YAML when it is imported; a binary-preferring
    // main object keeps the file (and its mesh sub-asset) binary.
    [PreferBinarySerialization]
    internal sealed class CharacterLodMeshSO : ScriptableObject
    {
        public Mesh Mesh;
    }
}
