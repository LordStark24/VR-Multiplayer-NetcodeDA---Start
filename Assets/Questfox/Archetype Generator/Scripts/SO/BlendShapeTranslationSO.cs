using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Blend Shape Translations")]
    public class BlendShapeTranslationSO : ScriptableObject
    {    
        // MT TODO probably should remove categories
        public enum Categories
        {
            // Face
            Face,
            
            HeadShape,
            JawAndChin,
            Ears,
            Brows,
            Eyes,
            Nose,
            Mouth,
            Cheeks,
            // Clothing
            Clothing,
            
            Tops,
            Bottoms,
            Shoes,
            FullOutfit,
            Accesories,
            // Hair
            Hairs,
            Hair,
            FacialHair,
            // Body
            Body,
            // Expressions
            Expressions,
            FacePresets
        }

        [System.Serializable]
        public class MaxSumPartner
        {
            public string BlendShapeName;

            // Normally MaxSum is a ceiling: this blend shape and the partner may never add up to more
            // than MaxSum — violated only by both being high at once, and resolved by lowering
            // whichever one wasn't just changed. Invert turns MaxSum into a FLOOR instead: the two may
            // never add up to less than MaxSum — violated only by both being low at once (e.g. both at
            // 0), resolved by raising whichever one wasn't just changed. Both at 100, both at 50, or
            // one high/one low are all left alone either way — only the "both low" case is blocked.
            public bool Invert;
        }

        [System.Serializable]
        public class TieMovementPoint
        {
            public float Value;
            public float Result;
        }

        [System.Serializable]
        public class TieMovement
        {
            public string BlendShapeName;
            public List<TieMovementPoint> Values = new();
        }

        [System.Serializable]
        public class Translation
        {
            public string BlendShape;
            public string NegativeBlendShape;
            public string UIName;
            public float LimitMin = 0;
            public float LimitMax = 100;
            public float NegativeLimitMin = 0;
            public float NegativeLimitMax = 100;
            // Flips the slider so LimitMax renders/drags on the left and LimitMin on the right.
            public bool Invert = false;

            // Caps how high this blend shape's value and the values of MaxSumWith's blend shapes can
            // add up to — e.g. MaxSum 100 with MaxSumWith listing "Smile" means pushing this one to 70
            // forces Smile down to 30 if it was higher. -1 means no cap (ignored). The relationship is
            // bidirectional even though it's only authored on one side — changing "Smile" adjusts this
            // one back too (see BlendShapeTranslationSO.GetAllTranslations). Only enforced while editing
            // a concrete (non-archetype) recipe — see RecipeManager.SetBlendShapeWeight and
            // CharacterRecipeSO.EnforceMaxSum — archetypes keep their full authored ranges untouched,
            // and Randomizer re-applies this once it flattens an archetype into an actual recipe.
            public float MaxSum = -1f;
            public List<MaxSumPartner> MaxSumWith = new();

            // With more than one entry, each entry's Values curve result is multiplied together.
            public List<TieMovement> TieMovementTo = new();

            public string GetOppositeName(string name)
            {
                if (name == BlendShape) return NegativeBlendShape;
                if (name == NegativeBlendShape) return BlendShape;

                return null;
            }
        }

        [System.Serializable]
        public class CategoryBlock
        {
            public Categories Category;
            public List<Translation> Translations = new();

            public Translation GetTranslation(string name, out bool negative)
            {
                negative = false;
                foreach (var translation in Translations)
                {
                    if (translation.BlendShape == name)
                        return translation;
                    if (translation.NegativeBlendShape == name)
                    {
                        negative = true;
                        return translation;
                    }
                }
                return null;
            }
        }

        public List<CategoryBlock> BlendShapeTranslations = new();
        public List<CategoryBlock> BlendShapeMagicaActiveOverrideTranslations = new();

        public CategoryBlock GetTranslationCategoryBlock(Categories category)
        {
            foreach (var blendShapeTranslationBlock in BlendShapeTranslations)
                if (blendShapeTranslationBlock.Category == category)
                    return blendShapeTranslationBlock;
            return null;
        }

        public Translation GetTranslation(string name, out bool negative)
        {
            negative = false;
            foreach (var blendShapeTranslationBlock in BlendShapeTranslations)
            {
                var translation = blendShapeTranslationBlock.GetTranslation(name, out negative);
                if (translation != null)
                    return translation;
            }

            return null;
        }

        // Every Translation across every category — used by CharacterRecipeSO.EnforceMaxSum to find
        // the reverse side of a MaxSumWith relationship (i.e. one authored only as A -> [B] still
        // needs changing B to affect A).
        public IEnumerable<Translation> GetAllTranslations()
        {
            foreach (var block in BlendShapeTranslations)
                foreach (var translation in block.Translations)
                    yield return translation;
        }

        // Looks up a blend shape only among the Magica-active override entries — null if this
        // blend shape has no override configured (i.e. it isn't affected while Magica is active).
        public Translation GetMagicaOverrideTranslation(string name, out bool negative)
        {
            negative = false;
            foreach (var blendShapeTranslationBlock in BlendShapeMagicaActiveOverrideTranslations)
            {
                var translation = blendShapeTranslationBlock.GetTranslation(name, out negative);
                if (translation != null)
                    return translation;
            }

            return null;
        }

        // Same as GetTranslation, but when magicaActive is true and this blend shape has a Magica
        // override entry, that override's limits take precedence over the normal translation's.
        public Translation GetTranslation(string name, out bool negative, bool magicaActive)
        {
            if (magicaActive)
            {
                var overrideTranslation = GetMagicaOverrideTranslation(name, out negative);
                if (overrideTranslation != null)
                    return overrideTranslation;
            }

            return GetTranslation(name, out negative);
        }

        // Every blend shape name (positive and negative) that has a Magica-active override entry —
        // i.e. every blend shape GeneratorManager needs to re-clamp the instant Magica activates.
        public IEnumerable<string> GetMagicaOverrideBlendShapeNames()
        {
            foreach (var block in BlendShapeMagicaActiveOverrideTranslations)
            {
                foreach (var translation in block.Translations)
                {
                    if (!string.IsNullOrEmpty(translation.BlendShape))
                        yield return translation.BlendShape;
                    if (!string.IsNullOrEmpty(translation.NegativeBlendShape))
                        yield return translation.NegativeBlendShape;
                }
            }
        }
    }


}
