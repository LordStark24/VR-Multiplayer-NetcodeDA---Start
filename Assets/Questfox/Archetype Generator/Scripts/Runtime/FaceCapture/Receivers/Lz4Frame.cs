using System;
using System.Buffers.Binary;

namespace QFS
{
    internal static class Lz4Frame
    {
        internal const uint Magic = 0x184D2204u;
        internal const int MaxDecodedBytes = 4 * 1024 * 1024;

        internal static bool TryDecode(ReadOnlySpan<byte> input, Span<byte> destination, out int written)
        {
            written = 0;
            destination = destination.Slice(0, Math.Min(destination.Length, MaxDecodedBytes));
            if (!TryReadHeader(input, destination.Length, out int position, out int contentSize, out byte flags, out int maxBlock)) return false;
            int decoded = 0;
            while (true)
            {
                if (input.Length - position < 4) return false;
                uint block = BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(position, 4));
                position += 4;
                if (block == 0) break;
                bool stored = (block & 0x80000000u) != 0;
                int size = (int)(block & 0x7FFFFFFFu);
                if (size == 0 || size > maxBlock || size > input.Length - position) return false;
                int blockStart = position;
                if (stored)
                {
                    if (decoded + size > destination.Length) return false;
                    input.Slice(position, size).CopyTo(destination.Slice(decoded));
                    decoded += size;
                }
                else if (!DecodeBlock(input, position, size, destination.Slice(0, Math.Min(destination.Length, decoded + maxBlock)),
                    (flags & 0x20) != 0 ? decoded : 0, ref decoded)) return false;
                position += size;
                if ((flags & 0x10) != 0)
                {
                    if (input.Length - position < 4) return false;
                    if (BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(position, 4)) != XxHash32.Hash(input.Slice(blockStart, size))) return false;
                    position += 4;
                }
            }
            if (contentSize >= 0 && decoded != contentSize) return false;
            if ((flags & 0x04) != 0)
            {
                if (input.Length - position < 4) return false;
                if (BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(position, 4)) != XxHash32.Hash(destination.Slice(0, decoded))) return false;
                position += 4;
            }
            if (position != input.Length) return false;
            written = decoded;
            return true;
        }

        private static bool TryReadHeader(ReadOnlySpan<byte> input, int capacity, out int position, out int contentSize, out byte flags, out int maxBlock)
        {
            position = 0;
            contentSize = -1;
            flags = 0;
            maxBlock = 0;
            if (input.Length < 7) return false;
            if (BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(0, 4)) != Magic) return false;
            flags = input[4];
            if ((flags >> 6) != 1) return false;
            if ((flags & 0x03) != 0) return false;
            maxBlock = BlockMaximum(input[5]);
            if (maxBlock < 0) return false;
            int cursor = 6;
            if ((flags & 0x08) != 0)
            {
                if (input.Length < cursor + 8) return false;
                ulong size = BinaryPrimitives.ReadUInt64LittleEndian(input.Slice(cursor, 8));
                if (size > MaxDecodedBytes || size > (ulong)capacity) return false;
                contentSize = (int)size;
                cursor += 8;
            }
            if (input.Length <= cursor) return false;
            if (input[cursor] != (byte)(XxHash32.Hash(input.Slice(4, cursor - 4)) >> 8)) return false;
            position = cursor + 1;
            return true;
        }

        private static int BlockMaximum(byte descriptor)
        {
            if ((descriptor & 0x8F) != 0) return -1;
            switch ((descriptor >> 4) & 0x07)
            {
                case 4: return 64 * 1024;
                case 5: return 256 * 1024;
                case 6: return 1024 * 1024;
                case 7: return MaxDecodedBytes;
                default: return -1;
            }
        }

        private static bool DecodeBlock(ReadOnlySpan<byte> input, int start, int size, Span<byte> destination, int historyStart, ref int written)
        {
            int position = start;
            int end = start + size;
            int write = written;
            while (position < end)
            {
                int token = input[position++];
                int literals = token >> 4;
                if (literals == 15)
                {
                    int extra;
                    do
                    {
                        if (position >= end) return false;
                        extra = input[position++];
                        literals += extra;
                    }
                    while (extra == 255);
                }
                if (literals > end - position || write + literals > destination.Length) return false;
                input.Slice(position, literals).CopyTo(destination.Slice(write));
                position += literals;
                write += literals;
                if (position == end) { written = write; return true; }
                if (end - position < 2) return false;
                int offset = input[position] | (input[position + 1] << 8);
                position += 2;
                if (offset == 0 || offset > write - historyStart) return false;
                int match = token & 15;
                if (match == 15)
                {
                    int extra;
                    do
                    {
                        if (position >= end) return false;
                        extra = input[position++];
                        match += extra;
                    }
                    while (extra == 255);
                }
                match += 4;
                if (write + match > destination.Length) return false;
                int from = write - offset;
                for (int index = 0; index < match; index++) destination[write + index] = destination[from + index];
                write += match;
            }
            written = write;
            return true;
        }

        private static class XxHash32
        {
            private const uint Prime1 = 2654435761u;
            private const uint Prime2 = 2246822519u;
            private const uint Prime3 = 3266489917u;
            private const uint Prime4 = 668265263u;
            private const uint Prime5 = 374761393u;

            internal static uint Hash(ReadOnlySpan<byte> data)
            {
                int index = 0;
                uint hash;
                if (data.Length >= 16)
                {
                    uint v1 = unchecked(Prime1 + Prime2);
                    uint v2 = Prime2;
                    uint v3 = 0;
                    uint v4 = unchecked(0 - Prime1);
                    int limit = data.Length - 16;
                    do
                    {
                        v1 = RotateLeft(v1 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(index, 4)) * Prime2, 13) * Prime1;
                        index += 4;
                        v2 = RotateLeft(v2 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(index, 4)) * Prime2, 13) * Prime1;
                        index += 4;
                        v3 = RotateLeft(v3 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(index, 4)) * Prime2, 13) * Prime1;
                        index += 4;
                        v4 = RotateLeft(v4 + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(index, 4)) * Prime2, 13) * Prime1;
                        index += 4;
                    }
                    while (index <= limit);
                    hash = RotateLeft(v1, 1) + RotateLeft(v2, 7) + RotateLeft(v3, 12) + RotateLeft(v4, 18);
                }
                else
                {
                    hash = Prime5;
                }
                hash += (uint)data.Length;
                while (index + 4 <= data.Length)
                {
                    hash = RotateLeft(hash + BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(index, 4)) * Prime3, 17) * Prime4;
                    index += 4;
                }
                while (index < data.Length)
                {
                    hash = RotateLeft(hash + data[index] * Prime5, 11) * Prime1;
                    index++;
                }
                hash ^= hash >> 15;
                hash *= Prime2;
                hash ^= hash >> 13;
                hash *= Prime3;
                hash ^= hash >> 16;
                return hash;
            }

            private static uint RotateLeft(uint value, int count) => (value << count) | (value >> (32 - count));
        }
    }
}
