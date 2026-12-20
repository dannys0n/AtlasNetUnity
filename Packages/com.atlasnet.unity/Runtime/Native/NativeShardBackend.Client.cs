using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using AtlasNet;
using AtlasNet.Native;
using UnityEngine;
using NativeClient = AtlasNet.Native.AtlasNetNativeClient;
using EntityId = AtlasNet.EntityId;

public partial class NativeShardBackend
{
    private const uint PacketMagic = 0x41544C43;
    private const int HeaderSize = 21;
    public const uint SessionSignal = 0x415506;
    // UnityShard shares this ID with ping. Dispatch by exact payload size on both transports.
    private const uint InterestOrPingSignal = 0x415509;
    public const byte AdapterBehaviour = byte.MaxValue;
    private const uint PingProbeMethod = 1;
    private const byte SessionSupportsPing = 1;
    private const byte SessionSupportsExtension = 2;
    private const byte SessionSupportsScaleInterest = 4;
    private const byte SessionSupportsOwnedObjects = 8;
    private const uint OwnedObjectCommand = 0x415510;
    private EntityId admissionEntity;
    private bool routesOwnedObjects;
    private bool scaleInterestSupported;
    private readonly System.Collections.Generic.HashSet<EntityId> visibleScaleEntities = new();
    public const uint ReadyMethod = 5;
    private const uint NamedMessageMethod = 6;
    private const uint OwnerVariableMethod = 7;
    private bool clientExtensionEnabled;
    private const double PingInterval = 1;
    private const double PingTimeout = 4;
    private readonly System.Collections.Generic.HashSet<EntityId> hiddenReplicas = new();
    private bool pingSupported;
    private uint nextPingId;
    private uint pendingPingId;
    private double pingSentAt;
    private double nextPingAt;
    private NetworkSimulator simulator;
    private double lastIncomingAt;
    private int connectTimeout, idleTimeout;
    private float roundTripMilliseconds = -1;

    private sealed partial class ClientConnection
    {
        public readonly ConcurrentQueue<byte[]> Incoming = new();
        public readonly ConcurrentQueue<byte[]> Outgoing = new();
        public readonly AutoResetEvent OutgoingReady = new(false);
        public volatile bool Stopping;
        public volatile string Error;
        public long BytesSent;

#if !UNITY_WEBGL || UNITY_EDITOR
        public void Run(string endpoint, byte[] admission)
        {
            try
            {
                if (NativeClient.anu_abi_version() != 1) throw new IOException("Unexpected AtlasNet client ABI.");
                using var handle = NativeClient.anu_create();
                if (handle.IsInvalid || NativeClient.anu_connect(handle, endpoint, admission, (uint)admission.Length) != NativeClient.Result.Ok)
                    throw new IOException("AtlasNet ingress connection failed.");

                var buffer = new byte[65536];
                while (!Stopping)
                {
                    while (!Stopping && Outgoing.TryDequeue(out byte[] packet))
                    {
                        if (NativeClient.anu_send(handle, packet, (uint)packet.Length) == NativeClient.Result.Error)
                            throw new IOException("AtlasNet command send failed.");
                        Interlocked.Add(ref BytesSent, packet.Length);
                    }
                    // Never dequeue a native packet that cannot fit. Continue draining commands during scene loads.
                    if (Incoming.Count >= 512) { OutgoingReady.WaitOne(2); continue; }
                    var result = NativeClient.anu_receive(handle, buffer, (uint)buffer.Length, out uint size);
                    if (result == NativeClient.Result.Empty) { OutgoingReady.WaitOne(2); continue; }
                    if (result != NativeClient.Result.Ok) throw new IOException("AtlasNet ingress receive failed.");
                    Incoming.Enqueue(new ReadOnlySpan<byte>(buffer, 0, (int)size).ToArray());
                }
            }
            catch (Exception error) { Error = error.Message; }
            finally { OutgoingReady.Dispose(); }
        }
#endif
    }

    private ClientConnection client;
    public static readonly System.Collections.Generic.Dictionary<ulong, Newtonsoft.Json.Linq.JObject> DebugRegions = new();
    private readonly System.Collections.Generic.Dictionary<ulong, Newtonsoft.Json.Linq.JObject> pendingRegions = new();
    private readonly System.Collections.Generic.Dictionary<ulong, double> regionLastSeen = new();
    private readonly System.Collections.Generic.List<ulong> expiredRegions = new();
    private ulong regionGeneration;
    private double regionApplyAt;

    private readonly System.Collections.Generic.HashSet<EntityId> removedEntities = new();
    private readonly System.Collections.Generic.Dictionary<EntityId,
        System.Collections.Generic.Dictionary<(uint Signal, byte Behaviour, byte Channel), uint>> stateSamples = new();
    private readonly System.Collections.Generic.Dictionary<EntityId,
        System.Collections.Generic.Dictionary<(byte, uint), (uint Epoch, uint Sequence)>> rpcStreams = new();

    public float TickInterpolation => manager != null ? Mathf.Clamp01(accumulated * manager.TickRate) : 1f;

    public bool TryGetPeerMetrics(SessionId session, out long sent, out float ping)
    {
        sent = BytesSent;
        ping = IsClient && session.Value == 0 ? roundTripMilliseconds : -1;
        return IsClient && LocalSession.Value != 0 && session.Value == 0;
    }

    public void StartClient()
    {
        if (IsRunning) throw new InvalidOperationException("An AtlasNet session is already running.");
        ValidateRegistry();
        manager.ResetConnectionDiagnostics();
        manager.ClientBytesReceived = 0;
        simulator = Debug.isDebugBuild ? manager.GetComponent<NetworkSimulator>() : null;
        var settings = manager.NetworkTransport;
        connectTimeout = settings ? settings.ConnectTimeout : 30;
        idleTimeout = settings ? settings.DisconnectTimeout : 30;
        lastIncomingAt = Time.realtimeSinceStartupAsDouble;
        var transport = new ClientConnection();
        byte[] admission = manager.ConnectionData ?? Array.Empty<byte>();

        Tick = 0;
        accumulated = 0;
        nextCommand = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
        string url = settings ? settings.WebSocketUrl : AtlasNetTransport.BuildWebSocketUrl(manager.Address, manager.Port);
        transport.OpenWebSocket(url, admission, connectTimeout);
#else
        string endpoint = $"{manager.Address}:{manager.Port}";
        new Thread(() => transport.Run(endpoint, admission)) { IsBackground = true, Name = "AtlasNet native client" }.Start();
#endif
        client = transport;
    }

    private void StopClient()
    {
        if (client != null)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            client.CloseWebSocket();
#else
            client.Stopping = true;
            try { client.OutgoingReady.Set(); } catch (ObjectDisposedException) { }
#endif
        }
        client = null;
        simulator?.Clear();
        hiddenReplicas.Clear();
        removedEntities.Clear();
        visibleScaleEntities.Clear();
        scaleInterestSupported = false;
        stateSamples.Clear();
        rpcStreams.Clear();
        DebugRegions.Clear();
        pendingRegions.Clear();
        regionLastSeen.Clear();
        regionGeneration = 0;
        regionApplyAt = 0;
        admissionEntity = default;
        routesOwnedObjects = false;
        LocalSession = default;
        pingSupported = false;
        pendingPingId = 0;
        nextPingAt = 0;
        clientExtensionEnabled = false;
        roundTripMilliseconds = -1;
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    private void ReadWebBatch(byte[] batch, int bytes)
    {
        var active = client;
        for (int offset = 0; offset < bytes && client == active;)
        {
            if (bytes - offset < HeaderSize) throw new IOException("Partial AtlasNet frame");
            uint size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(batch.AsSpan(offset + 17));
            if (size > bytes - offset - HeaderSize) throw new IOException("Partial AtlasNet payload");
            int length = HeaderSize + (int)size;
            ReceiveClientSignal(batch, false, offset, length);
            offset += length;
        }
    }
#endif


    private void PollClient(float deltaTime)
    {
        // Signal handlers may stop or replace the session, including on a server disconnect.
        var active = client;
#if UNITY_WEBGL && !UNITY_EDITOR
        client.PollWebSocket(true);
        if (client.batchBytes > 0) ReadWebBatch(client.batch, client.batchBytes);
        if (client != active) return;
#endif
        if (client.Error != null) throw new IOException(client.Error);
        bool snap = false;
#if UNITY_WEBGL && !UNITY_EDITOR
        snap = client.SnapIncoming;
#endif
        int budget = snap ? 4096 : 128;
        for (int i = 0; i < budget && client.Incoming.TryDequeue(out var packet); i++)
        {
            ReceiveClientSignal(packet, snap);
            if (client != active) return;
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        if (client.Incoming.IsEmpty)
            for (int i = 0; i < 128 && client.Catchup.TryDequeue(out var sample); i++)
            {
                ReceiveClientSignal(sample, snapPose: true);
                if (client != active) return;
            }
#endif

        double now = Time.realtimeSinceStartupAsDouble;
        if (simulator)
            while (simulator.TryReceive(now, out var delayed))
            {
                ReceiveClientSignal(delayed, simulated: true);
                if (client != active) return;
            }
        bool joining = LocalSession.Value == 0;
        int timeout = joining ? connectTimeout : idleTimeout;
        if (timeout > 0 && now - lastIncomingAt >= timeout)
            throw new TimeoutException(joining ? "AtlasNet session timed out before approval." : "AtlasNet stopped receiving server packets.");
        UpdateDebugRegions(now);
        SamplePing(now);
        if (clientExtensionEnabled) OnClientPoll(now);

        float interval = 1f / manager.TickRate;
        accumulated = Mathf.Min(accumulated + deltaTime * manager.ClientTickRateScale, interval * 4);
        while (LocalSession.Value != 0 && accumulated >= interval)
        {
            accumulated -= interval;
            Tick++;
            manager.TickBackendReplicas();
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        // Web has no native send thread. Drain commands even on frames without a replica tick.
        if (client == active) active.FlushWebSocket();
#endif
    }

    private void SamplePing(double now)
    {
        if (!pingSupported || LocalSession.Value == 0) return;
        if (pendingPingId != 0)
        {
            if (now - pingSentAt < PingTimeout) return;
            pendingPingId = 0;
            roundTripMilliseconds = -1;
        }
        if (now < nextPingAt || !client.Outgoing.IsEmpty) return;

        if (++nextPingId == 0) nextPingId = 1;
        pendingPingId = nextPingId;
        pingSentAt = now;
        nextPingAt = now + PingInterval;
        using var contents = new NetWriter();
        contents.Write(pendingPingId);
        QueueClientCommand(AdapterBehaviour, PingProbeMethod, contents.ToArray());
    }

    private void ReceivePingReply(NetReader reader)
    {
        if (pendingPingId == 0 || reader.ReadUInt() != pendingPingId) return;
        pendingPingId = 0;
        double elapsed = Time.realtimeSinceStartupAsDouble - pingSentAt;
        if (elapsed > PingTimeout)
        {
            roundTripMilliseconds = -1;
            return;
        }
        float sample = (float)(elapsed * 1000);
        roundTripMilliseconds = roundTripMilliseconds < 0 ? sample :
            Mathf.Lerp(roundTripMilliseconds, sample, .25f);
    }

    private ulong nextCommand;

    protected bool CanSendClientCommand => client.Outgoing.Count < 64;

    protected void SendClientCommand(byte behaviour, uint method, Action<NetWriter> write,
        NetworkDelivery delivery = NetworkDelivery.ReliableOrdered)
    {
        using var content = new NetWriter();
        write?.Invoke(content);
        QueueClientCommand(behaviour, method, content.ToArray(), delivery);
    }

    private void QueueClientCommand(byte behaviour, uint method, byte[] contents,
        NetworkDelivery delivery = NetworkDelivery.ReliableOrdered, uint? stream = null)
    {
        var packet = EncodeGameplayCommand(behaviour, method, contents, ++nextCommand, delivery, stream);
        if (client.Outgoing.Count >= 128)
        {
            if (delivery != NetworkDelivery.ReliableOrdered) return;
            throw new IOException("AtlasNet client command queue is full.");
        }
        client.Outgoing.Enqueue(packet);
        try { client.OutgoingReady.Set(); } catch (ObjectDisposedException) { }
    }

    public static byte[] EncodeGameplayCommand(byte behaviour, uint method, byte[] contents,
        ulong sequence, NetworkDelivery delivery)
        => EncodeGameplayCommand(behaviour, method, contents, sequence, delivery, null);

    private static byte[] EncodeGameplayCommand(byte behaviour, uint method, byte[] contents,
        ulong sequence, NetworkDelivery delivery, uint? stream)
    {
        bool reliable = delivery == NetworkDelivery.ReliableOrdered;
        using var payload = new NetWriter();
        payload.Write(reliable ? (byte)0 : (byte)1);
        payload.Write((byte)delivery);
        payload.Write(reliable ? (byte)1 : (byte)0);
        payload.Write(reliable ? 0u : stream ?? method);
        payload.Write(sequence);
        payload.Write(behaviour);
        payload.Write(method);
        payload.WriteBytes(contents);
        return EncodeClientPacket(12, 1, payload.ToArray());
    }

    public static byte[] EncodeClientPacket(ushort instruction, uint channel, byte[] body)
    {
        using var writer = new NetWriter();
        writer.Write(PacketMagic);
        writer.Write((byte)1);
        writer.Write(channel);
        writer.Write((ushort)0);
        writer.Write(instruction);
        writer.Write(0u);
        writer.Write((uint)body.Length);
        writer.WriteRaw(body);
        byte[] packet = writer.ToArray();
        uint crc = uint.MaxValue;
        foreach (byte value in packet)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        }
        crc = ~crc;
        for (int i = 0; i < 4; i++) packet[13 + i] = (byte)(crc >> (i * 8));
        return packet;
    }

    private void ReceiveClientSignal(byte[] packet, bool snapPose = false, int offset = 0, int length = -1, bool simulated = false)
    {
        bool borrowed = length >= 0;
        if (!borrowed) length = packet.Length;
        using var reader = new NetReader(packet, offset, length);
        if (length < HeaderSize || reader.ReadUInt() != PacketMagic || reader.ReadByte() != 1 || (borrowed && (packet[offset + 9] != 0 || packet[offset + 10] != 0)))
            throw new IOException("Invalid AtlasNet packet header.");
        reader.ReadUInt();
        reader.ReadUShort();
        ushort instruction = reader.ReadUShort();
        reader.ReadUInt();
        if (reader.ReadUInt() != length - HeaderSize)
            throw new IOException("Invalid AtlasNet packet size.");
        if (!simulated)
        {
            lastIncomingAt = Time.realtimeSinceStartupAsDouble;
            manager.ClientBytesReceived += length;
        }
        if (instruction != 7) return;
        uint signal = reader.ReadUInt();
        uint instance = reader.ReadUInt();
        if (reader.ReadUInt() != length - HeaderSize - 12)
            throw new IOException("Invalid AtlasNet signal size.");
        if (simulator && !simulated && !snapPose)
        {
            const int maskIndex = HeaderSize + 12 + 20 + 1;
            bool canDrop = signal == TransformSignal && length > maskIndex && (packet[offset + maskIndex] & TransformDelta.Snap) == 0;
            if (simulator.Enqueue(lastIncomingAt, packet, offset, length, canDrop)) return;
        }
        if (signal == ScalePoseBatchSignal)
        {
            if (LocalSession.Value != 0) ReceiveScalePoseBatch(reader, snapPose);
            return;
        }
        if (signal == 0x415508)
        {
            ulong source = reader.ReadULong();
            var shape = Newtonsoft.Json.Linq.JToken.Parse(reader.ReadString());
            if (shape is Newtonsoft.Json.Linq.JObject region)
            {
                ulong generation = region.Value<ulong>("generation");
                if (generation < regionGeneration) return;
                double now = Time.realtimeSinceStartupAsDouble;
                if (generation > regionGeneration)
                {
                    regionGeneration = generation;
                    pendingRegions.Clear();
                    regionLastSeen.Clear();
                    regionApplyAt = now + .15;
                }
                regionLastSeen[source] = now;
                if (regionApplyAt > 0) pendingRegions[source] = region;
                else DebugRegions[source] = region;
            }
            else
            {
                pendingRegions.Remove(source);
                regionLastSeen.Remove(source);
                DebugRegions.Remove(source);
            }
            return;
        }
        if (signal == InterestOrPingSignal)
        {
            int payloadLength = length - HeaderSize - 12;
            if (payloadLength == sizeof(uint))
            {
                ReceivePingReply(reader);
                return;
            }
            if (payloadLength != sizeof(ulong) + sizeof(byte)) return;
            if (LocalSession.Value != 0 && !scaleInterestSupported) return;
            var observed = reader.ReadEntityId();
            if (reader.ReadByte() != 0) visibleScaleEntities.Add(observed);
            else
            {
                visibleScaleEntities.Remove(observed);
                rpcStreams.Remove(observed);
                stateSamples.Remove(observed);
                if (manager.TryGet(observed, out var hidden) && !hidden.IsOwner)
                    manager.RemoveReplica(observed);
            }
            return;
        }
        if (signal == VisibilitySignal)
        {
            var id = reader.ReadEntityId();
            if (removedEntities.Contains(id)) return;
            if (reader.ReadBool()) hiddenReplicas.Remove(id);
            else
            {
                hiddenReplicas.Add(id);
                stateSamples.Remove(id);
                rpcStreams.Remove(id);
                manager.RemoveReplica(id);
            }
            return;
        }
        if (signal == SessionSignal)
        {
            var session = reader.ReadSessionId();
            byte capabilities = reader.HasRemaining ? reader.ReadByte() : (byte)0;
            if (reader.Remaining >= 9)
            {
                admissionEntity = reader.ReadEntityId();
                reader.ReadByte();
            }
            manager.ReadSessionSettings(reader);
            if (LocalSession.Value != 0) return;
            routesOwnedObjects = (capabilities & SessionSupportsOwnedObjects) != 0 && admissionEntity.Value != 0;
            LocalSession = session;
            scaleInterestSupported = (capabilities & SessionSupportsScaleInterest) != 0;
            pingSupported = (capabilities & SessionSupportsPing) != 0;
            clientExtensionEnabled = (capabilities & SessionSupportsExtension) != 0;
            QueueClientCommand(AdapterBehaviour, ReadyMethod, Array.Empty<byte>());
            SessionJoined?.Invoke(LocalSession);
            return;
        }

        if (LocalSession.Value != 0 && signal == 0x415507)
        {
            var removed = reader.ReadEntityId();
            hiddenReplicas.Remove(removed);
            removedEntities.Add(removed);
            visibleScaleEntities.Remove(removed);
            rpcStreams.Remove(removed);
            stateSamples.Remove(removed);
            manager.RemoveReplica(removed);
            return;
        }
        if (signal == DisconnectSignal && LocalSession.Value != 0)
        {
            string reason = reader.ReadString();
            manager.ReportDisconnectReason(reason);
            Stop();
            return;
        }
        if (signal == ParentSignal && LocalSession.Value != 0)
        {
            var childEntity = reader.ReadEntityId();
            if (removedEntities.Contains(childEntity) || hiddenReplicas.Contains(childEntity)) return;
            ulong parentWorker = reader.ReadULong();
            uint parentEpoch = reader.ReadUInt();
            var parentEntity = reader.ReadEntityId();
            bool worldStays = reader.ReadBool();
            if (manager.TryGet(childEntity, out var childObj) &&
                (parentEpoch > childObj.AuthorityEpoch ||
                 (parentEpoch == childObj.AuthorityEpoch && parentWorker == childObj.SimulationWorker)))
                manager.SetBackendReplicaParent(childEntity, parentEntity, worldStays);
            return;
        }
        if (signal == NamedMessageSignal && LocalSession.Value != 0)
        {
            ulong messageId = reader.ReadULong();
            byte[] payload = reader.ReadBytes();
            if (!reader.HasRemaining && payload.Length <= MaxNamedMessagePayloadSize)
                manager.DispatchNamedMessage(NetworkManager.ServerSessionId, messageId, payload);
            return;
        }
        if (signal == OwnershipSignal && LocalSession.Value != 0)
        {
            var ownedEntity = reader.ReadEntityId();
            if (removedEntities.Contains(ownedEntity) || hiddenReplicas.Contains(ownedEntity)) return;
            ulong ownerWorker = reader.ReadULong();
            uint ownerEpoch = reader.ReadUInt();
            var newOwner = reader.ReadSessionId();
            if (manager.TryGet(ownedEntity, out var targetObj) &&
                (ownerEpoch > targetObj.AuthorityEpoch ||
                 (ownerEpoch == targetObj.AuthorityEpoch && ownerWorker == targetObj.SimulationWorker)))
                manager.SetBackendReplicaOwner(ownedEntity, newOwner);
            return;
        }
        if (LocalSession.Value == 0 || (signal < SnapshotSignal || signal > RpcSignal) && signal != SequencedRpcSignal) return;
        var entity = reader.ReadEntityId();
        if (removedEntities.Contains(entity) || hiddenReplicas.Contains(entity)) return;
        ulong worker = reader.ReadULong();
        uint epoch = reader.ReadUInt();
        bool exists = manager.TryGet(entity, out var replica);
        if (exists && (replica.AuthorityEpoch > epoch ||
                       (replica.AuthorityEpoch == epoch && replica.SimulationWorker != worker))) return;
        if (signal == SnapshotSignal)
        {
            var key = reader.ReadString();
            bool hasRootPose = !string.IsNullOrEmpty(key);
            if (!hasRootPose) key = reader.ReadString();
            var owner = reader.ReadSessionId();
            if (scaleInterestSupported && owner != LocalSession && !visibleScaleEntities.Contains(entity)) return;
            var position = hasRootPose ? reader.ReadVector3() : default;
            var rotation = hasRootPose ? reader.ReadQuaternion() : Quaternion.identity;
            if (!NativeReplicationSamples.TryReadSnapshotTick(reader.UnreadSpan, out var snapshotTick))
                throw new IOException("Invalid replica snapshot.");
            using var snapshot = reader.ReadSlice();
            uint sampleTick = snapshotTick ?? instance;
            if (snapshotTick.HasValue && reader.Remaining >= sizeof(uint)) reader.ReadUInt();
            EntityId snapshotParent = reader.Remaining >= sizeof(ulong) ? reader.ReadEntityId() : default;

            if (!exists)
            {
                if (!manager.TryGetRegisteredPrefab(key, out var prefab))
                    throw new IOException($"AtlasNet server selected unknown prefab {key}.");
                if (owner != LocalSession && manager.ClientReplicaFilter?.Invoke(prefab, entity, owner) == false)
                    return;
                if (!hasRootPose)
                {
                    position = prefab.transform.position;
                    rotation = prefab.transform.rotation;
                }
                replica = manager.CreateReplica(prefab, entity, owner, position, rotation, worker, epoch, snapshot);
                if (snapshotParent.Value != 0) manager.SetBackendReplicaParent(entity, snapshotParent, true);
                AcceptStateSample(entity, SnapshotSignal, 0, sampleTick);
                foreach (var component in replica.Behaviours) AcceptSnapshotComponent(entity, component, sampleTick);
                return;
            }

            if (epoch != replica.AuthorityEpoch) stateSamples.Remove(entity);
            if (!AcceptStateSample(entity, SnapshotSignal, 0, sampleTick)) return;
            manager.SetBackendReplicaOwner(entity, owner);
            if (snapshotParent != replica.ParentEntityId) manager.SetBackendReplicaParent(entity, snapshotParent, true);
            manager.ApplyBackendReplicaSnapshot(entity, snapshot, component => AcceptSnapshotComponent(entity, component, sampleTick));
            manager.SetBackendReplicaAuthority(entity, worker, epoch);
            return;
        }

        if (!exists) return;
        if (epoch != replica.AuthorityEpoch)
        {
            // A committed worker may deliver its first pose before its full snapshot.
            // Accept it for this existing replica without resetting the render buffers.
            if (signal != TransformSignal) return;
            stateSamples.Remove(entity);
            manager.SetBackendReplicaAuthority(entity, worker, epoch);
        }
        byte behaviour = reader.ReadByte();
        switch (signal)
        {
            case VariableSignal:
                ushort variableId = reader.ReadUShort();
                byte[] variablePayload = reader.ReadBytes();
                // Owner-written collection edits already ran locally. Replaying an
                // echoed Add/RemoveAt would apply the same operation twice.
                if (replica.IsOwner && behaviour < replica.Behaviours.Length &&
                    replica.Behaviours[behaviour].GetVariable(variableId) is INetworkDeltaVariable delta &&
                    delta.WritePermission == NetworkVariableWritePermission.Owner) break;
                manager.DispatchBackendVariable(entity, behaviour, variableId, variablePayload);
                break;
            case TransformSignal:
                if (!NativeReplicationSamples.TryReadTransformTick(reader.UnreadSpan, out var transformTick))
                    throw new IOException("Invalid replica transform.");
                byte flags = reader.ReadByte();
                bool compact = (flags & TransformDelta.Compact) != 0;
                Vector3 position = !compact || (flags & 1) != 0 ? TransformDelta.ReadVector(reader, flags) : default;
                Quaternion rotation = !compact || (flags & 2) != 0 ? TransformDelta.ReadRotation(reader, flags) : default;
                Vector3 scale = (flags & 4) != 0 ? TransformDelta.ReadVector(reader, flags) : default;
                bool teleport = (flags & TransformDelta.Snap) != 0;
                flags &= 7;
                uint poseTick = transformTick ?? instance;
                flags = AcceptPoseChannels(entity, behaviour, flags, poseTick, teleport);
                if (flags != 0)
                    manager.DispatchBackendTransform(entity, behaviour, flags, position, rotation, scale, snapPose || teleport);
                break;
            case AnimatorSignal:
                byte[] animation = reader.ReadBytes();
                bool trigger = NetworkAnimator.IsTriggerEvent(animation);
                bool stamped = reader.HasRemaining;
                uint animationTick = stamped ? reader.ReadUInt() : instance;
                // Reliable trigger events have their own order, independent of replaceable state samples.
                if (trigger || AcceptStateSample(entity, signal, behaviour, animationTick))
                    manager.DispatchBackendAnimator(entity, behaviour, animation);
                break;
            case SequencedRpcSignal:
            case RpcSignal:
                uint method = reader.ReadUInt();
                var destination = (RpcDestination)reader.ReadByte();
                if (signal == SequencedRpcSignal)
                {
                    uint sequence = reader.ReadUInt();
                    if (!rpcStreams.TryGetValue(entity, out var streams))
                        rpcStreams.Add(entity, streams = new());
                    var stream = (behaviour, method);
                    if (streams.TryGetValue(stream, out var previous) && previous.Epoch == epoch &&
                        unchecked((int)(sequence - previous.Sequence)) <= 0) break;
                    streams[stream] = (epoch, sequence);
                }
                manager.DispatchBackendRpc(entity, behaviour, method, reader.ReadBytes(), default, destination, LocalSession);
                break;
        }
    }
    private void ReceiveScalePoseBatch(NetReader reader, bool snapPose)
    {
        ulong worker = reader.ReadULong();
        uint tick = reader.ReadUInt();
        int count = reader.ReadByte();
        if (count == 0 || count > ScalePosesPerPacket) throw new IOException("Invalid Scale pose count.");
        for (int i = 0; i < count; ++i)
        {
            EntityId entity = reader.ReadEntityId();
            uint epoch = reader.ReadUInt();
            byte behaviour = reader.ReadByte();
            byte flags = reader.ReadByte();
            Vector3 position = reader.ReadVector3();
            Quaternion rotation = reader.ReadQuaternion();
            Vector3 scale = (flags & 4) != 0 ? reader.ReadVector3() : default;
            if (removedEntities.Contains(entity) ||
                !manager.TryGet(entity, out var replica) || epoch < replica.AuthorityEpoch) continue;
            if (epoch == replica.AuthorityEpoch)
            {
                if (worker != replica.SimulationWorker) continue;
            }
            else
            {
                if (!UsesSpatialPoseBatch(replica)) continue;
                stateSamples.Remove(entity);
                manager.SetBackendReplicaAuthority(entity, worker, epoch);
            }
            flags = AcceptPoseChannels(entity, behaviour, flags, tick);
            if (flags == 0) continue;
            manager.DispatchBackendTransform(entity, behaviour, flags, position, rotation, scale, snapPose);
        }
        if (reader.HasRemaining) throw new IOException("Unexpected Scale pose batch data.");
    }

    private void UpdateDebugRegions(double now)
    {
        if (regionApplyAt > 0)
        {
            if (now < regionApplyAt) return;
            DebugRegions.Clear();
            foreach (var region in pendingRegions) DebugRegions.Add(region.Key, region.Value);
            pendingRegions.Clear();
            regionApplyAt = 0;
        }

        expiredRegions.Clear();
        foreach (var region in regionLastSeen)
            if (now - region.Value > 3) expiredRegions.Add(region.Key);
        foreach (ulong worker in expiredRegions)
        {
            regionLastSeen.Remove(worker);
            DebugRegions.Remove(worker);
        }
    }

    private byte AcceptSnapshotComponent(EntityId entity, NetworkBehaviour component, uint tick) => component switch
    {
        NetworkTransform => AcceptPoseChannels(entity, component.BehaviourIndex, 7, tick),
        NetworkAnimator => AcceptStateSample(entity, AnimatorSignal, component.BehaviourIndex, tick) ? byte.MaxValue : (byte)0,
        _ => byte.MaxValue
    };

    private byte AcceptPoseChannels(EntityId entity, byte behaviour, byte flags, uint tick, bool allowSameTick = false)
    {
        if ((flags & ~7) != 0) throw new IOException("Invalid transform channels.");
        byte accepted = 0;
        for (byte channel = 1; channel <= 4; channel <<= 1)
            if ((flags & channel) != 0 && AcceptStateSample(entity, TransformSignal, behaviour, tick, allowSameTick, channel))
                accepted |= channel;
        return accepted;
    }

    private bool AcceptStateSample(EntityId entity, uint signal, byte behaviour, uint tick, bool allowSameTick = false, byte channel = 0)
    {
        if (!stateSamples.TryGetValue(entity, out var streams))
            stateSamples.Add(entity, streams = new());
        var stream = (signal, behaviour, channel);
        if (streams.TryGetValue(stream, out uint previous) &&
            !NativeReplicationSamples.IsNewer(tick, previous, allowSameTick)) return false;
        streams[stream] = tick;
        return true;
    }
}
