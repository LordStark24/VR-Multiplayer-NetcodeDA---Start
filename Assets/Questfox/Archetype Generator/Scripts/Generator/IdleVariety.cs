// Idle Variety: a varied idle for the creator's preview character, made only from the generator's own Idle.anim.
// The clip is played in pieces, each a time range of it that starts and ends where the body is close to its average
// pose, cross-faded in a changing order (idle study, 2026-11-11). Mirrored pieces put the weight on the other leg.
// The pieces play Idle Planted (Idle.anim frame for frame, its root kept as recorded) without Foot IK, so the knees
// bend and straighten as the weight moves, and the whole rig is moved to keep her feet on their spot (Foot IK held both
// knees at about 20 degrees, which made every weight change glide). Calm or lively mostly changes which pieces she
// picks (calm ones settle, lively ones sway), and only a little the size and tempo of the motion (a layer holding a
// near-average frame at a small weight).
// Moving the weight to the other leg (Leg Switch, the first setting in the Inspector): off by default, so each character
// stays on her seed's leg. Weight Shift plays a baked clip of her own hips crossing from one leg to the other (real
// frames of Idle.anim at their recorded speed, see the Idle Weight Shift baker), and no two crossings are the same: each
// one picks where in the clip it starts (where it joins the piece before cleanly), how big the wind-up is (a near-
// average frame held at a small weight, as for calm characters), whether she pauses at the low point and on landing
// (those frames play slower), and how fast she crosses; the gaps between crossings are random too, shorter for lively
// characters. Blend is the first version's slow cross-fade into the calmest piece.
// Rests (on by default): between moves she settles into the calmest stretch of the clip (the Settle frames, 252-303,
// ending on its most symmetric pose; with Several Rest Spots, other calm windows too, see RestSpot) and plays it very
// slowly for a few seconds, so she drifts and breathes instead of swaying all the time; head, eyes and blinks stay alive. The tempo eases down into a rest and up out of it, and a
// long rest turns round gently at the ends of the stretch (the frames then play backwards, just as slowly). Each rest
// starts on the frame that best matches the move before it, and the move after it is picked by how well its first
// frame matches where the rest has got to. How long the rests last, how slowly they play, how often two moves come
// between them instead of one, big sways or small settles, move tempo and size are shared settings (Idle Tuning), the
// same for every character.
// The neck and head don't take the clip's big turns: a layer holds them still and Character Look owns the head. A
// look-around takes their place, with the clip's rhythm: a small glance that keeps eye contact, a quick glance of the
// eyes aside (Character Look's own glances stay off here, so Look-around Rate sets them all), or a bigger look away
// where the eyes leave the viewer first and the head follows, sometimes in two steps; on the way back the eyes find
// the viewer first. The body gives the head a little life: it rides on the chest's turn and tilts a little with the
// sway.
// While she looks at the viewer and nothing else moves her head, an expressive head layer (Idle Head Expression) drifts
// it slowly between poses that carry a feeling (a curious tilt, a shy chin-down, a confident chin-up, a playful
// three-quarter turn, a settling nod), her eyes held on the viewer. It gives way while the head turns for a look-around;
// once a look away holds on its spot (Look Hold Length makes that hold longer), the poses come back around that spot,
// the eyes held on it (Head Poses While Away), and give way again before she turns back. Quick glances stay without.
// Everything that varies comes from one seed, taken from the character (its body and face shape), so the same
// character always idles the same way and two characters never move in step.
// The shared Animator Controller carries the extra states and layers (all off by default, so the Character Spawner's
// idle is unchanged); the close-up freeze (CameraRig's Stopped Layer) keeps working, mirrored with the standing leg.
// Added by every GeneratorManager that has a camera rig (the creator's preview character and each archetype-view
// character), in Play Mode; its Preview Idle Variety switch turns it off.
// Buyers' characters (Character Idle, 2026-11-13): the same body idle and expressive head drive a character the
// Character Spawner made or an exported prefab, through a hidden instance Character Idle adds next to itself. There
// it uses the shipping tuning (never the dev panel's), its own random sequence per character, no look-around of its own
// (Character Look chooses where to look), and it steps aside by itself: when the Animator leaves the idle (your walk
// or sit state, your own parameters changing), when the character moves, and with a controller without these states
// (one warning). It drives from LateUpdate, after the Animator has taken your scripts' cross-fades of the frame, so
// it never overrides them. The neck and head hold (the twitch fix) is Character Look's there, so it also works with
// Character Idle off.
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    [DefaultExecutionOrder(480)] // before PreviewIdleFace (490), which asks it where the viewer is looked at
    [AddComponentMenu("")]
    internal sealed partial class IdleVariety : MonoBehaviour
    {
        // Names in the shared Animator Controller (built by the internal Idle Variety controller builder).
        internal const string TempoParameter = "Idle Tempo", ShiftSpeedParameter = "Idle Shift Speed";
        internal const string StateA = "Idle A", StateB = "Idle B", StateAMirrored = "Idle A Mirrored", StateBMirrored = "Idle B Mirrored";
        internal const string StoppedState = "Hold Planted", StoppedMirroredState = "Hold Planted Mirrored"; // in the Stopped Layer
        internal const string CalmLayer = "Idle Calm", HeadHoldLayer = "Idle Head Hold";
        internal const string HoldState = "Hold", MirroredHoldState = "Hold Mirrored";
        internal const string StateShift = "Idle Shift", StateShiftMirrored = "Idle Shift Mirrored", ShiftClip = "Idle Weight Shift";
        // The baked shift runs on past the mirrored cut it lands on, by this much, so the blend out of it never holds a
        // still last frame.
        internal const float ShiftTail = 14f / 30f;
        const int StoppedLayer = 1; // CameraRig's close-up freeze

        // The pieces, in frames of Idle.anim at 30 fps: cut where the body (below the neck) is near its average pose
        // and moving slowly. The fifth starts on the most symmetric frame (303), where sides switch.
        static readonly Vector2Int[] Pieces = { new Vector2Int(6, 111), new Vector2Int(111, 174), new Vector2Int(174, 252), new Vector2Int(252, 303), new Vector2Int(303, 386) };
        // How lively each piece is (0 calm, 1 lively); a character picks the pieces near her own energy most often.
        static readonly float[] PieceEnergy = { 1f, 0.6f, 0.6f, 0.2f, 0f };
        // How badly the end of piece i (row) joins the start of piece j (column): the gap in the hips' sideways speed,
        // cm/s, measured on the clip (the animator's hand-keyed idle, third version, 2026-11-18, female body). Some cuts
        // sit mid-sway (111, 174 and 303), so some joins would turn the hips round within the blend; those joins come up
        // rarely. 0 is the clip's own order.
        static readonly float[,] JoinGap =
        {
            { 3.2f, 0.0f, 14.8f, 8.8f, 20.7f }, { 11.7f, 14.8f, 0.0f, 6.0f, 5.9f }, { 5.6f, 8.8f, 6.0f, 0.0f, 11.9f },
            { 17.5f, 20.7f, 5.9f, 11.9f, 0.0f }, { 4.7f, 7.9f, 6.9f, 0.9f, 12.8f },
        };
        static float JoinWeight(int from, int to) { if (from < 0) return 1f; float g = JoinGap[from, to] / 8f; return Mathf.Exp(-g * g); }
        const int SwitchPiece = 4, SettlePiece = 3; // the weight shift lands on the mirrored cut at 252, where Settle starts
        // The weight shift clip, in frames of Idle.anim: it starts at 0 and plays as recorded up to the cross-over. The
        // hips are at their lowest over the standing leg at 45 (the wind-up) and arrive on the other leg at 93 (measured
        // 2026-11-19 on the animator's third version, both bodies).
        const float ShiftFirstFrame = 0f, LowFrame = 45f, ArrivalFrame = 93f, HoldWidth = 9f;
        // Where a crossing may start after each piece (frames of Idle.anim, a random one in the range): the shift starts
        // at the piece's cut, and over the blend the two match in pose and hip speed about as well as two pieces join
        // (measured 2026-11-19 on the animator's third version, both bodies; after the last piece, frame 0 is the clip's
        // own next frame). After the first piece the hips are already on their way, so the wind-up starts a little later
        // in the clip and is shorter. After Sway back (174) and after Settle (303) nothing matches well enough.
        static readonly Vector2Int[] ShiftStarts = { new Vector2Int(4, 12), new Vector2Int(-1, -1), new Vector2Int(0, 6), new Vector2Int(-1, -1), new Vector2Int(0, 6) };
        const float Fps = 30f;
        const float CalmHoldFrame = 301f; // the frame nearest the loop's average body pose

        // Rests: the Settle frames, the calmest stretch near the average pose, ending on the most symmetric frame.
        const float SettleFirst = 252f, SettleLast = 303f;
        // Where a rest in Settle starts after each piece: the frame in the stretch whose pose best matches the piece's end.
        static readonly float[] RestEntry = { 253f, 265f, 252f, 268f, 252f };
        // How far each frame of the stretch (252, 255, ... 303; rows) is from each piece's first frame (columns), body
        // pose distance below the neck as in the idle study: the move after a rest is picked by this, and a far one
        // blends longer.
        static readonly float[,] RestGap =
        {
            { 0.22f, 0.19f, 0.29f, 0.00f, 0.32f }, { 0.22f, 0.19f, 0.29f, 0.03f, 0.31f }, { 0.22f, 0.22f, 0.27f, 0.07f, 0.27f },
            { 0.24f, 0.27f, 0.24f, 0.13f, 0.22f }, { 0.28f, 0.35f, 0.21f, 0.21f, 0.15f }, { 0.35f, 0.45f, 0.22f, 0.30f, 0.09f },
            { 0.44f, 0.55f, 0.26f, 0.41f, 0.13f }, { 0.54f, 0.66f, 0.34f, 0.52f, 0.22f }, { 0.63f, 0.76f, 0.41f, 0.61f, 0.31f },
            { 0.70f, 0.83f, 0.48f, 0.69f, 0.38f }, { 0.74f, 0.87f, 0.52f, 0.73f, 0.42f }, { 0.75f, 0.88f, 0.52f, 0.74f, 0.43f },
            { 0.74f, 0.87f, 0.50f, 0.72f, 0.41f }, { 0.70f, 0.83f, 0.46f, 0.68f, 0.37f }, { 0.65f, 0.77f, 0.40f, 0.62f, 0.31f },
            { 0.58f, 0.69f, 0.32f, 0.54f, 0.23f }, { 0.49f, 0.59f, 0.23f, 0.44f, 0.12f }, { 0.38f, 0.47f, 0.16f, 0.32f, 0.00f },
        };

        // How far the rest's frame is from each piece's first frame, in the current rest spot's table.
        float RestGapAt(float frame, int piece)
        {
            var gap = _spot > 0 && _spot < Spots.Length ? Spots[_spot].Gap : RestGap;
            if (gap == null) return 0.3f;
            int rows = gap.GetLength(0);
            float x = Mathf.Clamp((frame - RestFirst) / 3f, 0f, rows - 1); int i = Mathf.Min((int)x, rows - 2);
            return Mathf.Lerp(gap[i, piece], gap[i + 1, piece], x - i);
        }

        // Rest spots (Idle Tuning > Several Rest Spots, on by default; 2026-11-18): besides Settle, other calm windows of
        // the clip, found by the body's speed (hips, chest and head; measured on the third version, clip mean 8.3 cm/s).
        // Two kinds:
        // - After a move, picked by how well the spot's entry frame matches where the move ended (the RestEntry and
        //   RestGap approach, tables measured the same way): Settle, and the end of Calm front (350-385, 1-9 cm/s,
        //   near the average pose).
        // - Inside a piece, where the body briefly holds still but far from any cut's pose (so no move could blend in
        //   cleanly): the piece itself slows into the hold and, after it, plays on to its cut. The hold in Sway and hold
        //   (204-224, 2-10 cm/s, hips held out to one side), the middle of Sway back (140-168, 2-9 cm/s,
        //   near the average pose) and the end of Big sway (84-104, 1-7 cm/s, a lean).
        // Rests play every spot as they play Settle: slowly, turning round at its ends.
        internal sealed class RestSpot
        {
            public string Name; public float First, Last; public int Piece = -1; // Piece: a hold inside that piece
            public float[] Entry, EntryGap; public float[,] Gap;
        }
        static readonly RestSpot[] Spots =
        {
            new RestSpot { Name = "Settle", First = SettleFirst, Last = SettleLast, EntryGap = new[] { 0.19f, 0.21f, 0.00f, 0.09f, 0.29f } },
            new RestSpot
            {
                Name = "Calm front end", First = 350f, Last = 385f, Entry = new[] { 377f, 364f, 373f, 364f, 383f }, EntryGap = new[] { 0.22f, 0.15f, 0.16f, 0.07f, 0.01f },
                Gap = new float[,]
                {
                    { 0.52f, 0.57f, 0.16f, 0.41f, 0.16f }, { 0.56f, 0.61f, 0.20f, 0.45f, 0.19f }, { 0.56f, 0.62f, 0.21f, 0.46f, 0.19f },
                    { 0.52f, 0.58f, 0.19f, 0.43f, 0.15f }, { 0.45f, 0.52f, 0.15f, 0.36f, 0.09f }, { 0.36f, 0.44f, 0.15f, 0.29f, 0.07f },
                    { 0.27f, 0.36f, 0.20f, 0.22f, 0.13f }, { 0.18f, 0.29f, 0.27f, 0.17f, 0.21f }, { 0.10f, 0.24f, 0.34f, 0.17f, 0.30f },
                    { 0.04f, 0.22f, 0.41f, 0.20f, 0.37f }, { 0.06f, 0.24f, 0.47f, 0.25f, 0.44f }, { 0.11f, 0.26f, 0.51f, 0.29f, 0.48f },
                },
            },
            new RestSpot { Name = "Sway and hold, the hold", First = 204f, Last = 224f, Piece = 2 },
            new RestSpot { Name = "Sway back, middle", First = 140f, Last = 168f, Piece = 1 },
            new RestSpot { Name = "Big sway end", First = 84f, Last = 104f, Piece = 0 },
        };
        const float HoldInPieceChance = 0.5f; // a piece with a hold in it stops there this often (several spots only)
        bool SeveralSpots => Tune.SeveralRestSpots && Spots.Length > 1;
        int _spot, _lastSpot = -1; bool _holdInPiece; int _holdPlanned = -1;
        float RestFirst => _spot > 0 && _spot < Spots.Length ? Spots[_spot].First : SettleFirst;
        float RestLast => _spot > 0 && _spot < Spots.Length ? Spots[_spot].Last : SettleLast;
        internal int RestSpotIndex => _resting ? _spot : -1;
        internal bool RestingInPiece => _resting && _holdInPiece;

        // After a move: Settle, or (several spots) a spot picked by how well its entry matches where the move ended.
        int PickSpot()
        {
            if (!SeveralSpots || _piece < 0) return 0;
            float total = 0f; var w = new float[Spots.Length];
            for (int i = 0; i < Spots.Length; i++)
            {
                if (Spots[i].Piece >= 0 || Spots[i].EntryGap == null) continue;
                w[i] = Mathf.Exp(-Sq(Spots[i].EntryGap[_piece] / 0.25f)) * (i == _lastSpot ? 0.4f : 1f);
                total += w[i];
            }
            if (total <= 0f) return 0;
            float r = (float)_rng.NextDouble() * total;
            for (int i = 0; i < w.Length; i++) { r -= w[i]; if (r <= 0f && w[i] > 0f) return i; }
            return 0;
        }

        float EntryOf(int spot, int piece)
        {
            if (piece < 0) return SettleFirst;
            if (spot <= 0 || Spots[spot].Entry == null) return RestEntry[piece];
            return Spots[spot].Entry[piece];
        }
        // Big sways (hips 9-16 cm) and small settles (6-9 cm, the calm pieces).
        static readonly int[] BigPieces = { 0, 1, 2 }, SmallPieces = { 3, 4 };
        // How quickly the tempo eases (SmoothDamp seconds): down into a rest, round at the ends of the stretch, up out of it.
        const float RestSettle = 0.22f, RestTurn = 0.5f, RestRise = 0.18f;

        [Header("Who (0: from the character)")]
        [Tooltip("The seed everything that varies comes from. 0: taken from the character (body and face shape), so each character has its own idle.")]
        public int SeedOverride;
        [Tooltip("Use Energy below instead of the seed's.")]
        public bool OverrideEnergy;
        [Range(0f, 1f)] public float Energy = 0.5f;

        public enum LegSwitchMode { Off, WeightShift, Blend }
        [Header("Leg switch (Off: she stays on one leg; Weight Shift: varied crossings)")]
        [Tooltip("Moving the weight to the other leg now and then. Off: she stays on her seed's leg. Weight Shift: her own hips crossing over, feet held still, different each time. Blend: the first version's slow cross-fade (no rests).\nShared: changing it on one character changes it on all of them (Off or Weight Shift is the Idle Tuning's Weight Shift setting, with the gaps between crossings).")]
        public LegSwitchMode LegSwitch = LegSwitchMode.Off;
        [Tooltip("Weight Shift: how fast she crosses, 1 = as recorded (random within the range, each crossing).")]
        public Vector2 CrossingSpeed = new Vector2(0.9f, 1.15f);
        [Tooltip("Weight Shift: chance of a pause at the low point before crossing, and again on landing (each on its own).")]
        [Range(0f, 1f)] public float HoldChance = 0.55f;
        [Tooltip("Weight Shift: the slowest those frames play in a pause (smaller: a longer pause).")]
        [Range(0.2f, 0.8f)] public float SlowestHold = 0.3f;
        [Tooltip("Weight Shift: at most this share of the wind-up is held back (0: always the full wind-up).")]
        [Range(0f, 0.5f)] public float SmallerWindUp = 0.35f;
        [Tooltip("Weight Shift: seconds of blend into the shift clip.")]
        [Range(0.2f, 1f)] public float ShiftFadeIn = 0.6f;

        [Header("Body")]
        [Tooltip("Share of the clip's motion at energy 0 (calm) and 1 (lively); the rest holds a near-average pose. Energy mostly picks calmer or livelier pieces; this only trims the size a little.")]
        [Range(0.2f, 1f)] public float CalmAmplitude = 0.88f;
        [Range(0.2f, 1f)] public float LivelyAmplitude = 1f;
        [Tooltip("Playback speed at energy 0 and 1.")]
        [Range(0.7f, 1f)] public float CalmTempo = 0.96f;
        [Range(1f, 1.3f)] public float LivelyTempo = 1.03f;
        [Tooltip("How strongly energy picks the pieces: smaller means a calm character almost only plays the calm pieces.")]
        [Range(0.15f, 1f)] public float PieceSpread = 0.35f;
        [Tooltip("Seconds of cross-fade between two pieces.")]
        [Range(0.1f, 1f)] public float CrossFade = 0.45f;
        [Tooltip("Blend: seconds of cross-fade when the weight moves to the other leg.")]
        [Range(0.5f, 3f)] public float SideSwitchTime = 1.5f;
        [Tooltip("Blend: chance of moving the weight to the other leg each time the calm piece comes up.")]
        [Range(0f, 1f)] public float SideSwitchChance = 0.35f;
        [Tooltip("Share of the clip's own neck and head motion that stays (0: the head rides on the chest only).")]
        [Range(0f, 0.3f)] public float ClipHeadShare = 0.08f;

        [Header("Look around")]
        public bool LookAround = true;
        [Tooltip("Seconds between two look-arounds for a calm and a lively character (random within the range).")]
        public Vector2 CalmGap = new Vector2(7f, 12f);
        public Vector2 LivelyGap = new Vector2(3.5f, 7f);
        [Tooltip("Small glances: the head turns up to this many degrees and the eyes keep contact.")]
        [Range(0f, 20f)] public float GlanceMax = 14f;
        [Tooltip("Looking away: the farthest turn in degrees (head and eyes together); the seed takes 70-100 % of it.")]
        [Range(20f, 56f)] public float LookAwayMax = 48f;
        // 14, not 18 (2026-11-13): with the head now easing out of its start, the eyes' first jump stays within their
        // comfortable reach (Character Look's Eye Easy Yaw, 15) instead of sitting near their corner while it gets going.
        [Tooltip("Looking away: how far the eyes may lead the head's turn, degrees (out and back). The eyes' own reach is 24, comfortably 15.")]
        [Range(5f, 22f)] public float EyeLead = 14f;
        [Tooltip("Looking away: the head's share of the turn; the eyes do the rest.")]
        [Range(0.5f, 1f)] public float HeadShare = 0.8f;
        [Tooltip("Head tilt into a turn, degrees per degree of turn.")]
        [Range(0f, 0.2f)] public float TiltIntoTurn = 0.09f;
        [Tooltip("Head tilt that follows the hips' sway, at most (degrees).")]
        [Range(0f, 4f)] public float SwayTilt = 1.5f;

        // ---------------------------------------------------------------------------------------------------------
        struct Personality { public bool RightLeg; public float Energy, Often, FarChance, Far, ShiftOften; public int FirstSide; }

        // What the seed sets: standing leg, energy, how often and how far she looks around, which side first, how often
        // she moves her weight across (Weight Shift).
        static Personality FromSeed(int seed)
        {
            var r = new System.Random(seed);
            return new Personality
            {
                RightLeg = r.NextDouble() < 0.5,
                Energy = (float)r.NextDouble(),
                Often = 0.75f + 0.5f * (float)r.NextDouble(),
                FarChance = 0.3f + 0.35f * (float)r.NextDouble(),
                Far = 0.7f + 0.3f * (float)r.NextDouble(),
                FirstSide = r.NextDouble() < 0.5 ? -1 : 1,
                ShiftOften = 0.75f + 0.55f * (float)r.NextDouble(), // drawn last, so the traits above stay as they were
            };
        }

        GeneratorManager _manager;
        Animator _animator; RuntimeAnimatorController _controller;
        int _calmLayer = -1, _headLayer = -1, _tempoId, _shiftSpeedId; bool _hasShiftSpeed;
        float _clipLength;
        int _seed; Personality _p; System.Random _rng;
        float _energy = -1f, _nextSeedCheck;

        // pieces
        int _piece = -1; bool _twin, _mirrored; float _clock; float _fade;
        // the other standing leg (Blend mode: how far the slow cross-fade has got)
        float _mirrorBlend, _mirrorTarget, _mirrorRate = 1f;
        // the weight shift: how long the clip runs to its landing cut, when the next one may come, and this one's choices
        bool _shifting, _shiftPending, _holdSwapped; float _shiftLength = -1f, _calmW, _nextShiftAt = -1f;
        struct Crossing { public int Start; public float Speed, HoldLow, HoldLanding, WindUp; }
        Crossing _cross;
        // Leg Switch is shared: set on one character, all follow (the archetype view has eight). Off or Weight Shift is
        // the shared Idle Tuning's Weight Shift; Blend (the first version's, kept for comparison) is a flag of its own.
        static bool s_blend; LegSwitchMode _seenLegSwitch;
        IdleTuning Tune => _owner != null ? IdleTuning.Shipping : IdleTuning.Current;
        static LegSwitchMode SharedLegSwitch => IdleTuning.Current.WeightShift ? LegSwitchMode.WeightShift : s_blend ? LegSwitchMode.Blend : LegSwitchMode.Off;
        // rests: where in the stretch she is (frames of Idle.anim), which way it plays, when it ends; moves until the next
        bool _resting; float _restFrame, _restDir = 1f, _restStart, _restEnd; int _movesLeft;
        // the base layer's tempo as it eases into and out of rests (NaN: not set yet)
        float _tempoNow = float.NaN, _tempoVel;
        bool RestsOn => Tune.Rests && LegSwitch != LegSwitchMode.Blend;
        // the feet held on their spot (see LateUpdate)
        Transform _shifted; Vector3 _lastShift, _pinLocal; bool _pinSet;
        const float PinLimit = 0.15f; // metres: past this, something else moved her, and her spot is taken afresh

        // look-around
        enum Mode { Rest, Glance, Away, EyeGlance }
        Mode _mode; float _modeStart, _next = -1f, _pauseUntil; int _side, _lastSide; // _next: when the next one is due (start to start)
        float _glanceYaw, _glancePitch, _glanceHold;
        float _eyeYaw, _eyePitch, _eyeHold; // a quick glance of the eyes aside (Mode.EyeGlance)
        float _awayYaw1, _awayYaw2, _awayPitch, _hold1, _hold2; bool _twoStep;
        float _lookYaw, _lookPitch, _tiltYaw, _tiltVel, _sway, _swayVel, _nudgeSeen, _nudgeSeenVel;
        CharacterLook _look;
        // the expressive head, between look-arounds
        readonly IdleHeadExpression _expression = new IdleHeadExpression();
        internal IdleHeadExpression Expression => _expression;
        // Edit focus, 0-1, eased (set each frame by the creator's PreviewIdleFace while the user designs; 0 elsewhere):
        // the expressive head and the head's sway tilt give way, the moves get smaller, big sways stop, rests last longer.
        internal float EditFocus;

        internal static void Attach(GeneratorManager manager)
        {
            if (!manager.TryGetComponent(out IdleVariety v)) v = manager.gameObject.AddComponent<IdleVariety>();
            v._manager = manager;
        }

        // The seed and what it set, for scripted captures and the Inspector.
        internal int CurrentSeed => _seed;
        internal float CurrentEnergy => _energy;
        internal bool StandsOnRightLeg => _mirrored;
        internal int CurrentPiece => _shifting ? -2 : _resting ? -3 : _piece;
        internal bool Resting => _resting;
        // For the hands (IdleHands): the Animator this drives when it is a preview character's (null otherwise), and the
        // tuning it uses.
        internal Animator PreviewAnimator => _manager != null && _owner == null ? _animator : null;
        internal IdleTuning TuneForHands => Tune;
        internal float RestFrame => _resting ? _restFrame : -1f;
        internal bool ShiftPlaying => _shifting;
        internal float ShiftProgress => _shifting && _shiftLength > 0f ? Mathf.Clamp01(_clock / _shiftLength) : 0f;
        internal string CrossingInfo => _shifting ? $"start {_cross.Start} speed {_cross.Speed:F2} pause {_cross.HoldLow:F2}/{_cross.HoldLanding:F2} windup {_cross.WindUp:F2}" : "";
        internal bool LookingAway => _mode == Mode.Away;
        internal bool Glancing => _mode == Mode.Glance;
        internal bool EyeGlancing => _mode == Mode.EyeGlance;
        // The look-around gives the eyes their quick glances aside too, on the Look-around rate's clock, so Character
        // Look's own glances stay off (PreviewIdleFace); without the look-around they are Character Look's as before.
        internal bool OwnsGlances => Wanted && Ready && LookAround;
        internal static string Describe(int seed) { var p = FromSeed(seed); return $"energy {p.Energy:F2}, {(p.RightLeg ? "right" : "left")} leg, looks around x{p.Often:F2}, far chance {p.FarChance:F2}, far {p.Far:F2}, first side {(p.FirstSide < 0 ? "left" : "right")}"; }
        internal static float EnergyOf(int seed) => FromSeed(seed).Energy;

        void Awake()
        {
            if (_owner == null) _owner = s_pendingOwner;
            if (_owner != null) { LegSwitch = _seenLegSwitch = IdleTuning.Shipping.WeightShift ? LegSwitchMode.WeightShift : LegSwitchMode.Off; return; }
            if (_manager == null) _manager = GetComponent<GeneratorManager>();
            LegSwitch = _seenLegSwitch = SharedLegSwitch;
        }

        // Leg Switch changed in this character's Inspector: every character follows (through the shared setting).
        void FollowLegSwitch()
        {
            if (LegSwitch != _seenLegSwitch)
            {
                Tune.WeightShift = LegSwitch == LegSwitchMode.WeightShift;
                s_blend = LegSwitch == LegSwitchMode.Blend;
            }
            LegSwitch = _seenLegSwitch = SharedLegSwitch;
        }

        void OnDisable() => Release();

        void Release()
        {
            if (_owner != null) { ReleaseCharacter(); return; }
            if (Ready && _animator.isActiveAndEnabled)
            {
                // Back to the controller's own idle, as the Character Spawner plays it.
                _animator.SetLayerWeight(_calmLayer, 0f);
                _animator.SetLayerWeight(_headLayer, 0f);
                _animator.SetFloat(_tempoId, 1f);
                if (_hasShiftSpeed) _animator.SetFloat(_shiftSpeedId, 1f);
                _animator.CrossFadeInFixedTime("Idle", 0.5f, 0);
                _animator.CrossFadeInFixedTime("Idle", 0.5f, StoppedLayer, 0f);
            }
            if (_look != null) _look.HeadNudge = Vector3.zero;
            _expression.Clear(_look);
            Unshift();
            _animator = null; _controller = null; _piece = -1; _resting = false; _tempoNow = float.NaN;
        }

        bool Ready => _animator != null && _calmLayer >= 0 && _headLayer >= 0 && _animator.runtimeAnimatorController == _controller;

        // Every preview character, in both views: each archetype-view character has its own sampled body, so its own seed.
        bool Wanted => _manager != null;

        void Update()
        {
            if (_owner != null) return; // a buyer's character: driven from LateUpdate (CharacterFrame)
            FollowLegSwitch();
            if (!Wanted) { if (_animator != null) Release(); return; }
            var rig = _manager != null && _manager.Assembly != null ? _manager.Assembly.Rig : null;
            var animator = rig != null && rig.IsBound ? rig.Animator : null;
            if (animator == null || !animator.isActiveAndEnabled) { _animator = null; return; }
            if (animator != _animator || animator.runtimeAnimatorController != _controller) Bind(animator);
            if (!Ready) return;
            Step(Time.deltaTime);
        }

        // The body: pieces, rests, tempo, the near-average hold. Every frame while this drives the base layer.
        void Step(float dt)
        {
            if (Time.unscaledTime >= _nextSeedCheck)
            {
                _nextSeedCheck = Time.unscaledTime + (_owner != null ? 2f : 0.5f);
                int seed = SeedOverride != 0 ? SeedOverride : CharacterSeed();
                if (seed != _seed) Reseed(seed);
            }

            // Energy eases over about two seconds, so a new character's temper doesn't snap in.
            float target = OverrideEnergy ? Energy : _p.Energy;
            _energy = _energy < 0f ? target : Mathf.MoveTowards(_energy, target, dt * 0.5f);
            float tempo = Mathf.Lerp(CalmTempo, LivelyTempo, _energy) * Mathf.Max(0.05f, Tune.MoveSpeed);
            // Rests turned off during one: it ends now, into a move as usual.
            if (_resting && !RestsOn) NextPiece();
            // The base layer's tempo: the moves' tempo, or in a rest the slow one, eased in and out (and round at the
            // ends of the stretch, where it plays back the way it came). Without rests it follows the moves' tempo exactly.
            float want = tempo;
            if (_resting)
            {
                // Over: it ends as soon as the frames play forward (turning forward first if it was playing back), so
                // the move after starts the way its frames run.
                if (Time.time >= _restEnd) _restDir = 1f;
                else if (Time.time - _restStart > _fade)
                {
                    float stop = Mathf.Abs(_tempoNow) * Fps * 2f * RestTurn + 0.5f; // frames it takes to turn round
                    if (_restDir > 0f && _restFrame + stop >= RestLast) _restDir = -1f;
                    else if (_restDir < 0f && _restFrame - stop <= RestFirst) _restDir = 1f;
                }
                want = _restDir * Mathf.Max(0.01f, Tune.RestPlaybackSpeed);
            }
            if (float.IsNaN(_tempoNow) || !RestsOn && Mathf.Abs(_tempoNow - want) < 0.01f) { _tempoNow = want; _tempoVel = 0f; }
            else
            {
                float ease = !_resting ? RestRise : Time.time - _restStart < _fade + 0.3f ? RestSettle : RestTurn;
                _tempoNow = Mathf.SmoothDamp(_tempoNow, want, ref _tempoVel, ease, Mathf.Infinity, dt);
            }
            _animator.SetFloat(_tempoId, _tempoNow);
            // The weight shift's speed for this stretch of this crossing (1 between crossings).
            float rate = _shifting ? ShiftRate(_clock * Fps + ShiftFirstFrame) : 1f;
            if (_hasShiftSpeed) _animator.SetFloat(_shiftSpeedId, tempo * rate);
            // The near-average hold (it has one standing leg): during a weight shift it holds back part of the wind-up,
            // then lets go before the hips cross, takes the new leg, and comes back after landing.
            float calm = 1f - Mathf.Lerp(CalmAmplitude, LivelyAmplitude, _energy) * Mathf.Clamp01(Tune.SwaySize) * (1f - 0.5f * Mathf.Clamp01(EditFocus));
            if (_shifting)
            {
                float f = _clock * Fps + ShiftFirstFrame;
                // In gently over 12 frames (a quick change of this weight moves the hips by itself), out before the crossing.
                float into = Smooth(_cross.Start, _cross.Start + 12f, f);
                calm = Mathf.Lerp(calm, Mathf.Max(calm, _cross.WindUp), into) * (1f - Smooth(LowFrame - 5f, LowFrame + 15f, f));
                if (!_holdSwapped && f >= LowFrame + 15f && (_calmW < 0.02f || f >= LowFrame + 25f)) SwapHold(0.1f);
            }
            _calmW = _calmW < 0f ? calm : Mathf.MoveTowards(_calmW, calm, dt * (_shifting ? 3f : 1f));
            if (_owner == null)
            {
                _animator.SetLayerWeight(_calmLayer, _calmW);
                _animator.SetLayerWeight(_headLayer, 1f - ClipHeadShare);
            }

            // Pieces: the clock runs as the Animator does (game time times tempo, and the shift's own speed).
            _clock += dt * (_shifting ? tempo * rate : _tempoNow) * _animator.speed;
            if (_resting)
            {
                _restFrame += dt * _tempoNow * Fps * _animator.speed;
                if (Time.time >= _restEnd && _tempoNow >= 0.5f * Mathf.Max(0.01f, Tune.RestPlaybackSpeed)) NextPiece();
            }
            else
            {
                float length = _shifting ? _shiftLength : (Pieces[_piece].y - Pieces[_piece].x) / Fps;
                if (_holdPlanned >= 0 && !_shifting && !_shiftPending && Pieces[_piece].x + _clock * Fps >= Spots[_holdPlanned].First) StartHold();
                // A weight shift waits for the piece's cut and starts there (its own clip begins at the clip's frame 0).
                if (_shiftPending) { if (_clock >= length) StartShift(); }
                else if (_clock >= length - _fade * 0.5f) NextPiece();
            }
            _mirrorBlend = Mathf.MoveTowards(_mirrorBlend, _mirrorTarget, dt * _mirrorRate);
        }

        // Her feet stay on their spot: after the Animator (and before Character Look), the whole rig moves so the point
        // between her feet keeps its place in the character's own space. On these bodies the clip's feet slide with the
        // hips by a few centimetres (the retargeted centre of mass doesn't match the actor's), and Foot IK, which stops
        // the slide, held both knees at about 20 degrees, so the legs stopped taking the weight. Moving the whole rig
        // changes no pose: the knees bend and straighten as recorded, the hips sway over planted feet, and the mirrored
        // stance and the weight shift land on the same spot.
        void LateUpdate()
        {
            if (_owner != null) { CharacterFrame(); return; }
            if (!Ready) return;
            var l = _animator.GetBoneTransform(HumanBodyBones.LeftFoot); var r = _animator.GetBoneTransform(HumanBodyBones.RightFoot);
            if (l == null || r == null) return;
            var t = _animator.transform; var space = t.parent;
            if (_shifted != t) { Unshift(); _shifted = t; }
            Vector3 feet = (l.position + r.position) * 0.5f;
            Vector3 Local(Vector3 w) => space != null ? space.InverseTransformPoint(w) : w;
            if (!_pinSet) { _pinLocal = Local(feet); _pinSet = true; return; }
            var d = (space != null ? space.TransformPoint(_pinLocal) : _pinLocal) - feet;
            d -= Vector3.Project(d, space != null ? space.up : Vector3.up);
            if ((_lastShift + d).magnitude > PinLimit) { _pinLocal = Local(feet); return; }
            t.position += d; _lastShift += d;
        }

        void Unshift()
        {
            if (_shifted != null) _shifted.position -= _lastShift;
            _shifted = null; _lastShift = Vector3.zero; _pinSet = false;
        }

        void Bind(Animator animator)
        {
            _animator = animator; _controller = animator.runtimeAnimatorController;
            IdleHands.Ensure(animator); // the idle's forearm twist
            if (_owner == null) IdleHandMotion.Ensure(animator, this); // a preview character's hands move a little
            _calmLayer = animator.GetLayerIndex(CalmLayer); _headLayer = animator.GetLayerIndex(HeadHoldLayer);
            _tempoId = Animator.StringToHash(TempoParameter); _shiftSpeedId = Animator.StringToHash(ShiftSpeedParameter);
            _hasShiftSpeed = false;
            foreach (var p in animator.parameters) if (p.nameHash == _shiftSpeedId) _hasShiftSpeed = true;
            _clipLength = 0f;
            _shiftLength = -1f;
            if (_controller != null) foreach (var c in _controller.animationClips)
            {
                if (c != null && c.name == "Idle") _clipLength = c.length;
                if (c != null && c.name == ShiftClip) _shiftLength = c.length - ShiftTail;
            }
            if (!Ready || _clipLength <= 0f) { _calmLayer = -1; return; } // a controller without Idle Variety's layers: leave it alone
            if (!_hasShiftSpeed) _shiftLength = -1f; // a controller from before the varied crossings: no weight shift
            int seed = SeedOverride != 0 ? SeedOverride : CharacterSeed();
            if (_rng == null || seed != _seed) Reseed(seed); // she starts on the leg of the seed she has now
            _mirrored = _p.RightLeg;
            _mirrorBlend = _mirrorTarget = _mirrored ? 1f : 0f;
            Unshift(); _shifting = _shiftPending = false; _holdSwapped = true; _calmW = -1f;
            _animator.Play(_mirrored ? MirroredHoldState : HoldState, _calmLayer, CalmHoldFrame / Fps / _clipLength);
            _animator.Play(HoldState, _headLayer, 0f);
            _animator.Play(_mirrored ? StoppedMirroredState : StoppedState, StoppedLayer, 0f);
            _piece = -1; _resting = false; _movesLeft = 0;
            if (_energy < 0f) _energy = OverrideEnergy ? Energy : _p.Energy;
            _tempoNow = RestsOn ? Mathf.Max(0.01f, Tune.RestPlaybackSpeed) : Mathf.Lerp(CalmTempo, LivelyTempo, _energy) * Mathf.Max(0.05f, Tune.MoveSpeed);
            _tempoVel = 0f; _animator.SetFloat(_tempoId, _tempoNow);
            // With rests she starts in one, somewhere in the stretch and partway through, so the archetype view's
            // characters don't start their first moves together.
            _spot = 0; _lastSpot = -1; _holdInPiece = false; _holdPlanned = -1;
            if (RestsOn) StartRest(Mathf.Lerp(SettleFirst, SettleLast - 12f, (float)_rng.NextDouble()), 0f, Mathf.Lerp(0.2f, 0.8f, (float)_rng.NextDouble()));
            else StartPiece(Pick(), 0f);
        }

        void Reseed(int seed)
        {
            _seed = seed; _p = FromSeed(seed); _rng = new System.Random(seed ^ 0x5bd1e995 ^ _salt);
            _expression.Reseed(seed, _salt); // its own random sequence, so the body's stays as it was
            _side = _p.FirstSide; _next = -1f;
            // The first weight shift comes sooner than the usual gap, so trying Weight Shift shows one quickly.
            _nextShiftAt = Time.time + ShiftGap() * Mathf.Lerp(0.15f, 0.5f, (float)_rng.NextDouble());
        }

        float ShiftGap()
        {
            float e = OverrideEnergy ? Energy : _p.Energy;
            var calm = new Vector2(Tune.ShiftGapCalmMinSeconds, Mathf.Max(Tune.ShiftGapCalmMinSeconds, Tune.ShiftGapCalmMaxSeconds));
            var lively = new Vector2(Tune.ShiftGapLivelyMinSeconds, Mathf.Max(Tune.ShiftGapLivelyMinSeconds, Tune.ShiftGapLivelyMaxSeconds));
            var range = Vector2.Lerp(calm, lively, e);
            return Mathf.Max(1f, Mathf.Lerp(range.x, range.y, (float)_rng.NextDouble())) / Mathf.Max(0.1f, _p.ShiftOften);
        }

        // A move: a big sway (Big Sway Chance; calm characters a little less often, lively ones more) or a small settle.
        // Within the group, pieces near her own energy come up most, weighted by how well they join where she is now:
        // after a rest, by how close its first frame is to the rest's frame; after a piece, by the measured join table.
        int PickMove()
        {
            float e = OverrideEnergy ? Energy : _p.Energy;
            bool big = _rng.NextDouble() < Mathf.Clamp01(Tune.BigSwayChance * Mathf.Lerp(0.7f, 1.3f, e)) * (1f - Mathf.Clamp01(EditFocus));
            var group = big ? BigPieces : SmallPieces;
            float total = 0f; var w = _weights;
            for (int i = 0; i < w.Length; i++) w[i] = 0f;
            foreach (int i in group)
            {
                float d = (e - PieceEnergy[i]) / Mathf.Max(0.05f, PieceSpread);
                float join = _resting ? Mathf.Exp(-Sq(RestGapAt(_restFrame, i) / 0.4f)) : i == _piece ? 0f : JoinWeight(_piece, i);
                w[i] = (0.08f + Mathf.Exp(-0.5f * d * d)) * join;
                total += w[i];
            }
            if (total <= 0f) return group[_rng.Next(group.Length)];
            float r = (float)_rng.NextDouble() * total;
            foreach (int i in group) { r -= w[i]; if (r <= 0f && w[i] > 0f) return i; }
            return group[group.Length - 1];
        }
        static float Sq(float x) => x * x;

        // Into a rest: the calm stretch from the frame given, slowly. The blend is centred like a piece's (the rest's
        // frames start as far before the entry frame as the move before is from its cut), and the tempo eases down.
        void StartRest(float entry, float fade, float lengthShare = 1f)
        {
            float lead = float.IsNaN(_tempoNow) ? 0f : fade * 0.5f * Fps * Mathf.Max(0f, _tempoNow);
            _resting = true; _restDir = 1f; _twin = !_twin; _fade = fade; _holdInPiece = false; _lastSpot = _spot;
            _restFrame = Mathf.Max(RestFirst - 8f, entry - lead);
            string state = _mirrored ? (_twin ? StateBMirrored : StateAMirrored) : (_twin ? StateB : StateA);
            FadeBase(state, fade, _restFrame / Fps);
            // Calm characters rest up to 20 % longer, lively ones up to 20 % shorter.
            float e = OverrideEnergy ? Energy : _p.Energy;
            float lo = Mathf.Max(0.2f, Tune.RestMinSeconds), hi = Mathf.Max(lo, Tune.RestMaxSeconds);
            _restStart = Time.time;
            _restEnd = Time.time + Mathf.Lerp(lo, hi, (float)_rng.NextDouble()) * Mathf.Lerp(1.2f, 0.8f, e) * lengthShare * (1f + Mathf.Clamp01(EditFocus));
        }

        // Into a hold inside the playing piece: no blend (the same frames go on), the tempo eases down into the rest's.
        void StartHold()
        {
            _spot = _holdPlanned; _holdPlanned = -1; _lastSpot = _spot;
            _resting = true; _holdInPiece = true; _restDir = 1f; _fade = 0.4f;
            _restFrame = Pieces[_piece].x + _clock * Fps;
            float e = OverrideEnergy ? Energy : _p.Energy;
            float lo = Mathf.Max(0.2f, Tune.RestMinSeconds), hi = Mathf.Max(lo, Tune.RestMaxSeconds);
            _restStart = Time.time;
            _restEnd = Time.time + Mathf.Lerp(lo, hi, (float)_rng.NextDouble()) * Mathf.Lerp(1.2f, 0.8f, e) * (1f + Mathf.Clamp01(EditFocus));
        }

        // Out of a rest into a move; a move whose first frame is far from the rest's frame blends longer.
        void EndRest()
        {
            if (_tempoNow < 0.05f) { _tempoNow = 0.05f; _tempoVel = 0f; _animator.SetFloat(_tempoId, _tempoNow); }
            if (_holdInPiece)
            {
                // A hold inside a piece: the piece plays on from here to its cut (the tempo rises as after any rest), and
                // one more whole move comes before the next rest.
                _resting = false; _holdInPiece = false; _fade = CrossFade;
                _movesLeft = Mathf.Max(_movesLeft, 1);
                return;
            }
            int n = PickMove();
            float fade = Mathf.Lerp(CrossFade * 1.2f, CrossFade * 2f, Mathf.InverseLerp(0.2f, 0.8f, RestGapAt(_restFrame, n)));
            _resting = false;
            _movesLeft = ExtraMoves();
            StartPiece(n, fade);
        }

        // Each character favours the pieces near her own energy (calm ones settle, lively ones sway); the others still
        // come up now and then; never the same piece twice.
        readonly float[] _weights = new float[5];
        int Pick()
        {
            float e = OverrideEnergy ? Energy : _p.Energy;
            float total = 0f; var w = _weights;
            for (int i = 0; i < w.Length; i++)
            {
                float d = (e - PieceEnergy[i]) / Mathf.Max(0.05f, PieceSpread);
                w[i] = i == _piece ? 0f : (0.08f + Mathf.Exp(-0.5f * d * d)) * JoinWeight(_piece, i);
                total += w[i];
            }
            float r = (float)_rng.NextDouble() * total;
            for (int i = 0; i < w.Length; i++) { r -= w[i]; if (r <= 0f && w[i] > 0f) return i; }
            return (_piece + 1) % Pieces.Length;
        }

        void NextPiece()
        {
            if (_shifting)
            {
                // Landed on the new leg, on the mirrored cut where Settle starts: the same frames on both sides of the blend.
                _shifting = false;
                if (!_holdSwapped) SwapHold(0.3f);
                _nextShiftAt = Time.time + ShiftGap();
                // With rests, the rest takes over right there: the landing cut is where the calm stretch begins.
                _spot = 0;
                if (RestsOn) StartRest(SettleFirst, CrossFade);
                else StartPiece(SettlePiece, CrossFade);
                return;
            }
            if (_resting) { EndRest(); return; }
            if (LegSwitch == LegSwitchMode.WeightShift || _mirrored != _p.RightLeg && LegSwitch == LegSwitchMode.Off)
            {
                if (WantsShift()) { _shiftPending = true; return; }
                if (RestsOn) { NextMoveOrRest(); return; }
                int n = Pick(); StartPiece(n, n == 0 ? CrossFade * 1.5f : CrossFade);
                return;
            }
            if (RestsOn) { NextMoveOrRest(); return; }
            if (LegSwitch == LegSwitchMode.Off) { int n = Pick(); StartPiece(n, n == 0 ? CrossFade * 1.5f : CrossFade); return; }
            int next = Pick();
            // Off the seed's leg (a new character, or an earlier switch): back to it soon, through the switch piece.
            bool offLeg = _mirrored != _p.RightLeg;
            if (offLeg && next != SwitchPiece && _piece != SwitchPiece && _rng.NextDouble() < 0.5) next = SwitchPiece;
            bool switchSide = next == SwitchPiece && _rng.NextDouble() < (offLeg ? 0.8f : SideSwitchChance);
            // The first piece starts a little farther from the others' ends: a longer blend into it.
            float fade = switchSide ? SideSwitchTime : next == 0 ? CrossFade * 1.5f : CrossFade;
            if (switchSide)
            {
                _mirrored = !_mirrored;
                _mirrorTarget = _mirrored ? 1f : 0f; _mirrorRate = 1f / fade;
                PlayHold();
                _animator.CrossFadeInFixedTime(_mirrored ? StoppedMirroredState : StoppedState, fade, StoppedLayer, 0f);
            }
            StartPiece(next, fade);
        }

        // Moves after the first before the next rest: usually none, now and then one more (Two Moves Chance).
        int ExtraMoves() => _rng.NextDouble() < Mathf.Clamp01(Tune.TwoMovesChance) ? 1 : 0;

        // After a move: another one (Two Moves Chance), or a rest from the frame that matches this piece's end best.
        void NextMoveOrRest()
        {
            if (_movesLeft <= 0) { _spot = PickSpot(); StartRest(EntryOf(_spot, _piece), CrossFade * 1.3f); return; }
            _movesLeft--;
            int n = PickMove(); StartPiece(n, n == 0 ? CrossFade * 1.5f : CrossFade);
        }

        // A weight shift now? Weight Shift: once the gap since the last one has passed. Off, but off the seed's leg (Leg
        // Switch was turned off after a shift): back soon. Only after a piece whose end joins the clip cleanly, never in
        // the close-up views, where the body holds still, and not without the baked clip.
        bool WantsShift()
        {
            if (_shiftLength <= 0f || _animator.GetLayerWeight(StoppedLayer) > 0.3f) return false;
            if (_piece >= 0 && ShiftStarts[_piece].x < 0) return false;
            if (LegSwitch == LegSwitchMode.Off) return _mirrored != _p.RightLeg && _rng.NextDouble() < 0.5;
            return LegSwitch == LegSwitchMode.WeightShift && Time.time >= _nextShiftAt;
        }

        // Her own hips cross to the other leg: the baked clip (mirrored for the way back), played its own way each time.
        void StartShift()
        {
            float R() => (float)_rng.NextDouble();
            _shiftPending = false;
            var range = _piece >= 0 && ShiftStarts[_piece].x >= 0 ? ShiftStarts[_piece] : new Vector2Int(0, 0);
            float past = _piece >= 0 ? Mathf.Max(0f, _clock - (Pieces[_piece].y - Pieces[_piece].x) / Fps) : 0f; // past the cut by
            _cross = new Crossing
            {
                // Where it starts: a later start skips the first part of the wind-up.
                Start = _rng.Next(range.x, range.y + 1),
                Speed = Mathf.Lerp(CrossingSpeed.x, CrossingSpeed.y, R()),
                // A pause at the low point and on landing: those frames play slower (1: no pause).
                HoldLow = R() < HoldChance ? Mathf.Lerp(SlowestHold, 0.75f, R()) : 1f,
                HoldLanding = R() < HoldChance ? Mathf.Lerp(SlowestHold, 0.75f, R()) : 1f,
                // How much of the wind-up the near-average hold keeps back (0: all of it shows).
                WindUp = R() < 0.35f ? 0f : Mathf.Lerp(0.1f, SmallerWindUp, R()),
            };
            // _fade times the landing: the blend out of the shift is centred on the mirrored cut it lands on. On the way in,
            // the blend starts at the piece's cut with the shift's start frame, and the piece plays on under it.
            _shifting = true; _holdSwapped = false; _fade = CrossFade;
            float start = (_cross.Start - ShiftFirstFrame) / Fps + past;
            _animator.CrossFadeInFixedTime(_mirrored ? StateShiftMirrored : StateShift, ShiftFadeIn, 0, start / ParamSpeed(_shiftSpeedId));
            _clock = start;
            _mirrored = !_mirrored;
            _mirrorTarget = _mirrored ? 1f : 0f;
            // The calm hold keeps the old leg through the wind-up and takes the new one as the hips cross (Update); the
            // close-up hold blends across.
            _animator.CrossFadeInFixedTime(_mirrored ? StoppedMirroredState : StoppedState, _shiftLength - start, StoppedLayer, 0f);
        }

        void SwapHold(float fade)
        {
            _holdSwapped = true;
            PlayHold();
        }

        // The near-average hold takes the standing leg. Its states have speed 0, so a fixed-time start would always
        // land on frame 0 (Unity scales it by the speed; measured 2026-11-12: after a weight shift the hold showed frame
        // 0, not 235): set it by normalized time instead. It swaps where its weight is near 0 (the hips crossing).
        void PlayHold() => _animator.Play(_mirrored ? MirroredHoldState : HoldState, _calmLayer, CalmHoldFrame / Fps / _clipLength);

        // How fast the shift clip plays at this frame of Idle.anim, for this crossing: as recorded, the crossing itself at
        // its own speed, slower around the low point and the landing when she pauses there.
        float ShiftRate(float frame)
        {
            float r = Mathf.Lerp(1f, _cross.Speed, Smooth(LowFrame + 5f, LowFrame + 11f, frame) * (1f - Smooth(ArrivalFrame - 11f, ArrivalFrame - 5f, frame)));
            r *= Mathf.Lerp(1f, _cross.HoldLow, Hump(frame, LowFrame, HoldWidth));
            r *= Mathf.Lerp(1f, _cross.HoldLanding, Hump(frame, ArrivalFrame, HoldWidth));
            return r;
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        static float Hump(float x, float centre, float half) => Mathf.Abs(x - centre) >= half ? 0f : 0.5f + 0.5f * Mathf.Cos(Mathf.PI * (x - centre) / half);

        // The start given to CrossFadeInFixedTime is state time, which Unity turns into clip time by the state's speed as
        // the Animator next updates (its speed parameter as set this frame): a start of t clip seconds is asked as
        // t / speed. Measured 2026-11-12: at tempo 0.2 a piece asked for frame 167 started at frame 33 (and at tempo
        // 0.96, 12 frames early).
        float ParamSpeed(int id) => Mathf.Max(0.05f, _animator.GetFloat(id));
        void FadeBase(string state, float fade, float clipSeconds)
        {
            float t = clipSeconds / ParamSpeed(_tempoId);
            if (fade <= 0f) _animator.PlayInFixedTime(state, 0, t);
            else _animator.CrossFadeInFixedTime(state, fade, 0, t);
        }

        // Cross-fades into a piece, the blend centred on its cut point; the twin states take turns, as a state can't
        // cross-fade into itself.
        void StartPiece(int piece, float fade)
        {
            _piece = piece; _twin = !_twin; _fade = fade;
            // Several rest spots: a piece with a hold in it may stop there (drawn only then, so the sequence is otherwise as before).
            _holdPlanned = -1;
            if (SeveralSpots && RestsOn)
                for (int i = 0; i < Spots.Length; i++)
                    if (Spots[i].Piece == piece) { if (_rng.NextDouble() < HoldInPieceChance) _holdPlanned = i; break; }
            string state = _mirrored ? (_twin ? StateBMirrored : StateAMirrored) : (_twin ? StateB : StateA);
            float start = Pieces[piece].x / Fps - fade * 0.5f;
            if (start < 0f) start += _clipLength;
            FadeBase(state, fade, start);
            _clock = -fade * 0.5f;
        }

        // A seed from what makes the character: its body and its shape sliders. Randomize gives a new one; clothes,
        // colours and expressions don't change it.
        int CharacterSeed()
        {
            var r = _manager != null ? _manager.ActiveRecipe : null;
            if (r == null) return _owner != null ? PrefabSeed() : 1;
            unchecked
            {
                uint h = 2166136261;
                void Add(int v) { h = (h ^ (uint)v) * 16777619; }
                if (r.BodyDefinitionData != null) foreach (char c in r.BodyDefinitionData.name) Add(c);
                foreach (var b in r.GlobalBlendShapesData)
                {
                    if (b == null) continue;
                    if (b.BlendShapeName != null) foreach (char c in b.BlendShapeName) Add(c);
                    Add(Mathf.RoundToInt(b.BlendShapeWeight.Min * 20f));
                }
                int seed = (int)h;
                return seed == 0 ? 1 : seed;
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // Look-around, asked each frame by the preview's attention (PreviewIdleFace) while it looks at the viewer.
        // free: nothing else wants the eyes (no cursor to follow, no look spot, no wink). onViewer: the eyes are on the
        // viewer now (not the cursor, a look spot or a wink), for the expressive head. Returns the point to look at
        // instead of the viewer; busy while a glance or a look away runs (the natural glances wait).
        internal Vector3 ViewerLook(Vector3 viewer, CharacterLook look, bool free, bool onViewer, out bool busy)
        {
            _look = look;
            float now = Time.time, dt = Mathf.Max(Time.deltaTime, 1e-4f);
            if (!Wanted || !Ready) { busy = false; _mode = Mode.Rest; if (look != null) look.HeadNudge = Vector3.zero; _expression.Clear(look); return viewer; }
            // The close-up freeze holds the body still; the look-around fades with it and stops when nearly frozen.
            float strength = Ready ? 1f - _animator.GetLayerWeight(StoppedLayer) : 1f;
            // Look-Around Rate changed: the wait for the next one shrinks or grows with it, at once (live while dragged).
            float lookRate = Tune.LookAroundRate;
            if (lookRate != _lookRate && _lookRate > 0.01f && lookRate > 0.01f && _next > now) _next = now + (_next - now) * _lookRate / lookRate;
            _lookRate = lookRate;
            bool off = !LookAround || lookRate <= 0.01f || !free || !Ready || look == null || !look.IsBound;
            // The close-up freeze (nearly frozen): no head glances or look aways, but the eyes' quick glances go on, as
            // Character Look's own did there before.
            bool frozen = strength < 0.4f;
            bool interrupted = off || (frozen && _mode != Mode.EyeGlance);
            if (interrupted)
            {
                // A look away cut short (the cursor, edit focus, a wink, the close-up): it ends now, and its turn comes
                // back along an eased path of its own, instead of the head and eyes dropping it at once.
                _mode = Mode.Rest;
                if (off) _next = Mathf.Max(_next, now + 2f);
            }
            if (!off && _mode == Mode.Rest && now >= _next && now >= _pauseUntil && !_expression.Listening // a listening hold is not interrupted
                && _turnPos == 0f && _turnTo == 0f) // and a turn cut short has come back
            {
                if (_next < 0f) _next = now + Gap() * 0.5f; // the first one comes sooner
                else StartLook(now, frozen);
            }

            Vector3 eyes = look != null && look.IsBound ? look.EyeCenter : viewer, toViewer = viewer - eyes;
            // The head's turn away from the viewer, degrees (positive: to her right).
            float head = look != null && look.IsBound ? Vector3.SignedAngle(Flat(toViewer), Flat(look.HeadForward), Vector3.up) : 0f;
            float nudgeYaw = 0f, nudgePitch = 0f, t = now - _modeStart;
            if (_mode == Mode.Glance)
            {
                // A small glance: only the head turns, the eyes stay on the viewer.
                float env = Envelope(t, 0.45f, _glanceHold, 0.5f);
                float want = _glanceYaw * env * strength;
                // The head already turns with the chest: the glance adds only what keeps the whole turn within Glance
                // Max, so the eyes holding the viewer never end up hard to the side.
                float body = head - _nudgeSeen;
                nudgeYaw = want >= 0f ? Mathf.Clamp(want, 0f, Mathf.Max(0f, GlanceMax - body)) : Mathf.Clamp(want, Mathf.Min(0f, -GlanceMax - body), 0f);
                nudgePitch = _glancePitch * env * strength;
                if (t > 0.45f + _glanceHold + 0.5f) EndLook(now);
            }
            else if (_mode == Mode.EyeGlance)
            {
                // A quick glance of the eyes aside (as Character Look's own glances were): the eyes jump there and back,
                // the head takes only Character Look's usual small share, the head poses go on meanwhile.
                _lookYaw = _eyeYaw; _lookPitch = _eyePitch;
                if (t >= _eyeHold) { EndLook(now); _lookYaw = 0f; _lookPitch = 0f; }
            }
            else if (look != null && look.IsBound && (_mode == Mode.Away || _turnPos != 0f || _turnTo != 0f || _lookPitch != 0f))
            {
                // Looking away (2026-11-13): each turn, out, partway on and back, follows an eased path of its own
                // (LookTurn): a soft start and a soft arrival, at a pace that varies a little from turn to turn. The head
                // takes its share of where that path is; the eyes go first, at most Eye Lead ahead of it, and stay on the
                // spot while the head poses or the idle's own sway move the head. Before, the head was handed the whole
                // turn at once and left at full pace (its peak 0.1-0.17 s in), easing only into the arrival.
                float end1 = _hold1, end2 = _twoStep ? _hold1 + _hold2 : _hold1;
                float goal = _mode != Mode.Away ? 0f : t < end1 ? _awayYaw1 : t < end2 ? _awayYaw2 : 0f;
                float path = LookTurn(goal, now, interrupted);
                if (_mode == Mode.Away) head -= _poseYawSeen; // the tilt into the turn follows the turn, not the head poses on its spot
                // Cut short, the eyes ride the way back with the head instead of jumping ahead of it: whatever took
                // over (the cursor) takes them from there, so they move once, not twice.
                _lookYaw = (_turnCut ? _turnPos : Mathf.Clamp(goal, _turnPos - EyeLead, _turnPos + EyeLead)) * strength;
                _lookPitch = Mathf.MoveTowards(_lookPitch, goal != 0f ? _awayPitch * strength : 0f, 20f * dt);
                // Character Look gives the head its usual share of where the eyes are; the nudge makes up the difference.
                nudgeYaw = HeadShare * path * strength - UsualHeadPart(_lookYaw, look);
                // Over when its own turn back has arrived, not when the head is within 5 degrees of the viewer: the
                // idle's rest pose and its moves hold the head up to 15 degrees aside by themselves, which kept a look
                // counted as away for seconds after she was back (no head poses, glances or new looks meanwhile).
                if (_mode == Mode.Away && t >= end2 && _turnPos == 0f && _turnTo == 0f && _lookPitch == 0f) EndLook(now);
            }
            else { _lookYaw = 0f; _lookPitch = 0f; _turnPos = _turnTo = _turnVel = 0f; _turnCut = false; }
            Vector3 point = viewer;
            if (_lookYaw != 0f || _lookPitch != 0f)
            {
                var right = Vector3.Cross(Vector3.up, toViewer);
                if (right.sqrMagnitude > 1e-6f)
                    point = eyes + Quaternion.AngleAxis(_lookYaw, Vector3.up) * Quaternion.AngleAxis(-_lookPitch, right.normalized) * toViewer.normalized * 2.5f;
            }
            busy = _mode != Mode.Rest || _turnPos != 0f;
            // The head turns for a glance or a look away (not for the eyes' quick glances, which leave the head be).
            bool turning = busy && _mode != Mode.EyeGlance;

            // The head tilts into a turn, as it turns; and a little with the sway (hips to her right: toward her left shoulder).
            _tiltYaw = Mathf.SmoothDamp(_tiltYaw, turning ? head : 0f, ref _tiltVel, 0.2f, Mathf.Infinity, dt);
            _sway = Mathf.SmoothDamp(_sway, Mathf.Clamp(SwayOffset() * 100f * 0.25f, -SwayTilt, SwayTilt), ref _swayVel, 0.5f, Mathf.Infinity, dt);
            // How much of the nudge the head shows by now (it eases in like Character Look's head, 0.3 s).
            _nudgeSeen = Mathf.SmoothDamp(_nudgeSeen, nudgeYaw, ref _nudgeSeenVel, 0.3f, Mathf.Infinity, dt);
            // The expressive head: while she holds the viewer's eyes and no look-around runs, and while a look away holds
            // on its spot (Head Poses While Away sizes it there). It gives way while the head turns out and back: the
            // spot it plays around moves from the viewer to the look's spot and back only while it is (nearly) out.
            // Edit focus takes it out (all of it at 1), and the sway's tilt with it.
            float keep = 1f - Mathf.Clamp01(EditFocus);
            float awayShare = Mathf.Clamp01(Tune.HeadPosesWhileAway);
            bool holdingAway = awayShare > 0f && AwayHoldNow(t);
            _awayW = Mathf.MoveTowards(_awayW, holdingAway ? 1f : 0f, dt / 0.6f);
            float aw = _awayW * _awayW * (3f - 2f * _awayW);
            Vector3 around = Vector3.Lerp(viewer, point, aw);
            Vector3 expression = _expression.Step(_animator, look, around, onViewer && (!turning || holdingAway), strength, _energy, now, dt,
                                                  keep * Mathf.Lerp(1f, awayShare, aw), new Vector2(nudgeYaw, nudgePitch));
            // The poses' whole turn of the head (the upper body's share included), as the head shows it by now.
            _poseYawSeen = Mathf.SmoothDamp(_poseYawSeen, _expression.LastTurn.x, ref _poseYawVel, 0.3f, Mathf.Infinity, dt);
            if (look != null) look.HeadNudge = new Vector3(nudgeYaw, nudgePitch, TiltIntoTurn * _tiltYaw + _sway * strength * keep) + expression;
            return point;
        }

        // A look away holding on its final spot: from when its turn has got there until a little before it turns back.
        bool AwayHoldNow(float t)
        {
            if (_mode != Mode.Away) return false;
            float start = _twoStep ? _hold1 : 0f, end = _twoStep ? _hold1 + _hold2 : _hold1;
            return t >= start && _turnTo != 0f && _turnPos == _turnTo && t < end - AwayLeave;
        }
        const float AwayLeave = 0.5f; // seconds: the poses easing out before the turn back
        float _awayW, _poseYawSeen, _poseYawVel;

        // ---------- the look-away's turns ----------
        // Each turn is a cubic from where the last one is (its place and its speed, so a new turn mid-way never jolts) to
        // the new spot, with zero speed on arrival: a soft start, a soft arrival, the most speed in the middle. Bigger
        // turns take longer (0.55 s plus about 0.01 s per degree of the look, ~0.85 s for 30 degrees, at Look Turn Speed
        // 1), and each turn's pace varies (Look Turn Variety 1: within +-18 %; lively characters a little brisker, calm
        // ones a little slower, +-8 %). Measured 2026-11-13 over 14 turns each: the old way peaked at 2.3x the turn a
        // second, 0.14 s in, with 30 % of the turn done in its first fifth; this one at 1.55x (about 35 % lower), 0.6 s
        // in, 9 % in its first fifth. Character Look's head smoothing (Head Smooth 0.3 s) still runs on top, so the head is handed the
        // path a little ahead of time (TurnLag x its speed), or it would trail the path and start later still.
        float _turnFrom, _turnTo, _turnV0, _turnStart, _turnDur = 1f, _turnPos, _turnVel;
        const float TurnBase = 0.55f, TurnPerDegree = 0.0096f, TurnLag = 0.15f, TurnVariety = 0.18f, TurnLiveliness = 0.08f;
        bool _turnCut; // the turn under way is a look cut short coming back

        // Where the turn is now (look degrees, from the viewer), for the head (with the lead for its smoothing); a new goal
        // starts a new turn from here.
        float LookTurn(float goal, float now, bool interrupted)
        {
            if (goal != _turnTo)
            {
                // A look cut short comes back from a standstill: kept, its outward speed would carry the head further
                // out first and then swing it back hard while it also turns to the cursor. The head's own smoothing
                // keeps its motion continuous across the change.
                _turnCut = interrupted && _turnPos != 0f;
                _turnFrom = _turnPos; _turnV0 = _turnCut ? 0f : _turnVel; _turnTo = goal; _turnStart = now;
                float e = Mathf.Clamp01(OverrideEnergy ? Energy : _p.Energy);
                float vary = Mathf.Max(0f, Tune.LookTurnVariety) * TurnVariety * ((float)_rng.NextDouble() * 2f - 1f);
                float pace = Mathf.Max(0.1f, Tune.LookTurnSpeed) * (1f + TurnLiveliness * (e * 2f - 1f)) * Mathf.Max(0.3f, 1f + vary);
                _turnDur = (TurnBase + TurnPerDegree * Mathf.Abs(goal - _turnFrom)) / pace;
            }
            float s = (now - _turnStart) / Mathf.Max(0.05f, _turnDur);
            if (s >= 1f) { _turnPos = _turnTo; _turnVel = 0f; _turnCut = false; return _turnPos; }
            s = Mathf.Max(0f, s);
            float s2 = s * s, s3 = s2 * s, v0 = _turnV0 * _turnDur;
            _turnPos = (2f * s3 - 3f * s2 + 1f) * _turnFrom + (s3 - 2f * s2 + s) * v0 + (3f * s2 - 2f * s3) * _turnTo;
            _turnVel = ((6f * s2 - 6f * s) * _turnFrom + (3f * s2 - 4f * s + 1f) * v0 + (6f * s - 6f * s2) * _turnTo) / _turnDur;
            return _turnPos + TurnLag * _turnVel;
        }
        internal bool HeadPosesAway => _awayW > 0.5f; // for scripted captures

        // What Character Look's head does on its own for a look this far to the side (its HeadPart, within Head Yaw).
        static float UsualHeadPart(float yaw, CharacterLook look) =>
            Mathf.Clamp(Mathf.Sign(yaw) * Mathf.Max(Mathf.Abs(yaw) * look.HeadShareYaw, Mathf.Abs(yaw) - look.EyeEasyYaw), -look.HeadYaw, look.HeadYaw);

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        // The time from one look-around's start to the next one's (2026-11-13). Counted from the start, not from the end
        // as before: a look away holds 3-6 s, so with the wait counted from its end, a higher rate only shortened the
        // short part and the looks came hardly more often (and Character Look's own glances, on a clock of their own,
        // filled the time a lower rate left free, so the eye-contact breaks per minute stayed at 7-10 at every rate).
        // Now the rate sets how often they start; only when they would overlap does the next one wait (Min Pause after
        // the last one), and one that had to wait more than Late Limit is a quick glance of the eyes: a look away holds
        // long enough that at high rates they would fill the minute (half of it at the old 2.29 already), and the
        // breaks per minute stopped growing. So a higher rate brings more glances once the look aways have no room left.
        // Gap Scale sets what rate 1 means.
        float Gap()
        {
            float e = OverrideEnergy ? Energy : _p.Energy;
            var range = Vector2.Lerp(CalmGap, LivelyGap, e);
            return GapScale * Mathf.Lerp(range.x, range.y, (float)_rng.NextDouble()) / Mathf.Max(0.1f, _p.Often) / Mathf.Max(0.05f, Tune.LookAroundRate);
        }
        float _lookRate = 1f;
        const float GapScale = 1.3f, MinPause = 0.6f, LateLimit = 1f;
        // Share of the look-arounds that are a quick glance of the eyes aside; the rest are head glances (eyes kept on
        // the viewer) or look aways, as before. Their lengths and sizes are Character Look's Friendly glances'.
        const float EyeGlanceShare = 0.15f, EyeGlanceYaw = 14f, EyeGlancePitchMin = 2f, EyeGlancePitchRange = 7f;

        void StartLook(float now, bool eyesOnly = false)
        {
            _modeStart = now;
            bool late = now - _next > LateLimit;
            _next = now + Gap();
            if (eyesOnly || late || _rng.NextDouble() < EyeGlanceShare)
            {
                _mode = Mode.EyeGlance;
                float yaw = ((float)_rng.NextDouble() * 2f - 1f) * EyeGlanceYaw;
                // Never into the corner of the eyes: with the head turned off the viewer (a head pose), the eyes already
                // sit to the other side, and the glance goes the way that keeps them nearer the middle.
                float eyesNow = -_poseYawSeen;
                if (_look != null && Mathf.Abs(eyesNow + yaw) > _look.EyeEasyYaw && Mathf.Abs(eyesNow - yaw) < Mathf.Abs(eyesNow + yaw)) yaw = -yaw;
                _eyeYaw = yaw;
                _eyePitch = -EyeGlancePitchMin - (float)_rng.NextDouble() * EyeGlancePitchRange;
                _eyeHold = 0.7f + (float)_rng.NextDouble() * 0.6f;
                return;
            }
            // Mostly the other side from last time; the seed picks the first side.
            _side = _lastSide == 0 ? _p.FirstSide : (_rng.NextDouble() < 0.65 ? -_lastSide : _lastSide);
            _lastSide = _side;
            if (_rng.NextDouble() >= _p.FarChance + 0.15f)
            {
                _mode = Mode.Glance;
                _glanceYaw = _side * Mathf.Lerp(GlanceMax * 0.6f, GlanceMax, (float)_rng.NextDouble());
                _glancePitch = Mathf.Lerp(-3f, 1.5f, (float)_rng.NextDouble());
                _glanceHold = Mathf.Lerp(0.8f, 1.4f, (float)_rng.NextDouble());
                return;
            }
            _mode = Mode.Away;
            float far = LookAwayMax * _p.Far;
            _twoStep = _rng.NextDouble() < _p.FarChance;
            _awayPitch = Mathf.Lerp(-7f, 2f, (float)_rng.NextDouble());
            // Look Hold Length stretches the hold on the spot she ends up on (the far one of two steps); the partway
            // stop keeps its length.
            float holdLength = Mathf.Clamp(Tune.LookHoldLength, 0.25f, 5f);
            if (_twoStep)
            {
                // Partway, a hold, then further: as the clip does (20 degrees, then 60).
                _awayYaw1 = _side * Mathf.Lerp(18f, 24f, (float)_rng.NextDouble());
                _awayYaw2 = _side * Mathf.Lerp(far * 0.8f, far, (float)_rng.NextDouble());
                _hold1 = Mathf.Lerp(0.7f, 1.1f, (float)_rng.NextDouble());
                _hold2 = Mathf.Lerp(0.9f, 1.6f, (float)_rng.NextDouble()) * holdLength;
            }
            else
            {
                _awayYaw1 = _awayYaw2 = _side * Mathf.Lerp(22f, Mathf.Min(34f, far), (float)_rng.NextDouble());
                _hold1 = Mathf.Lerp(1.0f, 1.8f, (float)_rng.NextDouble()) * holdLength;
                _hold2 = 0f;
            }
        }

        void EndLook(float now) { _mode = Mode.Rest; _pauseUntil = now + MinPause; }

        static float Envelope(float t, float rise, float hold, float fall)
        {
            if (t <= 0f || t >= rise + hold + fall) return 0f;
            float x = t < rise ? t / rise : t < rise + hold ? 1f : 1f - (t - rise - hold) / fall;
            return x * x * (3f - 2f * x);
        }

        // The hips' sideways offset from between the feet, in metres (positive: to her right).
        float SwayOffset()
        {
            if (!Ready) return 0f;
            var hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            var l = _animator.GetBoneTransform(HumanBodyBones.LeftFoot); var r = _animator.GetBoneTransform(HumanBodyBones.RightFoot);
            if (hips == null || l == null || r == null) return 0f;
            Vector3 across = r.position - l.position; across.y = 0f;
            if (across.sqrMagnitude < 1e-6f) return 0f;
            return Vector3.Dot(hips.position - (l.position + r.position) * 0.5f, across.normalized);
        }
    }
}
