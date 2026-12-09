using System;
using System.Buffers.Binary;

namespace AtlasNet.Native
{
    /// <summary>Wire-format helpers for lightweight native clients that consume replication without Unity replicas.</summary>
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
            const int frameSize = 1 + 3 * sizeof(float) + 4 * sizeof(float);
            if (payload.Length < frameSize || (payload[0] & ~7) != 0) return false;
            int size = frameSize + ((payload[0] & 4) != 0 ? 3 * sizeof(float) : 0);
            if (payload.Length < size) return false;
            tick = ReadOptionalTick(payload.Slice(size));
            return true;
        }

        private static uint? ReadOptionalTick(ReadOnlySpan<byte> trailer) =>
            trailer.Length >= sizeof(uint) ? BinaryPrimitives.ReadUInt32LittleEndian(trailer) : (uint?)null;
    }
}
