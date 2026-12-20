using System;
using System.Buffers.Binary;
using System.ComponentModel;

namespace AtlasNet.Native
{
    /// <summary>Wire-format helpers for lightweight native clients that consume replication without Unity replicas.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static class NativeReplicationSamples
    {
        public static bool IsNewer(uint tick, uint previous, bool allowSameTick = false)
        {
            int difference = unchecked((int)(tick - previous));
            return difference > 0 || (allowSameTick && difference == 0);
        }

        /// <summary>Reads the optional sample tick after a length-prefixed snapshot payload.</summary>
        public static bool TryReadSnapshotTick(ReadOnlySpan<byte> payload, out uint? tick)
        {
            tick = null;
            if (payload.Length < sizeof(int)) return false;
            int size = BinaryPrimitives.ReadInt32LittleEndian(payload);
            if (size < 0 || size > 1024 * 1024 || size > payload.Length - sizeof(int)) return false;
            tick = ReadOptionalTick(payload.Slice(sizeof(int) + size));
            return true;
        }

        /// <summary>Reads the optional sample tick from a transform starting at its channel mask.</summary>
        public static bool TryReadTransformTick(ReadOnlySpan<byte> payload, out uint? tick)
        {
            tick = null;
            if (payload.IsEmpty || (payload[0] & 128) != 0 || (payload[0] & 7) == 0) return false;
            byte flags = payload[0];
            bool compact = (flags & 16) != 0;
            int vectorSize = (flags & 32) != 0 ? 6 : 12;
            int rotationSize = (flags & 64) != 0 ? 8 : 16;
            int size = 1 + (!compact || (flags & 1) != 0 ? vectorSize : 0)
                + (!compact || (flags & 2) != 0 ? rotationSize : 0)
                + ((flags & 4) != 0 ? vectorSize : 0);
            if (payload.Length < size) return false;
            tick = ReadOptionalTick(payload.Slice(size));
            return true;
        }

        private static uint? ReadOptionalTick(ReadOnlySpan<byte> trailer) =>
            trailer.Length >= sizeof(uint) ? BinaryPrimitives.ReadUInt32LittleEndian(trailer) : (uint?)null;
    }
}
