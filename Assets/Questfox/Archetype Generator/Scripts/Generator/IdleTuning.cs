// The preview idle's shared settings (Idle Variety): every preview character, the creator's and the eight in the
// archetype view, reads them every frame, so a change shows on all of them at once.
// The values written below are the shipping defaults (tuned live, 2026-11-12; the requester's own values of 2026-11-13
// for rests, moves, look-around and head tilt; the look-around rate recalibrated the same day, 1.8 = her old 2.29; rest
// spots, big moves and the hands from the idle feel tests of 2026-11-18). To change what ships, change them here,
// nowhere else.
namespace QFS
{
    [System.Serializable]
    internal sealed class IdleTuning
    {
        // Rests: between moves she settles into the calmest stretch of the idle (frames 252-303, the Settle frames,
        // ending on the most symmetric pose) and plays it very slowly, so she still drifts and breathes while head,
        // eyes and blinks stay alive.
        public bool Rests = true;
        public float RestMinSeconds = 3.2f;     // each rest lasts a random time between these two
        public float RestMaxSeconds = 11.5f;
        public float RestPlaybackSpeed = 0.2f;     // how fast the calm stretch plays during a rest (1 = as recorded)
        // Rest spots (2026-11-18): on, rests also use other calm windows of the clip besides Settle (Idle Variety's
        // RestSpot: the end of Calm front, and holds inside three of the moves); off, every rest is Settle.
        public bool SeveralRestSpots = true;
        // Moves between two rests: one, or now and then two in a row (a new draw after every rest).
        public float TwoMovesChance = 0.25f;       // chance of two moves between rests instead of one (0 = always one, 1 = always two)

        // Moves.
        public float BigSwayChance = 0.28f;        // chance that a move is a big sway rather than a small settle
        public float MoveSpeed = 0.96f;            // tempo of the moves (1 = as recorded)
        public float SwaySize = 0.78f;          // share of the moves' amplitude (1 = full; the rest holds a near-average pose)

        // Weight shift: her own hips crossing to the other leg now and then (Leg Switch = Weight Shift).
        public bool WeightShift = false;
        public float ShiftGapCalmMinSeconds = 22f; // seconds between crossings for a calm character (random in the range)
        public float ShiftGapCalmMaxSeconds = 40f;
        public float ShiftGapLivelyMinSeconds = 9f; // the same for a lively character
        public float ShiftGapLivelyMaxSeconds = 18f;

        // Look-around: how often she breaks eye contact, her eyes going somewhere else (a quick glance aside or a look
        // away), all of them together: about 4 times a minute at 1, twice as often at 2, never at 0 (blinks, the cursor and
        // edit focus aside). Recalibrated 2026-11-13: before, it only spaced out the look aways, and the eyes' own
        // glances ran on a clock of their own, so the breaks per minute hardly changed (7-10 at every rate); 1.8 now
        // matches the old 2.29. Her head-only glances (eyes kept on the viewer) come with it too.
        public float LookAroundRate = 1.8f;
        // How long a look away holds on its spot (1 = as first designed: about 1-1.8 s; 3 = about 3-5.4 s), long enough
        // for the head poses to show there. Quick glances keep their length.
        public float LookHoldLength = 3f;
        // How a look away turns (2026-11-13): each turn, out and back, eases in and out. 1 = the default pace, a peak
        // about 35 % below the old turn's (about 1.8 matches the old peak; the old turn also left at full pace).
        public float LookTurnSpeed = 1f;
        // How much that pace varies from turn to turn (1 = within +-18 %, 0 = every turn the same).
        public float LookTurnVariety = 1f;

        // Expressive head: while she looks at the viewer, her head drifts slowly between poses that carry a feeling
        // (a curious tilt, a shy chin-down, a confident chin-up, a playful three-quarter turn, a settling nod) while her
        // eyes stay on the viewer; while a look away holds on its spot, they go on around that spot (Head Poses While
        // Away). Off during quick glances, cursor following, winks and the look-down glance.
        public float HeadExpression = 2f;       // size of the head poses (0 = off, 1 = as first designed)
        public float HeadTilt = 0.56f;          // only the side tilt of the head poses, on top of Head Expression (1 = as designed, 0 = none)
        public float HeadPoseRate = 1.28f;      // how often she changes pose (1 = holds of about 2.5-6 s, 2 = twice as often)
        public float HeadMoodBias = 0f;         // -1 soft and shy ... +1 playful and confident; 0 = each character's own (from the seed)
        public float FaceTouches = 1.44f;       // the small brow, lid and smile touches that go with the poses (0 = none)
        public float HeadCloseUpShare = 0.22f;  // share of the head poses kept in the face close-up (1 = as in the full view)
        public float ListeningChance = 0.06f;   // chance that a pose is held much longer, as if listening (0 = never)
        public float HeadPosesWhileAway = 1f;   // the poses while a look away holds (0 = off, 1 = as big as toward the viewer)

        // Each head pose's own values (tuned one pose at a time in the Head Motion Lab, 2026-11-13): the Head
        // Expression, Head Tilt, Pose Changes and Face Touches set for that pose alone, while the shared values were
        // 2, 1, 1.28 and 1.44 (LabShared). They work as factors on the shared settings above and on Character Idle's
        // Head Expression: at the shared defaults each pose shows as tuned, and the shared settings still scale them all.
        // A Curious pose held as a listening hold takes the Listening values; a Soft one keeps Soft's. Settle and the
        // slow sway keep the shared values. Not in the F8 panel or its files: they ship as written here.
        internal enum HeadPose { Curious, Soft, Confident, Playful, Listening }
        internal static readonly HeadPoseValues[] ShippingHeadPoses =
        {
            new HeadPoseValues(1.6363636255264283f, 0.5454545617103577f, 1.3742423057556153f, 1.3636362552642823f), // Curious tilt
            new HeadPoseValues(0.4848484694957733f, 1.6363636255264283f, 2.246666669845581f, 0.8490909934043884f),  // Soft chin-down
            new HeadPoseValues(1.1818181276321412f, 0.5757575631141663f, 1.1481817960739136f, 0.6363636255264282f), // Confident chin-up
            new HeadPoseValues(1.0606061220169068f, 1.5757575035095215f, 1.28f, 0.8036364316940308f),                // Playful three-quarter turn
            new HeadPoseValues(2f, 0.7878788113594055f, 1.28f, 1.44f),                                                 // Listening hold
        };
        // Dev tools (the Head Motion Lab): this copy's own per-pose values; null = the shipping ones.
        [System.NonSerialized] internal HeadPoseValues[] HeadPoses;
        internal HeadPoseValues HeadPoseFor(HeadPose pose) => (HeadPoses ?? ShippingHeadPoses)[(int)pose];

        internal struct HeadPoseValues
        {
            public float HeadExpression, HeadTilt, PoseRate, FaceTouches;
            public HeadPoseValues(float headExpression, float headTilt, float poseRate, float faceTouches)
            {
                HeadExpression = headExpression; HeadTilt = headTilt; PoseRate = poseRate; FaceTouches = faceTouches;
            }
            // The shared values the poses were tuned against (the shipping defaults of 2026-11-13): a pose with these
            // values shows as the shared settings alone would show it.
            internal static readonly HeadPoseValues LabShared = new HeadPoseValues(2f, 1f, 1.28f, 1.44f);
            // As factors on the shared settings. Head Expression sizes the face touches too, up to 1 (as the code does),
            // so a pose tuned below 1 also has smaller face touches.
            internal float Size => HeadExpression / LabShared.HeadExpression;
            internal float Tilt => HeadTilt / LabShared.HeadTilt;
            internal float Rate => PoseRate / LabShared.PoseRate;
            internal float Touches => UnityEngine.Mathf.Clamp01(HeadExpression) * FaceTouches / (UnityEngine.Mathf.Clamp01(LabShared.HeadExpression) * LabShared.FaceTouches);
        }

        // Edit focus (the creator's preview only): once the user drags a slider (or a colour picker, or picks a face
        // preset) in the right-hand panel, or in the Hair, Clothes and Emotions tabs clicks in the list or scrolls it,
        // she stops following the cursor and holds still toward the camera, so the character can be judged while it is
        // designed. Switching to another tab ends it, and so does the cursor staying away from the panel for a while.
        // Blinks go on.
        public bool EditFocus = true;
        public float EditFocusFace = 1f;        // how still she gets in the Face and Emotions tabs and Facial Hair (1 = head straight, no face touches)
        public float EditFocusOther = 0.6f;     // the same in the Body, Clothes and Hair tabs (0 = only the cursor following stops)
        public float EditFocusAwaySeconds = 8f; // cursor away from the panel this long: she follows it again (0 = never)
        public bool EditFocusCloseUps = false; // the tabs that show her in a close-up (Face, Hair with Facial Hair, Emotions): still from the moment they open

        // The archetype view (eight characters, one cursor): who follows the cursor. 0 = all of them at once (the old
        // way), 1 = only the one whose cell the cursor is over, 2 = that one, and now and then one of the others looks
        // over at her for a second or so (never two starting together, at most two at a time).
        public int ArchetypeGaze = 2;
        public float ArchetypeNotice = 1f;      // how often the others look over (1 = about one look every 4 s in all, 0 = never)

        // Hands (2026-11-18). Every character's resting hand pose is baked into the idle clips (Tools/QFS/Internal/Bake
        // Idle Hand Pose): HandHome below, offsets from the animator's own hands, in the units of the finger muscles
        // (percent of their range) and the forearm twist in degrees (+ turns the backs of the hands forward). Change it
        // there and bake again; changing it here alone does nothing.
        // On the creator's preview characters only (the creator's own and the archetype view's), the hands also move
        // a little around that pose (IdleHands): slow finger motion (Life), now and then a pose from HandPoses held for a
        // few seconds (Leave home: how often, Pose size: how far), and small gestures. Every value 0: the pose holds still.
        public float HandLife = 85f;            // slow finger motion, percent (0 = none)
        public float HandLifeSpeed = 1.35f;     // its pace (1 = periods of 3-8 s)
        public float HandLeaveHome = 60f;       // how often a hand eases into one of the poses, percent (0 = never)
        public float HandPoseSize = 75f;        // how far toward the pose, percent
        public float HandGestures = 55f;        // how often a small gesture plays (finger stretch, thumb rub, light tap), percent
        internal static readonly HandOffsets HandHome = new HandOffsets(26f, 7f, -20f, -7f, -9f, 23f); // the team's pick, 2026-11-18
        internal static readonly HandOffsets[] HandPoses =
        {
            new HandOffsets(-4f, -18f, -8f, -15f, -10f, 8f),               // looser, more open
            new HandOffsets(0f, 22f, 10f, 8f, 12f, 0f),                    // softly curled
            new HandOffsets(0f, 6f, 0f, 0f, 25f, -35f),                    // thumb tucked in
            new HandOffsets(0f, -6f, 6f, -30f, 0f, 0f),                    // fingers a little fanned
            new HandOffsets(0f, 6f, 0f, -8f, 0f, 0f, -30f, -6f),           // index slightly lifted
        };

        // A hand pose as offsets: twist in degrees, the rest in percent of the muscle range. Curl closes the four
        // fingers, Cascade adds curl towards the little finger, Together lays the fingers side by side (- spreads them),
        // Thumb Curl bends the thumb, Thumb Out takes it away from the fingers; Index..Little curl one finger more.
        internal readonly struct HandOffsets
        {
            public readonly float Twist, Curl, Cascade, Together, ThumbCurl, ThumbOut, Index, Middle, Ring, Little;
            public HandOffsets(float twist, float curl, float cascade, float together, float thumbCurl, float thumbOut,
                float index = 0f, float middle = 0f, float ring = 0f, float little = 0f)
            {
                Twist = twist; Curl = curl; Cascade = cascade; Together = together; ThumbCurl = thumbCurl; ThumbOut = thumbOut;
                Index = index; Middle = middle; Ring = ring; Little = little;
            }
            // By channel: 0 twist, 1 curl, 2 cascade, 3 together, 4 thumb curl, 5 thumb out, 6-9 index..little.
            public float this[int channel] => channel switch
            {
                0 => Twist, 1 => Curl, 2 => Cascade, 3 => Together, 4 => ThumbCurl, 5 => ThumbOut, 6 => Index, 7 => Middle, 8 => Ring, _ => Little,
            };
        }

        // The values in use, shared by every preview character.
        internal static IdleTuning Current = new IdleTuning();
        // The shipping values as written above, never changed at runtime: buyers' characters (Character Idle) use these,
        // so the dev panel's live tuning of the preview never reaches them.
        internal static readonly IdleTuning Shipping = new IdleTuning();

        internal IdleTuning Copy() => (IdleTuning)MemberwiseClone();
    }
}
