using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [Serializable]
    public class BlendShapesData
    {
        public string BlendShapeName;
        public RangedFloat BlendShapeWeight = new();

        public BlendShapesData Copy() => new BlendShapesData() { BlendShapeName = this.BlendShapeName, BlendShapeWeight = new RangedFloat(this.BlendShapeWeight.Min, this.BlendShapeWeight.Max)};
    }
}
