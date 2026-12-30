using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal static class SpeechBarks
    {
        private const int MaxEntries = 64;
        private const int MaxSamples = 60 * 60;
        private static readonly LinkedList<SpeechTicket> Recent = new LinkedList<SpeechTicket>();
        private static readonly Dictionary<(string Text, SpeechCompileSettings Timing), LinkedListNode<SpeechTicket>> Tickets = new Dictionary<(string, SpeechCompileSettings), LinkedListNode<SpeechTicket>>();
        private static int s_samples;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Clear()
        {
            lock (Tickets)
            {
                Tickets.Clear();
                Recent.Clear();
                s_samples = 0;
            }
        }

        internal static SpeechTicket Prepare(string text, SpeechStyle style, SpeechOptions options, SpeechPronunciations project)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            bool tagged = (options?.ParseTags ?? true) && text.IndexOf(options?.TagOpen ?? '[') >= 0;
            bool customized = options != null && (options.Clock == SpeechClock.Audio || options.Recording != null || options.VoiceTiming != null
                || options.SpokenText != null || options.Respellings != null || options.Tags != null || options.WordFixes != null || options.Duration != 0f);
            if (text.Length > 512 || project != null || tagged || customized)
                return SpeechTicket.Prepare(text, style, options, project);

            var key = (text, new SpeechCompileSettings(style != null ? style : SpeechTicket.Natural, options));
            lock (Tickets)
            {
                if (Tickets.TryGetValue(key, out var cached))
                {
                    Recent.Remove(cached);
                    Recent.AddFirst(cached);
                    return cached.Value;
                }
            }

            var ticket = SpeechTicket.Prepare(text, style, options, project);
            int samples = ticket.Performance.Samples;
            if (samples > MaxSamples) return ticket;
            lock (Tickets)
            {
                if (Tickets.TryGetValue(key, out var cached)) return cached.Value;
                while (Recent.Count >= MaxEntries || s_samples + samples > MaxSamples)
                {
                    var oldest = Recent.Last.Value;
                    Tickets.Remove((oldest.Text, oldest.Settings));
                    Recent.RemoveLast();
                    s_samples -= oldest.Performance.Samples;
                }
                Tickets.Add(key, Recent.AddFirst(ticket));
                s_samples += samples;
                return ticket;
            }
        }
    }
}
