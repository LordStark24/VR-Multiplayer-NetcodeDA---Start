using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Categories/Subcategory")]
    internal class SubcategorySO : ScriptableObject
    {
        public Sprite Icon;
        public string Name;
        public BlendShapeTranslationSO.Categories Category;
        public DefinitionModelType DefinitionModelType = DefinitionModelType.None;
        public CameraPosition CameraPosition = CameraPosition.Body;
        public BodyDefinitionSO[] ExcludeFromBody = Array.Empty<BodyDefinitionSO>();
        public UICategoryBase Prefab;
    }
}
