using System.Collections.Generic;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    internal sealed class CharacterCompilationManifestSO : ScriptableObject
    {
        public List<string> Paths = new List<string>();
    }
}
