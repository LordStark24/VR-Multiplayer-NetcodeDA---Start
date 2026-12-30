using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // The body directions of a line. Everything is worked out from the line's time alone, so a pause holds the body and
    // a scrub, forwards or back, always finds the same pose.
    internal sealed class SpeechBodyCues
    {
        private struct Cue
        {
            internal float Start, Duration, Amount, Limit;
            internal bool Slow, Planted, Own, RightFirst, Glide;
            internal SpeechHandPose Hand;
            internal Vector3 Value;
            internal float Yaw, Seconds, Origin;
            internal SpeechMood Mood;
        }

        private const float RestBeat = .75f;      // seconds, without a [tempo]
        private const float StepLift = .055f, Stride = .25f;
        private const float TurnAngle = 34f;

        private readonly List<Cue> _tempo = new List<Cue>(), _sway = new List<Cue>(), _bounce = new List<Cue>(), _tap = new List<Cue>(), _stand = new List<Cue>(),
            _left = new List<Cue>(), _right = new List<Cue>(), _head = new List<Cue>(), _eyes = new List<Cue>(), _feel = new List<Cue>(), _sing = new List<Cue>(),
            _chest = new List<Cue>(), _leans = new List<Cue>(), _sweeps = new List<Cue>(), _shakes = new List<Cue>(), _shrugs = new List<Cue>(), _breaths = new List<Cue>();
        // A stream's directions arrive while it plays, so they cannot start before their word.
        private readonly bool _live;

        internal SpeechBodyCues(bool live) => _live = live;

        // ---------- reading ----------
        internal bool MovesSkeleton { get; private set; }
        internal bool HasBeam { get; private set; }

        internal void Add(SpeechTag tag)
        {
            string words = tag.Argument;
            switch (tag.Name)
            {
                case "tempo": AddTempo(tag); break;
                case "sway": _sway.Add(Rhythm(tag, .9f)); break;
                case "bounce": _bounce.Add(Rhythm(tag, .5f)); break;
                case "tap":
                    _tap.Add(new Cue { Start = Lead(tag, .15f), Duration = .4f, Amount = Has(words, "off") ? 0f : 1f, RightFirst = !Has(words, "left") });
                    break;
                case "glide":
                case "step":
                case "turn": AddStand(tag); break;
                case "hand":
                case "hands": AddHands(tag); break;
                case "chest":
                    if (Has(words, "sweep"))
                    {
                        float beat = StepSeconds(tag.Time);
                        _sweeps.Add(new Cue { Start = Lead(tag, .63f * beat), Seconds = beat, Amount = Has(words, "left") ? -1f : 1f });
                        break;
                    }
                    if (Has(words, "ask") || Has(words, "catch"))
                    {
                        _leans.Add(new Cue { Start = Lead(tag, .25f), Amount = Has(words, "left") ? -1f : 1f,
                            Duration = Has(words, "catch") ? .86f : 1.15f });
                        break;
                    }
                    _chest.Add(new Cue { Start = Lead(tag, .24f), Duration = .8f, Amount = Has(words, "lift") ? 1f : 0f });
                    break;
                case "head":
                    if (Has(words, "ask"))
                    {
                        // Start turning into the glance just before the word.
                        float side = Has(words, "left") ? -1f : 1f;
                        _head.Add(new Cue { Start = Lead(tag, .2f), Duration = .43f, Amount = 1f,
                            Value = new Vector3(6.5f * side, 1.5f, -6.5f * side) });
                    }
                    else _head.Add(new Cue { Start = Lead(tag, .2f), Duration = .65f, Value = Head(words) });
                    break;
                case "eyes":
                    float shut = Has(words, "closed") ? 1f : 0f;
                    _eyes.Add(new Cue { Start = Lead(tag, shut > 0f ? .08f : 0f), Duration = shut > 0f ? .34f : .26f, Value = new Vector3(shut, Has(words, "soft") ? 1f : 0f, 0f) });
                    break;
                case "feel":
                    HasBeam |= Has(words, "beam");
                    _feel.Add(new Cue { Start = Lead(tag, .25f), Duration = Has(words, "surprised") ? .39f : .6f, Mood = Mood(words) });
                    break;
                case "speak":
                case "sing":
                    _sing.Add(new Cue { Start = Lead(tag, .05f), Duration = .2f, Amount = tag.Name == "speak" || Has(words, "off") ? 0f : Has(words, "soft") ? .55f : Has(words, "big") ? 1.6f : 1f });
                    break;
                case "shake": _shakes.Add(new Cue { Start = tag.Time, Duration = .72f }); break;
                case "shrug": AddShrug(tag); break;
                case "breathe": _breaths.Add(new Cue { Start = Lead(tag, .62f), Duration = 1.5f }); break;
                case "relax": Relax(tag); break;
            }
            MovesSkeleton = _sway.Count + _bounce.Count + _tap.Count + _stand.Count + _left.Count + _right.Count + _breaths.Count + _chest.Count + _leans.Count + _sweeps.Count > 0;
        }

        private static bool Has(string argument, string word) => SpeechBodyTags.Has(argument, word);

        private float Lead(SpeechTag tag, float seconds) => _live ? tag.Time : Mathf.Max(0f, tag.Time - seconds);

        private Cue Rhythm(SpeechTag tag, float duration) => new Cue
        {
            Start = Lead(tag, .2f), Duration = duration, Slow = Has(tag.Argument, "slow"), Planted = Has(tag.Argument, "planted"),
            Amount = Has(tag.Argument, "off") ? 0f : Has(tag.Argument, "small") ? .55f : Has(tag.Argument, "big") ? 1.7f : 1f
        };

        private void AddTempo(SpeechTag tag)
        {
            if (!SpeechBodyTags.TryTempo(tag.Argument, out float bpm)) return;
            // The word after the tag falls on a beat.
            float before = _tempo.Count == 0 ? tag.Time / RestBeat : BeatAt(tag.Time, out _);
            _tempo.Add(new Cue { Start = tag.Time, Seconds = 60f / bpm, Origin = Mathf.Round(before) });
        }

        private void AddStand(SpeechTag tag)
        {
            float beat = StepSeconds(tag.Time);
            var from = _stand.Count > 0 ? _stand[_stand.Count - 1] : new Cue();
            var cue = new Cue { Start = Lead(tag, beat), Duration = beat, Value = from.Value, Yaw = from.Yaw };
            string words = tag.Argument;
            if (tag.Name == "glide")
            {
                cue.Glide = true;
                cue.Value = Reach(from.Value + Vector3.right * (Has(words, "right") ? .15f : -.15f));
            }
            else if (tag.Name == "turn")
            {
                float angle = Has(words, "wide") ? 70f : TurnAngle;
                cue.Yaw = Has(words, "left") ? -angle : Has(words, "right") ? angle : 0f;
            }
            else
            {
                float stride = Has(words, "small") ? .16f : Stride;
                cue.Value = Has(words, "left") ? Reach(from.Value + new Vector3(-stride, 0f, 0f)) : Has(words, "right") ? Reach(from.Value + new Vector3(stride, 0f, 0f))
                    : Has(words, "forward") ? Reach(from.Value + new Vector3(0f, 0f, stride)) : Has(words, "back") ? Reach(from.Value + new Vector3(0f, 0f, -stride)) : Vector3.zero;
            }
            // [step left][turn right] is one move.
            bool together = _stand.Count > 0 && _stand[_stand.Count - 1].Start == cue.Start;
            if (together)
            {
                if (tag.Name == "turn") cue.Glide = from.Glide;
                _stand.RemoveAt(_stand.Count - 1);
                from = _stand.Count > 0 ? _stand[_stand.Count - 1] : new Cue();
            }
            Vector3 way = cue.Value - from.Value;
            // Open with the outside foot on a large pivot, even when stepping forward.
            cue.RightFirst = Mathf.Abs(cue.Yaw - from.Yaw) >= 70f ? cue.Yaw > from.Yaw :
                Mathf.Abs(way.x) > .01f ? way.x > 0f : Mathf.Abs(way.z) > .01f ? way.z > 0f : cue.Yaw > from.Yaw;
            _stand.Add(cue);
        }

        // The character itself stays where the game put it, so the steps stay within two of that place.
        private static Vector3 Reach(Vector3 place) => new Vector3(Mathf.Clamp(place.x, -2f * Stride, 2f * Stride), 0f, Mathf.Clamp(place.z, -2f * Stride, 2f * Stride));

        // A step lands on the beat when there is one of a walkable length.
        private float StepSeconds(float time)
        {
            BeatAt(time, out float seconds);
            if (_tempo.Count == 0) return .44f;
            while (seconds < .33f) seconds *= 2f;
            while (seconds > .62f) seconds *= .5f;
            return seconds;
        }

        private void AddHands(SpeechTag tag)
        {
            if (tag.Name == "hands" && Has(tag.Argument, "ask"))
            {
                // Pick up an existing palms-up offer, letting it open just briefly.
                // Both elbows then come in together. From rest, go straight to the low pose.
                float start = Lead(tag, .42f);
                float emphasis = Has(tag.Argument, "left") ? 1f : Has(tag.Argument, "right") ? -1f : 0f;
                Ask(_left, 0f, emphasis);
                Ask(_right, .05f, -emphasis);
                void Ask(List<Cue> side, float delay, float accent)
                {
                    bool offered = side.Count > 0 && side[side.Count - 1].Hand == SpeechHandPose.Open;
                    bool passing = side.Count > 0 && side[side.Count - 1].Hand == SpeechHandPose.Ask;
                    const float pickup = 1f / 6f;
                    if (offered)
                        Direct(side, new Cue { Hand = SpeechHandPose.Out, Start = start + delay,
                            Duration = Travel(SpeechHandPose.Out), Limit = pickup - delay });
                    Direct(side, new Cue { Hand = SpeechHandPose.Ask, Start = start + (offered ? pickup : delay),
                        Amount = accent, Duration = offered ? .44f : passing ? .56f : .76f });
                }
                return;
            }
            if (tag.Name == "hands" && Has(tag.Argument, "chest"))
            {
                // The lower hand arrives first. The upper one is free to leave first.
                var chest = new Cue { Start = Lead(tag, .58f), Duration = 1.08f, Hand = SpeechHandPose.Chest };
                Direct(_left, chest);
                chest.Start += .17f;
                Direct(_right, chest);
                return;
            }
            if (tag.Name == "hands" && Has(tag.Argument, "behind"))
            {
                // A leading hold sets the starting posture, including any silence before the first word.
                // Otherwise one arm leads the other into place.
                bool initial = !_live && tag.Position == 0 && _left.Count == 0 && _right.Count == 0;
                var hold = new Cue { Start = initial ? -1.3f : Lead(tag, .42f), Duration = .95f, Hand = SpeechHandPose.Behind };
                var previous = _left.Count > 0 ? _left[_left.Count - 1].Hand : SpeechHandPose.Rest;
                if (previous == SpeechHandPose.Chest) hold.Duration = 1.12f;
                Direct(_right, hold);
                hold.Start += previous == SpeechHandPose.Swing || previous == SpeechHandPose.Chest ? .19f : .06f;
                Direct(_left, hold);
                return;
            }
            SpeechHandPose pose;
            if (tag.Name == "hands" && Has(tag.Argument, "swing")) pose = SpeechHandPose.Swing;
            else if (tag.Name == "hands" && Has(tag.Argument, "press")) pose = SpeechHandPose.Press;
            else if (!SpeechBodyTags.TryHand(tag.Argument, out pose)) return;
            bool both = tag.Name == "hands", left = Has(tag.Argument, "left");
            var cue = new Cue { Start = Lead(tag, .42f), Duration = Travel(pose), Hand = pose };
            if (pose == SpeechHandPose.Swing) cue.Duration = .86f;
            if (both || left) Direct(_left, cue);
            if (both) cue.Start += pose == SpeechHandPose.Swing ? .16f : _live ? 0f : .05f; // never both to the frame
            if (both || !left) Direct(_right, cue);
        }

        private static float Travel(SpeechHandPose pose) => pose switch
        {
            SpeechHandPose.Rest => .95f,
            SpeechHandPose.Float => 1.05f,
            SpeechHandPose.Fist => .62f,
            SpeechHandPose.Point => .58f,
            SpeechHandPose.Stop => .55f,
            SpeechHandPose.Shrug => .42f,
            _ => .78f
        };

        // A new direction takes over from a shrug's own way back.
        private static void Direct(List<Cue> hand, Cue cue)
        {
            while (hand.Count > 0 && hand[hand.Count - 1].Own && hand[hand.Count - 1].Start >= cue.Start) hand.RemoveAt(hand.Count - 1);
            if (hand.Count > 0) cue.Start = Mathf.Max(cue.Start, hand[hand.Count - 1].Start);
            if (cue.Hand == SpeechHandPose.Stop && hand.Count > 0 && hand[hand.Count - 1].Hand == SpeechHandPose.Behind)
                cue.Duration = .71f;
            hand.Add(cue);
        }

        private void AddShrug(SpeechTag tag)
        {
            float start = Lead(tag, .22f);
            _shrugs.Add(new Cue { Start = start, Duration = 1.45f });
            foreach (var hand in new[] { _left, _right })
            {
                var before = hand.Count > 0 ? hand[hand.Count - 1].Hand : SpeechHandPose.Rest;
                Direct(hand, new Cue { Start = start, Duration = Travel(SpeechHandPose.Shrug), Hand = SpeechHandPose.Shrug });
                hand.Add(new Cue { Start = start + .78f, Duration = .85f, Hand = before, Own = true });
            }
        }

        private void Relax(SpeechTag tag)
        {
            float start = Lead(tag, .2f);
            if (_sway.Count > 0) _sway.Add(new Cue { Start = start, Duration = 1f });
            if (_bounce.Count > 0) _bounce.Add(new Cue { Start = start, Duration = .7f });
            if (_tap.Count > 0) _tap.Add(new Cue { Start = start, Duration = .4f, RightFirst = _tap[_tap.Count - 1].RightFirst });
            if (_chest.Count > 0) _chest.Add(new Cue { Start = start, Duration = .8f });
            if (_head.Count > 0) _head.Add(new Cue { Start = start, Duration = .7f });
            if (_eyes.Count > 0) _eyes.Add(new Cue { Start = start, Duration = .26f });
            if (_feel.Count > 0) _feel.Add(new Cue { Start = start, Duration = .7f });
            if (_sing.Count > 0) _sing.Add(new Cue { Start = start, Duration = .3f });
            if (_left.Count > 0) Direct(_left, new Cue { Start = start, Duration = Travel(SpeechHandPose.Rest) });
            if (_right.Count > 0) Direct(_right, new Cue { Start = start, Duration = Travel(SpeechHandPose.Rest) });
            if (_stand.Count > 0 && (_stand[_stand.Count - 1].Value != Vector3.zero || _stand[_stand.Count - 1].Yaw != 0f))
                AddStand(new SpeechTag("step", "center", tag.Position, tag.Time));
            if (_stand.Count > 0 && _stand[_stand.Count - 1].Yaw != 0f) AddStand(new SpeechTag("turn", "center", tag.Position, tag.Time));
        }

        private static Vector3 Head(string words) => Has(words, "up") ? new Vector3(0f, 10f, 0f) : Has(words, "down") ? new Vector3(0f, -10f, 0f)
            : Has(words, "left") ? new Vector3(0f, 0f, 11f) : Has(words, "right") ? new Vector3(0f, 0f, -11f) : Vector3.zero;

        private static SpeechMood Mood(string words)
        {
            if (Has(words, "smile")) return new SpeechMood { HappyFace = 1f, Parted = Has(words, "small") ? .21f : .32f };
            if (Has(words, "grin")) return new SpeechMood { Grin = .85f, Outer = .28f, Smile = .62f, Squint = .4f };
            if (Has(words, "beam")) return new SpeechMood { Grin = .76f, Beam = 1f, Inner = .12f, Outer = .34f, Smile = .72f, Squint = .08f };
            if (Has(words, "surprised")) return new SpeechMood { Surprise = .95f, Inner = .54f, Outer = .68f };
            if (Has(words, "excited")) return new SpeechMood { Inner = .23f, Outer = .51f, Wide = .46f, Smile = 1f, Grin = .24f };
            if (Has(words, "happy")) return new SpeechMood { Outer = .22f, Inner = .12f, Squint = .22f, Smile = .62f };
            if (Has(words, "tender")) return new SpeechMood { Inner = .42f, Squint = .18f, Smile = .34f };
            if (Has(words, "sad")) return new SpeechMood { Inner = .9f, Squint = .1f, Frown = .55f };
            if (Has(words, "bold")) return new SpeechMood { Down = .62f, Squint = .42f, Smile = .1f };
            return default;
        }

        // ---------- playing ----------
        private static float Ease(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        // From nothing up, held, and back.
        private static float Swell(float t, float rise, float fall, float end) => t <= 0f || t >= end ? 0f : t < rise ? Ease(t / rise) : 1f - Ease((t - fall) / (end - fall));

        private static int Last(List<Cue> cues, float time)
        {
            int low = 0, high = cues.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (cues[mid].Start <= time) low = mid + 1;
                else high = mid;
            }
            return low - 1;
        }

        // The first cue that still shows: everything before the last one to have finished is over.
        private static int First(List<Cue> cues, int last, float time)
        {
            int first = last;
            while (first > 0 && time < cues[first].Start + cues[first].Duration) first--;
            return Mathf.Max(0, first);
        }

        private float BeatAt(float time, out float seconds)
        {
            seconds = RestBeat;
            if (_tempo.Count == 0) return time / RestBeat;
            int index = Last(_tempo, time);
            if (index < 0)
            {
                if (_live) return time / RestBeat;
                index = 0;
            }
            var cue = _tempo[index];
            seconds = cue.Seconds;
            float beat = cue.Origin + (time - cue.Start) / seconds;
            if (index == 0 && !_live) return beat;
            float before = index == 0 ? cue.Start / RestBeat : _tempo[index - 1].Origin + (cue.Start - _tempo[index - 1].Start) / _tempo[index - 1].Seconds;
            return beat + (before - cue.Origin) * (1f - Ease((time - cue.Start) / .8f));
        }

        internal float QuestionBrow(float time)
        {
            int at = Last(_head, time);
            if (at < 0 || _head[at].Amount == 0f) return 0f;
            return Swell(time - _head[at].Start, .34f, .49f, .85f);
        }

        internal SpeechStance Stance(float time)
        {
            var stance = new SpeechStance();
            float beat = BeatAt(time, out float seconds);
            AddSway(time, beat, seconds, ref stance);
            AddBounce(time, beat, seconds, ref stance);
            AddTap(time, beat, seconds, ref stance);
            AddSteps(time, ref stance);
            int last = Last(_head, time);
            Vector3 head = Vector3.zero;
            for (int i = First(_head, last, time); i <= last; i++) head = Vector3.Lerp(head, _head[i].Value, Ease((time - _head[i].Start) / _head[i].Duration));
            stance.Head += head;
            float lift = Motion(_chest, time);
            stance.Torso.x -= 6f * lift;
            stance.Shoulders += .12f * lift;
            // Fold into the word, then let the chest catch up with the glance.
            // The head is aimed in world space, so give it its own shorter arc.
            for (int i = Last(_leans, time); i >= 0; --i)
            {
                float t = time - _leans[i].Start;
                if (t >= 1.15f) break;
                float side = _leans[i].Amount;
                if (t >= _leans[i].Duration) continue;
                if (_leans[i].Duration < 1f)
                {
                    // A brief look across the room. Let the shoulders arrive and leave last.
                    float glance = Swell(t, .33f, .52f, .82f);
                    float follow = Swell(t - .055f, .36f, .505f, .805f);
                    stance.Head += new Vector3(side * 17f, -4f, -side * 6f) * glance;
                    stance.Torso += new Vector3(7f, side * 15f, -side * 1.5f) * follow;
                    continue;
                }
                float dip = Swell(t, .30f, .32f, .68f);
                float turn = Swell(t - .07f, .42f, .53f, 1.08f);
                float look = Swell(t - .025f, .35f, .47f, .97f);
                stance.Torso += new Vector3(9f * dip + 7f * turn, side * 21f * turn, side * .75f * turn);
                stance.Head += new Vector3(side * 12f * look, -4.5f * dip + 1f * turn, side * 2f * turn);
            }
            // Gather on one side and turn through the middle without stopping.
            // Carry the shoulders a little behind the face and rise out of the dip.
            for (int i = Last(_sweeps, time); i >= 0; --i)
            {
                var sweep = _sweeps[i];
                float t = (time - sweep.Start) / sweep.Seconds;
                if (t >= 5.2f) continue;
                float headArc = sweep.Amount * (2f * Ease((t - 1.43f) / 1.65f) - 1f) * Swell(t, .93f, 3.52f, 4.82f);
                float bodyArc = sweep.Amount * (2f * Ease((t - 1.58f) / 1.73f) - 1f) * Swell(t, 1.12f, 3.62f, 5f);
                float fold = Swell(t, .95f, 3.45f, 4.75f);
                float dip = Swell(t - 1.41f, .8f, .86f, 1.72f);
                stance.Head += new Vector3(21f * headArc, -2f * fold - 4f * dip, -6.5f * headArc);
                stance.Torso += new Vector3(7f * fold + 6f * dip, 18f * bodyArc, -.6f * bodyArc);
            }
            // Keep the eyes on the target while the head swings and settles.
            for (int i = Last(_shakes, time); i >= 0; --i)
            {
                float phase = (time - _shakes[i].Start) / _shakes[i].Duration;
                if (phase >= 1f) break;
                float envelope = Mathf.Sin(Mathf.PI * phase);
                stance.Head.x += 10f * envelope * Mathf.Sin(2f * Mathf.PI * phase);
            }
            foreach (var breath in _breaths)
            {
                float air = Swell(time - breath.Start, .55f, .62f, breath.Duration);
                stance.Torso.x -= 4.2f * air;
                stance.Head.y += 3f * Swell(time - breath.Start - .06f, .5f, .56f, breath.Duration - .2f);
                stance.Shoulders += .42f * air;
                stance.Hips.y += .004f * air;
            }
            foreach (var shrug in _shrugs)
            {
                float t = time - shrug.Start, up = Swell(t, .26f, .52f, 1.1f);
                stance.Shoulders += up;
                stance.Head.z += 7f * Swell(t - .05f, .34f, .7f, shrug.Duration);
                stance.Head.y -= 2f * up;
                stance.Torso.x += 1.5f * up;
            }
            return stance;
        }

        // The weight travels from foot to foot and is over one of them on the beat. The chest follows the hips and the
        // head follows the chest; the free heel comes up as the knee lets go.
        private void AddSway(float time, float beat, float seconds, ref SpeechStance stance)
        {
            int last = Last(_sway, time);
            if (last < 0) return;
            var sum = new SpeechStance();
            for (int i = First(_sway, last, time); i <= last; i++)
            {
                var cue = _sway[i];
                float fraction = Ease((time - cue.Start) / cue.Duration), amount = cue.Amount;
                float sides = cue.Slow ? 2f : 1f;
                while (sides * seconds < (cue.Slow ? 1.5f : .76f)) sides *= 2f;
                float phase = Mathf.PI * beat / sides, side = Mathf.Cos(phase), chest = Mathf.Cos(phase - .42f), head = Mathf.Cos(phase - .85f), hands = Mathf.Cos(phase - 1.15f);
                var wave = new SpeechStance
                {
                    Hips = new Vector3(.042f * side, -.004f - .007f * (1f - side * side), .006f * Mathf.Cos(2f * phase - .4f)) * amount,
                    HipsTurn = new Vector3(0f, 4.5f * Mathf.Cos(phase - .25f), 3.6f * side) * amount,
                    Torso = new Vector3(.8f * Mathf.Cos(2f * phase - .8f), -3.4f * chest, -3.6f * chest) * amount,
                    Head = new Vector3(1.6f * head, .8f * Mathf.Cos(2f * phase - 1.2f), -3f * head) * amount,
                    Swing = -4.2f * hands * amount,
                    Elbows = (6f + 2.5f * Mathf.Cos(2f * phase - 1.4f)) * amount
                };
                // Keep the beat in the shoulders with only a small shift at the waist.
                if (cue.Planted)
                {
                    wave.Plant = 1f;
                    wave.Hips *= .42f;
                    wave.HipsTurn *= .32f;
                }
                float heel = cue.Planted ? 0f : 11f * Mathf.Max(0f, amount - .35f);
                wave.LeftFoot.Heel = heel * Ease((side - .1f) / .85f);
                wave.RightFoot.Heel = heel * Ease((-side - .1f) / .85f);
                sum = Mix(sum, wave, fraction);
            }
            stance.Add(sum, 1f);
        }

        // The knees give on every beat.
        private void AddBounce(float time, float beat, float seconds, ref SpeechStance stance)
        {
            int last = Last(_bounce, time);
            if (last < 0) return;
            var sum = new SpeechStance();
            for (int i = First(_bounce, last, time); i <= last; i++)
            {
                var cue = _bounce[i];
                float every = cue.Slow ? 2f : 1f;
                while (every * seconds < .34f) every *= 2f;
                float phase = 2f * Mathf.PI * beat / every;
                float down = Dip(phase), chest = Dip(phase - .5f), head = Dip(phase - .9f), arms = Dip(phase - 1.1f);
                var wave = new SpeechStance
                {
                    Hips = new Vector3(0f, -.021f * down - .004f, -.005f * down) * cue.Amount,
                    HipsTurn = new Vector3(1.4f * down, 0f, 0f) * cue.Amount,
                    Torso = new Vector3(1.7f * chest, 0f, 0f) * cue.Amount,
                    Head = new Vector3(0f, -2.1f * head, 0f) * cue.Amount,
                    Shoulders = .10f * (1f - chest) * cue.Amount,
                    Elbows = (3f + 4.5f * arms) * cue.Amount
                };
                sum = Mix(sum, wave, Ease((time - cue.Start) / cue.Duration));
            }
            stance.Add(sum, 1f);
        }

        private static float Dip(float phase) => .5f + .5f * Mathf.Cos(phase + .28f * Mathf.Sin(phase)); // a little quicker down than up

        private void AddTap(float time, float beat, float seconds, ref SpeechStance stance)
        {
            int last = Last(_tap, time);
            if (last < 0) return;
            float left = 0f, right = 0f;
            for (int i = First(_tap, last, time); i <= last; i++)
            {
                float fraction = Ease((time - _tap[i].Start) / _tap[i].Duration);
                left = Mathf.Lerp(left, _tap[i].RightFirst ? 0f : _tap[i].Amount, fraction);
                right = Mathf.Lerp(right, _tap[i].RightFirst ? _tap[i].Amount : 0f, fraction);
            }
            float every = 1f;
            while (every * seconds < .34f) every *= 2f;
            float along = Mathf.Repeat(beat / every, 1f);
            float up = along < .62f ? Ease(along / .62f) : 1f - Mathf.Pow((along - .62f) / .38f, 2f); // lifts, then drops onto the beat
            stance.LeftFoot.Toe += 15f * up * left;
            stance.RightFoot.Toe += 15f * up * right;
            stance.Hips += new Vector3(.022f * (left - right), -.004f, 0f) * Mathf.Max(left, right);
            stance.HipsTurn.z += 1.4f * (left - right);
        }

        // One foot, then the other; the weight goes over between them.
        private void AddSteps(float time, ref SpeechStance stance)
        {
            // Keep the walk balanced across the gaps between consecutive
            // glides. Ease into and out of the standing idle only at the ends.
            foreach (var walk in _stand)
            {
                if (!walk.Glide) continue;
                float phase = (time - walk.Start) / walk.Duration;
                float blend = Ease((phase + (_live ? 0f : .95f)) / (_live ? .5f : 1f)) * (1f - Ease((phase - 2.2f) / .86f));
                stance.Glide = Mathf.Max(stance.Glide, blend);
            }
            int last = Last(_stand, time);
            if (last < 0) return;
            int first = last;
            while (first > 0 && time < _stand[first].Start + 2f * _stand[first].Duration) first--;
            Vector3 left = Vector3.zero, right = Vector3.zero, body = Vector3.zero;
            float leftYaw = 0f, rightYaw = 0f, hipYaw = 0f, chestYaw = 0f, leftLift = 0f, rightLift = 0f, dip = 0f;
            for (int i = Mathf.Max(0, first); i <= last; i++)
            {
                var cue = _stand[i];
                var from = i > 0 ? _stand[i - 1] : new Cue();
                float d = cue.Duration, t = time - cue.Start;
                float one = Mathf.Clamp01(t / d), two = Mathf.Clamp01((t - .92f * d) / d);
                if (cue.Glide)
                {
                    // Plant the lead foot on the word. Start closing the gap only
                    // after the weight has begun to cross the planted sole.
                    one = Mathf.Clamp01((t / d - .16f) / .84f);
                    two = Mathf.Clamp01((t / d - 1.10f) / .80f);
                }
                float l = cue.RightFirst ? two : one, r = cue.RightFirst ? one : two;
                // Clear the ground before travelling and finish travelling
                // before settling the sole.
                left = Vector3.Lerp(left, cue.Value, Ease(cue.Glide ? (l - .07f) / .86f : l));
                right = Vector3.Lerp(right, cue.Value, Ease(cue.Glide ? (r - .07f) / .86f : r));
                leftYaw = Mathf.Lerp(leftYaw, cue.Yaw, Ease(l));
                rightYaw = Mathf.Lerp(rightYaw, cue.Yaw, Ease(r));
                float over = Ease((t - .12f * d) / (1.6f * d));
                if (cue.Glide) over = Ease((t / d - .38f) / 1.32f);
                body = Vector3.Lerp(body, cue.Value, over);
                hipYaw = Mathf.Lerp(hipYaw, cue.Yaw, Ease((t - .05f * d) / (1.7f * d)));
                chestYaw = Mathf.Lerp(chestYaw, cue.Yaw, Ease((t + .05f * d) / (1.6f * d)));
                float size = Mathf.Clamp01((cue.Value - from.Value).magnitude / .22f + Mathf.Abs(cue.Yaw - from.Yaw) / 50f);
                if (cue.Glide)
                {
                    float phase = t / d;
                    float direction = Mathf.Clamp((cue.Value.x - from.Value.x) / .15f, -1f, 1f);
                    float transfer = phase >= 2f ? 0f : Hop(phase * .5f);
                    float weight = direction * transfer * (2f * over - 1f);
                    stance.Hips += new Vector3(.048f * weight, -.008f * transfer, 0f);
                    stance.HipsTurn += new Vector3(0, -3f * direction * transfer, 2.4f * weight);
                    stance.Torso += new Vector3(0, 4f * direction * transfer, -2f * weight);
                    stance.Head.z -= 1.8f * weight;
                    GlideFoot(ref stance.LeftFoot, l, size);
                    GlideFoot(ref stance.RightFoot, r, size);
                    continue;
                }
                leftLift = Mathf.Max(leftLift, size * Hop(l));
                rightLift = Mathf.Max(rightLift, size * Hop(r));
                dip = Mathf.Max(dip, size * (Hop(one) + Hop(two)));
            }
            stance.LeftFoot.Offset += left + new Vector3(0f, StepLift * leftLift, 0f);
            stance.RightFoot.Offset += right + new Vector3(0f, StepLift * rightLift, 0f);
            stance.LeftFoot.Yaw += leftYaw;
            stance.RightFoot.Yaw += rightYaw;
            stance.LeftFoot.Heel += 14f * leftLift;
            stance.RightFoot.Heel += 14f * rightLift;
            // The weight is on the foot that stays down.
            stance.Hips += body + new Vector3(.03f * (leftLift - rightLift), -.014f * dip, 0f);
            stance.HipsTurn += new Vector3(0f, hipYaw, -2.2f * (leftLift - rightLift));
            stance.Torso += new Vector3(1.2f * dip, .88f * chestYaw, 1.6f * (leftLift - rightLift));
            stance.Elbows += 7f * dip;

            static void GlideFoot(ref SpeechFoot foot, float fraction, float amount)
            {
                if (fraction <= 0f || fraction >= 1f) return;
                float rise = amount * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.PI * fraction)), 1.55f);
                foot.Offset.y += .025f * rise;
                foot.Heel += (10f - 6f * fraction) * rise;
            }

            static float Hop(float x)
            {
                float s = Mathf.Sin(Mathf.PI * x);
                return s * s;
            }
        }

        private static SpeechStance Mix(in SpeechStance a, in SpeechStance b, float t)
        {
            var mixed = new SpeechStance();
            mixed.Add(a, 1f - t);
            mixed.Add(b, t);
            return mixed;
        }

        private static float Motion(List<Cue> cues, float time)
        {
            int at = Last(cues, time);
            float amount = 0f;
            for (int i = First(cues, at, time); i <= at; i++)
                amount = Mathf.Lerp(amount, cues[i].Amount, Ease((time - cues[i].Start) / cues[i].Duration));
            return amount;
        }

        internal SpeechHand Hand(float time, bool left)
        {
            var cues = left ? _left : _right;
            var hand = new SpeechHand();
            int last = Last(cues, time);
            if (last < 0) return hand;
            float beat = BeatAt(time, out float seconds);
            for (int slot = SpeechHand.Slots - 1, i = last; slot >= 0 && i >= 0; slot--, i--)
            {
                var cue = cues[i];
                float age = time - cue.Start;
                if (cue.Limit > 0f) age = Mathf.Min(age, cue.Limit);
                hand[slot] = new SpeechHandCue { Pose = cue.Hand, Since = age, Duration = cue.Duration, Emphasis = cue.Amount };
            }
            // A held hand is never quite still, and it gives with the beat when the body does.
            float seed = left ? 2.1f : 0f;
            hand.Drift = .6f * Mathf.Sin(time * 1.27f + seed) + .4f * Mathf.Sin(time * 2.09f + 1.7f * seed + .8f);
            float moving = Mathf.Max(Motion(_sway, time), Motion(_bounce, time));
            float every = 1f;
            while (every * seconds < .7f) every *= 2f;
            hand.Bob = moving * Mathf.Cos(2f * Mathf.PI * beat / every - 1f - .5f * seed);
            // Press just after the knees give. Subdivide fast music like the bounce.
            float interval = 1f;
            while (interval * seconds < .34f) interval *= 2f;
            hand.Press = Dip(2f * Mathf.PI * beat / interval - (left ? .42f : .23f));
            hand.Swing = Mathf.Sin(Mathf.PI * beat / every - .55f);
            hand.Wave = Mathf.Sin(2f * Mathf.PI * 1.55f * time);
            return hand;
        }

        // x: how far the eyes are held shut, y: how far they are lowered.
        internal Vector2 Eyes(float time)
        {
            Vector2 eyes = Vector2.zero;
            int last = Last(_eyes, time);
            for (int i = First(_eyes, last, time); i <= last; i++) eyes = Vector2.Lerp(eyes, _eyes[i].Value, Ease((time - _eyes[i].Start) / _eyes[i].Duration));
            return eyes;
        }

        internal SpeechMood Mood(float time)
        {
            var mood = new SpeechMood();
            int last = Last(_feel, time);
            for (int i = First(_feel, last, time); i <= last; i++) mood = SpeechMood.Lerp(mood, _feel[i].Mood, Ease((time - _feel[i].Start) / _feel[i].Duration));
            foreach (var shrug in _shrugs) mood.Outer = Mathf.Max(mood.Outer, .5f * Swell(time - shrug.Start - .04f, .24f, .6f, 1.15f));
            return mood;
        }

        internal float Singing(float time)
        {
            float amount = 0f;
            int last = Last(_sing, time);
            for (int i = First(_sing, last, time); i <= last; i++) amount = Mathf.Lerp(amount, _sing[i].Amount, Ease((time - _sing[i].Start) / _sing[i].Duration));
            return amount;
        }
    }
}
