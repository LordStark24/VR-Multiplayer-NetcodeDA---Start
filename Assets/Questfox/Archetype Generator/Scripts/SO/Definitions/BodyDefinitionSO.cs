using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Builder Definitions/Body Definition")]
    public class BodyDefinitionSO : DefinitionBaseSO
    {
        public Sprite bodyIcon;
        public Material skinMaterial;
#if UNITY_EDITOR
        public SkinDetailProfileSO SkinDetailProfile;
#endif
        public GameObject EyesTemplate;
        public int DefaultSkinColorId = -1;
        public int DefaultLipsColorId = -1;
        public int DefaultEyebrowColorId = -1;
        public int DefaultPupilsColorId = -1;
        [SerializeField, ColorUsage(false)] public Color EyebrowColorOffset;

        public bool UsesBangs;
    }
}
