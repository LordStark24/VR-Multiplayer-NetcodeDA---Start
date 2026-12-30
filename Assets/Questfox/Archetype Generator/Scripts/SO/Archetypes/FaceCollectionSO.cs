using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace QFS
{
    /// <summary>
    /// Defines distributions for face-sculpt blend shapes (FC_ prefix).
    /// Reuses <see cref="CollectionBlendShapeEntry"/> from BodyCollectionSO.cs.
    /// </summary>
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Archetypes/Face Collection")]
    internal class FaceCollectionSO : ScriptableObject
    {
        [FormerlySerializedAs("PaletteName")]
        public string CollectionName;
        public List<CollectionBlendShapeEntry> BlendShapeRanges;
    }
}
