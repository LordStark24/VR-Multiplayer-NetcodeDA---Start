using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QFS
{
    [RequireComponent(typeof(RigDefinitionBuilder))]
    internal class BodyDefinitionBuilder : DefinitionBuilderBase
    {
        public override DefinitionModelType DefinitionModelType => DefinitionModelType.Body;

        public override void ScanAndPopulate()
        {
            base.ScanAndPopulate();

            //Special case: Add Top_Bottom slot ONLY applicable for a Body definition (full clothes replacing top and bottom)
            bool hasTopBottom = base._slots.Exists(s => s.BodySlot == Slots.Top_Bottom);
            if (!hasTopBottom && DefinitionSO is BodyDefinitionSO)
            {
                var topSlot = base._slots.FirstOrDefault(s => s.BodySlot == Slots.Top);
                var bottomSlot = base._slots.FirstOrDefault(s => s.BodySlot == Slots.Bottom);

                List<string> combinedAnchors = new List<string>();
                if (topSlot != null) combinedAnchors.AddRange(topSlot.SlotAnchorNames);
                if (bottomSlot != null) combinedAnchors.AddRange(bottomSlot.SlotAnchorNames);

                base._slots.Add(new BodySlotItem
                {
                    BodySlot = Slots.Top_Bottom,
                    SlotBlendShapes = Array.Empty<SlotBlendShape>(),
                    SlotAnchorNames = combinedAnchors
                });

                //re-finalize the updated blendshapes. Might want to tweak it to not be done twice (here and previously on base method, but not expensive)
                base.DefinitionSO.Slots = _slots.ToArray();
                PopulateGroups(base._blendShapeUsage);
                ApplyAllBlendshapes();
            }
        }
    }
}
