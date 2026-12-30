using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // Turns a hat style into the matrix that moves the hat's vertices before skinning. The hat is weighted to the head
    // bone only, so moving its vertices in bind space moves it rigidly with the head, at every LOD level and in every
    // exported mesh, without touching bind poses (the head width keys are baked first, so they keep working).
    //
    // Everything turns about the middle of the skull, not the middle of the hat: a hat on a round head slides over it,
    // so tipping it back lifts the front and drops the back the way a real hat does, instead of digging the back of the
    // brim into the neck.
    internal static class HatStylePlacement
    {
        // A bigger hat settles lower on the head and a smaller one perches higher. Centimetres per percent of size.
        public const float SettlePerSizePercent = 0.11f;

        // The skull's middle relative to the head bone, in the rig's axes (x her right, y up, z her front), metres, at
        // the default head. Measured from each body's head mesh (sphere fit of the cranium above the ears).
        static Vector3 SkullOffset(string bodyId) => bodyId == "male" ? MaleSkull : FemaleSkull;
        internal static readonly Vector3 FemaleSkull = new Vector3(0f, 0.126f, 0.019f);
        internal static readonly Vector3 MaleSkull = new Vector3(0f, 0.111f, 0.019f);

        // The head bone's rest pose in the character's space (x her right, y up, z her front, metres), from the body's rig
        // shell, cached per body.
        static readonly Dictionary<CompiledBody, Matrix4x4> HeadRests = new Dictionary<CompiledBody, Matrix4x4>();

        internal static bool TryHeadRest(CompiledBody body, out Matrix4x4 headRest)
        {
            headRest = Matrix4x4.identity;
            if (body == null) return false;
            // Read by the hat map jobs too (HatPrep), which only come once the main thread has found it.
            lock (HeadRests) if (HeadRests.TryGetValue(body, out headRest)) return true;
            if (body.RigShellPrefab == null || body.HeadIndex < 0 || body.HeadIndex >= body.BoneChildPaths.Count) return false;
            var current = body.RigShellPrefab.transform;
            var path = body.BoneChildPaths[body.HeadIndex];
            for (int i = 0; i < path.Count; i++)
            {
                if (path[i] < 0 || path[i] >= current.childCount) return false;
                current = current.GetChild(path[i]);
            }
            headRest = current.localToWorldMatrix;
            lock (HeadRests) HeadRests[body] = headRest;
            return true;
        }

        // headInRig: the head bone's position in rig space at bind time.
        public static Vector3 Pivot(string bodyId, Vector3 headInRig, HatProfile profile) => headInRig + SkullOffset(bodyId) + profile.PivotOffset;

        // A hat turns about the axis of the head's hat line, not straight up: the line where a hat sits runs lower at the
        // back of the head than at the forehead, so the axis leans back. A cap turned round then sits with its strap on
        // the forehead instead of across the eyes. Degrees, from the cap turned round on both bodies.
        public const float TurnAxisLean = 10f;

        // The move in rig space (x her right, y up, z her front). Turn happens first, then the tips, so the pad's
        // directions stay her directions whatever way the hat is turned.
        public static Matrix4x4 RigMatrix(HatStyle style, Vector3 pivot)
        {
            float size = 1f + style.Size / 100f;
            float width = 1f + style.Width / 100f;
            float raise = (style.Raise - style.Size * SettlePerSizePercent) / 100f;
            var lean = Quaternion.Euler(-TurnAxisLean, 0f, 0f);
            var turn = lean * Quaternion.Euler(0f, style.Turn, 0f) * Quaternion.Inverse(lean);
            var rotation = Quaternion.Euler(style.TiltForward, 0f, 0f) * Quaternion.Euler(0f, 0f, -style.TiltSide) * turn;
            return Matrix4x4.Translate(pivot + new Vector3(0f, raise, 0f)) * Matrix4x4.Rotate(rotation)
                * Matrix4x4.Scale(new Vector3(size * width, size, size)) * Matrix4x4.Translate(-pivot);
        }

        // Hat fit off gives back the hats of 1.3.0. One stock hat's mesh has moved since: for 1.4.0 the women's Straw Hat
        // (the fedora) was made smaller and lower by baking this plain move about the skull's middle into its mesh and its
        // stock LOD levels. Hair under it was made for the hat of 1.3.0, and only the hat fit's pressing keeps it inside
        // the lower hat; so with the fit off the hat is put back where 1.3.0 had it (the inverse of the bake, before its
        // hat style), and the hair under it is as clean as in 1.3.0.
        const string BakedFedora = "hat_normal_straw";
        static readonly HatStyle FedoraBake = new HatStyle(0f, 0f, 0f, -2.9f, -3.5f, -1f);

        // In the worn hat's geometry key (and the glasses' key under a styled hat) while the hat is put back.
        public const float Back130KeyMark = -987675f;

        public static bool MovedSince130(string hatDefinitionId) => hatDefinitionId == BakedFedora;

        // Rig space to rig space: where 1.3.0 had the hat. Identity for a hat that has not moved.
        public static Matrix4x4 Back130(string hatDefinitionId, Vector3 pivot) =>
            MovedSince130(hatDefinitionId) ? RigMatrix(FedoraBake, pivot).inverse : Matrix4x4.identity;

        // The same move taken apart, for the hat fit (keep in step with RigMatrix): size and width, the turn about the
        // leaning axis, the tips, and the raise in metres.
        public static void Parts(HatStyle style, out Vector3 scale, out Quaternion turn, out Quaternion tips, out float raise)
        {
            float size = 1f + style.Size / 100f;
            float width = 1f + style.Width / 100f;
            raise = (style.Raise - style.Size * SettlePerSizePercent) / 100f;
            var lean = Quaternion.Euler(-TurnAxisLean, 0f, 0f);
            turn = lean * Quaternion.Euler(0f, style.Turn, 0f) * Quaternion.Inverse(lean);
            tips = Quaternion.Euler(style.TiltForward, 0f, 0f) * Quaternion.Euler(0f, 0f, -style.TiltSide);
            scale = new Vector3(size * width, size, size);
        }
    }
}
