using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Burst;

namespace QFS
{
    [BurstCompile]
    internal static class SpeechCompiler
    {
        private const float Sharpness = 1.2f;
        private const float Reach = 4f;
        private const float MinHalfWidth = .035f;
        private const float RoundingLead = .05f;
        private const float RoundingWiden = .06f;
        private const float BlipJaw = .55f;
        private const float BlipLip = .45f;
        internal const float TimedContactMargin = .02f;

        internal static void Compile(SpeechEvidence evidence, in SpeechCompileSettings settings, SpeechPerformance performance, float fromTime = 0f)
        {
            float end = evidence.IsClosed ? evidence.End : evidence.Cursor;
            performance.LabiodentalAmount = settings.LabiodentalAmount;
            int samples = (int)Math.Ceiling(end * SpeechPerformance.Fps) + 1;
            int computed = performance.Samples;
            performance.Resize(samples);
            samples = performance.Samples;
            int frontier = Math.Max(performance.Origin, (int)Math.Floor(fromTime * SpeechPerformance.Fps));
            int from = Math.Min(frontier, samples);
            if (from > computed)
            {
                int start = (computed - performance.Origin) * SpeechPerformance.Channels;
                int count = (from - computed) * SpeechPerformance.Channels;
                Array.Clear(performance.Forward, start, count);
                Array.Clear(performance.Curves, start, count);
            }
            int gestures = int.MaxValue;
            var segments = evidence.Segments;
            for (int index = performance.CompiledSegments; index < segments.Count; index++)
                gestures = Math.Min(gestures, Bump(segments[index], performance, from));
            Arrive(evidence, settings, performance, frontier > 0 ? frontier / SpeechPerformance.Fps : float.NegativeInfinity);
            int pinned = Math.Max(from, Math.Min(computed, Sweep(performance)));
            Pin(performance, pinned, samples);
            int dirty = Math.Max(from, Math.Min(pinned, gestures));
            int origin = performance.Origin;
            Solve(ref performance.Gestures[0], ref performance.Pins[0], ref performance.Forward[0], ref performance.Curves[0],
                from - origin, dirty - origin, samples - origin, settings.SpeedLimit / SpeechPerformance.Fps, settings.LabiodentalAmount);
            performance.CompiledSegments = segments.Count;
        }

        private static int Bump(in SpeechSegment segment, SpeechPerformance performance, int from)
        {
            if (segment.Kind == SpeechSegmentKind.Pause) return int.MaxValue;
            bool blip = segment.Kind == SpeechSegmentKind.Blip;
            byte phone = segment.Phone;
            float centre = segment.Centre, half = Math.Max(MinHalfWidth, .5f * (segment.End - segment.Start));
            if (!blip && SpeechPhones.Round[phone])
            {
                centre -= RoundingLead;
                half += RoundingWiden;
            }
            float theta = Sharpness / half, reach = Reach / theta;
            int first = Math.Max(Math.Max(performance.Origin, from), (int)Math.Floor((centre - reach) * SpeechPerformance.Fps));
            int last = (int)Math.Ceiling((centre + reach) * SpeechPerformance.Fps);
            if (first > last) return int.MaxValue;
            performance.Reserve(last + 1);
            var gestures = performance.Gestures;
            int origin = performance.Origin;
            float jaw = (blip ? BlipJaw : SpeechPhones.Jaw[phone]) * segment.Amount;
            int anchor = blip ? (int)FaceCaptureViseme.Aa : (int)SpeechPhones.Anchor[phone];
            float lipTarget = blip ? BlipLip : SpeechPhones.Lip[phone];
            float lip = anchor == (int)FaceCaptureViseme.PP ? 0f : lipTarget * segment.Amount;
            int middle = (int)Math.Ceiling(centre * SpeechPerformance.Fps);
            float decay = (float)Math.Exp(-theta / SpeechPerformance.Fps);
            float weight = (float)Math.Exp(-theta * (middle / SpeechPerformance.Fps - centre));
            for (int sample = middle; sample <= last; sample++, weight *= decay)
            {
                if (sample < first) continue;
                int offset = (sample - origin) * SpeechPerformance.Channels;
                if (jaw * weight > gestures[offset]) gestures[offset] = jaw * weight;
                if (lip * weight > gestures[offset + anchor]) gestures[offset + anchor] = lip * weight;
            }
            weight = (float)Math.Exp(-theta * (centre - (middle - 1) / SpeechPerformance.Fps));
            for (int sample = middle - 1; sample >= first; sample--, weight *= decay)
            {
                int offset = (sample - origin) * SpeechPerformance.Channels;
                if (jaw * weight > gestures[offset]) gestures[offset] = jaw * weight;
                if (lip * weight > gestures[offset + anchor]) gestures[offset + anchor] = lip * weight;
            }
            return first;
        }

        private static void Arrive(SpeechEvidence evidence, in SpeechCompileSettings settings, SpeechPerformance performance, float committed)
        {
            var contacts = performance.Contacts;
            var candidates = performance.Candidates;
            int frozen = performance.Frozen, consumed = 0;
            for (; frozen < contacts.Count && contacts[frozen].HoldStart < committed; frozen++)
            {
                consumed += contacts[frozen].Marks;
                performance.SettledConflicts += contacts[frozen].Conflicts;
            }
            candidates.RemoveRange(0, consumed);
            performance.Frozen = frozen;
            var segments = evidence.Segments;
            for (int index = performance.CompiledSegments; index < segments.Count; index++)
            {
                var segment = segments[index];
                if (segment.Kind != SpeechSegmentKind.Phone || segment.Amount <= 0f) continue;
                var kind = SpeechPhones.Contact[segment.Phone];
                if (kind == SpeechContactKind.None) continue;
                float margin = segment.Timed ? TimedContactMargin : 0f;
                float half = Math.Max(.5f * settings.ClosureHold, .5f * (segment.End - segment.Start) + margin);
                if (segment.Centre + half < committed) continue;
                var candidate = new SpeechContact
                {
                    Kind = kind, MarkStart = segment.Start, MarkEnd = segment.End, Marks = 1, FirstMark = index, LastMark = index,
                    Estimated = !segment.Timed, HoldStart = Math.Max(committed, segment.Centre - half), HoldEnd = segment.Centre + half
                };
                int low = 0, high = candidates.Count;
                while (low < high)
                {
                    int middle = (low + high) >> 1;
                    if (candidates[middle].HoldStart <= candidate.HoldStart) low = middle + 1;
                    else high = middle;
                }
                candidates.Insert(low, candidate);
            }
        }

        private static int Sweep(SpeechPerformance performance)
        {
            var contacts = performance.Contacts;
            var candidates = performance.Candidates;
            int frozen = performance.Frozen, write = Math.Max(0, frozen - 1), changed = int.MaxValue;
            bool open = frozen > 0;
            var previous = open ? contacts[write] : default;
            for (int index = 0; index < candidates.Count; index++)
            {
                var current = candidates[index];
                bool settled = write < frozen, touches = open && current.HoldStart <= previous.HoldEnd;
                if (touches && current.Kind == previous.Kind)
                {
                    previous.HoldEnd = Math.Max(previous.HoldEnd, current.HoldEnd);
                    previous.MarkEnd = Math.Max(previous.MarkEnd, current.MarkEnd);
                    previous.Estimated |= current.Estimated;
                    previous.FirstMark = Math.Min(previous.FirstMark, current.FirstMark);
                    previous.LastMark = Math.Max(previous.LastMark, current.LastMark);
                    previous.Marks += current.Marks;
                    if (settled) candidates.RemoveAt(index--);
                    continue;
                }
                if (touches && !Abut(ref previous, ref current, !settled))
                {
                    performance.SettledConflicts++;
                    candidates.RemoveAt(index--);
                    continue;
                }
                if (open) changed = Math.Min(changed, Emit(contacts, write++, previous));
                previous = current;
                open = true;
            }
            if (open) changed = Math.Min(changed, Emit(contacts, write++, previous));
            return Math.Min(changed, Trim(performance, write));
        }

        private static bool Abut(ref SpeechContact previous, ref SpeechContact current, bool trim)
        {
            if (trim)
            {
                float split = .5f * (previous.MarkEnd + current.MarkStart);
                previous.HoldEnd = Math.Min(Math.Max(split, current.HoldStart), Math.Min(previous.HoldEnd, current.HoldEnd));
            }
            current.HoldStart = previous.HoldEnd;
            current.Conflicts = 1;
            return current.HoldStart < current.HoldEnd;
        }

        private static int Trim(SpeechPerformance performance, int count)
        {
            var contacts = performance.Contacts;
            int changed = count < contacts.Count ? Row(contacts[count].HoldStart) : int.MaxValue;
            contacts.RemoveRange(count, contacts.Count - count);
            int conflicts = performance.SettledConflicts;
            for (int index = performance.Frozen; index < contacts.Count; index++) conflicts += contacts[index].Conflicts;
            performance.Conflicts = conflicts;
            return changed;
        }

        private static int Emit(List<SpeechContact> contacts, int index, in SpeechContact contact)
        {
            if (index == contacts.Count)
            {
                contacts.Add(contact);
                return Row(contact.HoldStart);
            }
            var old = contacts[index];
            contacts[index] = contact;
            bool same = old.Kind == contact.Kind && old.HoldStart == contact.HoldStart && old.HoldEnd == contact.HoldEnd;
            return same ? int.MaxValue : Row(Math.Min(old.HoldStart, contact.HoldStart));
        }

        private static int Row(float time) => (int)Math.Floor(time * SpeechPerformance.Fps);

        private static void Pin(SpeechPerformance performance, int start, int samples)
        {
            var pins = performance.Pins;
            int origin = performance.Origin;
            Array.Clear(pins, start - origin, samples - start);
            var contacts = performance.Contacts;
            int first = contacts.Count;
            while (first > 0 && Math.Ceiling(contacts[first - 1].HoldEnd * SpeechPerformance.Fps) >= start) first--;
            for (var kind = SpeechContactKind.Bilabial; kind <= SpeechContactKind.Labiodental; kind++)
                for (int index = first; index < contacts.Count; index++)
                {
                    var contact = contacts[index];
                    if (contact.Kind != kind) continue;
                    int last = Math.Min(samples - 1, (int)Math.Ceiling(contact.HoldEnd * SpeechPerformance.Fps));
                    for (int sample = Math.Max(start, Row(contact.HoldStart)); sample <= last; sample++) pins[sample - origin] = kind;
                }
        }

        [BurstCompile(FloatMode = FloatMode.Strict, CompileSynchronously = true)]
        private static void Solve(ref float firstGesture, ref SpeechContactKind firstPin, ref float firstForward, ref float firstCurve,
            int from, int dirty, int samples, float step, float labiodentalAmount, int dry = 0)
        {
            if (dry != 0) return;
            const int stride = SpeechPerformance.Channels;
            var gestures = MemoryMarshal.CreateReadOnlySpan(ref firstGesture, samples * stride);
            var pins = MemoryMarshal.CreateReadOnlySpan(ref firstPin, samples);
            var forward = MemoryMarshal.CreateSpan(ref firstForward, samples * stride);
            var curves = MemoryMarshal.CreateSpan(ref firstCurve, samples * stride);
            for (int sample = dirty; sample < samples; sample++)
            {
                int at = sample * stride;
                if (pins[sample] != SpeechContactKind.None)
                {
                    for (int i = 0; i < stride; i++) forward[at + i] = 0f;
                    if (pins[sample] == SpeechContactKind.Labiodental)
                    {
                        forward[at] = SpeechLabiodentalTarget.Jaw * labiodentalAmount;
                        forward[at + (int)FaceCaptureViseme.FF] = labiodentalAmount;
                    }
                }
                else if (sample == 0)
                {
                    for (int i = 0; i < stride; i++) forward[i] = gestures[i];
                }
                else
                {
                    for (int end = at + stride; at < end; at++) forward[at] = Limit(gestures[at], forward[at - stride], step);
                }
            }
            for (int sample = samples - 1; sample >= from; sample--)
            {
                int at = sample * stride;
                if (sample == samples - 1 || pins[sample] != SpeechContactKind.None)
                {
                    for (int i = 0; i < stride; i++) curves[at + i] = forward[at + i];
                    if (sample < dirty) break;
                    continue;
                }
                bool same = true;
                for (int end = at + stride; at < end; at++)
                {
                    float value = Limit(forward[at], curves[at + stride], step);
                    same &= curves[at] == value;
                    curves[at] = value;
                }
                if (same && sample < dirty) break;
            }
        }

        // See HatPrep.FirstCalls. A line can be prepared away from the main thread (SpeechTicket.BuildAsync).
        internal static void FirstCalls()
        {
            float value = 0f;
            var pin = SpeechContactKind.None;
            Solve(ref value, ref pin, ref value, ref value, 0, 0, 0, 0f, 0f, 1);
        }

        private static float Limit(float value, float adjacent, float step)
        {
            if (value < adjacent - step) return adjacent - step;
            if (value > adjacent + step) return adjacent + step;
            return value;
        }
    }
}
