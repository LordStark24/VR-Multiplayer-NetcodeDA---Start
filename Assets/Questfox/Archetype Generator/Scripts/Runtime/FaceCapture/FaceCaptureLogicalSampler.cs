using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureLogicalSampler
    {
        private readonly struct Track
        {
            internal readonly int[] Starts;
            internal readonly int[] Ends;
            internal readonly float[] Begins;
            internal readonly float[] Finishes;

            internal Track(List<int> starts, List<int> ends, List<float> begins, List<float> finishes)
            {
                Starts = starts.ToArray();
                Ends = ends.ToArray();
                Begins = begins.ToArray();
                Finishes = finishes.ToArray();
            }
        }

        private readonly FaceCapturePerformance _performance;
        private readonly Track[] _outputs;
        private readonly Track _eyes;
        private readonly Track _head;
        private readonly Track _position;

        internal FaceCaptureLogicalSampler(FaceCapturePerformance performance)
        {
            _performance = performance;
            int frames = performance.FrameCount;
            var times = new float[frames];
            for (int frame = 0; frame < frames; frame++) times[frame] = performance.Time(frame);
            _outputs = new Track[FaceCaptureShapes.OutputCount];
            for (int output = 0; output < _outputs.Length; output++)
            {
                int slot = output;
                _outputs[output] = Build(times, frame => performance.OwnsLogical(frame, slot));
            }
            _eyes = Build(times, frame => performance.TryGetEyes(frame, out _, out _));
            _head = Build(times, frame => performance.TryGetHeadRotation(frame, out _));
            _position = Build(times, frame => performance.TryGetHeadPosition(frame, out _));
        }

        internal void Sample(float time, FaceCaptureFrame into)
        {
            into.Clear();
            for (int output = 0; output < _outputs.Length; output++)
            {
                if (!Locate(_outputs[output], time, out int from, out int to, out float blend)) continue;
                into.Weights[output] = Mathf.LerpUnclamped(_performance.LogicalWeight(from, output), _performance.LogicalWeight(to, output), blend);
                into.Provided[output] = true;
            }
            if (Locate(_eyes, time, out int eyeFrom, out int eyeTo, out float eyeBlend))
            {
                _performance.TryGetEyes(eyeFrom, out var left, out var right);
                _performance.TryGetEyes(eyeTo, out var nextLeft, out var nextRight);
                into.SetEyeAngles(Vector2.LerpUnclamped(left, nextLeft, eyeBlend), Vector2.LerpUnclamped(right, nextRight, eyeBlend));
            }
            if (Locate(_head, time, out int headFrom, out int headTo, out float headBlend))
            {
                _performance.TryGetHeadRotation(headFrom, out var rotation);
                _performance.TryGetHeadRotation(headTo, out var nextRotation);
                into.SetHeadRotation(Quaternion.SlerpUnclamped(rotation, nextRotation, headBlend));
            }
            if (Locate(_position, time, out int positionFrom, out int positionTo, out float positionBlend))
            {
                _performance.TryGetHeadPosition(positionFrom, out var position);
                _performance.TryGetHeadPosition(positionTo, out var nextPosition);
                into.SetHeadPosition(Vector3.LerpUnclamped(position, nextPosition, positionBlend));
            }
        }

        private static Track Build(float[] times, Func<int, bool> owns)
        {
            var starts = new List<int>();
            var ends = new List<int>();
            var begins = new List<float>();
            var finishes = new List<float>();
            int frame = 0;
            while (frame < times.Length)
            {
                while (frame < times.Length && !owns(frame)) frame++;
                if (frame >= times.Length) break;
                int start = frame;
                while (frame < times.Length && owns(frame)) frame++;
                int end = frame - 1;
                starts.Add(start);
                ends.Add(end);
                begins.Add(times[start]);
                finishes.Add(end + 1 < times.Length ? times[end + 1] : times[end]);
            }
            return new Track(starts, ends, begins, finishes);
        }

        private bool Locate(Track track, float time, out int from, out int to, out float blend)
        {
            from = to = 0;
            blend = 0f;
            if (track.Starts.Length == 0) return false;
            int low = UpperBound(track.Begins, time) - 1;
            if (low < 0) return false;
            if (time < track.Begins[low]) return false;
            bool inclusive = track.Ends[low] + 1 >= _performance.FrameCount;
            if (inclusive ? time > track.Finishes[low] : time >= track.Finishes[low]) return false;
            int first = track.Starts[low];
            int last = track.Ends[low];
            while (first < last)
            {
                int middle = first + (last - first + 1) / 2;
                if (_performance.Time(middle) <= time) first = middle;
                else last = middle - 1;
            }
            from = first;
            to = Mathf.Min(first + 1, track.Ends[low]);
            if (from == to) return true;
            blend = (_performance.Time(to) - _performance.Time(from)) <= 0f
                ? 0f : (time - _performance.Time(from)) / (_performance.Time(to) - _performance.Time(from));
            return true;
        }

        private static int UpperBound(float[] values, float value)
        {
            int low = 0;
            int high = values.Length;
            while (low < high)
            {
                int middle = (low + high) >> 1;
                if (values[middle] <= value) low = middle + 1;
                else high = middle;
            }
            return low;
        }
    }
}
