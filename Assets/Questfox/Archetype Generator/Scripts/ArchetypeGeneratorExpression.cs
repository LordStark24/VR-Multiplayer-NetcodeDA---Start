using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // Drop this on any field to get a list of independently-settable expression blend shapes in
    // the inspector (each entry picks one "EX_" blend shape via dropdown plus a weight) — see
    // ArchetypeGeneratorExpressionDrawer. Same idea as ArchetypeGeneratorExpressionMap, just entry-
    // by-entry instead of a 2D map. In code it just returns the resulting blend shape weights
    // (Dictionary<string, float>, blend shape name -> weight 0-100).
    [Serializable]
    public class ArchetypeGeneratorExpression
    {
        [Serializable]
        private class Entry
        {
            [SerializeField] internal string _blendShapeName;
            [SerializeField] [Range(0f, 100f)] internal float _weight = 100f;
        }

        [SerializeField] private List<Entry> _entries = new();
        [SerializeField] private bool _resetOtherBlendShapes = true;

        public Dictionary<string, float> GetExpressionWeights()
        {
            var result = new Dictionary<string, float>();

            if (_resetOtherBlendShapes)
                foreach (var name in ExpressionBlendShapeDiscovery.GetAvailableExpressionNames())
                    result[name] = 0f;

            foreach (var entry in _entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry._blendShapeName))
                    continue;
                result[entry._blendShapeName] = entry._weight;
            }
            return result;
        }

        public static implicit operator Dictionary<string, float>(ArchetypeGeneratorExpression expression) =>
            expression?.GetExpressionWeights() ?? new Dictionary<string, float>();
    }
}
