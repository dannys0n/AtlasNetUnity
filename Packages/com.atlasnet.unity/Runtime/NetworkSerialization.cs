using System;
using UnityEngine;

namespace AtlasNet
{
    /// <summary>Implement on structs or classes to serialize custom types in NetworkVariable, NetworkList, and [Rpc].</summary>
    public interface INetworkSerializable
    {
        void NetworkSerialize(NetBufferSerializer serializer);
    }

    /// <summary>Two-way serializer wrapping a NetWriter or NetReader, matching NGO's BufferSerializer pattern.</summary>
    public readonly struct NetBufferSerializer
    {
        public struct ForEnums { }
        public struct ForNetworkSerializable { }

        private readonly NetWriter writer;
        private readonly NetReader reader;

        public bool IsWriter => writer != null;
        public bool IsReader => reader != null;

        public NetBufferSerializer(NetWriter writer)
        {
            this.writer = writer ?? throw new ArgumentNullException(nameof(writer));
            reader = null;
        }

        public NetBufferSerializer(NetReader reader)
        {
            this.reader = reader ?? throw new ArgumentNullException(nameof(reader));
            writer = null;
        }

        public NetWriter GetWriter()
        {
            if (writer == null) throw new InvalidOperationException("Serializer is in read mode.");
            return writer;
        }

        public NetReader GetReader()
        {
            if (reader == null) throw new InvalidOperationException("Serializer is in write mode.");
            return reader;
        }

        public void SerializeValue(ref byte value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadByte();
        }

        public void SerializeValue(ref sbyte value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadSByte();
        }

        public void SerializeValue(ref short value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadShort();
        }

        public void SerializeValue(ref ushort value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadUShort();
        }

        public void SerializeValue(ref int value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadInt();
        }

        public void SerializeValue(ref uint value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadUInt();
        }

        public void SerializeValue(ref long value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadLong();
        }

        public void SerializeValue(ref ulong value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadULong();
        }

        public void SerializeValue(ref float value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadFloat();
        }

        public void SerializeValue(ref double value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadDouble();
        }

        public void SerializeValue(ref bool value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadBool();
        }

        public void SerializeValue(ref char value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadChar();
        }

        public void SerializeValue(ref string value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadString();
        }

        public void SerializeValue(ref byte[] value)
        {
            if (writer != null) writer.WriteBytes(value);
            else value = reader.ReadBytes();
        }

        public void SerializeValue(ref Vector2 value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadVector2();
        }

        public void SerializeValue(ref Vector3 value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadVector3();
        }

        public void SerializeValue(ref Vector4 value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadVector4();
        }

        public void SerializeValue(ref Quaternion value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadQuaternion();
        }

        public void SerializeValue(ref Color value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadColor();
        }

        public void SerializeValue(ref Color32 value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadColor32();
        }

        public void SerializeValue(ref EntityId value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadEntityId();
        }

        public void SerializeValue(ref SessionId value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadSessionId();
        }

        public void SerializeValue(ref NetworkObjectReference value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadNetworkObjectReference();
        }

        public void SerializeValue(ref NetworkBehaviourReference value)
        {
            if (writer != null) writer.Write(value);
            else value = reader.ReadNetworkBehaviourReference();
        }

        public void SerializeValue<T>(ref T value, ForEnums unused = default) where T : unmanaged, Enum
        {
            if (writer != null) NetValueCodec<T>.Write(writer, value);
            else value = NetValueCodec<T>.Read(reader);
        }

        public void SerializeValue<T>(ref T value, ForNetworkSerializable unused = default) where T : struct, INetworkSerializable
        {
            value.NetworkSerialize(this);
        }
    }
}
