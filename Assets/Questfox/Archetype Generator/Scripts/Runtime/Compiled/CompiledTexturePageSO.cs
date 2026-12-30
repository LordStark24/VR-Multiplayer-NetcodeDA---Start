using UnityEngine;

namespace QFS
{
    // Binary container: a text-serialized Texture2DArray stores its payload as hex YAML, which the
    // editor parses on every first Resources.Load (about 7 ms per MB on the immediate build path).
    [PreferBinarySerialization]
    internal sealed class CompiledTexturePageSO : ScriptableObject
    {
        public Texture2DArray Array;
    }
}
