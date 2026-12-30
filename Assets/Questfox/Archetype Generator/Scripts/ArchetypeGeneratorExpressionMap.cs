using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // Drop this on any field to get a draggable 2D expression map in the inspector, with a live
    // preview render of the default character making that expression — see
    // ArchetypeGeneratorExpressionMapDrawer. In code it just returns the resulting blend shape
    // weights (Dictionary<string, float>, blend shape name -> weight 0-100).
    [Serializable]
    public class ArchetypeGeneratorExpressionMap
    {
        [SerializeField] private Vector2 _position;
        [SerializeField, Range(0f, 1f)] private float _mouthOpen = 1f;

        public Vector2 Position => _position;
        public float MouthOpen => _mouthOpen;

        public Dictionary<string, float> GetExpressionWeights()
        {
            var weights = ExpressionBlendSpace.ComputeWeights(_position, _mouthOpen);
            var result = new Dictionary<string, float>(weights.Count);
            foreach (var kvp in weights)
                result[kvp.Key] = kvp.Value * 100f;
            return result;
        }

        public static implicit operator Dictionary<string, float>(ArchetypeGeneratorExpressionMap map) =>
            map?.GetExpressionWeights() ?? new Dictionary<string, float>();
    }
}
