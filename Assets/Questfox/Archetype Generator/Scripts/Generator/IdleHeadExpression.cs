// Expressive head for the creator's preview characters (owned by Idle Variety): while she looks at the viewer, her head
// drifts slowly between poses that carry a feeling, and her eyes stay on the viewer. While a look away holds on its spot,
// the poses go on around that spot the same way, the eyes on it (Idle Tuning's Head Poses While Away).
//   Curious     the head tilted to one side and a little forward, the brows up a touch
//   Soft        chin down and a slight turn away, so she looks up at the viewer; softer lids, a small smile
//   Confident   chin up, so she looks down at the viewer; the lids a little narrower, a closed smile
//   Playful     a three-quarter turn: the shoulders turn, the head a little more, the eyes hold the viewer
//   Settling    back to straight on through a small slow nod, so it breathes between poses
//   Listening   (rare) a curious or soft pose held much longer, with a small nod now and then
// Why it reads as alive (requester, 2026-11-12): when a real head moves, the eyes turn back to stay on what they look
// at. Two layers of head motion with different rhythms never line up the same way twice while the eyes hold steady:
// here a slow drift between poses (soft ease in and out, holds of a few seconds, seeded timing) and a tiny sway on top
// whose rhythm never repeats. The head leads, the upper body follows a little later. While the layer is on she also
// squares up to the viewer a little (half of the head's slow offset from facing them: the idle's stance, a camera above
// her), so the poses sit around the viewer. The eyes never sit more than about 13 degrees off centre sideways (11 up or
// down): past that the head gives way, so a bigger turn is carried by the shoulders.
// Each character's mood comes from her seed: calm ones lean curious and soft, lively ones playful and confident.
// Everything goes through Character Look: the head's poses as its Head Nudge (it adds them to its own look and eases
// them, the neck taking its share), the face touches as small offsets on the expression shapes, the eyes as always on
// what it looks at. Only the upper body's turn is written here, on the spine bones, after the Animator and before
// Character Look reads the head. Shared settings: Idle Tuning (Head Expression and the six after it); Head Tilt sizes
// only the side tilt (the head's and the upper body's, the sway's too), on top of Head Expression. Each pose also has
// its own size, tilt, pace and face touches (Idle Tuning's head pose values), as factors on the shared ones: built into
// the pose, its move in and its hold, and a move back to straight on goes at the pace of the pose it leaves.
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace QFS
{
    internal sealed class IdleHeadExpression
    {
        internal enum Kind { Neutral, Curious, Soft, Confident, Playful, Settle }

        // Character Look eases the head over about 0.3 s: the head's poses are asked for that much early, so they show on
        // time. The upper body follows the head a little later.
        const float Lead = 0.3f, ChestLag = 0.22f;
        // How far the eyes may sit off centre while holding the viewer (degrees): sideways, looking down, looking up.
        const float ComfortYaw = 13f, ComfortDown = 11f, ComfortUp = 11f;
        // Share of the head's slow offset from facing the viewer that is taken out while the layer is on.
        const float SquareUp = 0.5f;
        // The upper body's turn, shared down the spine (lower to upper).
        static readonly HumanBodyBones[] SpineBones = { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest };
        static readonly float[] SpineShare = { 0.25f, 0.35f, 0.4f };

        // For scripted captures: poses to play in this order before the random choice takes over again, e.g.
        // "Curious+,Settle,Soft-,Listen+". + and - pick the side (her right, her left); Listen is a listening hold.
        internal static readonly Queue<string> Scripted = new Queue<string>();
        // Dev tools (the Head Motion Lab): the same, for this character only (null: none, as in the package). An item
        // may end in @seconds to set the hold after it, e.g. "Neutral@1.2".
        internal Queue<string> OwnScript;
        // Dev tools: share of the slow sway on top of the poses (1 = as designed; the Head Motion Lab sets 0 to show a
        // pose on its own).
        internal float SwayShare = 1f;

        // One pose. Head: its turn away from the viewer (+ to her right), pitch (+ chin up), tilt (+ toward her left
        // shoulder), degrees. Upper body: turn, tilt and forward lean. Face: brows and smile 0-100, softer lids 0-1.
        // ArcRoll: the head's tilt before the pose's own Head Tilt, for the arc of a move (the tilt never sized the arc).
        struct Pose
        {
            public float Yaw, Pitch, Roll, ChestYaw, ChestRoll, Lean, Brows, Smile, Lids, ArcRoll;
            public static Pose Mix(in Pose a, in Pose b, float t) => new Pose
            {
                Yaw = Mathf.LerpUnclamped(a.Yaw, b.Yaw, t), Pitch = Mathf.LerpUnclamped(a.Pitch, b.Pitch, t), Roll = Mathf.LerpUnclamped(a.Roll, b.Roll, t),
                ArcRoll = Mathf.LerpUnclamped(a.ArcRoll, b.ArcRoll, t),
                ChestYaw = Mathf.LerpUnclamped(a.ChestYaw, b.ChestYaw, t), ChestRoll = Mathf.LerpUnclamped(a.ChestRoll, b.ChestRoll, t), Lean = Mathf.LerpUnclamped(a.Lean, b.Lean, t),
                Brows = Mathf.LerpUnclamped(a.Brows, b.Brows, t), Smile = Mathf.LerpUnclamped(a.Smile, b.Smile, t), Lids = Mathf.LerpUnclamped(a.Lids, b.Lids, t),
            };
        }

        // A move into a pose and the hold after it. Dip: how far the chin dips on the way (an arc, or the settling nod).
        // Nods: a listening hold's small nods, seconds from the start, NodSize their size. Pace: the pose's own Pose
        // Changes factor (1 for Settle and Neutral).
        struct Segment
        {
            public Pose From, To; public float Start, Duration, HoldEnd, Dip, NodSize, Pace; public Kind Kind; public bool Listening; public float[] Nods;
            public Pose Eval(float t)
            {
                float u = Duration > 0f ? Mathf.Clamp01((t - Start) / Duration) : 1f;
                var p = Pose.Mix(From, To, Smoother(u));
                p.Pitch -= Dip * Bump(u);
                if (Nods != null)
                    foreach (float n in Nods)
                    {
                        float k = t - Start - n;
                        if (k > 0f && k < 0.9f) p.Pitch -= 1.6f * NodSize * (k < 0.3f ? Smoother(k / 0.3f) : 1f - Smoother((k - 0.3f) / 0.6f));
                    }
                return p;
            }
        }

        Segment _prev, _cur; bool _started;
        Kind _lastPose = Kind.Neutral;
        float _gate;
        Vector2 _baseSlow, _baseSlowVel;
        // what the seed sets: favourite side and how loyal she is to it, how big and how slow her poses are, the sway's
        // place in the noise
        int _favSide = 1; float _loyalty = 0.65f, _amp = 1f, _slow = 1f; Vector3 _swayAt;
        System.Random _rng = new System.Random(1);
        float R() => (float)_rng.NextDouble();

        // For scripted captures (the idle study's probe).
        internal string PoseName => _cur.Listening ? _cur.Kind + " (listening)" : _cur.Kind.ToString();
        internal float Gate => _gate;
        // In a listening hold that shows: the look-around waits until it is over.
        internal bool Listening => _cur.Listening && _gate > 0.5f;
        internal Vector2 LastBase, LastTurn; internal Vector3 LastNudge, LastChest;
        // Character Idle (buyers' characters): its own size of the poses (Head Expression) and mood (0 shy ... 1
        // playful); NaN: the shared tuning's size, and the mood from the character's energy.
        internal float AmountOverride = float.NaN, MoodOverride = float.NaN;
        // The settings read each frame: the preview's shared tuning, or the shipping values for buyers' characters.
        internal IdleTuning Tuning;

        // salt: 0 for the preview (as before); a buyer's character mixes in its own, so two copies of one character
        // (the same seed) never move in step.
        internal void Reseed(int seed, int salt = 0)
        {
            var r = new System.Random(unchecked(seed * 486187739 + 0x2c1b3c6d));
            _favSide = r.NextDouble() < 0.5 ? -1 : 1;
            _loyalty = 0.55f + 0.25f * (float)r.NextDouble();
            _amp = 0.88f + 0.24f * (float)r.NextDouble();
            _slow = 0.9f + 0.25f * (float)r.NextDouble();
            var swayAt = new Vector3((float)r.NextDouble() * 100f, (float)r.NextDouble() * 100f, (float)r.NextDouble() * 100f);
            if (salt != 0) swayAt += new Vector3((salt & 0xff) * 0.37f, ((salt >> 8) & 0xff) * 0.41f, ((salt >> 16) & 0xff) * 0.29f);
            _rng = new System.Random(unchecked(seed ^ 0x6d2b79f5 ^ salt));
            // The seed changes with every shape slider (sculpting the face changes it many times a second): only what
            // comes next changes. The pose she is in, the fade and the sway's place in the noise carry on, or the head
            // would jump.
            if (!_seeded) { _swayAt = swayAt; _seeded = true; }
        }
        bool _seeded;

        // Off: the face touches back to nothing (the head nudge is the caller's).
        internal void Clear(CharacterLook look)
        {
            _gate = 0f;
            if (look != null) look.TouchBrows = look.TouchSmile = look.TouchLids = 0f;
        }

        // Every frame, from Idle Variety's look-around (after the Animator, before Character Look). viewer: the point the
        // eyes hold and the poses play around (the viewer, or the spot a look away holds on). onViewer: her eyes hold that
        // point and nothing else moves the head (no cursor, look spot or wink; no look-around turning). strength: the
        // idle's share in this camera view (1 full view, 0.15 face close-up). keep: the share left (edit focus, Head Poses
        // While Away; 1 = all, 0 = none, eased by the caller). headExtra: the caller's own turn and nod of the head on top
        // of Character Look's (a look away's), so the eyes' comfort is judged from where the head really points. Returns
        // the head's turn, nod and tilt to add to Character Look's Head Nudge; turns the upper body and sets the face
        // touches itself.
        internal Vector3 Step(Animator animator, CharacterLook look, Vector3 viewer, bool onViewer, float strength, float energy, float now, float dt, float keep = 1f,
                              Vector2 headExtra = default)
        {
            var tune = Tuning ?? IdleTuning.Current;
            if (!_started) { _started = true; _cur = Hold(Kind.Neutral, default, now, Mathf.Lerp(0.8f, 2f, R())); _prev = _cur; }
            // Pose Changes changed (the F8 panel): the hold she is in follows at once, as the look-around's wait does.
            // Before, the hold kept the length it got from the old value, or from a low value passed while the slider
            // was dragged: at the slider's low end one pose, then up to half a minute without a new one.
            float rate = Mathf.Clamp(tune.HeadPoseRate, 0.1f, 5f);
            if (_rateSeen > 0f && rate != _rateSeen) Retime(now, _rateSeen / rate);
            _rateSeen = rate;
            // Not stepped for a while (the character rebuilt, the idle paused): the next pose starts now, not back when
            // the last hold ended, or she would skip through the missed poses one frame each.
            if (now + Lead >= _cur.HoldEnd) Next(Mathf.Max(_cur.HoldEnd, now), energy, tune);

            float size = float.IsNaN(AmountOverride) ? tune.HeadExpression : AmountOverride;
            float amount = Mathf.Max(0f, size) * Mathf.Clamp01(keep);
            bool want = onViewer && amount > 0f;
            // In slowly (a new attitude as she settles on the viewer), out quicker (the cursor or a look-around takes over).
            _gate = Mathf.MoveTowards(_gate, want ? 1f : 0f, dt / (want ? 1.2f : 0.7f));
            float view = Mathf.Lerp(Mathf.Clamp01(tune.HeadCloseUpShare), 1f, Mathf.InverseLerp(0.15f, 1f, strength));
            float g = Smoother(_gate) * amount * view;
            if (g <= 1e-4f || look == null || !look.IsBound)
            {
                _baseSlowVel = Vector2.zero; _baseSlow = Vector2.zero;
                if (look != null) look.TouchBrows = look.TouchSmile = look.TouchLids = 0f;
                LastNudge = LastChest = Vector3.zero; LastTurn = Vector2.zero;
                return Vector3.zero;
            }

            // The head as it should show (asked for early), with the sway on top: half of it while listening.
            var head = Eval(now + Lead);
            Vector3 sway = Sway(now + Lead) * (_cur.Listening && now >= _cur.Start + _cur.Duration ? 0.5f : 1f) * SwayShare;
            var want2 = new Vector2(head.Yaw + sway.x, head.Pitch + sway.y) * g;
            float tilt = Mathf.Max(0f, tune.HeadTilt);
            float roll = (head.Roll + sway.z) * g * tilt;

            // Where the head would point without this layer (the animation's head plus Character Look's own share of the
            // look), as a turn away from the viewer; the eyes do the rest. This layer's whole turn keeps the eyes within
            // comfort: past it, the head gives way.
            Vector2 v = look.AnglesFromHead(viewer);
            Vector2 baseAway = look.HeadAnglesNow + look.HeadPartOf(v) + headExtra - v;
            // Squaring up: the slow part of that offset (the stance, the camera's height), not the sway riding on it.
            _baseSlow = Vector2.SmoothDamp(_baseSlow, baseAway, ref _baseSlowVel, 1.5f, Mathf.Infinity, dt);
            want2 -= SquareUp * Mathf.Clamp01(g) * _baseSlow;
            Vector2 turn = Comfort(baseAway, want2);

            // The upper body now (it follows the head), and its part in the head's turn by the time the head shows the
            // nudge: taken off the head's own.
            var chest = Eval(now - ChestLag);
            var chestThen = Eval(now + Lead - ChestLag);
            ApplyChest(animator, look.FacingRotation, chest.ChestYaw * g, chest.ChestRoll * g * tilt, chest.Lean * g);
            var nudge = new Vector3(turn.x - chestThen.ChestYaw * g, turn.y + chestThen.Lean * g, roll - chestThen.ChestRoll * g * tilt);

            // The face, on time with the head.
            var face = Eval(now);
            float f = Smoother(_gate) * Mathf.Clamp01(size) * Mathf.Clamp01(keep) * view * Mathf.Max(0f, tune.FaceTouches);
            look.TouchBrows = face.Brows * f; look.TouchSmile = face.Smile * f; look.TouchLids = Mathf.Clamp01(face.Lids * f);

            LastBase = baseAway; LastTurn = turn; LastNudge = nudge; LastChest = new Vector3(chest.ChestYaw, chest.Lean, chest.ChestRoll * tilt) * g;
            return nudge;
        }

        Pose Eval(float t) => t < _cur.Start ? _prev.Eval(t) : _cur.Eval(t);

        // A slow sway on top of the poses whose rhythm never repeats (Perlin noise, at incommensurate rates).
        Vector3 Sway(float t) => new Vector3(Noise(t * 0.14f, _swayAt.x) * 1.4f, Noise(t * 0.11f, _swayAt.y) * 0.9f, Noise(t * 0.09f, _swayAt.z) * 1.2f) * _amp;
        static float Noise(float x, float row) => (Mathf.PerlinNoise(x, row) - 0.5f) * 2f;

        // ---------- choosing the next pose ----------
        void Next(float start, float energy, IdleTuning tune)
        {
            float rate = Mathf.Clamp(tune.HeadPoseRate, 0.1f, 5f);
            // Calm characters a little slower, lively ones a little quicker.
            float tempo = _slow * Mathf.Lerp(1.12f, 0.9f, energy);
            Kind kind; int side; bool listen = false; float holdSet = -1f;
            if (OwnScript != null && OwnScript.Count > 0) ParseScripted(OwnScript.Dequeue(), out kind, out side, out listen, out holdSet);
            else if (Scripted.Count > 0) ParseScripted(Scripted.Dequeue(), out kind, out side, out listen, out holdSet);
            else
            {
                side = R() < _loyalty ? _favSide : -_favSide;
                // Between two poses, often a settle back to straight on.
                if (_cur.Kind != Kind.Settle && _cur.Kind != Kind.Neutral && R() < 0.4f) kind = Kind.Settle;
                else kind = PickPose(energy, tune.HeadMoodBias);
                listen = (kind == Kind.Curious || kind == Kind.Soft) && R() < Mathf.Clamp01(tune.ListeningChance);
            }
            if (kind != Kind.Settle && kind != Kind.Neutral) _lastPose = kind;

            var from = _cur.Eval(start);
            var own = ValuesFor(kind, listen, tune);
            var to = Build(kind, side, listen, own);
            // The pose's own pace for the move into it and its hold; a move back to straight on (Settle, Neutral) goes
            // at the pace of the pose it leaves.
            bool isPose = kind != Kind.Settle && kind != Kind.Neutral;
            float pace = isPose ? own.Rate : _cur.Pace > 0f ? _cur.Pace : 1f;
            float moveRate = Mathf.Clamp(rate * pace, 0.1f, 5f), holdRate = Mathf.Clamp(rate * own.Rate, 0.1f, 5f);
            float duration = Mathf.Lerp(1.3f, 2.1f, R()) * tempo / Mathf.Sqrt(moveRate);
            float hold = kind == Kind.Settle ? Mathf.Lerp(1.2f, 2.8f, R()) : listen ? Mathf.Lerp(9f, 15f, R()) : Mathf.Lerp(2.5f, 6f, R());
            if (!listen) hold = hold * tempo / holdRate;
            if (holdSet >= 0f) hold = holdSet;
            // The head moves in an arc, not a straight line: the chin dips a little on the way, more for a bigger move;
            // the settle is a small slow nod.
            float dip = kind == Kind.Settle ? Mathf.Lerp(1.8f, 3f, R()) * _amp
                      : 0.08f * (Mathf.Abs(to.Yaw - from.Yaw) + Mathf.Abs(to.ArcRoll - from.ArcRoll) + 0.5f * Mathf.Abs(to.ChestYaw - from.ChestYaw));
            _prev = _cur;
            _cur = new Segment { From = from, To = to, Start = start, Duration = duration, HoldEnd = start + duration + hold, Dip = dip, Kind = kind, Listening = listen,
                                 NodSize = own.Size, Pace = isPose ? own.Rate : 1f };
            if (listen)
            {
                // A small nod now and then while listening, the first one after she has settled.
                var nods = new List<float>();
                for (float t = duration + Mathf.Lerp(1.5f, 3f, R()); t < duration + hold - 1.5f; t += Mathf.Lerp(2.4f, 4.4f, R())) nods.Add(t);
                _cur.Nods = nods.ToArray();
            }
        }

        // What is left of the current hold, scaled (the move into it, already under way, keeps its pace). A listening
        // hold doesn't follow Pose Changes.
        void Retime(float now, float scale)
        {
            if (_cur.Listening || now >= _cur.HoldEnd) return;
            float from = Mathf.Max(now, _cur.Start + _cur.Duration);
            if (_cur.HoldEnd > from) _cur.HoldEnd = from + (_cur.HoldEnd - from) * scale;
        }
        float _rateSeen = -1f;

        static Segment Hold(Kind kind, Pose pose, float start, float seconds) =>
            new Segment { From = pose, To = pose, Start = start, Duration = 0f, HoldEnd = start + seconds, Kind = kind, Pace = 1f };

        // Calm characters lean curious and soft, lively ones playful and confident; Mood Bias leans everyone. Never the
        // same pose twice in a row.
        Kind PickPose(float energy, float bias)
        {
            float m = float.IsNaN(MoodOverride) ? Mathf.Clamp((energy - 0.5f) * 1.4f + bias, -1f, 1f) : Mathf.Clamp(MoodOverride * 2f - 1f, -1f, 1f);
            Kind[] kinds = { Kind.Curious, Kind.Soft, Kind.Confident, Kind.Playful };
            float[] w = { 1f * (1f - 0.35f * m), 0.85f * (1f - 0.8f * m), 0.65f * (1f + 0.8f * m), 0.85f * (1f + 0.8f * m) };
            float total = 0f;
            for (int i = 0; i < w.Length; i++) { if (kinds[i] == _lastPose) w[i] = 0f; w[i] = Mathf.Max(0f, w[i]); total += w[i]; }
            float r = R() * total;
            for (int i = 0; i < w.Length; i++) { r -= w[i]; if (r <= 0f && w[i] > 0f) return kinds[i]; }
            return Kind.Curious;
        }

        // The pose's own values: its size on the head and upper body, its own Head Tilt on the side tilt, its own Face
        // Touches on the face (on top of the shared settings, which Step applies).
        Pose Build(Kind kind, int side, bool listen, in IdleTuning.HeadPoseValues own)
        {
            var p = Shape(kind, side, listen);
            float size = own.Size, tilt = own.Tilt, touches = own.Touches;
            p.Yaw *= size; p.Pitch *= size; p.ChestYaw *= size; p.Lean *= size;
            p.ArcRoll = p.Roll * size;
            p.Roll *= size * tilt; p.ChestRoll *= size * tilt;
            p.Brows *= touches; p.Smile *= touches; p.Lids *= touches;
            return p;
        }

        static IdleTuning.HeadPoseValues ValuesFor(Kind kind, bool listen, IdleTuning tune)
        {
            switch (kind)
            {
                case Kind.Curious: return tune.HeadPoseFor(listen ? IdleTuning.HeadPose.Listening : IdleTuning.HeadPose.Curious);
                case Kind.Soft: return tune.HeadPoseFor(IdleTuning.HeadPose.Soft);
                case Kind.Confident: return tune.HeadPoseFor(IdleTuning.HeadPose.Confident);
                case Kind.Playful: return tune.HeadPoseFor(IdleTuning.HeadPose.Playful);
                default: return IdleTuning.HeadPoseValues.LabShared;
            }
        }

        // The poses as designed (side: +1 her right, -1 her left). Each one varies a little every time, and with the
        // character.
        Pose Shape(Kind kind, int side, bool listen)
        {
            float s = side, a = _amp * Mathf.Lerp(0.85f, 1.1f, R());
            switch (kind)
            {
                case Kind.Curious:
                    // The tilt toward one shoulder with a slight turn, the head a little forward (the chest leans, the head
                    // stays level), brows up a touch. Listening, a little deeper.
                    return new Pose { Yaw = 3f * s * a, Pitch = -1f * a, Roll = 10f * s * a * (listen ? 1.1f : 1f), ChestYaw = 1.5f * s * a, ChestRoll = 1.3f * s * a,
                                      Lean = 2.5f * a, Brows = 24f, Smile = 4f };
                case Kind.Soft:
                    // Chin down and a little away, tipped toward the shoulder she turns to; she looks up at the viewer.
                    return new Pose { Yaw = 7f * s * a, Pitch = -8f * a, Roll = -4f * s * a, ChestYaw = 3f * s * a, Lean = 1f * a, Smile = 9f, Lids = 0.16f };
                case Kind.Confident:
                    // Chin up, a slight turn, the chest lifted; she looks down at the viewer.
                    return new Pose { Yaw = 4f * s * a, Pitch = 5.5f * a, Roll = 2.5f * s * a, ChestYaw = 3f * s * a, Lean = -1.5f * a, Smile = 11f, Lids = 0.13f };
                case Kind.Playful:
                    // Three-quarters: the shoulders turn most of the way, the head a little further, chin a touch down;
                    // half the time a small tilt.
                    float tilt = R() < 0.5f ? 5f * s : -3f * s;
                    return new Pose { Yaw = 12f * s * a, Pitch = -2.5f * a, Roll = tilt * a, ChestYaw = 9f * s * a, Lean = 0.5f * a, Smile = 14f, Lids = 0.1f, Brows = 8f };
                default:
                    return default;
            }
        }

        static void ParseScripted(string item, out Kind kind, out int side, out bool listen, out float hold)
        {
            item = item.Trim();
            hold = -1f;
            int at = item.IndexOf('@');
            if (at >= 0)
            {
                if (!float.TryParse(item.Substring(at + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out hold)) hold = -1f;
                item = item.Substring(0, at).Trim();
            }
            side = item.EndsWith("-") ? -1 : 1;
            string name = item.TrimEnd('+', '-');
            listen = name == "Listen";
            if (listen) name = "Curious";
            if (!System.Enum.TryParse(name, out kind)) kind = Kind.Settle;
        }

        // ---------- helpers ----------
        // This layer's turn of the head (want: yaw, pitch away from the viewer), held so the eyes stay within comfort
        // when they come back to the viewer. Where the head already points too far without this layer (a turned view),
        // nothing more is added in that direction, and nothing is taken away: with no wish there is no change.
        static Vector2 Comfort(Vector2 baseAway, Vector2 want)
        {
            Vector2 total = baseAway + want;
            float n1 = Norm(total), n0 = Norm(baseAway);
            float knee = Mathf.Max(0.75f, n0);
            if (n1 <= knee || n1 < 1e-5f) return want;
            // Already at or past comfort without this layer (the idle's own turn, a weight shift): no further that way.
            if (knee >= 1f) return total * (knee / n1) - baseAway;
            float k = 1f - knee;
            float m = 1f - k * Mathf.Exp(-(n1 - knee) / k);
            return total * (m / n1) - baseAway;
        }

        // How far off centre the eyes would sit, as a share of comfort (1: at the edge).
        static float Norm(Vector2 away) => new Vector2(away.x / ComfortYaw, away.y / (away.y >= 0f ? ComfortDown : ComfortUp)).magnitude;

        // The upper body's turn, tilt and forward lean, shared down the spine, about the body's own axes.
        static void ApplyChest(Animator animator, Quaternion facing, float yaw, float roll, float lean)
        {
            if (animator == null || Mathf.Abs(yaw) + Mathf.Abs(roll) + Mathf.Abs(lean) < 1e-3f) return;
            var inv = Quaternion.Inverse(facing);
            float carry = 0f;
            for (int i = SpineBones.Length - 1; i >= 0; i--)
            {
                // A rig without an upper chest: the chest takes its share.
                var bone = animator.GetBoneTransform(SpineBones[i]);
                if (bone == null) { carry += SpineShare[i]; continue; }
                float k = SpineShare[i] + carry; carry = 0f;
                var q = Quaternion.AngleAxis(yaw * k, Vector3.up) * Quaternion.AngleAxis(lean * k, Vector3.right) * Quaternion.AngleAxis(roll * k, Vector3.forward);
                bone.rotation = facing * q * inv * bone.rotation;
            }
        }

        static float Smoother(float x) { x = Mathf.Clamp01(x); return x * x * x * (x * (6f * x - 15f) + 10f); }
        static float Bump(float u) => Mathf.Sin(Mathf.PI * Mathf.Clamp01(u));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Scripted.Clear();
    }
}
