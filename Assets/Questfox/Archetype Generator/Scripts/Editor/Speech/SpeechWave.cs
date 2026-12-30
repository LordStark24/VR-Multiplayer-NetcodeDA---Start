using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal sealed class SpeechWave
    {
        private SpeechWave(float[] samples, int channels, int frequency)
        {
            Samples = samples;
            Channels = channels;
            Frequency = frequency;
        }

        internal float[] Samples { get; }

        internal int Channels { get; }

        internal int Frequency { get; }

        internal static SpeechWave Of(AudioClip clip)
        {
            if (clip.loadType == AudioClipLoadType.DecompressOnLoad)
            {
                if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
                var samples = new float[clip.samples * clip.channels];
                if (clip.loadState == AudioDataLoadState.Loaded && clip.GetData(samples, 0)) return new SpeechWave(samples, clip.channels, clip.frequency);
            }
            string path = AssetDatabase.GetAssetPath(clip);
            if (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) return Read(path);
            throw new InvalidOperationException($"Cannot read the samples of '{clip.name}': set its Load Type to Decompress On Load, or use a WAV source file.");
        }

        internal static SpeechWave Read(string path)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 12 || Ascii(bytes, 0) != "RIFF" || Ascii(bytes, 8) != "WAVE") throw new InvalidDataException($"'{path}' is not a WAV file.");
            int format = 0, channels = 0, frequency = 0, bits = 0;
            for (long chunk = 12; chunk + 8 <= bytes.Length;)
            {
                string id = Ascii(bytes, (int)chunk);
                long size = BitConverter.ToUInt32(bytes, (int)chunk + 4);
                int body = (int)chunk + 8;
                if (size > bytes.Length - body) throw new InvalidDataException($"'{path}' has a truncated {id} chunk.");
                if (id == "fmt " && size >= 16)
                {
                    format = BitConverter.ToUInt16(bytes, body);
                    channels = BitConverter.ToUInt16(bytes, body + 2);
                    frequency = BitConverter.ToInt32(bytes, body + 4);
                    bits = BitConverter.ToUInt16(bytes, body + 14);
                    if (format == 0xFFFE && size >= 26) format = BitConverter.ToUInt16(bytes, body + 24);
                }
                else if (id == "data" && channels > 0 && frequency > 0)
                    return new SpeechWave(Decode(bytes, body, (int)size, format, bits), channels, frequency);
                chunk = body + size + (size & 1);
            }
            throw new InvalidDataException($"'{path}' has no audio data after its format.");
        }

        internal float[] Energy() => SpeechClipEnergy.Of(Samples, Channels, Frequency);

        internal string Hash()
        {
            var hash = new Hash128();
            hash.Append(Samples);
            hash.Append(Channels);
            hash.Append(Frequency);
            return hash.ToString();
        }

        internal void WriteMono(string path)
        {
            int frames = Samples.Length / Channels;
            using var writer = new BinaryWriter(File.Create(path));
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + frames * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(Frequency);
            writer.Write(Frequency * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(frames * 2);
            for (int frame = 0; frame < frames; frame++)
            {
                float sum = 0f;
                for (int channel = 0; channel < Channels; channel++) sum += Samples[frame * Channels + channel];
                writer.Write((short)Math.Round(Math.Max(-1f, Math.Min(1f, sum / Channels)) * short.MaxValue));
            }
        }

        private static string Ascii(byte[] bytes, int offset) => Encoding.ASCII.GetString(bytes, offset, 4);

        private static float[] Decode(byte[] bytes, int from, int length, int format, int bits)
        {
            int width = bits / 8;
            if (bits % 8 != 0 || !(format == 1 && width >= 1 && width <= 4) && !(format == 3 && width == 4))
                throw new InvalidDataException($"Only 8/16/24/32-bit PCM and 32-bit float WAV files can be read (format {format}, {bits} bits).");
            var samples = new float[length / width];
            for (int index = 0; index < samples.Length; index++)
            {
                int at = from + index * width;
                samples[index] = format == 3 ? BitConverter.ToSingle(bytes, at)
                    : width == 1 ? (bytes[at] - 128) / 128f
                    : width == 2 ? BitConverter.ToInt16(bytes, at) / 32768f
                    : width == 3 ? ((bytes[at] << 8 | bytes[at + 1] << 16 | bytes[at + 2] << 24) >> 8) / 8388608f
                    : BitConverter.ToInt32(bytes, at) / 2147483648f;
            }
            return samples;
        }
    }
}
