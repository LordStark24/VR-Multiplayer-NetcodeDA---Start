using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    public static class SpeechVoiceTimingBake
    {
        private const string AlignFolder = "Temp/QFSSpeechAlign";

        public static SpeechVoiceTiming Create(AudioClip clip)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            string clipPath = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(clipPath)) throw new ArgumentException("The clip must be a project asset.", nameof(clip));
            var timing = ScriptableObject.CreateInstance<SpeechVoiceTiming>();
            Analyze(timing, clip);
            string folder = Path.GetDirectoryName(clipPath).Replace('\\', '/');
            AssetDatabase.CreateAsset(timing, AssetDatabase.GenerateUniqueAssetPath($"{folder}/{clip.name} Voice Timing.asset"));
            return timing;
        }

        public static void Analyze(SpeechVoiceTiming timing, AudioClip clip)
        {
            if (timing == null) throw new ArgumentNullException(nameof(timing));
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            var wave = SpeechWave.Of(clip);
            string path = AssetDatabase.GetAssetPath(clip);
            string hash = string.IsNullOrEmpty(path) ? wave.Hash() : AssetDatabase.GetAssetDependencyHash(path).ToString();
            Undo.RecordObject(timing, "Analyze Voice Timing");
            timing.SetAnalysis(clip, clip.length, wave.Energy(), hash);
            EditorUtility.SetDirty(timing);
        }

        public static void SetMarks(SpeechVoiceTiming timing, SpeechEvidence marks, string source)
        {
            if (timing == null) throw new ArgumentNullException(nameof(timing));
            if (marks == null) throw new ArgumentNullException(nameof(marks));
            if (!IsCurrent(timing)) throw new InvalidOperationException("Analyze the current clip before adding marks.");
            if (marks.WordCount == 0) throw new ArgumentException("The marks have no words.", nameof(marks));
            if (marks.KnownEnd > timing.Length + SpeechVoiceTiming.LengthTolerance)
                throw new ArgumentException($"The marks end at {marks.KnownEnd:F2} s, after the {timing.Length:F2} s clip.", nameof(marks));
            var words = new List<SpeechVoiceTimingWord>(marks.WordCount);
            foreach (var word in marks.Words)
                words.Add(new SpeechVoiceTimingWord { CharStart = word.CharStart, CharLength = word.CharEnd - word.CharStart, Start = word.Start, End = word.End });
            var phones = new List<SpeechVoiceTimingPhone>();
            foreach (var segment in marks.Segments)
            {
                if (segment.Kind != SpeechSegmentKind.Phone) continue;
                int owner = segment.Word >= 0 ? segment.Word : marks.Words.FindIndex(word => word.Start <= segment.Centre && segment.Centre <= word.End);
                if (owner < 0 || owner >= words.Count) throw new ArgumentException($"The phone at {segment.Start:F3} s is outside every marked word.", nameof(marks));
                string arpabet = SpeechPhones.Names[segment.Phone] + (SpeechPhones.Vowel[segment.Phone] ? segment.Stress.ToString() : string.Empty);
                phones.Add(new SpeechVoiceTimingPhone { Arpabet = arpabet, Start = segment.Start, End = segment.End, Word = owner });
            }
            Undo.RecordObject(timing, "Set Voice Timing Marks");
            timing.SetMarks(marks.Text, words, phones, source ?? string.Empty);
            EditorUtility.SetDirty(timing);
        }

        public static int ImportMarks(SpeechVoiceTiming timing, string script, string path)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            return Import(timing, script, path, Path.GetFileName(path));
        }

        public static int AlignWithMfa(SpeechVoiceTiming timing, string script, string mfa = "mfa", string dictionary = "english_us_arpa", string acousticModel = "english_us_arpa")
        {
            if (timing == null) throw new ArgumentNullException(nameof(timing));
            if (timing.Clip == null) throw new InvalidOperationException("The voice timing has no clip.");
            string root = Path.GetFullPath(Path.Combine(AlignFolder, Guid.NewGuid().ToString("N")));
            string corpus = Path.Combine(root, "corpus"), output = Path.Combine(root, "aligned");
            Directory.CreateDirectory(corpus);
            try
            {
                SpeechWave.Of(timing.Clip).WriteMono(Path.Combine(corpus, "line.wav"));
                File.WriteAllText(Path.Combine(corpus, "line.lab"), Spoken(script).Text);
                RunAligner(mfa, $"align --clean --single_speaker \"{corpus}\" \"{dictionary}\" \"{acousticModel}\" \"{output}\"");
                string[] aligned = Directory.Exists(output) ? Directory.GetFiles(output, "line.TextGrid", SearchOption.AllDirectories) : Array.Empty<string>();
                if (aligned.Length == 0) throw new InvalidOperationException($"Montreal Forced Aligner wrote no TextGrid to '{output}'.");
                return Import(timing, script, aligned[0], $"Montreal Forced Aligner ({acousticModel})");
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        public static void ClearMarks(SpeechVoiceTiming timing)
        {
            if (timing == null) throw new ArgumentNullException(nameof(timing));
            Undo.RecordObject(timing, "Clear Voice Timing Marks");
            timing.ClearMarks();
            EditorUtility.SetDirty(timing);
        }

        internal static bool IsCurrent(SpeechVoiceTiming timing) => timing.Clip != null && timing.Fits(timing.Clip);

        private static int Import(SpeechVoiceTiming timing, string script, string path, string source)
        {
            var spoken = Spoken(script);
            var marks = SpeechTimedLabels.Read(path).Mark(spoken);
            if (marks.WordCount < spoken.WordCount)
                throw new InvalidOperationException($"Only {marks.WordCount} of the script's {spoken.WordCount} words were found in '{path}'. Check that the script is the text spoken in the clip.");
            SetMarks(timing, marks, source);
            return marks.WordCount;
        }

        private static SpeechEvidence Spoken(string script)
        {
            if (script == null) throw new ArgumentNullException(nameof(script));
            return SpeechTicket.TextEvidence(script, null, new SpeechCompileSettings(SpeechTicket.Natural, null), null);
        }

        private static void RunAligner(string mfa, string arguments)
        {
            var log = new StringBuilder();
            var start = new ProcessStartInfo(mfa, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = new Process { StartInfo = start };
            process.OutputDataReceived += (_, line) => { lock (log) log.AppendLine(line.Data); };
            process.ErrorDataReceived += (_, line) => { lock (log) log.AppendLine(line.Data); };
            try
            {
                process.Start();
            }
            catch (Win32Exception exception)
            {
                throw new InvalidOperationException($"Montreal Forced Aligner was not found at '{mfa}'. Install it (conda install -c conda-forge montreal-forced-aligner), "
                    + "download its models (mfa model download acoustic english_us_arpa; mfa model download dictionary english_us_arpa) and pass the full path of the mfa executable.", exception);
            }
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try
            {
                while (!process.WaitForExit(100))
                {
                    if (!EditorUtility.DisplayCancelableProgressBar("Voice Timing", "Aligning with Montreal Forced Aligner...", .5f)) continue;
                    process.Kill();
                    throw new OperationCanceledException("The alignment was cancelled.");
                }
                process.WaitForExit();
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            if (process.ExitCode == 0) return;
            string output;
            lock (log) output = log.ToString();
            throw new InvalidOperationException($"Montreal Forced Aligner failed (exit code {process.ExitCode}):\n{output}");
        }
    }
}
