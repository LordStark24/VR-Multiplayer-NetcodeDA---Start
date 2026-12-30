using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    // One clock per line. Each new cue starts from the previous movement's exact
    // value at that instant, so even interrupted gestures survive a backward seek.
    internal sealed class SpeechGestures
    {
        private sealed class Track
        {
            private readonly List<(float time, Vector3 start, Vector3 end)> _keys = new List<(float, Vector3, Vector3)>();
            private readonly float _duration;

            internal Track(float duration) => _duration = duration;

            internal void Add(float time, Vector3 target) => _keys.Add((time, At(time), target));

            internal Vector3 At(float time)
            {
                int lo = 0, hi = _keys.Count;
                while (lo < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (_keys[mid].time <= time) lo = mid + 1;
                    else hi = mid;
                }
                if (lo == 0) return default;
                var key = _keys[lo - 1];
                return Vector3.Lerp(key.start, key.end, Mathf.SmoothStep(0f, 1f, (time - key.time) / _duration));
            }
        }

        private readonly Track _sway = new Track(.68f);
        private readonly Track _left = new Track(.50f), _right = new Track(.50f);
        private readonly List<float> _dips = new List<float>();

        internal static void Collect(SpeechTag tag, ref SpeechGestures gestures)
        {
            bool Is(string value) => string.Equals(tag.Argument, value, StringComparison.OrdinalIgnoreCase);
            int side = Is("left") ? -1 : Is("right") ? 1 : 0;
            float t = tag.Time;
            switch (tag.Name)
            {
                case "sway" when side != 0 || Is("center"):
                    (gestures ??= new SpeechGestures())._sway.Add(t, Vector3.right * side);
                    break;
                case "dip" when Is(""):
                    (gestures ??= new SpeechGestures())._dips.Add(t);
                    break;
                // Arm weights: heart, offer, both open.
                case "heart" when side != 0:
                case "offer" when side != 0:
                    var gesture = tag.Name == "heart" ? Vector3.right : Vector3.up;
                    gestures ??= new SpeechGestures();
                    gestures._left.Add(t, side < 0 ? gesture : default);
                    gestures._right.Add(t, side > 0 ? gesture : default);
                    break;
                case "arms" when Is("open") || Is("down"):
                    gestures ??= new SpeechGestures();
                    var spread = Is("open") ? Vector3.forward : default;
                    gestures._left.Add(t, spread);
                    gestures._right.Add(t, spread);
                    break;
            }
        }

        internal void Sample(float strength, float weight, ref SpeechPose pose)
        {
            float t = pose.Time;
            float amount = Mathf.Clamp01(strength / .6f) * weight;
            pose.Sway = _sway.At(t).x * amount;
            pose.Rock = _sway.At(t - .105f).x * amount;
            pose.HeadOffset.z += 3f * pose.Rock;
            pose.LeftArm = _left.At(t) * amount;
            pose.RightArm = _right.At(t) * amount;
            pose.LeftHand = _left.At(t - .085f) * amount;
            pose.RightHand = _right.At(t - .085f) * amount;
            for (int i = _dips.Count - 1; i >= 0; --i)
            {
                float elapsed = t - _dips[i];
                if (elapsed < 0f) continue;
                if (elapsed >= .55f) break;
                pose.Dip = Mathf.Max(pose.Dip, amount * SpeechDirections.Pulse(elapsed, .18f, .20f, .55f));
            }
        }
    }
}
