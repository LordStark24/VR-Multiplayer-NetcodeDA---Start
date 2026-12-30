using System;
using System.Collections.Generic;

namespace QFS
{
    internal sealed class SpeechPerformance
    {
        internal const float Fps = 60f;
        internal const int Channels = 15;
        internal const int Jaw = 0;

        internal readonly List<SpeechContact> Contacts = new List<SpeechContact>();
        internal readonly List<SpeechContact> Candidates = new List<SpeechContact>();

        private float[] _curves = new float[Channels * 64];
        private float[] _forward = new float[Channels * 64];
        private float[] _gestures = new float[Channels * 64];
        private SpeechContactKind[] _pins = new SpeechContactKind[64];

        internal int Samples { get; private set; }

        internal int Origin { get; private set; }

        internal int Extent { get; private set; }

        internal int Conflicts { get; set; }

        internal int SettledConflicts { get; set; }

        internal int Frozen { get; set; }

        internal int CompiledSegments { get; set; }

        internal float LabiodentalAmount { get; set; }

        internal float[] Curves => _curves;

        internal float[] Forward => _forward;

        internal float[] Gestures => _gestures;

        internal SpeechContactKind[] Pins => _pins;

        internal float Duration => Samples <= 1 ? 0f : (Samples - 1) / Fps;

        internal void Resize(int samples)
        {
            Reserve(samples);
            Samples = Math.Max(samples, Origin + 1);
        }

        internal void Reserve(int rows)
        {
            int stored = rows - Origin;
            if (stored > _pins.Length)
            {
                int capacity = Math.Max(stored, _pins.Length * 2);
                Array.Resize(ref _curves, capacity * Channels);
                Array.Resize(ref _forward, capacity * Channels);
                Array.Resize(ref _gestures, capacity * Channels);
                Array.Resize(ref _pins, capacity);
            }
            Extent = Math.Max(Extent, rows);
        }

        internal void Reset()
        {
            Array.Clear(_gestures, 0, (Extent - Origin) * Channels);
            Contacts.Clear();
            Candidates.Clear();
            Samples = Origin = Extent = 0;
            Conflicts = SettledConflicts = Frozen = CompiledSegments = 0;
        }

        internal void Forget(float before)
        {
            int drop = Math.Min(Samples - 1, (int)Math.Floor(before * Fps)) - Origin;
            if (drop <= 0) return;
            int kept = Extent - Origin - drop;
            Array.Copy(_curves, drop * Channels, _curves, 0, kept * Channels);
            Array.Copy(_forward, drop * Channels, _forward, 0, kept * Channels);
            Array.Copy(_gestures, drop * Channels, _gestures, 0, kept * Channels);
            Array.Clear(_gestures, kept * Channels, drop * Channels);
            Array.Copy(_pins, drop, _pins, 0, kept);
            Origin += drop;
            float cutoff = Origin / Fps;
            int expired = 0;
            while (expired < Contacts.Count && Contacts[expired].HoldEnd < cutoff) expired++;
            Contacts.RemoveRange(0, expired);
            Frozen -= expired;
        }

        internal SpeechContactKind Sample(float time, float[] into) => Sample(time, into, ContactAt(time));

        internal SpeechContactKind Sample(float time, float[] into, SpeechContactKind contact)
        {
            if (Samples == 0)
            {
                Array.Clear(into, 0, Channels);
                return SpeechContactKind.None;
            }
            if (contact != SpeechContactKind.None)
            {
                Array.Clear(into, 0, Channels);
                if (contact == SpeechContactKind.Labiodental)
                {
                    into[Jaw] = SpeechLabiodentalTarget.Jaw * LabiodentalAmount;
                    into[(int)FaceCaptureViseme.FF] = LabiodentalAmount;
                }
                return contact;
            }
            float position = Math.Max(Origin, Math.Max(0f, time) * Fps);
            int index = (int)position;
            if (index >= Samples - 1)
            {
                Array.Copy(_curves, (Samples - 1 - Origin) * Channels, into, 0, Channels);
                return contact;
            }
            float fraction = position - index;
            int from = (index - Origin) * Channels, to = from + Channels;
            for (int channel = 0; channel < Channels; channel++)
                into[channel] = _curves[from + channel] + (_curves[to + channel] - _curves[from + channel]) * fraction;
            return contact;
        }

        internal SpeechContactKind ContactAt(float time)
        {
            int index = ContactIndex(time);
            return index < 0 ? SpeechContactKind.None : Contacts[index].Kind;
        }

        internal int ContactIndex(float time)
        {
            int low = 0, high = Contacts.Count - 1;
            while (low <= high)
            {
                int middle = (low + high) >> 1;
                var contact = Contacts[middle];
                if (time < contact.HoldStart) high = middle - 1;
                else if (time >= contact.HoldEnd) low = middle + 1;
                else return middle;
            }
            return -1;
        }
    }
}
