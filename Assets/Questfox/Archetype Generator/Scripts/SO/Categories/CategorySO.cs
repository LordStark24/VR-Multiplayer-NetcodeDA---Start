using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Categories/Category")]
    internal class CategorySO : ScriptableObject
    {
        public string CategoryName;
        public BlendShapeTranslationSO.Categories Category;
        public CameraPosition CameraPosition = CameraPosition.Body;
        public BodyDefinitionSO[] ExcludeFromBody = Array.Empty<BodyDefinitionSO>();
        public List<SubcategorySO> SubCategories = new List<SubcategorySO>();
        public Sprite Icon;
    }
}
