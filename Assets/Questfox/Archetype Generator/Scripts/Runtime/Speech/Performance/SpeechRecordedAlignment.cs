using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Burst;

namespace QFS
{
    [BurstCompile]
    internal sealed class SpeechRecordedAlignment
    {
        private const float Frame = SpeechClipEnergy.Frame;
        private const float Hesitation = 12f;
        private const float SkipBase = 1f;
        private const float SkipPerSecond = 10f;
        private const float DurationWeight = 4f;
        private const float LongestStretch = 4f;
        private const int Drift = 500;
        private const int MaxPhoneFrames = 255;
        private const int InitialClosureFrames = 6;
        private const byte Entered = 1;
        private const byte Skipped = 2;

        private readonly SpeechEvidence _evidence;
        private readonly SpeechLoudness _loudness;
        private readonly List<SpeechAlignedUnit> _units = new List<SpeechAlignedUnit>();
        private float _nominalSpeech;
        private int _phones;

        internal SpeechRecordedAlignment(SpeechEvidence evidence, SpeechLoudness loudness)
        {
            _evidence = evidence;
            _loudness = loudness;
            Collect();
        }

        internal bool TryApply()
        {
            if (_nominalSpeech <= 0f || !_loudness.HasSpeech || _phones > _loudness.Frames) return false;
            float tempo = _loudness.SpokenFrames * Frame / _nominalSpeech;
            if (!TryAlign(tempo, out var ends)) return false;
            Write(ends);
            return true;
        }

        private void Collect()
        {
            _units.Add(new SpeechAlignedUnit { Sound = SpeechSoundClass.Silence, First = -1, Last = -1, Word = -1, Edge = true });
            var segments = _evidence.Segments;
            for (int index = 0; index < segments.Count; index++)
            {
                var segment = segments[index];
                if (segment.Kind == SpeechSegmentKind.Pause) AddPause(index, segment.End - segment.Start);
                else if (segment.Kind == SpeechSegmentKind.Phone) AddPhone(index, segment);
            }
            var last = _units[_units.Count - 1];
            if (!last.IsGap) _units.Add(new SpeechAlignedUnit { Sound = SpeechSoundClass.Silence, First = -1, Last = -1, Word = -1, Edge = true });
            else _units[_units.Count - 1] = new SpeechAlignedUnit { Sound = SpeechSoundClass.Silence, First = last.First, Last = last.Last, Word = -1, Nominal = last.Nominal, Edge = true };
        }

        private void AddPause(int index, float nominal)
        {
            var last = _units[_units.Count - 1];
            if (!last.IsGap)
            {
                _units.Add(new SpeechAlignedUnit { Sound = SpeechSoundClass.Silence, First = index, Last = index, Word = -1, Nominal = nominal, Skip = SkipBase + SkipPerSecond * nominal });
                return;
            }
            if (last.First < 0) last.First = index;
            last.Last = index;
            last.Nominal += nominal;
            if (!last.Edge)
            {
                last.Entry = 0f;
                last.Skip = SkipBase + SkipPerSecond * last.Nominal;
            }
            _units[_units.Count - 1] = last;
        }

        private void AddPhone(int index, SpeechSegment segment)
        {
            var last = _units[_units.Count - 1];
            if (!last.IsGap && last.Word != segment.Word)
                _units.Add(new SpeechAlignedUnit { Sound = SpeechSoundClass.Silence, First = -1, Last = -1, Word = -1, Entry = Hesitation });
            float nominal = segment.End - segment.Start;
            _nominalSpeech += nominal;
            _phones++;
            _units.Add(new SpeechAlignedUnit { Sound = SpeechLoudness.SoundOf(segment.Phone), First = index, Last = index, Word = segment.Word, Nominal = nominal });
        }

        private bool TryAlign(float tempo, out int[] ends)
        {
            int frames = _loudness.Frames, count = _units.Count;
            var highs = Bands(out var lows);
            var previous = Unreached(frames + 1);
            var current = Unreached(frames + 1);
            previous[0] = 0d;
            var steps = new byte[count][];
            int low = 0, high = 0, staleLow = 0, staleHigh = -1;
            for (int unit = 0; unit < count; unit++)
            {
                Array.Fill(current, double.PositiveInfinity, staleLow, staleHigh + 1 - staleLow);
                bool gap = _units[unit].IsGap;
                int from = gap ? low : Math.Max(lows[unit], low + 1), to = Math.Max(from, highs[unit]);
                steps[unit] = gap ? Gap(_units[unit], previous, current, from, to) : Phone(_units[unit], tempo, previous, current, from, to);
                staleLow = low;
                staleHigh = high;
                low = from;
                high = to;
                lows[unit] = from;
                if (unit == 0)
                {
                    int earliest = Math.Min(frames - _phones, _loudness.FirstSound - InitialClosureFrames);
                    if (earliest > 0) Array.Fill(current, double.PositiveInfinity, 0, earliest);
                }
                var scratch = previous;
                previous = current;
                current = scratch;
            }
            ends = new int[count];
            if (double.IsPositiveInfinity(previous[frames])) return false;
            int end = frames;
            for (int unit = count - 1; unit >= 0; unit--)
            {
                ends[unit] = end;
                end = _units[unit].IsGap ? GapStart(steps[unit], lows[unit], end) : end - steps[unit][end - lows[unit]];
            }
            return true;
        }

        private int[] Bands(out int[] lows)
        {
            int frames = _loudness.Frames, loud = _loudness.LoudBefore(frames), first = 0, last = 0, phonesAfter = _phones;
            lows = new int[_units.Count];
            var highs = new int[_units.Count];
            float spoken = 0f;
            for (int unit = 0; unit < _units.Count; unit++)
            {
                if (!_units[unit].IsGap)
                {
                    spoken += _units[unit].Nominal;
                    phonesAfter--;
                }
                float target = spoken / _nominalSpeech * loud;
                while (first < frames && _loudness.LoudBefore(first) < target) first++;
                while (last < frames && _loudness.LoudBefore(last + 1) <= target) last++;
                lows[unit] = Math.Min(frames - phonesAfter, Math.Max(0, first - Drift));
                highs[unit] = Math.Min(frames, Math.Max(first, last) + Drift);
            }
            highs[_units.Count - 1] = frames;
            return highs;
        }

        private static double[] Unreached(int length)
        {
            var costs = new double[length];
            Array.Fill(costs, double.PositiveInfinity);
            return costs;
        }

        private byte[] Phone(in SpeechAlignedUnit unit, float tempo, double[] previous, double[] current, int from, int to)
        {
            float nominal = Math.Max(1f, unit.Nominal * tempo / Frame);
            int longest = Math.Min(MaxPhoneFrames, (int)Math.Ceiling(nominal * LongestStretch) + 1);
            var prior = new double[longest + 1];
            for (int length = 1; length <= longest; length++)
            {
                double ratio = Math.Log(length / nominal);
                prior[length] = DurationWeight * ratio * ratio;
            }
            var steps = new byte[to + 1 - from];
            FitPhone(ref previous[0], ref current[0], ref _loudness.Costs(unit.Sound), ref prior[0], ref steps[0], longest, from, to);
            return steps;
        }

        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        private static void FitPhone(ref double before, ref double after, ref double sums, ref double durations, ref byte choices, int longest, int from, int to, int dry = 0)
        {
            if (dry != 0) return;
            var previous = MemoryMarshal.CreateReadOnlySpan(ref before, to + 1);
            var current = MemoryMarshal.CreateSpan(ref after, to + 1);
            var costs = MemoryMarshal.CreateReadOnlySpan(ref sums, to + 1);
            var prior = MemoryMarshal.CreateReadOnlySpan(ref durations, longest + 1);
            var steps = MemoryMarshal.CreateSpan(ref choices, to + 1 - from);
            for (int end = from; end <= to; end++)
            {
                double best = double.PositiveInfinity;
                int pick = 0;
                for (int length = 1; length <= Math.Min(longest, end); length++)
                {
                    double cost = previous[end - length] + prior[length] + (costs[end] - costs[end - length]);
                    if (cost < best)
                    {
                        best = cost;
                        pick = length;
                    }
                }
                current[end] = best;
                steps[end - from] = (byte)pick;
            }
        }

        // See HatPrep.FirstCalls.
        internal static void FirstCalls()
        {
            double value = 0d;
            byte choice = 0;
            FitPhone(ref value, ref value, ref value, ref value, ref choice, 0, 0, 0, 1);
        }

        private byte[] Gap(in SpeechAlignedUnit unit, double[] previous, double[] current, int from, int to)
        {
            var steps = new byte[to + 1 - from];
            double inside = double.PositiveInfinity;
            current[from] = previous[from] + unit.Skip;
            steps[0] = Skipped;
            for (int end = from + 1; end <= to; end++)
            {
                double enter = previous[end - 1] + unit.Entry;
                byte step = enter <= inside ? Entered : (byte)0;
                inside = Math.Min(enter, inside) + _loudness.Cost(SpeechSoundClass.Silence, end - 1, end);
                double skip = previous[end] + unit.Skip;
                if (skip <= inside) step |= Skipped;
                current[end] = Math.Min(skip, inside);
                steps[end - from] = step;
            }
            return steps;
        }

        private static int GapStart(byte[] steps, int from, int end)
        {
            if ((steps[end - from] & Skipped) != 0) return end;
            int frame = end;
            while ((steps[frame - from] & Entered) == 0) frame--;
            return frame - 1;
        }

        private void Write(int[] ends)
        {
            var segments = _evidence.Segments;
            var warp = new SpeechTimeWarp();
            var placed = new List<SpeechSegment>(segments);
            for (int unit = 0; unit < _units.Count; unit++)
            {
                float start = unit == 0 ? 0f : ends[unit - 1] * Frame, end = ends[unit] * Frame;
                var current = _units[unit];
                if (current.First < 0) continue;
                if (current.Edge && unit == 0) start = Math.Max(0f, end - current.Nominal);
                else if (current.Edge) end = Math.Min(end, start + current.Nominal);
                Place(current, start, end, warp, placed);
            }
            _evidence.Remap(warp.Map);
            for (int index = 0; index < segments.Count; index++)
                if (segments[index].Kind != SpeechSegmentKind.Blip) segments[index] = placed[index];
            Words();
        }

        private static void Place(in SpeechAlignedUnit unit, float start, float end, SpeechTimeWarp warp, List<SpeechSegment> placed)
        {
            float scale = unit.Nominal > 0f ? (end - start) / unit.Nominal : 0f, time = start;
            for (int index = unit.First; index <= unit.Last; index++)
            {
                var segment = placed[index];
                if (segment.Kind == SpeechSegmentKind.Blip) continue;
                float length = unit.IsGap ? (segment.End - segment.Start) * scale : end - start;
                warp.Add(segment.Start, time);
                warp.Add(segment.End, time + length);
                segment.Start = time;
                segment.End = Math.Min(end, time + length);
                placed[index] = segment;
                time += length;
            }
        }

        private void Words()
        {
            var words = _evidence.Words;
            int word = -1;
            foreach (var segment in _evidence.Segments)
            {
                if (segment.Kind != SpeechSegmentKind.Phone) continue;
                var placed = words[segment.Word];
                if (segment.Word != word) placed.Start = segment.Start;
                placed.End = segment.End;
                words[segment.Word] = placed;
                word = segment.Word;
            }
        }
    }
}
