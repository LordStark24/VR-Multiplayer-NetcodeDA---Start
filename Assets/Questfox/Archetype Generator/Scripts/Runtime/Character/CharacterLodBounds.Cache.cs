using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static partial class CharacterLodBounds
    {
        internal sealed class Cache
        {
            internal readonly Dictionary<RenderGroupInstance, CacheEntry> Entries = new Dictionary<RenderGroupInstance, CacheEntry>();
            internal readonly Dictionary<int, Matrix4x4> Bones = new Dictionary<int, Matrix4x4>();
            internal CharacterRigBinding BoneRig;
            internal int BoneRevision;
            internal Matrix4x4 BoneToActor;

            internal bool PrepareBones(CharacterRigBinding rig, Matrix4x4 toActor)
            {
                if (BoneRig == rig && BoneRevision == rig.RestRevision && Same(BoneToActor, toActor)) return false;
                Bones.Clear(); BoneRig = rig; BoneRevision = rig.RestRevision; BoneToActor = toActor;
                return true;
            }

            internal Matrix4x4 BoneToActorFor(int bone)
            {
                if (!Bones.TryGetValue(bone, out var matrix)) Bones[bone] = matrix = BoneToActor * BoneRig.RestBoneToRoot(bone);
                return matrix;
            }
        }
    }
}
