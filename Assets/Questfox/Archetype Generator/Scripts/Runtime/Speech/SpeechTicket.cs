using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace QFS
{
    public sealed class SpeechTicket
    {
        private const char TimingSeparator = '\u0004';
        private static SpeechStyle s_natural;

        internal readonly SpeechEvidence Evidence;
        internal readonly SpeechTextMap TextMap;
        internal readonly SpeechPerformance Performance;
        internal readonly SpeechCompileSettings Settings;
        internal readonly AudioClip Clip;
        private readonly string _source;
        private readonly SpeechEvidence _origin;
        private readonly string _key;

        private SpeechTicket(SpeechEvidence evidence, SpeechCompileSettings settings, AudioClip clip, string source, SpeechEvidence origin, string key, string shown, SpeechTextMap map, SpeechTimingSource timing)
        {
            TimingSource = timing;
            Evidence = evidence;
            Settings = settings;
            Clip = clip;
            _source = source;
            _origin = origin;
            _key = key;
            Text = shown;
            TextMap = map;
            Performance = new SpeechPerformance();
            SpeechCompiler.Compile(evidence, settings, Performance);
        }

        public string Text { get; }

        public float Duration => Evidence.Duration;

        public int WordCount => Evidence.WordCount;

        public SpeechTimingSource TimingSource { get; }

        public SpeechWordSpan GetWord(int index)
        {
            var word = Evidence.Words[index];
            TextMap.ShownRange(word.CharStart, word.CharEnd, out int start, out int end);
            return new SpeechWordSpan(index, start, end - start, word.Start, word.End);
        }

        internal SpeechTicket Retime(Func<float, float> map)
        {
            var evidence = Evidence.Copy();
            evidence.Remap(map);
            evidence.Close(Duration);
            return new SpeechTicket(evidence, Settings, Clip, _source, _origin, _key, Text, TextMap, TimingSource);
        }

        internal static SpeechStyle Natural => s_natural != null ? s_natural : s_natural = SpeechStyle.Create(SpeechStylePreset.Natural);

        public static SpeechTicket Prepare(string text, SpeechOptions options = null)
            => new TextJob(text, options, options?.Style, options?.Pronunciations).BuildReading();

        public static SpeechTicket Prepare(SpeechEvidence evidence, SpeechOptions options = null) => Prepare(evidence, options?.Style, options, options?.Pronunciations);

        public static int PreloadEnglish() => EnglishPronunciation.Shared.Count;

        public static bool AnalyzeClip(AudioClip clip)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            return SpeechClipEnergy.Read(clip) != null;
        }

        public static async Task<bool> AnalyzeClipAsync(AudioClip clip)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            return await SpeechClipEnergy.ReadAsync(clip) != null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetNatural() => s_natural = null;

        public static Task<SpeechTicket> PrepareAsync(string text, SpeechOptions options = null)
            => new TextJob(text, options?.Clone(), options?.Style, options?.Pronunciations).BuildAsync();

        internal static SpeechTicket Prepare(string text, SpeechStyle style, SpeechOptions options, SpeechPronunciations project)
            => new TextJob(text, options, style, project).Build();

        internal static SpeechTicket Prepare(SpeechEvidence evidence, SpeechStyle style, SpeechOptions options, SpeechPronunciations project)
        {
            if (evidence == null) throw new ArgumentNullException(nameof(evidence));
            var settings = new SpeechCompileSettings(style != null ? style : Natural, options);
            var origin = evidence.Copy();
            var timed = origin.Copy();
            SpeechWordMarks.Voice(timed, settings, project != null ? project.Table : null);
            timed.Close();
            var timing = timed.WordCount == 0 ? SpeechTimingSource.Script : timed.TimingEstimated ? SpeechTimingSource.AlignedWords : SpeechTimingSource.AlignedPhones;
            return new SpeechTicket(timed, settings, null, null, origin, ProjectKey(project), timed.Text, new SpeechTextMap(timed.Text, timed.Text, null), timing);
        }

        internal static SpeechEvidence TextEvidence(string text, SpeechOptions options, in SpeechCompileSettings settings, SpeechPronunciationTable project)
            => TextEvidence(text, options, settings, project, out _, out _);

        private static SpeechEvidence TextEvidence(string text, SpeechOptions options, in SpeechCompileSettings settings, SpeechPronunciationTable project,
            out string shown, out SpeechTextMap map)
        {
            var tags = new List<SpeechTag>();
            shown = Clean(text, options, tags);
            SpeechTags.Merge(tags, options?.Tags);
            string spoken = shown;
            if (options?.SpokenText != null && options.SpokenText != text)
            {
                var spokenTags = new List<SpeechTag>();
                spoken = Clean(options.SpokenText, options, spokenTags);
                map = new SpeechTextMap(shown, spoken, options.Respellings);
                for (int i = 0; i < tags.Count; i++)
                {
                    var tag = tags[i];
                    tags[i] = tag.ForSpeech(map.ToSpoken(tag.Position));
                }
                SpeechTags.Merge(tags, spokenTags);
            }
            else map = new SpeechTextMap(shown, spoken, options?.Respellings);
            var evidence = new SpeechEvidence(spoken);
            SpeechTextFrontEnd.Append(evidence, tags, spoken.Length, true, settings, project);
            return evidence;
        }

        internal bool Matches(SpeechStyle style, SpeechOptions options, SpeechPronunciations project)
        {
            bool sameSettings = Settings.Equals(new SpeechCompileSettings(style != null ? style : Natural, options));
            if (_origin != null) return sameSettings && _key == ProjectKey(project);
            var clip = FitClip(options);
            return sameSettings && Clip == clip && _key == TextKey(_source, options, project) + TimingSeparator + TimingKey(clip, options);
        }

        internal SpeechTicket Reprepare(SpeechStyle style, SpeechOptions options, SpeechPronunciations project)
        {
            if (_origin != null) return Prepare(_origin, style, options, project);
            return Prepare(_source, style, options, project);
        }

        private static string Clean(string text, SpeechOptions options, List<SpeechTag> tags)
        {
            bool parse = options?.ParseTags ?? true;
            return parse ? SpeechTags.Parse(text, tags, options?.TagOpen ?? '[', options?.TagClose ?? ']') : text;
        }

        private static string ProjectKey(SpeechPronunciations project)
            => project != null ? UnityObjectId.Of(project) + ":" + project.Revision : string.Empty;

        private static string TextKey(string text, SpeechOptions options, SpeechPronunciations project)
        {
            bool parse = options?.ParseTags ?? true;
            float duration = options?.Duration ?? 0f;
            return string.Join("\u0001", text, options?.SpokenText ?? text, parse ? "tags" : "plain", options?.TagOpen ?? '[', options?.TagClose ?? ']',
                ProjectKey(project), duration, TagsKey(options?.Tags), options?.Respellings == null ? string.Empty : string.Join(";", options.Respellings));
        }

        private static string TimingKey(AudioClip clip, SpeechOptions options)
            => clip != null ? SpeechClipTiming.KeyOf(clip, options.VoiceTiming) : string.Empty;

        private static string TagsKey(IReadOnlyList<SpeechTag> tags)
        {
            if (tags == null) return string.Empty;
            var key = new System.Text.StringBuilder();
            foreach (var tag in tags) key.Append(tag.Position).Append('\u0002').Append(tag.Name).Append('\u0002').Append(tag.Argument).Append('\u0003');
            return key.ToString();
        }

        private static AudioClip FitClip(SpeechOptions options)
        {
            if (options == null) return null;
            if (options.Clock == SpeechClock.Audio && options.Audio != null)
            {
                if (options.Recording != null && options.Recording != options.Audio.clip)
                    throw new ArgumentException("Recording must match the clip on the audio clock.", nameof(options));
                return options.Audio.clip;
            }
            if (options.Recording != null) return options.Recording;
            return options.VoiceTiming != null ? options.VoiceTiming.Clip : null;
        }

        private sealed class TextJob
        {
            private readonly string _text;
            private readonly SpeechOptions _options;
            private readonly SpeechPronunciationTable _project;
            private readonly SpeechCompileSettings _settings;
            private readonly AudioClip _clip;
            private readonly string _key;

            internal TextJob(string text, SpeechOptions options, SpeechStyle style, SpeechPronunciations project)
            {
                _text = text ?? throw new ArgumentNullException(nameof(text));
                _options = options;
                _project = project != null ? project.Table : null;
                _settings = new SpeechCompileSettings(style != null ? style : Natural, options);
                _key = TextKey(text, options, project);
                _clip = FitClip(options);
                PreloadEnglish();
                SpeechCompiler.FirstCalls();
                SpeechRecordedAlignment.FirstCalls();
            }

            internal SpeechTicket Build() => Compose(_clip != null ? SpeechClipTiming.Prepared(_clip, _options.VoiceTiming) : null);

            internal SpeechTicket BuildReading() => Compose(_clip != null ? SpeechClipTiming.Read(_clip, _options.VoiceTiming) : null);

            internal async Task<SpeechTicket> BuildAsync()
            {
                var timing = _clip != null ? await SpeechClipTiming.ReadAsync(_clip, _options.VoiceTiming) : null;
                if (Application.platform == RuntimePlatform.WebGLPlayer) return Compose(timing);
                return await Task.Run(() => Compose(timing)).ConfigureAwait(false);
            }

            private SpeechTicket Compose(SpeechClipTiming timing)
            {
                var evidence = TextEvidence(_text, _options, _settings, _project, out string shown, out var map);
                var source = SpeechTimingSource.Script;
                if (timing != null) source = timing.Apply(evidence);
                else if (_options != null && _options.Duration > 0f)
                {
                    SpeechRecordedTiming.Stretch(evidence, _options.Duration);
                    source = SpeechTimingSource.Stretched;
                }
                if (timing == null) evidence.Close();
                else evidence.Close(timing.Duration);
                return new SpeechTicket(evidence, _settings, _clip, _text, null, _key + TimingSeparator + (timing != null ? timing.Key : string.Empty), shown, map, source);
            }
        }
    }
}
