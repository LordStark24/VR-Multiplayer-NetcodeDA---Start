using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class ExpressionBlendShapeDiscovery
    {
        private static string[] _cachedNames;

        public static string[] GetAvailableExpressionNames()
        {
            if (_cachedNames != null)
                return _cachedNames;

            var root = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
#if UNITY_EDITOR
            _cachedNames = ScanBodyPrefabs(root?.bodyDefinitions);
#else
            _cachedNames = root?.expressionBlendShapeNames ?? Array.Empty<string>();
#endif
            return _cachedNames;
        }

#if UNITY_EDITOR
        public static string[] ScanBodyPrefabs(IEnumerable<BodyDefinitionSO> bodies)
        {
            var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (bodies != null)
            {
                foreach (var body in bodies)
                {
                    if (body == null || body.PrefabTemplate == null)
                        continue;

                    foreach (var renderer in body.PrefabTemplate.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        Mesh mesh = renderer.sharedMesh;
                        if (mesh == null) continue;

                        for (int i = 0; i < mesh.blendShapeCount; i++)
                        {
                            string name = mesh.GetBlendShapeName(i);
                            if (name.StartsWith(CharacterAPI.BLENDSHAPE_PREFIX_EXPRESSIONS, StringComparison.OrdinalIgnoreCase))
                                names.Add(name);
                        }
                    }
                }
            }

            var result = new string[names.Count];
            names.CopyTo(result);
            return result;
        }
#endif
    }
}
