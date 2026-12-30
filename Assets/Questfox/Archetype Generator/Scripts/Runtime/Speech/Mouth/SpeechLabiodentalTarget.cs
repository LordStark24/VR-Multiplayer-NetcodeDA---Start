using System;

namespace QFS
{
    internal static class SpeechLabiodentalTarget
    {
        internal const float Jaw = .1f;
        private static readonly float[] Pose = CreatePose(.43f);
        // The male lower lip has further to travel to the upper incisors.
        private static readonly float[] MalePose = CreatePose(.88f);

        private static float[] CreatePose(float roll)
        {
            var pose = new float[FaceCaptureShapes.ArKitCount];
            // Roll the centre of the lower lip to the incisors. A small lift at the
            // corners offsets the jaw and roll so the sound keeps the speaker's expression.
            pose[(int)FaceCaptureShape.MouthRollLower] = roll;
            pose[(int)FaceCaptureShape.MouthClose] = .063f;
            pose[(int)FaceCaptureShape.MouthShrugLower] = .10f;
            pose[(int)FaceCaptureShape.MouthPressLeft] = pose[(int)FaceCaptureShape.MouthPressRight] = .14f;
            pose[(int)FaceCaptureShape.MouthPucker] = .10f;
            pose[(int)FaceCaptureShape.MouthShrugUpper] = .80f;
            pose[(int)FaceCaptureShape.MouthUpperUpLeft] = pose[(int)FaceCaptureShape.MouthUpperUpRight] = .14f;
            pose[(int)FaceCaptureShape.MouthSmileLeft] = pose[(int)FaceCaptureShape.MouthSmileRight] = .12f;
            pose[(int)FaceCaptureShape.JawOpen] = Jaw;
            return pose;
        }

        internal static bool AvailableOn(CharacterFaceCaptureChannels face)
        {
            for (int output = 0; output < Pose.Length; output++)
                if (Pose[output] != 0f && !face.Deforms(output)) return false;
            return true;
        }

        internal static void Write(float amount, float[] arkit, bool male = false)
        {
            var pose = male ? MalePose : Pose;
            if (amount == 1f) Array.Copy(pose, arkit, pose.Length);
            else for (int output = 0; output < pose.Length; output++) arkit[output] = pose[output] * amount;
        }

        // The F channel already ramps on both sides of the hold. Ease from the viseme
        // into the same lip tuck used on the hold instead of swapping the entire mouth.
        internal static void Approach(float ff, float amount, float[] arkit, bool male = false)
        {
            if (amount <= 0f || ff <= .66f * amount) return;
            float blend = UnityEngine.Mathf.InverseLerp(.66f * amount, amount, ff);
            var pose = male ? MalePose : Pose;
            for (int i = 0; i < pose.Length; i++)
                arkit[i] += (pose[i] * amount - arkit[i]) * blend;
        }
    }
}
