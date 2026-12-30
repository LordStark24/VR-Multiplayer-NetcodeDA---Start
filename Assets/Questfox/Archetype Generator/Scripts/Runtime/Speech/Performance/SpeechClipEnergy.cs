using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechClipEnergy
    {
        internal const float Frame = .01f;
        private const int FramesPerSecond = 100;
        private const int FramesPerRead = 100;
        private static readonly object s_gate = new object();
        private static ConditionalWeakTable<AudioClip, SpeechClipEnergy> s_cache = new ConditionalWeakTable<AudioClip, SpeechClipEnergy>();
        private static int s_generation;

        private readonly int _samples;
        private readonly int _channels;
        private readonly int _frequency;
#if UNITY_EDITOR
        private readonly Hash128 _import;

        private static Hash128 ImportOf(AudioClip clip)
        {
            string path = UnityEditor.AssetDatabase.GetAssetPath(clip);
            return string.IsNullOrEmpty(path) ? new Hash128() : UnityEditor.AssetDatabase.GetAssetDependencyHash(path);
        }
#endif

        private SpeechClipEnergy(AudioClip clip, float[] frames)
        {
            _samples = clip.samples;
            _channels = clip.channels;
            _frequency = clip.frequency;
#if UNITY_EDITOR
            _import = ImportOf(clip);
#endif
            Frames = frames;
            Key = "energy:" + Interlocked.Increment(ref s_generation);
        }

        internal float[] Frames { get; }

        internal string Key { get; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Forget()
        {
            lock (s_gate) s_cache = new ConditionalWeakTable<AudioClip, SpeechClipEnergy>();
        }

        internal static SpeechClipEnergy Cached(AudioClip clip)
        {
            SpeechClipEnergy energy;
            lock (s_gate)
                if (!s_cache.TryGetValue(clip, out energy)) return null;
#if UNITY_EDITOR
            if (energy._import != ImportOf(clip)) return null;
#endif
            return energy._samples == clip.samples && energy._channels == clip.channels && energy._frequency == clip.frequency ? energy : null;
        }

        internal static SpeechClipEnergy Read(AudioClip clip)
        {
            if (clip.loadState == AudioDataLoadState.Unloaded && clip.loadType == AudioClipLoadType.DecompressOnLoad) clip.LoadAudioData();
            var reader = Reader.Open(clip);
            if (reader == null) return null;
            while (reader.Read()) reader.Reduce();
            return reader.Store();
        }

        internal static async Task<SpeechClipEnergy> ReadAsync(AudioClip clip)
        {
            if (clip.loadState == AudioDataLoadState.Unloaded && clip.loadType == AudioClipLoadType.DecompressOnLoad) clip.LoadAudioData();
            while (clip != null && clip.loadState == AudioDataLoadState.Loading) await Task.Yield();
            if (clip == null) return null;
            var reader = Reader.Open(clip);
            if (reader == null) return null;
            bool threads = Application.platform != RuntimePlatform.WebGLPlayer;
            while (reader.Read())
            {
                if (threads) await Task.Run(reader.Reduce);
                else
                {
                    reader.Reduce();
                    await Task.Yield();
                }
            }
            return reader.Store();
        }

        internal static float[] Of(float[] interleaved, int channels, int frequency)
        {
            var frames = new float[FrameCount(interleaved.Length / channels, frequency)];
            for (int index = 0; index < frames.Length; index++)
            {
                int from = Boundary(index, frequency);
                frames[index] = Loudness(interleaved, from * channels, (Boundary(index + 1, frequency) - from) * channels);
            }
            return frames;
        }

        private static int FrameCount(int samples, int frequency) => (int)((long)samples * FramesPerSecond / frequency);

        private static int Boundary(int frame, int frequency) => (int)((long)frame * frequency / FramesPerSecond);

        private static float Loudness(float[] samples, int from, int count)
        {
            double sum = 0;
            for (int sample = from; sample < from + count; sample++) sum += samples[sample] * samples[sample];
            return (float)(10.0 * Math.Log10(sum / Math.Max(1, count) + 1e-10));
        }

        private sealed class Reader
        {
            private readonly AudioClip _clip;
            private readonly int _frequency;
            private readonly int _channels;
            private readonly int _samples;
#if UNITY_EDITOR
            private readonly Hash128 _import;
#endif
            private readonly float[] _frames;
            private float[] _buffer;
            private int _next;
            private int _chunk;
            private bool _failed;

            private Reader(AudioClip clip, int count)
            {
                _clip = clip;
                _frequency = clip.frequency;
                _channels = clip.channels;
                _samples = clip.samples;
#if UNITY_EDITOR
                _import = ImportOf(clip);
#endif
                _frames = new float[count];
                _buffer = Array.Empty<float>();
            }

            internal static Reader Open(AudioClip clip)
            {
                if (clip.loadType != AudioClipLoadType.DecompressOnLoad || clip.loadState != AudioDataLoadState.Loaded || clip.channels <= 0 || clip.frequency <= 0) return null;
                int count = FrameCount(clip.samples, clip.frequency);
                return count > 0 ? new Reader(clip, count) : null;
            }

            internal bool Read()
            {
                if (_failed || _next >= _frames.Length) return false;
                _chunk = Math.Min(FramesPerRead, _frames.Length - _next);
                int from = Boundary(_next, _frequency);
                int width = (Boundary(_next + _chunk, _frequency) - from) * _channels;
                if (_buffer.Length != width) _buffer = new float[width];
                _failed = _clip == null || !_clip.GetData(_buffer, from);
                return !_failed;
            }

            internal void Reduce()
            {
                int origin = Boundary(_next, _frequency);
                for (int index = _next; index < _next + _chunk; index++)
                {
                    int from = Boundary(index, _frequency);
                    _frames[index] = Loudness(_buffer, (from - origin) * _channels, (Boundary(index + 1, _frequency) - from) * _channels);
                }
                _next += _chunk;
            }

            internal SpeechClipEnergy Store()
            {
                if (_failed || _clip == null || _samples != _clip.samples || _channels != _clip.channels || _frequency != _clip.frequency) return null;
#if UNITY_EDITOR
                if (_import != ImportOf(_clip)) return null;
#endif
                var energy = new SpeechClipEnergy(_clip, _frames);
                lock (s_gate) s_cache.AddOrUpdate(_clip, energy);
                return energy;
            }
        }
    }
}
