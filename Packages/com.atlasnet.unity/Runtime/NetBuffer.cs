using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using UnityEngine;

namespace AtlasNet
{
    public sealed class NetWriter : IDisposable
    {
        private const int DefaultCapacity = 256;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, false);

        private byte[] buffer;
        private int position;
        private bool disposed;

        public NetWriter() : this(DefaultCapacity) { }

        public NetWriter(int initialCapacity)
        {
            buffer = ArrayPool<byte>.Shared.Rent(initialCapacity > 0 ? initialCapacity : DefaultCapacity);
            position = 0;
        }

        private void EnsureCapacity(int additionalBytes)
        {
            if (disposed) throw new ObjectDisposedException(nameof(NetWriter));
            int required = checked(position + additionalBytes);
            if (required <= buffer.Length) return;
            int nextSize = buffer.Length * 2;
            if (nextSize < required) nextSize = required;
            byte[] next = ArrayPool<byte>.Shared.Rent(nextSize);
            Buffer.BlockCopy(buffer, 0, next, 0, position);
            ArrayPool<byte>.Shared.Return(buffer);
            buffer = next;
        }

        private void Write7BitEncodedInt(int value)
        {
            uint v = (uint)value;
            while (v >= 0x80u)
            {
                EnsureCapacity(1);
                buffer[position++] = (byte)(v | 0x80u);
                v >>= 7;
            }
            EnsureCapacity(1);
            buffer[position++] = (byte)v;
        }

        public void Write(byte value)
        {
            EnsureCapacity(1);
            buffer[position++] = value;
        }

        public void Write(sbyte value)
        {
            EnsureCapacity(1);
            buffer[position++] = unchecked((byte)value);
        }

        public void Write(bool value)
        {
            EnsureCapacity(1);
            buffer[position++] = value ? (byte)1 : (byte)0;
        }

        public void Write(short value)
        {
            EnsureCapacity(2);
            BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(position, 2), value);
            position += 2;
        }

        public void Write(ushort value)
        {
            EnsureCapacity(2);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(position, 2), value);
            position += 2;
        }

        public void Write(int value)
        {
            EnsureCapacity(4);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(position, 4), value);
            position += 4;
        }

        public void Write(uint value)
        {
            EnsureCapacity(4);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(position, 4), value);
            position += 4;
        }

        public void Write(long value)
        {
            EnsureCapacity(8);
            BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(position, 8), value);
            position += 8;
        }

        public void Write(ulong value)
        {
            EnsureCapacity(8);
            BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(position, 8), value);
            position += 8;
        }

        public void Write(float value) => Write(BitConverter.SingleToInt32Bits(value));
        public void Write(double value) => Write(BitConverter.DoubleToInt64Bits(value));

        public void Write(char value)
        {
            Span<char> chars = stackalloc char[1];
            chars[0] = value;
            int byteCount = Utf8.GetByteCount(chars);
            EnsureCapacity(byteCount);
            position += Utf8.GetBytes(chars, buffer.AsSpan(position, byteCount));
        }

        public void Write(string value)
        {
            if (value == null) value = string.Empty;
            int byteCount = Utf8.GetByteCount(value);
            Write7BitEncodedInt(byteCount);
            if (byteCount == 0) return;
            EnsureCapacity(byteCount);
            position += Utf8.GetBytes(value.AsSpan(), buffer.AsSpan(position, byteCount));
        }

        public void Write(EntityId value) => Write(value.Value);
        public void Write(SessionId value) => Write(value.Value);
        public void Write(NetworkObjectReference value) => Write(value.EntityId.Value);

        public void Write(NetworkBehaviourReference value)
        {
            Write(value.EntityId.Value);
            Write(value.BehaviourIndex);
        }

        public void Write(Vector2 value)
        {
            EnsureCapacity(8);
            var span = buffer.AsSpan(position, 8);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), BitConverter.SingleToInt32Bits(value.x));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), BitConverter.SingleToInt32Bits(value.y));
            position += 8;
        }

        public void Write(Vector3 value)
        {
            EnsureCapacity(12);
            var span = buffer.AsSpan(position, 12);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), BitConverter.SingleToInt32Bits(value.x));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), BitConverter.SingleToInt32Bits(value.y));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), BitConverter.SingleToInt32Bits(value.z));
            position += 12;
        }

        public void Write(Vector4 value)
        {
            EnsureCapacity(16);
            var span = buffer.AsSpan(position, 16);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), BitConverter.SingleToInt32Bits(value.x));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), BitConverter.SingleToInt32Bits(value.y));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), BitConverter.SingleToInt32Bits(value.z));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(12, 4), BitConverter.SingleToInt32Bits(value.w));
            position += 16;
        }

        public void Write(Quaternion value)
        {
            EnsureCapacity(16);
            var span = buffer.AsSpan(position, 16);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), BitConverter.SingleToInt32Bits(value.x));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), BitConverter.SingleToInt32Bits(value.y));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), BitConverter.SingleToInt32Bits(value.z));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(12, 4), BitConverter.SingleToInt32Bits(value.w));
            position += 16;
        }

        public void Write(Color value)
        {
            EnsureCapacity(16);
            var span = buffer.AsSpan(position, 16);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), BitConverter.SingleToInt32Bits(value.r));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), BitConverter.SingleToInt32Bits(value.g));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8, 4), BitConverter.SingleToInt32Bits(value.b));
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(12, 4), BitConverter.SingleToInt32Bits(value.a));
            position += 16;
        }

        public void Write(Color32 value)
        {
            EnsureCapacity(4);
            buffer[position] = value.r;
            buffer[position + 1] = value.g;
            buffer[position + 2] = value.b;
            buffer[position + 3] = value.a;
            position += 4;
        }

        public void WriteBytes(byte[] value)
        {
            if (value == null || value.Length == 0)
            {
                Write(0);
                return;
            }
            Write(value.Length);
            EnsureCapacity(value.Length);
            Buffer.BlockCopy(value, 0, buffer, position, value.Length);
            position += value.Length;
        }

        /// <summary>Write bytes without a length prefix, for existing binary codecs.</summary>
        public void WriteRaw(byte[] value)
        {
            if (value == null || value.Length == 0) return;
            EnsureCapacity(value.Length);
            Buffer.BlockCopy(value, 0, buffer, position, value.Length);
            position += value.Length;
        }

        public int Length => position;

        public byte[] ToArray()
        {
            if (disposed) throw new ObjectDisposedException(nameof(NetWriter));
            if (position == 0) return Array.Empty<byte>();
            var result = new byte[position];
            Buffer.BlockCopy(buffer, 0, result, 0, position);
            return result;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (buffer != null)
            {
                ArrayPool<byte>.Shared.Return(buffer);
                buffer = null;
            }
        }
    }

    public sealed class NetReader : IDisposable
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, false);

        private readonly byte[] data;
        private readonly int origin;
        private readonly int length;
        private int position;

        internal ReadOnlySpan<byte> UnreadSpan => data.AsSpan(origin + position, length - position);

        internal NetReader(byte[] data, int offset, int count)
        {
            this.data = data ?? throw new ArgumentNullException(nameof(data));
            if (offset < 0 || count < 0 || offset + count > data.Length)
                throw new ArgumentOutOfRangeException(nameof(count));
            origin = offset;
            length = count;
            position = 0;
        }

        // Borrow only for the current synchronous dispatch. No receive buffer escapes.
        internal NetReader ReadSlice()
        {
            int size = ReadInt();
            if (size < 0 || size > 1024 * 1024 || size > Remaining)
                throw new InvalidDataException($"Invalid payload size {size}");
            var slice = new NetReader(data, origin + position, size);
            position += size;
            return slice;
        }

        public NetReader(byte[] data)
        {
            this.data = data ?? throw new ArgumentNullException(nameof(data));
            origin = 0;
            length = data.Length;
            position = 0;
        }

        private void EnsureRemaining(int count)
        {
            if (count < 0 || count > length - position)
                throw new EndOfStreamException("Attempted to read past the end of the message payload.");
        }

        private int Read7BitEncodedInt()
        {
            int count = 0;
            int shift = 0;
            byte b;
            do
            {
                if (shift == 35) throw new FormatException("Invalid 7-bit encoded integer.");
                b = ReadByte();
                count |= (b & 0x7F) << shift;
                shift += 7;
            } while ((b & 0x80) != 0);
            return count;
        }

        public bool HasRemaining => position < length;
        public int Length => length;
        public int Position => position;
        public int Remaining => length - position;

        public byte[] ReadRawBytes(int count)
        {
            if (count < 0 || count > Remaining) throw new InvalidDataException("Read exceeds the message payload.");
            if (count == 0) return Array.Empty<byte>();
            var result = new byte[count];
            Buffer.BlockCopy(data, origin + position, result, 0, count);
            position += count;
            return result;
        }

        public byte ReadByte()
        {
            EnsureRemaining(1);
            return data[origin + position++];
        }

        public sbyte ReadSByte() => unchecked((sbyte)ReadByte());
        public bool ReadBool() => ReadByte() != 0;

        public short ReadShort()
        {
            EnsureRemaining(2);
            short v = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(origin + position, 2));
            position += 2;
            return v;
        }

        public ushort ReadUShort()
        {
            EnsureRemaining(2);
            ushort v = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(origin + position, 2));
            position += 2;
            return v;
        }

        public int ReadInt()
        {
            EnsureRemaining(4);
            int v = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(origin + position, 4));
            position += 4;
            return v;
        }

        public uint ReadUInt()
        {
            EnsureRemaining(4);
            uint v = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(origin + position, 4));
            position += 4;
            return v;
        }

        public long ReadLong()
        {
            EnsureRemaining(8);
            long v = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(origin + position, 8));
            position += 8;
            return v;
        }

        public ulong ReadULong()
        {
            EnsureRemaining(8);
            ulong v = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(origin + position, 8));
            position += 8;
            return v;
        }

        public float ReadFloat() => BitConverter.Int32BitsToSingle(ReadInt());
        public double ReadDouble() => BitConverter.Int64BitsToDouble(ReadLong());

        public char ReadChar()
        {
            byte first = ReadByte();
            if ((first & 0x80) == 0) return (char)first;
            int extra = (first & 0xE0) == 0xC0 ? 1 : (first & 0xF0) == 0xE0 ? 2 : 3;
            EnsureRemaining(extra);
            Span<byte> utf8 = stackalloc byte[4];
            utf8[0] = first;
            for (int i = 0; i < extra; i++) utf8[i + 1] = data[origin + position++];
            Span<char> chars = stackalloc char[2];
            int decoded = Utf8.GetChars(utf8.Slice(0, extra + 1), chars);
            if (decoded == 0) throw new FormatException("Invalid UTF-8 character.");
            return chars[0];
        }

        public string ReadString()
        {
            int byteCount = Read7BitEncodedInt();
            if (byteCount < 0) throw new InvalidDataException($"Invalid string length {byteCount}");
            if (byteCount == 0) return string.Empty;
            EnsureRemaining(byteCount);
            string result = Utf8.GetString(data, origin + position, byteCount);
            position += byteCount;
            return result;
        }

        public EntityId ReadEntityId() => new EntityId(ReadULong());
        public SessionId ReadSessionId() => new SessionId(ReadULong());
        public NetworkObjectReference ReadNetworkObjectReference() => new NetworkObjectReference(new EntityId(ReadULong()));
        public NetworkBehaviourReference ReadNetworkBehaviourReference() => new NetworkBehaviourReference(new EntityId(ReadULong()), ReadByte());

        public Vector2 ReadVector2()
        {
            EnsureRemaining(8);
            var span = data.AsSpan(origin + position, 8);
            position += 8;
            return new Vector2(
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(0, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(4, 4))));
        }

        public Vector3 ReadVector3()
        {
            EnsureRemaining(12);
            var span = data.AsSpan(origin + position, 12);
            position += 12;
            return new Vector3(
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(0, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(4, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(8, 4))));
        }

        public Vector4 ReadVector4()
        {
            EnsureRemaining(16);
            var span = data.AsSpan(origin + position, 16);
            position += 16;
            return new Vector4(
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(0, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(4, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(8, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(12, 4))));
        }

        public Quaternion ReadQuaternion()
        {
            EnsureRemaining(16);
            var span = data.AsSpan(origin + position, 16);
            position += 16;
            return new Quaternion(
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(0, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(4, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(8, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(12, 4))));
        }

        public Color ReadColor()
        {
            EnsureRemaining(16);
            var span = data.AsSpan(origin + position, 16);
            position += 16;
            return new Color(
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(0, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(4, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(8, 4))),
                BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span.Slice(12, 4))));
        }

        public Color32 ReadColor32()
        {
            EnsureRemaining(4);
            var c = new Color32(data[origin + position], data[origin + position + 1], data[origin + position + 2], data[origin + position + 3]);
            position += 4;
            return c;
        }

        public byte[] ReadBytes()
        {
            int size = ReadInt();
            if (size < 0 || size > 1024 * 1024 || size > Remaining)
                throw new InvalidDataException($"Invalid payload size {size}");
            return ReadRawBytes(size);
        }

        public void Dispose() { }
    }

    // AOT-safe (no MakeGenericMethod): safe on WebGL / IL2CPP builds.
    internal static class NetValueCodec
    {
        private sealed class CodecEntry
        {
            public readonly Action<NetWriter, object> Write;
            public readonly Func<NetReader, object> Read;

            public CodecEntry(Action<NetWriter, object> write, Func<NetReader, object> read)
            {
                Write = write;
                Read = read;
            }
        }

        private static readonly ConcurrentDictionary<Type, CodecEntry> Cache = new ConcurrentDictionary<Type, CodecEntry>();

        public static bool IsSupported(Type type)
        {
            if (type == null || type.IsByRef || type.IsPointer || type.ContainsGenericParameters)
                return false;

            if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
                type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong) ||
                type == typeof(float) || type == typeof(double) || type == typeof(bool) || type == typeof(char) ||
                type == typeof(string) || type == typeof(byte[]) ||
                type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4) ||
                type == typeof(Quaternion) || type == typeof(Color) || type == typeof(Color32) ||
                type == typeof(EntityId) || type == typeof(SessionId) ||
                type == typeof(NetworkObjectReference) || type == typeof(NetworkBehaviourReference))
                return true;

            if (type.IsEnum)
                return IsSupported(Enum.GetUnderlyingType(type));

            if (typeof(INetworkSerializable).IsAssignableFrom(type))
            {
                if (type.IsValueType) return true;
                return !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null;
            }

            return false;
        }

        public static void Write(NetWriter writer, Type type, object value) => GetEntry(type).Write(writer, value);
        public static object Read(NetReader reader, Type type) => GetEntry(type).Read(reader);

        private static CodecEntry GetEntry(Type type) => Cache.GetOrAdd(type, CreateEntry);

        private static CodecEntry CreateEntry(Type type)
        {
            if (type == typeof(byte)) return new CodecEntry((w, v) => w.Write((byte)v), r => r.ReadByte());
            if (type == typeof(sbyte)) return new CodecEntry((w, v) => w.Write((sbyte)v), r => r.ReadSByte());
            if (type == typeof(short)) return new CodecEntry((w, v) => w.Write((short)v), r => r.ReadShort());
            if (type == typeof(ushort)) return new CodecEntry((w, v) => w.Write((ushort)v), r => r.ReadUShort());
            if (type == typeof(int)) return new CodecEntry((w, v) => w.Write((int)v), r => r.ReadInt());
            if (type == typeof(uint)) return new CodecEntry((w, v) => w.Write((uint)v), r => r.ReadUInt());
            if (type == typeof(long)) return new CodecEntry((w, v) => w.Write((long)v), r => r.ReadLong());
            if (type == typeof(ulong)) return new CodecEntry((w, v) => w.Write((ulong)v), r => r.ReadULong());
            if (type == typeof(float)) return new CodecEntry((w, v) => w.Write((float)v), r => r.ReadFloat());
            if (type == typeof(double)) return new CodecEntry((w, v) => w.Write((double)v), r => r.ReadDouble());
            if (type == typeof(bool)) return new CodecEntry((w, v) => w.Write((bool)v), r => r.ReadBool());
            if (type == typeof(char)) return new CodecEntry((w, v) => w.Write((char)v), r => r.ReadChar());
            if (type == typeof(string)) return new CodecEntry((w, v) => w.Write((string)v), r => r.ReadString());
            if (type == typeof(byte[])) return new CodecEntry((w, v) => w.WriteBytes((byte[])v), r => r.ReadBytes());
            if (type == typeof(Vector2)) return new CodecEntry((w, v) => w.Write((Vector2)v), r => r.ReadVector2());
            if (type == typeof(Vector3)) return new CodecEntry((w, v) => w.Write((Vector3)v), r => r.ReadVector3());
            if (type == typeof(Vector4)) return new CodecEntry((w, v) => w.Write((Vector4)v), r => r.ReadVector4());
            if (type == typeof(Quaternion)) return new CodecEntry((w, v) => w.Write((Quaternion)v), r => r.ReadQuaternion());
            if (type == typeof(Color)) return new CodecEntry((w, v) => w.Write((Color)v), r => r.ReadColor());
            if (type == typeof(Color32)) return new CodecEntry((w, v) => w.Write((Color32)v), r => r.ReadColor32());
            if (type == typeof(EntityId)) return new CodecEntry((w, v) => w.Write((EntityId)v), r => r.ReadEntityId());
            if (type == typeof(SessionId)) return new CodecEntry((w, v) => w.Write((SessionId)v), r => r.ReadSessionId());
            if (type == typeof(NetworkObjectReference)) return new CodecEntry((w, v) => w.Write((NetworkObjectReference)v), r => r.ReadNetworkObjectReference());
            if (type == typeof(NetworkBehaviourReference)) return new CodecEntry((w, v) => w.Write((NetworkBehaviourReference)v), r => r.ReadNetworkBehaviourReference());

            if (type.IsEnum)
            {
                var underlying = Enum.GetUnderlyingType(type);
                var underlyingEntry = GetEntry(underlying);
                return new CodecEntry(
                    (w, v) => underlyingEntry.Write(w, Convert.ChangeType(v, underlying)),
                    r => Enum.ToObject(type, underlyingEntry.Read(r)));
            }

            if (typeof(INetworkSerializable).IsAssignableFrom(type) &&
                (type.IsValueType || (!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null)))
            {
                return new CodecEntry(
                    (w, v) =>
                    {
                        var serializable = (INetworkSerializable)(v != null ? v : Activator.CreateInstance(type));
                        serializable.NetworkSerialize(new NetBufferSerializer(w));
                    },
                    r =>
                    {
                        var serializable = (INetworkSerializable)Activator.CreateInstance(type);
                        serializable.NetworkSerialize(new NetBufferSerializer(r));
                        return serializable;
                    });
            }

            throw new NotSupportedException($"Network serialization type {type.Name} is not supported");
        }
    }

    internal static class NetValueCodec<T>
    {
        private static readonly Action<NetWriter, T> writer;
        private static readonly Func<NetReader, T> reader;

        static NetValueCodec()
        {
            Create(out writer, out reader);
        }

        public static void Write(NetWriter target, T value)
        {
            if (writer == null)
                throw new NotSupportedException($"NetworkVariable<{typeof(T).Name}> is not supported");
            writer(target, value);
        }

        public static T Read(NetReader source)
        {
            if (reader == null)
                throw new NotSupportedException($"NetworkVariable<{typeof(T).Name}> is not supported");
            return reader(source);
        }

        private static void Create(out Action<NetWriter, T> writeFn, out Func<NetReader, T> readFn)
        {
            var type = typeof(T);
            if (TryBindDirect<byte>(type, (w, v) => w.Write(v), r => r.ReadByte(), out writeFn, out readFn)) return;
            if (TryBindDirect<sbyte>(type, (w, v) => w.Write(v), r => r.ReadSByte(), out writeFn, out readFn)) return;
            if (TryBindDirect<short>(type, (w, v) => w.Write(v), r => r.ReadShort(), out writeFn, out readFn)) return;
            if (TryBindDirect<ushort>(type, (w, v) => w.Write(v), r => r.ReadUShort(), out writeFn, out readFn)) return;
            if (TryBindDirect<int>(type, (w, v) => w.Write(v), r => r.ReadInt(), out writeFn, out readFn)) return;
            if (TryBindDirect<uint>(type, (w, v) => w.Write(v), r => r.ReadUInt(), out writeFn, out readFn)) return;
            if (TryBindDirect<long>(type, (w, v) => w.Write(v), r => r.ReadLong(), out writeFn, out readFn)) return;
            if (TryBindDirect<ulong>(type, (w, v) => w.Write(v), r => r.ReadULong(), out writeFn, out readFn)) return;
            if (TryBindDirect<float>(type, (w, v) => w.Write(v), r => r.ReadFloat(), out writeFn, out readFn)) return;
            if (TryBindDirect<double>(type, (w, v) => w.Write(v), r => r.ReadDouble(), out writeFn, out readFn)) return;
            if (TryBindDirect<bool>(type, (w, v) => w.Write(v), r => r.ReadBool(), out writeFn, out readFn)) return;
            if (TryBindDirect<char>(type, (w, v) => w.Write(v), r => r.ReadChar(), out writeFn, out readFn)) return;
            if (TryBindDirect<string>(type, (w, v) => w.Write(v), r => r.ReadString(), out writeFn, out readFn)) return;
            if (TryBindDirect<byte[]>(type, (w, v) => w.WriteBytes(v), r => r.ReadBytes(), out writeFn, out readFn)) return;
            if (TryBindDirect<Vector2>(type, (w, v) => w.Write(v), r => r.ReadVector2(), out writeFn, out readFn)) return;
            if (TryBindDirect<Vector3>(type, (w, v) => w.Write(v), r => r.ReadVector3(), out writeFn, out readFn)) return;
            if (TryBindDirect<Vector4>(type, (w, v) => w.Write(v), r => r.ReadVector4(), out writeFn, out readFn)) return;
            if (TryBindDirect<Quaternion>(type, (w, v) => w.Write(v), r => r.ReadQuaternion(), out writeFn, out readFn)) return;
            if (TryBindDirect<Color>(type, (w, v) => w.Write(v), r => r.ReadColor(), out writeFn, out readFn)) return;
            if (TryBindDirect<Color32>(type, (w, v) => w.Write(v), r => r.ReadColor32(), out writeFn, out readFn)) return;
            if (TryBindDirect<EntityId>(type, (w, v) => w.Write(v), r => r.ReadEntityId(), out writeFn, out readFn)) return;
            if (TryBindDirect<SessionId>(type, (w, v) => w.Write(v), r => r.ReadSessionId(), out writeFn, out readFn)) return;
            if (TryBindDirect<NetworkObjectReference>(type, (w, v) => w.Write(v), r => r.ReadNetworkObjectReference(), out writeFn, out readFn)) return;
            if (TryBindDirect<NetworkBehaviourReference>(type, (w, v) => w.Write(v), r => r.ReadNetworkBehaviourReference(), out writeFn, out readFn)) return;

            if (type.IsEnum)
            {
                var underlying = Enum.GetUnderlyingType(type);
                writeFn = (w, v) => NetValueCodec.Write(w, underlying, Convert.ChangeType(v, underlying));
                readFn = r => (T)Enum.ToObject(type, NetValueCodec.Read(r, underlying));
                return;
            }

            if (typeof(INetworkSerializable).IsAssignableFrom(type) &&
                (type.IsValueType || (!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null)))
            {
                // Avoid MakeGenericMethod for WebGL / IL2CPP AOT safety.
                writeFn = (w, v) =>
                {
                    var serializable = (INetworkSerializable)(v != null ? (object)v : Activator.CreateInstance(type));
                    serializable.NetworkSerialize(new NetBufferSerializer(w));
                };
                readFn = r =>
                {
                    var serializable = (INetworkSerializable)Activator.CreateInstance(type);
                    serializable.NetworkSerialize(new NetBufferSerializer(r));
                    return (T)serializable;
                };
                return;
            }

            writeFn = null;
            readFn = null;
        }

        private static bool TryBindDirect<TCandidate>(
            Type targetType,
            Action<NetWriter, TCandidate> candidateWrite,
            Func<NetReader, TCandidate> candidateRead,
            out Action<NetWriter, T> writeFn,
            out Func<NetReader, T> readFn)
        {
            if (targetType == typeof(TCandidate))
            {
                writeFn = (Action<NetWriter, T>)(object)candidateWrite;
                readFn = (Func<NetReader, T>)(object)candidateRead;
                return true;
            }
            writeFn = null;
            readFn = null;
            return false;
        }
    }
}
