using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class ColliderBlendShapeAdaptingController : MonoBehaviour
    {
        [Serializable]
        public class BlendShapeMapping
        {
            public string BlendShapeName;

            [Tooltip("Local position/rotation/scale this collider should have when this blend shape alone is fully at weight 100. Combined with the controller's Standard transform additively — see the Mappings tooltip.")]
            public Vector3 Position;
            public Vector3 Rotation;
            public Vector3 Scale = Vector3.one;

        }

        [Tooltip("The renderer whose blend shape weights drive this collider's transform.")]
        public SkinnedMeshRenderer TargetRenderer;

        [Tooltip("Transform to reposition/rotate/scale. Defaults to this GameObject's own transform if left empty.")]
        public Transform ColliderTransform;

        [Tooltip("Local position/rotation/scale used when every mapping below is at weight 0. Each mapping's Position/Rotation/Scale is this transform's value when that blend shape alone is at weight 100.")]
        public Vector3 StandardPosition;
        public Vector3 StandardRotation;
        public Vector3 StandardScale = Vector3.one;

        [Tooltip("Each mapping contributes weight * (its Position/Rotation/Scale - Standard), and all contributions are summed with Standard — additive, not averaged. So with Standard X 0.1, a \"Fat\" mapping of 0.2 and a \"Hips\" mapping of 0.3, having both blend shapes fully at 100 gives 0.1 + (0.2-0.1) + (0.3-0.1) = 0.4.")]
        public List<BlendShapeMapping> Mappings = new();

    }
}
