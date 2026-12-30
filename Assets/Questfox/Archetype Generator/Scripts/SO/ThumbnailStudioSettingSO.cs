using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu( fileName ="ThumbnailStudioSetting",menuName = "QFS/ThumbnailStudioSetting")]
    internal class ThumbnailStudioSettingSO : ScriptableObject
    {
        public GameObject studioPrefab;
        public Vector3 faceCamOffset;
        public Vector3 faceFocalPointOffset;
        public Vector3 recipeFaceCamOffset;
        public Vector3 recipeFaceFocalPointOffset;
    }
}
