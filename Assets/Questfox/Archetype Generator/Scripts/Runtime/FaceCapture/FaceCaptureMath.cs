using UnityEngine;

namespace QFS
{
    internal static class FaceCaptureMath
    {
        internal const float LidFollowDown = .45f;

        internal static Vector2 GazeFromCoefficients(float lookIn, float lookOut, float lookUp, float lookDown, bool leftEye, float yawLimit, float upLimit, float downLimit)
        {
            float yaw = (lookIn - lookOut) * yawLimit;
            if (!leftEye) yaw = -yaw;
            return new Vector2(yaw, lookUp * upLimit - lookDown * downLimit);
        }

        internal static Vector2 ClampGaze(Vector2 gaze, float yawLimit, float upLimit, float downLimit) =>
            new Vector2(Mathf.Clamp(gaze.x, -yawLimit, yawLimit), Mathf.Clamp(gaze.y, -downLimit, upLimit));

        internal static void CoefficientsFromGaze(Vector2 gaze, bool leftEye, float yawLimit, float upLimit, float downLimit,
            out float lookIn, out float lookOut, out float lookUp, out float lookDown)
        {
            float inward = (leftEye ? gaze.x : -gaze.x) / yawLimit;
            lookIn = Mathf.Max(0f, inward);
            lookOut = Mathf.Max(0f, -inward);
            lookUp = Mathf.Max(0f, gaze.y / upLimit);
            lookDown = Mathf.Max(0f, -gaze.y / downLimit);
        }

        internal static float Droop(float pitch, float downLimit)
        {
            float x = Mathf.InverseLerp(3f, downLimit, -pitch);
            return LidFollowDown * x * x * (3f - 2f * x);
        }

        internal static float CombineClosure(float blink, float droop) => 1f - (1f - blink) * (1f - droop);

        // Unchanged up to the knee, then eases off to reach the limit at 1. The slope is 1 at the knee and never negative.
        internal static float LimitOpening(float open, float limit)
        {
            limit = Mathf.Clamp(limit, .5f, 1f);
            float knee = Mathf.Min(.5f, 2f * limit - 1f);
            if (limit == 1f || open <= knee) return open;
            if (open >= 1f) return limit;
            float range = 1f - knee, u = (open - knee) / range;
            return open - (1f - limit) * u * u;
        }

        internal static Quaternion EyeTurn(Quaternion basis, Vector2 gaze) =>
            basis * Quaternion.AngleAxis(gaze.x, Vector3.up) * Quaternion.AngleAxis(-gaze.y, Vector3.right) * Quaternion.Inverse(basis);

        // How much of the gaze's pull on the lids is left: nearly all of it while the eye is open, none once it's shut.
        internal static float LidFollow(float blink) => 1f - blink * blink;

        // How much of its turn the eye keeps under a closing lid. The lids are shaped to close over an eye that looks
        // straight ahead; a turned one pushes its cornea through them.
        internal static float ShutEyeTurn(float blink) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.8f, 1f, blink));

        internal static Quaternion ConvertHeadAxes(Quaternion rotation, Vector3 signs) =>
            new Quaternion(rotation.x * signs.x, rotation.y * signs.y, rotation.z * signs.z, rotation.w);
    }
}
