using System;
using System.Buffers.Binary;

namespace QFS
{
    internal struct Fmv3Header
    {
        public byte Type;
        public byte Flags;
        public ulong Session;
        public uint Schema;
        public uint Sequence;
        public uint Total;
        public ushort PartIndex;
        public ushort PartCount;
        public int Chunk;

        public bool Tracking => (Flags & 1) != 0;
    }

    internal struct Fmv3Schema
    {
        public ulong Nonce;
        public int Fps;
        public int MaxUdp;
        public int LeaseMilliseconds;
        public bool Fixed52;
    }

    internal static class Fmv3
    {
        public const int Port = 49983;
        public const int HeaderSize = 40;
        public const int Revision = 6;
        public const int FixedSchemaBody = 26;
        public const int FixedFrameBody = 256;
        public const int MaxUdp = 1200;
        public const byte Hello = 1;
        public const byte Schema = 2;
        public const byte SchemaAck = 3;
        public const byte Frame = 4;
        public const byte GetSchema = 5;
        public const byte Ping = 6;
        public const byte Pong = 7;
        public const byte Stop = 8;
        public const byte Error = 9;

        public static int Write(byte[] buffer, byte type, ulong session, uint schema, uint sequence, int body)
        {
            var span = buffer.AsSpan(0, HeaderSize);
            span.Clear();
            span[0] = (byte)'F';
            span[1] = (byte)'M';
            span[2] = (byte)'V';
            span[3] = (byte)'3';
            span[4] = type;
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6), HeaderSize);
            BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(8), session);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16), schema);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(20), sequence);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(28), (uint)body);
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(34), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(36), (uint)body);
            return HeaderSize + body;
        }

        public static int WriteHello(byte[] buffer, ulong nonce, int fps, int maxUdp)
        {
            int length = Write(buffer, Hello, nonce, 0, 0, 10);
            var body = buffer.AsSpan(HeaderSize, 10);
            BinaryPrimitives.WriteUInt16LittleEndian(body, (ushort)fps);
            BinaryPrimitives.WriteUInt16LittleEndian(body.Slice(2), (ushort)maxUdp);
            BinaryPrimitives.WriteUInt32LittleEndian(body.Slice(4), Revision);
            BinaryPrimitives.WriteUInt16LittleEndian(body.Slice(8), 1);
            return length;
        }

        public static bool TryReadHeader(byte[] buffer, int length, out Fmv3Header header)
        {
            header = default;
            if (length < HeaderSize || buffer[0] != 'F' || buffer[1] != 'M' || buffer[2] != 'V' || buffer[3] != '3') return false;
            var span = buffer.AsSpan(0, length);
            if (BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(6)) != HeaderSize) return false;
            header.Type = span[4];
            header.Flags = span[5];
            header.Session = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(8));
            header.Schema = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(16));
            header.Sequence = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(20));
            header.Total = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(28));
            header.PartIndex = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(32));
            header.PartCount = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(34));
            uint chunk = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(36));
            if (header.Type < Hello || header.Type > Error || header.Session == 0) return false;
            if (chunk != (uint)(length - HeaderSize)) return false;
            if (header.Type == Frame ? (header.Flags & ~3) != 0 : header.Flags != 0) return false;
            if (header.PartCount == 0 || header.PartIndex >= header.PartCount) return false;
            header.Chunk = (int)chunk;
            return true;
        }

        public static bool TryReadSchema(byte[] buffer, in Fmv3Header header, out Fmv3Schema schema)
        {
            schema = default;
            if (header.Type != Schema || header.PartIndex != 0 || header.Chunk < FixedSchemaBody) return false;
            var body = buffer.AsSpan(HeaderSize, header.Chunk);
            schema.Nonce = BinaryPrimitives.ReadUInt64LittleEndian(body);
            schema.Fps = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(8));
            schema.MaxUdp = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(10));
            schema.LeaseMilliseconds = (int)BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(12));
            uint revision = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(16));
            int mode = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(20));
            if (revision != Revision) return false;
            if (schema.Fps < 1 || schema.Fps > 60 || schema.MaxUdp < 576 || schema.MaxUdp > 1200) return false;
            if (schema.LeaseMilliseconds < 5000 || schema.LeaseMilliseconds > 60000) return false;
            schema.Fixed52 = mode == 1 && header.PartCount == 1 && header.Chunk == FixedSchemaBody && header.Total == FixedSchemaBody
                && header.Schema == 1 && body[22] == 2 && body[23] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(24)) == 52;
            return true;
        }

        public static bool TryReadFrame(byte[] buffer, in Fmv3Header header, int[] percents, float[] values)
        {
            if (header.Type != Frame || header.PartCount != 1 || header.Schema != 1 || header.Chunk != FixedFrameBody) return false;
            var body = buffer.AsSpan(HeaderSize, FixedFrameBody);
            for (int i = 0; i < FaceCaptureShapes.ArKitCount; i++)
                percents[i] = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(4 * i));
            for (int i = 0; i < 12; i++)
            {
                float value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(body.Slice(208 + 4 * i)));
                if (!float.IsFinite(value)) return false;
                values[i] = value;
            }
            return true;
        }

        public static bool IsNewer(uint sequence, uint last)
        {
            uint delta = unchecked(sequence - last);
            return delta >= 1u && delta <= 0x7FFFFFFFu;
        }
    }
}
