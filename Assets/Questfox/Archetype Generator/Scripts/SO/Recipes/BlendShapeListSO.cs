using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using static QFS.CharacterRecipeSO;

namespace QFS
{
    internal class BlendShapeListSO : ScriptableObject
    {
        public Slots Slot;
        public List<BlendShapesData> BlendShapeData = new();
        public EyeColorPreset EyeColor = new();
        public Texture2D Thumbnail;
        public bool IsArchetype;
        public bool IsCustom = true;

        public void Populate(CharacterRecipeBodySlotData slot, bool isArchetype, EyeColorPreset eyeColor = null)
        {
            Slot = slot.Slot;
            BlendShapeData.Clear();
            IsArchetype = isArchetype;
            EyeColor = eyeColor != null ? eyeColor.Copy() : new EyeColorPreset();

            foreach(var blendShape in slot.BlendShapeData)
                BlendShapeData.Add(blendShape.Copy());
        }

        public bool Compare(BlendShapeListSO other)
        {
            if (other == null) return false;
            if (Slot != other.Slot) return false;
            if (!CompareEyeColor(EyeColor, other.EyeColor)) return false;
            if (BlendShapeData.Count != other.BlendShapeData.Count) return false;

            for (int i = 0; i < BlendShapeData.Count; i++)
            {
                if (!CompareBlendShapeData(BlendShapeData[i], other.BlendShapeData[i]))
                    return false;
            }

            return true;
        }

        // Unlike Compare(), only requires agreement on shared blend shape names (ignoring count/order/eye color).
        public bool BlendShapesMatchByName(BlendShapeListSO other)
        {
            if (other == null || Slot != other.Slot) return false;

            foreach (var mine in BlendShapeData)
            {
                var theirs = other.BlendShapeData.Find(b => b.BlendShapeName == mine.BlendShapeName);
                if (theirs != null && !CompareRangedFloat(mine.BlendShapeWeight, theirs.BlendShapeWeight))
                    return false;
            }

            return true;
        }
        
        public bool MatchesLiveBlendShapes(List<BlendShapesData> liveBlendShapes)
        {
            foreach (var live in liveBlendShapes)
            {
                var stored = BlendShapeData.Find(b => b.BlendShapeName == live.BlendShapeName);
                if (stored != null && (live.BlendShapeWeight.Min != stored.BlendShapeWeight.Min || live.BlendShapeWeight.Max != stored.BlendShapeWeight.Max))
                    return false;
            }

            return true;
        }

        private static bool CompareBlendShapeData(BlendShapesData a, BlendShapesData b)
        {
            return a.BlendShapeName == b.BlendShapeName && CompareRangedFloat(a.BlendShapeWeight, b.BlendShapeWeight);
        }

        private static bool CompareEyeColor(EyeColorPreset a, EyeColorPreset b)
        {
            return CompareRangedFloat(a.IrisRadius, b.IrisRadius)
                && CompareRangedFloat(a.IrisSoftness, b.IrisSoftness)
                && CompareRangedFloat(a.IrisDepth, b.IrisDepth)
                && CompareRangedFloat(a.IrisDetail, b.IrisDetail)
                && CompareRangedFloat(a.IrisDetailDensity, b.IrisDetailDensity)
                && CompareRangedFloat(a.PupilRadius, b.PupilRadius)
                && CompareRangedFloat(a.PupilSoftness, b.PupilSoftness)
                && CompareRangedFloat(a.SpecRadius, b.SpecRadius)
                && CompareRangedFloat(a.SpecSoftness, b.SpecSoftness)
                && CompareRangedFloat(a.ShadowRadius, b.ShadowRadius)
                && CompareRangedFloat(a.ShadowOffset, b.ShadowOffset)
                && CompareRangedFloat(a.ShadowSoftness, b.ShadowSoftness)
                && CompareRangedFloat(a.ShadowLightness, b.ShadowLightness);
        }

        private static bool CompareRangedFloat(RangedFloat a, RangedFloat b)
        {
            return Mathf.Approximately(a.Min, b.Min) && Mathf.Approximately(a.Max, b.Max);
        }
    }
}
