using UnityEngine;

namespace QFS
{
    // A hand pose for either arm, in the chest's own directions: x away from the body on this arm's side, y up,
    // z forward. Fingers are degrees per joint.
    internal readonly struct SpeechHandShape
    {
        internal readonly Vector3 Upper, Fore, Fingers, Palm;
        internal readonly float Index, Middle, Ring, Little, Thumb, Spread;

        private SpeechHandShape(Vector3 upper, Vector3 fore, Vector3 fingers, Vector3 palm, float index, float middle, float ring, float little, float thumb, float spread)
        {
            Upper = upper.normalized;
            Fore = fore.normalized;
            Fingers = fingers.normalized;
            Palm = palm.normalized;
            Index = index;
            Middle = middle;
            Ring = ring;
            Little = little;
            Thumb = thumb;
            Spread = spread;
        }

        internal float Curl(int finger) => finger switch { 0 => Index, 1 => Middle, 2 => Ring, _ => Little };

        private static Vector3 V(float x, float y, float z) => new Vector3(x, y, z);

        internal static SpeechHandShape Of(SpeechHandPose pose)
        {
            switch (pose)
            {
                case SpeechHandPose.Chest: return new SpeechHandShape(V(.25f, -.94f, .32f), V(-.65f, .65f, .42f), V(-.84f, .52f, 0f), V(0f, 0f, -1f), 4f, 5f, 7f, 9f, 7f, -.8f);
                case SpeechHandPose.Heart: return new SpeechHandShape(V(.45f, -.85f, .25f), V(-.75f, .5f, .45f), V(-.9f, .42f, .1f), V(-.1f, 0f, -1f), 11f, 12f, 14f, 16f, 6f, 1f);
                case SpeechHandPose.Open: return new SpeechHandShape(V(.40f, -.87f, .28f), V(.50f, .10f, .86f), V(.60f, .02f, .80f), V(-.12f, .96f, .22f), 6f, 11f, 16f, 20f, 2f, 5f);
                case SpeechHandPose.Out: return new SpeechHandShape(V(.90f, -.36f, .24f), V(.90f, .10f, .42f), V(.96f, -.02f, .28f), V(-.12f, .58f, .80f), 4f, 9f, 13f, 16f, 2f, 5f);
                case SpeechHandPose.Up: return new SpeechHandShape(V(.66f, .60f, .45f), V(.30f, .94f, .16f), V(.20f, .97f, .06f), V(-.62f, .04f, .78f), 5f, 9f, 13f, 16f, 2f, 5f);
                case SpeechHandPose.Float: return new SpeechHandShape(V(.62f, -.76f, .20f), V(.78f, -.34f, .52f), V(.90f, .02f, .44f), V(.05f, -.97f, .22f), 3f, 8f, 11f, 13f, 2f, 5f);
                case SpeechHandPose.Ask: return new SpeechHandShape(V(.145f, -.99f, .06f), V(.45f, -.22f, .86f), V(.58f, -.06f, .81f), V(.02f, .98f, .18f), 5f, 9f, 12f, 17f, 3f, 5f);
                case SpeechHandPose.Press: return new SpeechHandShape(V(.35f, -.91f, -.18f), V(.32f, -.60f, .74f), V(.74f, -.06f, .67f), V(0f, -1f, 0f), 3f, 5f, 7f, 10f, 5f, 3f);
                case SpeechHandPose.Swing: return new SpeechHandShape(V(.31f, -.95f, .02f), V(.39f, -.80f, .46f), V(.08f, -.95f, .28f), V(-1f, 0f, -.38f), 11f, 16f, 19f, 24f, 11f, 1.4f);
                case SpeechHandPose.Behind: return new SpeechHandShape(V(.08f, -.9f, -.42f), V(-.4f, -.9f, -.06f), V(-.2f, -1f, 0f), V(-1f, 0f, -.68f), 12f, 15f, 19f, 23f, 12f, 1f);
                case SpeechHandPose.Hip: return new SpeechHandShape(V(.72f, -.60f, -.35f), V(-.35f, -.60f, .70f), V(-.30f, -.42f, .85f), V(-.95f, 0f, -.3f), 10f, 13f, 16f, 18f, 0f, 2f);
                case SpeechHandPose.Gather: return new SpeechHandShape(V(.4f, -.86f, .22f), V(-.23f, .66f, .7f), V(-.44f, .73f, .52f), V(-.54f, .21f, -.82f), 18f, 20f, 23f, 25f, 11f, 2f);
                case SpeechHandPose.Fist: return new SpeechHandShape(V(.38f, -.90f, .22f), V(-.18f, .74f, .65f), V(-.18f, .80f, .57f), V(-.72f, .10f, -.68f), 72f, 74f, 76f, 78f, 34f, 0f);
                case SpeechHandPose.Point: return new SpeechHandShape(V(.34f, -.62f, .70f), V(.02f, .16f, .98f), V(0f, .08f, 1f), V(-.62f, -.78f, .06f), 3f, 62f, 68f, 72f, 26f, 0f);
                case SpeechHandPose.Stop: return new SpeechHandShape(V(.36f, -.74f, .56f), V(.10f, .52f, .85f), V(.05f, .95f, .30f), V(-.08f, -.30f, .95f), 2f, 3f, 4f, 6f, 0f, 4f);
                case SpeechHandPose.Wave: return new SpeechHandShape(V(.70f, -.62f, .34f), V(.34f, .90f, .26f), V(.30f, .95f, .10f), V(-.20f, -.05f, .97f), 3f, 5f, 8f, 11f, 2f, 6f);
                case SpeechHandPose.Shrug: return new SpeechHandShape(V(.32f, -.94f, .10f), V(.74f, .06f, .66f), V(.88f, -.06f, .48f), V(-.05f, .98f, .16f), 5f, 9f, 13f, 16f, 0f, 6f);
                default: return default;
            }
        }
    }
}
