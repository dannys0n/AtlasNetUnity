using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AtlasNet.Native
{
    /// <summary>Binary IPC v3 framing and opcode codec matching AtlasNet's UnityShardModule.</summary>
    internal static class UnityShardBinaryCodec
    {
        public const byte Magic = 0x01;
        public const int HeaderSize = 5; // [u8 magic][u32_le bodyLength]
        public const int MaxFrameBody = 1024 * 1024;
        public const byte ProtocolVersion = 3;

        // Unity -> C++ opcodes
        public const byte OpReady = 0x01;
        public const byte OpReply = 0x02;
        public const byte OpTransform = 0x03;
        public const byte OpSignal = 0x04;
        public const byte OpRegister = 0x05;
        public const byte OpRegionSignal = 0x06;
        public const byte OpScalePoseBatch = 0x07;
        public const byte OpAuthorityInteraction = 0x08;
        public const byte OpStateStoreRequest = 0x09;
        public const byte OpGhostPublish = 0x0A;

        // C++ -> Unity opcodes
        public const byte OpSpawn = 0x81;
        public const byte OpCommands = 0x82;
        public const byte OpDespawn = 0x83;
        public const byte OpShutdown = 0x84;
        public const byte OpRegion = 0x85;
        public const byte OpServerAuthorityInteraction = 0x86;
        public const byte OpRegistrationReply = 0x87;
        public const byte OpMigration = 0x88;
        public const byte OpStateStoreReply = 0x89;
        public const byte OpGhostEvent = 0x8A;

        // Migration sub-opcodes for 0x88
        public const byte MigPrepareExtract = 1;
        public const byte MigPrepareRestore = 2;
        public const byte MigCommitExtract = 3;
        public const byte MigCommitRestore = 4;
        public const byte MigAbortExtract = 5;
        public const byte MigAbortRestore = 6;

        // StateStore actions for 0x09
        public const byte StateActionGet = 1;
        public const byte StateActionPut = 2;
        public const byte StateActionDelete = 3;
        public const byte StateActionCas = 4;
        public const byte StateActionIncrement = 5;

        // Ghost event kinds for 0x0A / 0x8A
        public const byte GhostSnapshot = 0;
        public const byte GhostTransform = 1;
        public const byte GhostVariable = 2;
        public const byte GhostRemove = 3;

        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        public readonly struct Frame
        {
            public readonly byte Opcode;
            public readonly byte[] Payload;

            public Frame(byte opcode, byte[] payload)
            {
                Opcode = opcode;
                Payload = payload ?? Array.Empty<byte>();
            }
        }

        public readonly struct ReadyPacket
        {
            public readonly byte Version;
            public readonly bool HasInterest;
            public readonly bool HasGhostHalo;
            public readonly double InterestRadius;
            public readonly double ExitPadding;
            public readonly double GhostHaloRadius;

            public ReadyPacket(byte version, bool hasInterest, bool hasGhostHalo,
                double interestRadius, double exitPadding, double ghostHaloRadius)
            {
                Version = version;
                HasInterest = hasInterest;
                HasGhostHalo = hasGhostHalo;
                InterestRadius = interestRadius;
                ExitPadding = exitPadding;
                GhostHaloRadius = ghostHaloRadius;
            }
        }

        public readonly struct CommandItem
        {
            public readonly ulong Entity;
            public readonly ulong Sequence;
            public readonly byte Delivery;
            public readonly byte Ordering;
            public readonly byte Batching;
            public readonly uint Stream;
            public readonly byte[] Payload;

            public CommandItem(ulong entity, ulong sequence, byte delivery, byte ordering,
                byte batching, uint stream, byte[] payload)
            {
                Entity = entity;
                Sequence = sequence;
                Delivery = delivery;
                Ordering = ordering;
                Batching = batching;
                Stream = stream;
                Payload = payload ?? Array.Empty<byte>();
            }
        }

        public readonly struct SpawnPacket
        {
            public readonly ulong Request;
            public readonly ulong Client;
            public readonly ulong Entity;
            public readonly string World;
            public readonly double X;
            public readonly double Y;
            public readonly double Z;
            public readonly byte[] Admission;
            public readonly string TicketUserId;

            public SpawnPacket(ulong request, ulong client, ulong entity, string world,
                double x, double y, double z, byte[] admission, string ticketUserId)
            {
                Request = request;
                Client = client;
                Entity = entity;
                World = world ?? string.Empty;
                X = x;
                Y = y;
                Z = z;
                Admission = admission ?? Array.Empty<byte>();
                TicketUserId = ticketUserId ?? string.Empty;
            }
        }

        public readonly struct MigrationPacket
        {
            public readonly ulong Request;
            public readonly byte Operation;
            public readonly ulong Entity;
            public readonly string TransferUuid;
            public readonly byte[] Snapshot;

            public MigrationPacket(ulong request, byte operation, ulong entity, string transferUuid, byte[] snapshot)
            {
                Request = request;
                Operation = operation;
                Entity = entity;
                TransferUuid = transferUuid ?? string.Empty;
                Snapshot = snapshot ?? Array.Empty<byte>();
            }
        }

        public readonly struct StateStoreRequestPacket
        {
            public readonly ulong OpId;
            public readonly byte Action;
            public readonly string Key;
            public readonly byte[] Value;
            public readonly bool HasExpected;
            public readonly byte[] Expected;
            public readonly long TtlMs;

            public StateStoreRequestPacket(ulong opId, byte action, string key, byte[] value,
                bool hasExpected, byte[] expected, long ttlMs)
            {
                OpId = opId;
                Action = action;
                Key = key ?? string.Empty;
                Value = value ?? Array.Empty<byte>();
                HasExpected = hasExpected;
                Expected = expected ?? Array.Empty<byte>();
                TtlMs = ttlMs;
            }
        }

        public readonly struct StateStoreReplyPacket
        {
            public readonly ulong OpId;
            public readonly bool Ok;
            public readonly bool Found;
            public readonly byte[] Value;
            public readonly string Error;

            public StateStoreReplyPacket(ulong opId, bool ok, bool found, byte[] value, string error)
            {
                OpId = opId;
                Ok = ok;
                Found = found;
                Value = value ?? Array.Empty<byte>();
                Error = error ?? string.Empty;
            }
        }

        public readonly struct GhostEventPacket
        {
            public readonly byte Kind;
            public readonly ulong Entity;
            public readonly ulong OwnerWorkerHash;
            public readonly byte[] Payload;

            public GhostEventPacket(byte kind, ulong entity, ulong ownerWorkerHash, byte[] payload)
            {
                Kind = kind;
                Entity = entity;
                OwnerWorkerHash = ownerWorkerHash;
                Payload = payload ?? Array.Empty<byte>();
            }
        }

        public sealed class BufferWriter : IDisposable
        {
            private byte[] buffer;
            private int position;

            public BufferWriter(int initialCapacity = 128)
            {
                buffer = ArrayPool<byte>.Shared.Rent(Math.Max(64, initialCapacity));
                position = 0;
            }

            public int Length => position;

            private void Ensure(int count)
            {
                int needed = position + count;
                if (needed <= buffer.Length) return;
                int size = Math.Max(buffer.Length * 2, needed);
                byte[] next = ArrayPool<byte>.Shared.Rent(size);
                Buffer.BlockCopy(buffer, 0, next, 0, position);
                ArrayPool<byte>.Shared.Return(buffer);
                buffer = next;
            }

            public void WriteU8(byte v) { Ensure(1); buffer[position++] = v; }
            public void WriteBool(bool v) => WriteU8(v ? (byte)1 : (byte)0);
            public void WriteU32(uint v) { Ensure(4); BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(position, 4), v); position += 4; }
            public void WriteU64(ulong v) { Ensure(8); BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(position, 8), v); position += 8; }
            public void WriteI64(long v) { Ensure(8); BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(position, 8), v); position += 8; }
            public void WriteF64(double v) => WriteI64(BitConverter.DoubleToInt64Bits(v));

            public void WriteRaw(byte[] bytes)
            {
                if (bytes == null || bytes.Length == 0) return;
                Ensure(bytes.Length);
                Buffer.BlockCopy(bytes, 0, buffer, position, bytes.Length);
                position += bytes.Length;
            }

            public void WriteBytes(byte[] bytes)
            {
                int len = bytes == null ? 0 : bytes.Length;
                if (len > MaxFrameBody) throw new InvalidDataException("Binary IPC byte array exceeds frame limit.");
                WriteU32((uint)len);
                if (len > 0) WriteRaw(bytes);
            }

            public void WriteString(string text)
            {
                if (string.IsNullOrEmpty(text)) { WriteU32(0); return; }
                int byteCount = Utf8.GetByteCount(text);
                if (byteCount > MaxFrameBody) throw new InvalidDataException("Binary IPC string exceeds frame limit.");
                WriteU32((uint)byteCount);
                Ensure(byteCount);
                Utf8.GetBytes(text, 0, text.Length, buffer, position);
                position += byteCount;
            }

            public byte[] ToArray()
            {
                if (position == 0) return Array.Empty<byte>();
                var result = new byte[position];
                Buffer.BlockCopy(buffer, 0, result, 0, position);
                return result;
            }

            public byte[] ToFramedPacket(byte opcode)
            {
                int bodyLength = 1 + position;
                if (bodyLength > MaxFrameBody) throw new InvalidDataException("Binary IPC frame exceeds 1 MiB.");
                var framed = new byte[HeaderSize + bodyLength];
                framed[0] = Magic;
                BinaryPrimitives.WriteUInt32LittleEndian(framed.AsSpan(1, 4), (uint)bodyLength);
                framed[5] = opcode;
                if (position > 0) Buffer.BlockCopy(buffer, 0, framed, 6, position);
                return framed;
            }

            public void Dispose()
            {
                var rented = buffer;
                if (rented == null) return;
                buffer = null;
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        public struct BufferReader
        {
            private readonly byte[] data;
            private int position;

            public BufferReader(byte[] data)
            {
                this.data = data ?? Array.Empty<byte>();
                position = 0;
            }

            public int Remaining => data.Length - position;

            private void Require(int count)
            {
                if (count < 0 || count > Remaining)
                    throw new InvalidDataException("Truncated Unity binary IPC frame.");
            }

            public byte ReadU8() { Require(1); return data[position++]; }
            public bool ReadBool() => ReadU8() != 0;
            public uint ReadU32() { Require(4); uint v = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position, 4)); position += 4; return v; }
            public ulong ReadU64() { Require(8); ulong v = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(position, 8)); position += 8; return v; }
            public long ReadI64() { Require(8); long v = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(position, 8)); position += 8; return v; }
            public double ReadF64() => BitConverter.Int64BitsToDouble(ReadI64());

            public byte[] ReadBytes(int limit = MaxFrameBody)
            {
                uint rawLen = ReadU32();
                if (rawLen > (uint)limit) throw new InvalidDataException("Unity binary IPC payload exceeds limit.");
                int len = (int)rawLen;
                Require(len);
                if (len == 0) return Array.Empty<byte>();
                var copy = new byte[len];
                Buffer.BlockCopy(data, position, copy, 0, len);
                position += len;
                return copy;
            }

            public string ReadString(int limit = MaxFrameBody)
            {
                uint rawLen = ReadU32();
                if (rawLen > (uint)limit) throw new InvalidDataException("Unity binary IPC string exceeds limit.");
                int len = (int)rawLen;
                Require(len);
                if (len == 0) return string.Empty;
                string value = Utf8.GetString(data, position, len);
                position += len;
                return value;
            }
        }

        public static byte[] BuildFrame(byte opcode, byte[] payload)
        {
            int payloadLength = payload == null ? 0 : payload.Length;
            int bodyLength = 1 + payloadLength;
            if (bodyLength > MaxFrameBody) throw new InvalidDataException("AtlasNet shard frame exceeds 1 MiB.");
            var framed = new byte[HeaderSize + bodyLength];
            framed[0] = Magic;
            BinaryPrimitives.WriteUInt32LittleEndian(framed.AsSpan(1, 4), (uint)bodyLength);
            framed[5] = opcode;
            if (payloadLength > 0) Buffer.BlockCopy(payload, 0, framed, 6, payloadLength);
            return framed;
        }

        public static byte[] EncodeReady(bool hasInterest, double interestRadius, double exitPadding, bool hasGhostHalo, double ghostHaloRadius)
        {
            using var w = new BufferWriter(32);
            w.WriteU8(ProtocolVersion);
            byte flags = 0;
            if (hasInterest) flags |= 0x01;
            if (hasGhostHalo) flags |= 0x02;
            w.WriteU8(flags);
            w.WriteF64(interestRadius);
            w.WriteF64(exitPadding);
            w.WriteF64(ghostHaloRadius);
            return w.ToArray();
        }

        public static ReadyPacket DecodeReady(byte[] payload)
        {
            var r = new BufferReader(payload);
            byte version = r.ReadU8();
            byte flags = r.ReadU8();
            double interestRadius = r.ReadF64();
            double exitPadding = r.ReadF64();
            double ghostHaloRadius = r.ReadF64();
            return new ReadyPacket(version, (flags & 0x01) != 0, (flags & 0x02) != 0, interestRadius, exitPadding, ghostHaloRadius);
        }

        public static byte[] EncodeReply(ulong request, bool ok, byte[] snapshot = null)
        {
            using var w = new BufferWriter(16 + (snapshot == null ? 0 : snapshot.Length));
            w.WriteU64(request);
            w.WriteBool(ok);
            w.WriteBytes(snapshot);
            return w.ToArray();
        }

        public static (ulong Request, bool Ok, byte[] Snapshot) DecodeReply(byte[] payload)
        {
            var r = new BufferReader(payload);
            return (r.ReadU64(), r.ReadBool(), r.ReadBytes());
        }

        public static byte[] EncodeTransform(ulong entity, Vector3 unityPosition)
        {
            // AtlasNet 2D uses XY; Unity plays on XZ.
            using var w = new BufferWriter(32);
            w.WriteU64(entity);
            w.WriteF64(unityPosition.x);
            w.WriteF64(unityPosition.z);
            w.WriteF64(unityPosition.y);
            return w.ToArray();
        }

        public static (ulong Entity, Vector3 UnityPosition) DecodeTransform(byte[] payload)
        {
            var r = new BufferReader(payload);
            ulong entity = r.ReadU64();
            double ax = r.ReadF64();
            double ay = r.ReadF64();
            double az = r.ReadF64();
            return (entity, new Vector3((float)ax, (float)az, (float)ay));
        }

        public static byte[] EncodeSignal(ulong entity, uint signal, ulong recipient, ulong sequence,
            bool transientRpc, bool hasSpatial, Vector3 unityCenter, double spatialRadius, byte[] payload)
        {
            using var w = new BufferWriter(64 + (payload == null ? 0 : payload.Length));
            w.WriteU64(entity);
            w.WriteU32(signal);
            w.WriteU64(recipient);
            w.WriteU64(sequence);
            byte flags = 0;
            if (transientRpc) flags |= 0x01;
            if (hasSpatial) flags |= 0x02;
            w.WriteU8(flags);
            if (hasSpatial)
            {
                w.WriteF64(unityCenter.x);
                w.WriteF64(unityCenter.z);
                w.WriteF64(unityCenter.y);
                w.WriteF64(spatialRadius);
            }
            w.WriteBytes(payload);
            return w.ToArray();
        }

        public static byte[] EncodeRegister(ulong registration, Vector3 unityPosition)
        {
            using var w = new BufferWriter(32);
            w.WriteU64(registration);
            w.WriteF64(unityPosition.x);
            w.WriteF64(unityPosition.z);
            w.WriteF64(unityPosition.y);
            return w.ToArray();
        }

        public static byte[] EncodeRegionSignal(byte[] payload)
        {
            using var w = new BufferWriter(8 + (payload == null ? 0 : payload.Length));
            w.WriteBytes(payload);
            return w.ToArray();
        }

        public static byte[] EncodeScalePoseBatch(Vector3 unityCenter, double radius, byte[] payload)
        {
            using var w = new BufferWriter(40 + (payload == null ? 0 : payload.Length));
            w.WriteF64(unityCenter.x);
            w.WriteF64(unityCenter.z);
            w.WriteF64(unityCenter.y);
            w.WriteF64(radius);
            w.WriteBytes(payload);
            return w.ToArray();
        }

        public static byte[] EncodeAuthorityInteraction(ulong entity, ulong target, byte behaviour, uint method, byte[] payload)
        {
            using var w = new BufferWriter(28 + (payload == null ? 0 : payload.Length));
            w.WriteU64(entity);
            w.WriteU64(target);
            w.WriteU8(behaviour);
            w.WriteU32(method);
            w.WriteBytes(payload);
            return w.ToArray();
        }

        public static byte[] EncodeStateStoreRequest(ulong opId, byte action, string key, byte[] value,
            bool hasExpected, byte[] expected, long ttlMs)
        {
            using var w = new BufferWriter(32 + (key?.Length ?? 0) + (value?.Length ?? 0) + (expected?.Length ?? 0));
            w.WriteU64(opId);
            w.WriteU8(action);
            w.WriteString(key);
            w.WriteBytes(value);
            w.WriteBool(hasExpected);
            w.WriteBytes(expected);
            w.WriteI64(ttlMs);
            return w.ToArray();
        }

        public static StateStoreRequestPacket DecodeStateStoreRequest(byte[] payload)
        {
            var r = new BufferReader(payload);
            ulong opId = r.ReadU64();
            byte action = r.ReadU8();
            string key = r.ReadString();
            byte[] value = r.ReadBytes();
            bool hasExpected = r.ReadBool();
            byte[] expected = r.ReadBytes();
            long ttlMs = r.ReadI64();
            return new StateStoreRequestPacket(opId, action, key, value, hasExpected, expected, ttlMs);
        }

        public static byte[] EncodeStateStoreReply(ulong opId, bool ok, bool found, byte[] value, string error)
        {
            using var w = new BufferWriter(24 + (value?.Length ?? 0) + (error?.Length ?? 0));
            w.WriteU64(opId);
            w.WriteBool(ok);
            w.WriteBool(found);
            w.WriteBytes(value);
            w.WriteString(error);
            return w.ToArray();
        }

        public static StateStoreReplyPacket DecodeStateStoreReply(byte[] payload)
        {
            var r = new BufferReader(payload);
            return new StateStoreReplyPacket(r.ReadU64(), r.ReadBool(), r.ReadBool(), r.ReadBytes(), r.ReadString());
        }

        public static byte[] EncodeGhostPublish(ulong entity, byte kind, byte[] payload)
        {
            using var w = new BufferWriter(16 + (payload == null ? 0 : payload.Length));
            w.WriteU64(entity);
            w.WriteU8(kind);
            w.WriteBytes(payload);
            return w.ToArray();
        }

        public static byte[] EncodeGhostEvent(byte kind, ulong entity, ulong ownerWorkerHash, byte[] payload)
        {
            using var w = new BufferWriter(24 + (payload == null ? 0 : payload.Length));
            w.WriteU8(kind);
            w.WriteU64(entity);
            w.WriteU64(ownerWorkerHash);
            w.WriteBytes(payload);
            return w.ToArray();
        }

        public static GhostEventPacket DecodeGhostEvent(byte[] payload)
        {
            var r = new BufferReader(payload);
            return new GhostEventPacket(r.ReadU8(), r.ReadU64(), r.ReadU64(), r.ReadBytes());
        }

        public static byte[] EncodeSpawn(ulong request, ulong client, ulong entity, string world,
            double x, double y, double z, byte[] admission, string ticketUserId)
        {
            using var w = new BufferWriter(64 + (world?.Length ?? 0) + (admission?.Length ?? 0) + (ticketUserId?.Length ?? 0));
            w.WriteU64(request);
            w.WriteU64(client);
            w.WriteU64(entity);
            w.WriteString(world);
            w.WriteF64(x);
            w.WriteF64(y);
            w.WriteF64(z);
            w.WriteBytes(admission);
            w.WriteString(ticketUserId);
            return w.ToArray();
        }

        public static SpawnPacket DecodeSpawn(byte[] payload)
        {
            var r = new BufferReader(payload);
            return new SpawnPacket(r.ReadU64(), r.ReadU64(), r.ReadU64(), r.ReadString(),
                r.ReadF64(), r.ReadF64(), r.ReadF64(), r.ReadBytes(), r.ReadString());
        }

        public static byte[] EncodeCommands(IReadOnlyList<CommandItem> items)
        {
            using var w = new BufferWriter(64);
            int count = items == null ? 0 : items.Count;
            w.WriteU32((uint)count);
            for (int i = 0; i < count; i++)
            {
                var item = items[i];
                w.WriteU64(item.Entity);
                w.WriteU64(item.Sequence);
                w.WriteU8(item.Delivery);
                w.WriteU8(item.Ordering);
                w.WriteU8(item.Batching);
                w.WriteU32(item.Stream);
                w.WriteBytes(item.Payload);
            }
            return w.ToArray();
        }

        public static List<CommandItem> DecodeCommands(byte[] payload)
        {
            var r = new BufferReader(payload);
            uint count = r.ReadU32();
            if (count > 65536) throw new InvalidDataException("Excessive command batch count.");
            var list = new List<CommandItem>((int)count);
            for (uint i = 0; i < count; i++)
                list.Add(new CommandItem(r.ReadU64(), r.ReadU64(), r.ReadU8(), r.ReadU8(), r.ReadU8(), r.ReadU32(), r.ReadBytes()));
            return list;
        }

        public static (ulong Request, ulong Entity) DecodeDespawn(byte[] payload)
        {
            var r = new BufferReader(payload);
            return (r.ReadU64(), r.ReadU64());
        }

        public static ulong DecodeShutdown(byte[] payload)
        {
            var r = new BufferReader(payload);
            return r.ReadU64();
        }

        public static (bool OwnsOrigin, JToken Shape) DecodeRegion(byte[] payload)
        {
            var r = new BufferReader(payload);
            bool ownsOrigin = r.ReadBool();
            bool hasShape = r.ReadBool();
            if (!hasShape) return (ownsOrigin, JValue.CreateNull());

            long id = r.ReadI64();
            ulong generation = r.ReadU64();
            byte dimension = r.ReadU8();
            var min = new JArray(NullableDouble(r.ReadF64()), NullableDouble(r.ReadF64()), NullableDouble(r.ReadF64()));
            var max = new JArray(NullableDouble(r.ReadF64()), NullableDouble(r.ReadF64()), NullableDouble(r.ReadF64()));
            uint planeCount = r.ReadU32();
            if (planeCount > 4096) throw new InvalidDataException("Excessive region plane count.");
            var planes = new JArray();
            for (uint i = 0; i < planeCount; i++)
            {
                var normal = new JArray(r.ReadF64(), r.ReadF64(), r.ReadF64());
                double offset = r.ReadF64();
                bool exclusive = r.ReadBool();
                planes.Add(new JObject
                {
                    ["normal"] = normal,
                    ["offset"] = offset,
                    ["exclusive"] = exclusive
                });
            }
            var shape = new JObject
            {
                ["id"] = id,
                ["generation"] = generation,
                ["dimension"] = dimension,
                ["min"] = min,
                ["max"] = max,
                ["planes"] = planes
            };
            return (ownsOrigin, shape);
        }

        public static (bool OwnsOrigin, string ShapeJson) DecodeRegionJson(byte[] payload)
        {
            var (ownsOrigin, shape) = DecodeRegion(payload);
            return (ownsOrigin, shape == null || shape.Type == JTokenType.Null ? null : shape.ToString(Newtonsoft.Json.Formatting.None));
        }

        private static JToken NullableDouble(double value) =>
            double.IsFinite(value) ? new JValue(value) : JValue.CreateNull();

        public static (ulong Entity, byte Behaviour, uint Method, byte[] Payload) DecodeServerAuthorityInteraction(byte[] payload)
        {
            var r = new BufferReader(payload);
            return (r.ReadU64(), r.ReadU8(), r.ReadU32(), r.ReadBytes());
        }

        public static (ulong Registration, ulong Entity, string Error) DecodeRegistrationReply(byte[] payload)
        {
            var r = new BufferReader(payload);
            return (r.ReadU64(), r.ReadU64(), r.ReadString());
        }

        public static byte[] EncodeMigration(ulong request, byte operation, ulong entity, string transferUuid, byte[] snapshot)
        {
            using var w = new BufferWriter(32 + (transferUuid?.Length ?? 0) + (snapshot?.Length ?? 0));
            w.WriteU64(request);
            w.WriteU8(operation);
            w.WriteU64(entity);
            w.WriteString(transferUuid);
            w.WriteBytes(snapshot);
            return w.ToArray();
        }

        public static MigrationPacket DecodeMigration(byte[] payload)
        {
            var r = new BufferReader(payload);
            return new MigrationPacket(r.ReadU64(), r.ReadU8(), r.ReadU64(), r.ReadString(), r.ReadBytes());
        }
    }
}
