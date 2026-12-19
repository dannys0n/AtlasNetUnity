#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

public partial class NativeShardBackend
{
    private sealed partial class ClientConnection
    {
        private const int MaxPayloadSize = 16 * 1024 * 1024;
        private readonly byte[] header = new byte[HeaderSize];
        private byte[] nextPacket;
        private int received;
        private bool requestedHandshake;
        private bool completedHandshake;
        private double handshakeDeadline;
        private byte[] admission;
        private double lastPoll;
        private bool catchingUp;
        public bool SnapIncoming { get; private set; }
        private long catchupOrder;
        private readonly Dictionary<(ulong Entity, uint Epoch, uint Signal, byte Behaviour, uint Stream),
            (long Order, uint Sequence, byte[] Packet)> latest = new();
        public readonly Queue<byte[]> Catchup = new();

        [DllImport("__Internal")] private static extern int AtlasNetWebSocketHidden();

        [DllImport("__Internal")] private static extern int AtlasNetWebSocketOpen(string url);
        [DllImport("__Internal")] private static extern void AtlasNetWebSocketClose();
        [DllImport("__Internal")] private static extern int AtlasNetWebSocketStatus();
        [DllImport("__Internal")] private static extern int AtlasNetWebSocketRead(
            [In, Out] byte[] buffer, int offset, int count);
        [DllImport("__Internal")] private static extern int AtlasNetWebSocketSend(byte[] buffer, int count);

        public void OpenWebSocket(string address, int port, byte[] admission, int timeout)
        {
            if (!address.Contains("://")) address = "ws://" + address;
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri endpoint) ||
                (endpoint.Scheme != "http" && endpoint.Scheme != "https" &&
                 endpoint.Scheme != "ws" && endpoint.Scheme != "wss"))
                throw new ArgumentException("Enter a WebSocket host or URL.");

            var url = new UriBuilder(endpoint)
            {
                Scheme = endpoint.Scheme == "https" || endpoint.Scheme == "wss" ? "wss" : "ws",
                Port = port
            };
            if (AtlasNetWebSocketOpen(url.Uri.AbsoluteUri) != 1)
                throw new IOException("Unable to open the AtlasNet WebSocket.");
            this.admission = admission;
            handshakeDeadline = Time.realtimeSinceStartupAsDouble + timeout;
        }

        public void CloseWebSocket() => AtlasNetWebSocketClose();

        [DllImport("__Internal")] private static extern int AtlasNetWebSocketBatch(
            [Out] byte[] buffer, int capacity, int limit);
        internal readonly byte[] batch = new byte[64 * 1024];
        internal int batchBytes;

        public void PollWebSocket(bool bulk)
        {
            batchBytes = 0;
            int status = AtlasNetWebSocketStatus();
            if (status < 0) throw new IOException("AtlasNet WebSocket closed or could not connect.");
            if (!completedHandshake && Time.realtimeSinceStartupAsDouble >= handshakeDeadline)
                throw new IOException("AtlasNet WebSocket handshake timed out.");
            if (status == 0) return;

            if (!requestedHandshake)
            {
                if (!SendWebPacket(EncodeClientPacket(1, 0, admission))) return;
                requestedHandshake = true;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            int visibility = AtlasNetWebSocketHidden();
            bool hidden = visibility == 1;
            if (completedHandshake && (visibility != 0 || (lastPoll > 0 && now - lastPoll > .5)))
                catchingUp = true;
            lastPoll = now;

            SnapIncoming = catchingUp || (SnapIncoming && !Incoming.IsEmpty);
            int limit = catchingUp ? 4096 : 128;
            // Never overtake ordered backlog or the visibility-resume snapshot queue.
            if (bulk && completedHandshake && !SnapIncoming && Incoming.IsEmpty &&
                Catchup.Count == 0 && nextPacket == null && received == 0)
            {
                int bytes = AtlasNetWebSocketBatch(batch, batch.Length, limit);
                if (bytes >= 0)
                {
                    batchBytes = bytes;
                    return;
                }
            }
            int read = 0;
            for (; read < limit && TryReadPacket(out byte[] packet); read++)
            {
                if (completedHandshake)
                {
                    if (!catchingUp || !KeepLatestState(packet)) Incoming.Enqueue(packet);
                    continue;
                }

                if (BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(5)) != 0 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(11)) != 2 ||
                    packet.Length != HeaderSize + 1)
                    throw new IOException("Invalid AtlasNet handshake response.");
                if (packet[HeaderSize] != 0)
                    throw new IOException($"AtlasNet rejected the handshake (status {packet[HeaderSize]}).");
                if (!SendWebPacket(EncodeClientPacket(3, 0, Array.Empty<byte>())))
                    throw new IOException("AtlasNet could not complete the WebSocket handshake.");
                completedHandshake = true;
            }

            if (catchingUp && !hidden && read < limit && nextPacket == null && received == 0)
            {
                // The room may have changed while hidden. Process ordered lifetime
                // events first, then apply each surviving stream's newest sample.
                var samples = new List<(long Order, uint Sequence, byte[] Packet)>(latest.Values);
                samples.Sort((a, b) => a.Order.CompareTo(b.Order));
                foreach (var sample in samples) Catchup.Enqueue(sample.Packet);
                latest.Clear();
                catchingUp = false;
            }
        }

        public void FlushWebSocket()
        {
            while (completedHandshake && Outgoing.TryPeek(out byte[] outgoing) && SendWebPacket(outgoing))
                Outgoing.TryDequeue(out _);
        }

        private bool KeepLatestState(byte[] packet)
        {
            const int signalOffset = HeaderSize;
            const int entityOffset = signalOffset + 12;
            const int epochOffset = entityOffset + 16;
            const int behaviourOffset = epochOffset + 4;
            if (packet.Length <= behaviourOffset ||
                BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(11)) != 7) return false;

            uint signal = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(signalOffset));
            uint stream = 0;
            uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(signalOffset + 4));
            switch (signal)
            {
                case TransformSignal:
                    if (packet.Length <= behaviourOffset + 1) return false;
                    // Transform deltas can update different combinations of channels.
                    stream = packet[behaviourOffset + 1];
                    break;
                case AnimatorSignal:
                    // Animator triggers are reliable one-shot events.
                    if (packet.Length == behaviourOffset + 13 &&
                        packet[behaviourOffset + 11] == (byte)AnimatorControllerParameterType.Trigger)
                        return false;
                    break;
                case SequencedRpcSignal:
                    if (packet.Length < behaviourOffset + 10) return false;
                    stream = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(behaviourOffset + 1));
                    sequence = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(behaviourOffset + 6));
                    break;
                default:
                    return false;
            }

            ulong entity = BinaryPrimitives.ReadUInt64LittleEndian(packet.AsSpan(entityOffset));
            uint epoch = BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(epochOffset));
            var key = (entity, epoch, signal, packet[behaviourOffset], stream);
            if (!latest.TryGetValue(key, out var previous) || unchecked((int)(sequence - previous.Sequence)) > 0)
                latest[key] = (++catchupOrder, sequence, packet);
            return true;
        }

        private bool SendWebPacket(byte[] packet)
        {
            int result = AtlasNetWebSocketSend(packet, packet.Length);
            if (result < 0) throw new IOException("AtlasNet WebSocket send failed.");
            if (result == 0) return false;
            BytesSent += packet.Length;
            return true;
        }

        private bool TryReadPacket(out byte[] packet)
        {
            packet = null;
            if (nextPacket == null)
            {
                received += AtlasNetWebSocketRead(header, received, HeaderSize - received);
                if (received != HeaderSize) return false;

                uint payloadSize = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(17));
                if (BinaryPrimitives.ReadUInt32LittleEndian(header) != PacketMagic || header[4] != 1 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(9)) != 0 || payloadSize > MaxPayloadSize)
                    throw new IOException("Invalid AtlasNet WebSocket packet header.");
                nextPacket = new byte[HeaderSize + (int)payloadSize];
                header.CopyTo(nextPacket, 0);
            }

            received += AtlasNetWebSocketRead(nextPacket, received, nextPacket.Length - received);
            if (received != nextPacket.Length) return false;
            packet = nextPacket;
            nextPacket = null;
            received = 0;
            return true;
        }
    }
}
#endif
