using System.Collections.Generic;
using UnityEngine;

namespace QFS.CharacterCompilation
{
    /// <summary>Keeps a compilation's loaded inputs and its unsaved catalog alive across the import passes its
    /// own writes trigger. The first compile after a large package import (Unity 6000.3) runs while the editor
    /// unloads assets that only managed code references: loaded definitions and the in-memory catalog were
    /// destroyed mid-compile. Objects reachable from a DontSave object are never unloaded.</summary>
    internal sealed class CompilationRoots : ScriptableObject
    {
        [SerializeField] private List<Object> _objects = new List<Object>();

        internal static CompilationRoots Create()
        {
            var roots = CreateInstance<CompilationRoots>();
            roots.hideFlags = HideFlags.HideAndDontSave;
            return roots;
        }

        internal void Hold(IEnumerable<Object> objects) => _objects.AddRange(objects);
        internal void Hold(Object value) => _objects.Add(value);
    }
}
