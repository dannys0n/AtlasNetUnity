using System.Collections.Generic;
using UnityEngine;

namespace AtlasNet
{
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkManager))]
    [AddComponentMenu("AtlasNet/Network Simulator")]
    public sealed class NetworkSimulator : MonoBehaviour
    {
        [SerializeField, Range(0, 2000)] private int delayMs = 100;
        [SerializeField, Range(0, 500)] private int jitterMs;
        [SerializeField, Range(0, 100), Tooltip("Only separate transform updates may be dropped. Lifecycle and teleports are preserved.")]
        private int transformLossPercent;
        private readonly Queue<(double time, byte[] packet)> packets = new();
        private readonly System.Random random = new();
        public int Pending => packets.Count;

        internal bool Enqueue(double now, byte[] packet, int offset, int length, bool canDrop)
        {
            if (!isActiveAndEnabled) return false;
            if (canDrop && transformLossPercent > 0 && random.Next(100) < transformLossPercent) return true;
            if (packets.Count == 0 && delayMs == 0 && jitterMs == 0) return false;
            if (packets.Count >= 4096) throw new System.InvalidOperationException("Network Simulator queue limit reached. Reduce simulated latency.");
            if (offset != 0 || length != packet.Length)
            {
                var copy = new byte[length];
                System.Buffer.BlockCopy(packet, offset, copy, 0, length);
                packet = copy;
            }
            packets.Enqueue((now + (delayMs + random.Next(-jitterMs, jitterMs + 1)) * .001, packet));
            return true;
        }

        internal bool TryReceive(double now, out byte[] packet)
        {
            packet = null;
            if (packets.Count == 0 || (isActiveAndEnabled && packets.Peek().time > now)) return false;
            packet = packets.Dequeue().packet;
            return true;
        }

        internal void Clear() => packets.Clear();
    }
}
