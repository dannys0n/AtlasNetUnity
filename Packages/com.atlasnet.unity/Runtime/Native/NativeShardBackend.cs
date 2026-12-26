using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AtlasNet;
using AtlasNet.Native;
using Newtonsoft.Json.Linq;
using UnityEngine;
using EntityId = AtlasNet.EntityId;

public partial class NativeShardBackend : IWorldBackend, IShardDiagnostics, IWorldBackendTelemetry
{
    public static readonly byte[] SpectatorAdmission = { 0x41, 0x54, 0x4C, 0x53, 1 };
    protected readonly NetworkManager manager;
    private readonly NetworkObject observerPrefab;
    private readonly HashSet<EntityId> frozen = new();
    private readonly HashSet<EntityId> nativeGhosts = new();
    private readonly Dictionary<EntityId, Vector3> positions = new();
    private readonly HashSet<EntityId> awaitingFirstClientCommand = new();
    private readonly UnityShardMigration migration;
    private readonly NativeWorldStateStore worldState;
    private UnityShardConnection connection;
    private float accumulated;
    private bool ownsOrigin;
    private JToken regionShape;
    private bool regionChanged;
    private ulong nextRegistration;
    private uint nextSnapshotTick;
    private double ghostHaloRadius;

    public NativeShardBackend(NetworkManager manager, NetworkObject observerPrefab)
    {
        this.manager = manager;
        this.observerPrefab = observerPrefab;
        migration = new UnityShardMigration(manager, Capture, Freeze, Restore, id => nativeGhosts.Contains(id));
        worldState = new NativeWorldStateStore(this);
    }

    public bool IsServer => connection != null;
    public bool IsClient => client != null;
    public bool IsHost => false;
    public bool IsRunning => IsServer || IsClient;
    public IWorldStateStore WorldState => worldState;
    public bool SupportsNamedMessages => true;
    public int MaxNamedMessagePayloadSize => 3900;
    public bool IsWorker => IsServer && !ownsOrigin;
    public SessionId LocalSession { get; private set; }
    public uint Tick { get; private set; }
    public int TrackedEntityCount => manager.SpawnedCount;
    public int RemoteClientCount => manager.ConnectedClientsIds.Count;
    public int ObserverCopies => 0;
    public int GhostCount => nativeGhosts.Count;
    public long BytesSent => client == null ? 0 : Interlocked.Read(ref client.BytesSent);
    public long BytesSentLastTick => 0;
    public long AllocatedBytesLastTick => -1;
    public double LastTickMilliseconds => 0;
    public ulong LocalWorkerId { get; private set; }
    public int WorkerCount => 0;
    public int PendingHandoffCount => frozen.Count;
    public IReadOnlyList<Vector2> LocalRegion => Array.Empty<Vector2>();
    public int LocalRegionVersion => 0;
    private NetworkObject debugPlayer;
    private JObject displayedRegion;
    private readonly List<Vector2> debugOutline = new();
    private int debugRegionVersion;
    public IReadOnlyList<Vector2> ClientDebugRegion => debugOutline;
    public EntityId ClientDebugRegionEntity => debugPlayer ? debugPlayer.EntityId : default;
    public ulong ClientDebugRegionWorker => debugPlayer ? debugPlayer.SimulationWorker : 0;
    public uint ClientDebugRegionEpoch => debugPlayer ? debugPlayer.AuthorityEpoch : 0;
    public int ClientDebugRegionVersion
    {
        get
        {
            DebugRegions.TryGetValue(ClientDebugRegionWorker, out var shape);
            if (JToken.DeepEquals(displayedRegion, shape)) return debugRegionVersion;
            displayedRegion = shape;
            debugRegionVersion++;
            BuildRegionOutline(shape, debugOutline);
            return debugRegionVersion;
        }
    }

    public static void BuildRegionOutline(JObject shape, List<Vector2> outline) =>
        AtlasNet.Native.NativeRegionOutline.Build(shape, outline);

    public static void BuildRegionOutline(JObject shape, List<Vector2> outline, Rect bounds) =>
        AtlasNet.Native.NativeRegionOutline.Build(shape, outline, bounds);

    public int LocalAuthorityCount => manager.SpawnedCount - frozen.Count - nativeGhosts.Count;
    public Func<SessionId, Vector3> PlayerSpawnPosition { get; set; }

    public event Action<SessionId> SessionJoined;
    public event Action<SessionId> SessionLeft;
    public event Action ServerStarted;
    public event Action<bool, bool> Stopped;

    public void ValidateRegistry() => manager.ValidatePrefabRegistry();

    public void StartServer()
    {
        if (IsRunning) throw new InvalidOperationException("Shard already running.");
        ValidateRegistry();
        string[] args = Environment.GetCommandLineArgs();
        int socketIndex = Array.IndexOf(args, "-atlasnet-socket");
        int shardIndex = Array.IndexOf(args, "-atlasnet-shard");
        if (socketIndex < 0 || socketIndex + 1 >= args.Length ||
            shardIndex < 0 || shardIndex + 1 >= args.Length ||
            !Guid.TryParse(args[shardIndex + 1], out var shard))
            throw new InvalidOperationException("Start this server through an AtlasNet shard worker.");
        byte[] id = shard.ToByteArray();
        LocalWorkerId = BitConverter.ToUInt64(id, 0) ^ BitConverter.ToUInt64(id, 8);
        connection = new UnityShardConnection(args[socketIndex + 1]);
        try { connection.Send(UnityShardBinaryCodec.OpReady, CreateReadyPayload()); }
        catch { Stop(); throw; }
        Tick = 0;
        accumulated = 0;
        nextSnapshotTick = 0;
        ServerStarted?.Invoke();
    }

    public void PollAndTick(float deltaTime)
    {
        if (!IsRunning) return;
        try
        {
            if (IsClient) { PollClient(deltaTime); return; }
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long budget = (long)(System.Diagnostics.Stopwatch.Frequency * (manager.ShardInboxBudgetMs / 1000d));
            while (IsRunning && connection.TryReceive(out var frame))
            {
                Handle(frame);
                if (System.Diagnostics.Stopwatch.GetTimestamp() - start >= budget) break;
            }
            if (!IsRunning) return;

            float interval = 1f / manager.TickRate;
            accumulated = Mathf.Min(accumulated + deltaTime, interval * 4);
            while (accumulated >= interval)
            {
                accumulated -= interval;
                Tick++;
                // Publish the committed baseline before the first deltas from the new authority.
                foreach (var obj in manager.SpawnedObjects)
                    if (CanSimulate(obj) && !positions.ContainsKey(obj.EntityId)) PublishSnapshot(obj);
                manager.TickBackendReplicas();
                PublishScalePoseBatches();
                bool publishSnapshots = Tick >= nextSnapshotTick;
                if (publishSnapshots) nextSnapshotTick = Tick + (uint)manager.TickRate;
                if (regionChanged || (publishSnapshots && regionShape is JObject))
                {
                    using var region = new NetWriter();
                    region.Write(LocalWorkerId);
                    region.Write(regionShape.ToString(Newtonsoft.Json.Formatting.None));
                    connection.Send(UnityShardBinaryCodec.OpRegionSignal, UnityShardBinaryCodec.EncodeRegionSignal(region.ToArray()));
                    regionChanged = false;
                }

                foreach (var obj in manager.SpawnedObjects)
                {
                    if (!CanSimulate(obj)) continue;
                    uint tickRate = (uint)manager.TickRate;
                    bool snapshotDue = scaleInterestEnabled || batchBroadcastPoses
                        ? Tick % tickRate == ScaleSendPhase(obj.EntityId, tickRate)
                        : publishSnapshots;
                    if (snapshotDue && positions.ContainsKey(obj.EntityId)) PublishSnapshot(obj);
                    Vector3 position = obj.SimulationPosition;
                    if (awaitingFirstClientCommand.Contains(obj.EntityId))
                    {
                        // Keep snapshots flowing while AtlasNet finishes registering the client actor.
                        positions[obj.EntityId] = position;
                        continue;
                    }
                    if (positions.TryGetValue(obj.EntityId, out var previous) && previous == position) continue;
                    connection.Send(UnityShardBinaryCodec.OpTransform, UnityShardBinaryCodec.EncodeTransform(obj.EntityId.Value, position));
                    positions[obj.EntityId] = position;
                }
            }
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            bool wasServer = IsServer;
            manager.ReportTransportFailure(error.Message);
            if (IsRunning) Stop();
            if (wasServer && !Application.isEditor) Application.Quit(1);
        }
    }

    private void Handle(UnityShardBinaryCodec.Frame frame)
    {
        switch (frame.Opcode)
        {
            case UnityShardBinaryCodec.OpRegion:
            {
                var (origin, shape) = UnityShardBinaryCodec.DecodeRegion(frame.Payload);
                ownsOrigin = origin;
                regionShape = shape;
                regionChanged = true;
                return;
            }
            case UnityShardBinaryCodec.OpServerAuthorityInteraction:
            {
                var (entityId, behaviour, method, arguments) = UnityShardBinaryCodec.DecodeServerAuthorityInteraction(frame.Payload);
                var entity = new EntityId(entityId);
                if (manager.TryGet(entity, out var obj) && CanSimulate(obj))
                {
                    if (behaviour == AdapterBehaviour && method == OwnedObjectCommand)
                        ReceiveOwnedCommand(obj, arguments);
                    else if (behaviour == AdapterBehaviour && method == OwnerVariableMethod)
                        ReceiveOwnerVariable(obj, arguments);
                    else if (behaviour == AdapterBehaviour)
                        OnShardCommand(obj, method, arguments);
                    else
                        manager.DispatchBackendRpc(entity, behaviour, method, arguments, default, RpcDestination.Authority);
                }
                return;
            }
            case UnityShardBinaryCodec.OpCommands:
            {
                var items = UnityShardBinaryCodec.DecodeCommands(frame.Payload);
                foreach (var item in items)
                {
                    var entity = new EntityId(item.Entity);
                    if (!manager.TryGet(entity, out var obj) || !CanSimulate(obj)) continue;
                    var sender = obj.AdmissionSession;
                    if (sender.Value == 0 || obj.AdmissionRevoked) continue;
                    using var payload = new NetReader(item.Payload);
                    byte behaviour = payload.ReadByte();
                    uint method = payload.ReadUInt();
                    byte[] arguments = payload.ReadBytes();
                    if (payload.HasRemaining) throw new InvalidOperationException("Trailing shard command data.");
                    // AtlasNet forwards client commands only after registration and handshake completion.
                    if (awaitingFirstClientCommand.Remove(entity))
                        positions.Remove(entity);
                    if (behaviour == AdapterBehaviour)
                    {
                        if (method == PingProbeMethod && arguments.Length == sizeof(uint) && obj.OwnerSession.Value != 0)
                        {
                            using var pong = new NetWriter();
                            pong.WriteRaw(arguments);
                            Publish(obj, InterestOrPingSignal, pong, sender);
                        }
                        if (method == OwnedObjectCommand) RouteOwnedCommand(obj, arguments);
                        else if (method == OwnerVariableMethod) RouteOwnerVariable(obj, arguments);
                        else if (method == NamedMessageMethod) ReceiveNamedMessageCommand(sender, arguments);
                        else OnClientCommand(obj, method, arguments);
                        continue;
                    }
                    DispatchClientRpc(obj, behaviour, method, arguments, sender);
                }
                return;
            }
            case UnityShardBinaryCodec.OpStateStoreReply:
                worldState.Complete(UnityShardBinaryCodec.DecodeStateStoreReply(frame.Payload));
                return;
            case UnityShardBinaryCodec.OpGhostEvent:
            {
                var evt = UnityShardBinaryCodec.DecodeGhostEvent(frame.Payload);
                HandleGhostEvent(evt.Kind, evt.Entity, evt.OwnerWorkerHash, evt.Payload);
                return;
            }
            case UnityShardBinaryCodec.OpSpawn:
            {
                var spawn = UnityShardBinaryCodec.DecodeSpawn(frame.Payload);
                bool ok = SpawnPlayer(spawn);
                connection.Send(UnityShardBinaryCodec.OpReply, UnityShardBinaryCodec.EncodeReply(spawn.Request, ok));
                return;
            }
            case UnityShardBinaryCodec.OpDespawn:
            {
                var (req, entityId) = UnityShardBinaryCodec.DecodeDespawn(frame.Payload);
                bool ok = RemoveFromWorld(new EntityId(entityId));
                connection.Send(UnityShardBinaryCodec.OpReply, UnityShardBinaryCodec.EncodeReply(req, ok));
                return;
            }
            case UnityShardBinaryCodec.OpShutdown:
            {
                ulong req = UnityShardBinaryCodec.DecodeShutdown(frame.Payload);
                connection.Send(UnityShardBinaryCodec.OpReply, UnityShardBinaryCodec.EncodeReply(req, true));
                Stop();
                if (!Application.isEditor) Application.Quit();
                return;
            }
            case UnityShardBinaryCodec.OpMigration:
            {
                var mig = UnityShardBinaryCodec.DecodeMigration(frame.Payload);
                bool ok = migration.Handle(mig, out byte[] snapshot);
                connection.Send(UnityShardBinaryCodec.OpReply, UnityShardBinaryCodec.EncodeReply(mig.Request, ok, snapshot));
                return;
            }
            default:
                throw new InvalidDataException($"Unknown Unity shard binary opcode 0x{frame.Opcode:X2}.");
        }
    }

    internal void HandleGhostEvent(byte kind, ulong entityId, ulong ownerWorkerHash, byte[] payload)
    {
        var entity = new EntityId(entityId);
        if (entity.Value == 0) return;

        if (kind == UnityShardBinaryCodec.GhostRemove)
        {
            if (ownerWorkerHash != 0 && manager.TryGet(entity, out var current) &&
                current.SimulationWorker != ownerWorkerHash) return;
            if (nativeGhosts.Remove(entity))
                manager.RemoveReplica(entity);
            return;
        }

        if (manager.TryGet(entity, out var existing) && !nativeGhosts.Contains(entity))
            return;

        if (ownerWorkerHash == LocalWorkerId)
            return;

        using var reader = new NetReader(payload ?? Array.Empty<byte>());
        var headerEntity = reader.ReadEntityId();
        reader.ReadULong(); // embedded worker replaced by authoritative ownerWorkerHash
        uint epoch = reader.ReadUInt();
        if (headerEntity != entity) return;
        if (existing && (epoch < existing.AuthorityEpoch ||
            (kind != UnityShardBinaryCodec.GhostSnapshot &&
             (epoch != existing.AuthorityEpoch || ownerWorkerHash != existing.SimulationWorker)))) return;

        switch (kind)
        {
            case UnityShardBinaryCodec.GhostSnapshot:
            {
                string key = reader.ReadString();
                bool hasPose = key.Length != 0;
                if (!hasPose) key = reader.ReadString();
                var owner = reader.ReadSessionId();
                Vector3 pos = hasPose ? reader.ReadVector3() : Vector3.zero;
                Quaternion rot = hasPose ? reader.ReadQuaternion() : Quaternion.identity;
                byte[] stateBytes = reader.ReadBytes();
                EntityId parentId = default;
                if (reader.Remaining >= sizeof(uint))
                {
                    reader.ReadUInt(); // tick
                    if (reader.Remaining >= sizeof(ulong))
                        parentId = reader.ReadEntityId();
                }

                if (!manager.TryGetRegisteredPrefab(key, out var prefab)) return;
                if (existing == null)
                {
                    using var state = new NetReader(stateBytes);
                    existing = manager.CreateReplica(prefab, entity, owner, pos, rot, ownerWorkerHash, epoch, state, migration: false);
                    nativeGhosts.Add(entity);
                }
                else
                {
                    manager.SetBackendReplicaAuthority(entity, ownerWorkerHash, epoch);
                    manager.SetBackendReplicaOwner(entity, owner);
                    if (hasPose && !(existing.TryGetComponent<NetworkRigidbody>(out var physics) && physics.Borrowed))
                        existing.transform.SetPositionAndRotation(pos, rot);
                    using var state = new NetReader(stateBytes);
                    manager.ApplyBackendReplicaSnapshot(entity, state);
                }
                if (manager.TryGet(entity, out var replica) && replica.ParentEntityId != parentId)
                    manager.SetBackendReplicaParent(entity, parentId, true);
                return;
            }
            case UnityShardBinaryCodec.GhostTransform:
            {
                if (!nativeGhosts.Contains(entity)) return;
                byte behaviour = reader.ReadByte();
                byte flags = reader.ReadByte();
                Vector3 pos = (flags & TransformDelta.Compact) == 0 || (flags & 1) != 0 ? TransformDelta.ReadVector(reader, flags) : Vector3.zero;
                Quaternion rot = (flags & TransformDelta.Compact) == 0 || (flags & 2) != 0 ? TransformDelta.ReadRotation(reader, flags) : Quaternion.identity;
                Vector3 scale = (flags & 4) != 0 ? TransformDelta.ReadVector(reader, flags) : Vector3.one;
                byte dispatchFlags = (flags & TransformDelta.Compact) == 0 ? (byte)((flags & 7) | 3) : (byte)(flags & 7);
                manager.DispatchBackendTransform(entity, behaviour, dispatchFlags, pos, rot, scale, (flags & TransformDelta.Snap) != 0);
                return;
            }
            case UnityShardBinaryCodec.GhostVariable:
            {
                if (!nativeGhosts.Contains(entity)) return;
                byte behaviour = reader.ReadByte();
                ushort varId = reader.ReadUShort();
                byte[] content = reader.ReadBytes();
                manager.DispatchBackendVariable(entity, behaviour, varId, content);
                return;
            }
        }
    }

    private bool SpawnPlayer(UnityShardBinaryCodec.SpawnPacket request)
    {
        var id = new EntityId(request.Entity);
        var owner = new SessionId(request.Client);
        byte[] admission = request.Admission ?? Array.Empty<byte>();
        bool spectator = admission.AsSpan().SequenceEqual(SpectatorAdmission);
        var prefab = spectator ? observerPrefab : manager.PlayerPrefab;
        if (!prefab || id.Value == 0 || owner.Value == 0) return false;
        if (manager.TryGet(id, out var existing))
            return !nativeGhosts.Contains(id) && existing.AdmissionSession == owner &&
                !existing.AdmissionRevoked && existing.AdmissionUserId == request.TicketUserId;
        foreach (var player in manager.SpawnedObjects)
            if (!nativeGhosts.Contains(player.EntityId) && player.AdmissionSession == owner) return false;
        string ticketUser = string.IsNullOrEmpty(request.TicketUserId) ? null : request.TicketUserId;
        var approval = manager.EvaluateConnectionApproval(owner, admission, spectator,
            requiresPlayerObject: true, ticketUserId: ticketUser);
        if (!approval.Approved) return false;
        var placement = new Vector3((float)request.X, (float)request.Z, (float)request.Y);
        var spawn = approval.Position ?? (spectator ? placement : PlayerSpawnPosition?.Invoke(owner) ?? placement);
        manager.CreateReplica(prefab, id, owner, spawn, approval.Rotation ?? Quaternion.identity, LocalWorkerId, 1,
            null, false, actor => actor.BindAdmission(owner, ticketUserId: ticketUser));
        awaitingFirstClientCommand.Add(id);
        if (!spectator) SessionJoined?.Invoke(owner);
        return true;
    }

    private byte[] Capture(EntityId entity)
    {
        if (!manager.TryGet(entity, out var obj)) throw new InvalidOperationException("Missing source replica.");
        using var writer = new NetWriter();
        writer.Write(obj.PrefabId);
        writer.Write(obj.OwnerSession);
        writer.Write(checked(obj.AuthorityEpoch + 1));
        writer.WriteBytes(manager.CaptureMigrationState(entity));
        writer.Write(obj.AdmissionSession);
        writer.Write(obj.AdmissionRevoked);
        // Private shard migration only. Leave unticketed snapshots byte-compatible.
        if (obj.AdmissionUserId.Length != 0) writer.Write(obj.AdmissionUserId);
        return writer.ToArray();
    }

    private void Restore(EntityId entity, byte[] snapshot)
    {
        if (nativeGhosts.Remove(entity))
            manager.RemoveReplica(entity);

        using var reader = new NetReader(snapshot);
        string key = reader.ReadString();
        var owner = reader.ReadSessionId();
        uint epoch = reader.ReadUInt();
        byte[] state = reader.ReadBytes();
        var admission = reader.HasRemaining ? reader.ReadSessionId() : default;
        bool revoked = reader.HasRemaining && reader.ReadBool();
        string userId = reader.HasRemaining ? reader.ReadString() : string.Empty;
        if (reader.HasRemaining || (userId.Length != 0 && (admission.Value == 0 || revoked || userId.Length > 128)) ||
            !manager.TryGetRegisteredPrefab(key, out var prefab))
            throw new InvalidOperationException("Invalid migrated prefab or state.");
        using var handoff = new NetReader(state);
        manager.CreateReplica(prefab, entity, owner, Vector3.zero, Quaternion.identity, LocalWorkerId, epoch,
            handoff, true, actor =>
            {
                if (admission.Value != 0) actor.BindAdmission(admission, revoked, userId);
            });
    }

    private void Freeze(EntityId id, bool value)
    {
        if (value) frozen.Add(id);
        else frozen.Remove(id);
        positions.Remove(id);
        OnReplicaRemoved(id);
        if (!manager.TryGet(id, out var obj)) return;
        if (value) manager.DetachReplicaChildren(obj);
        obj.gameObject.SetActive(!value);
        if (!value) manager.ResolvePendingChildren(obj);
    }

    public bool CanSimulate(NetworkObject obj) => IsServer && obj.SimulationWorker == LocalWorkerId &&
        !frozen.Contains(obj.EntityId) && !nativeGhosts.Contains(obj.EntityId);

    public void Stop()
    {
        if (!IsRunning) return;
        bool wasServer = IsServer;
        var session = LocalSession;
        connection?.Dispose();
        StopClient();
        connection = null;
        worldState.CancelAll("AtlasNet shard connection closed.");
        var objects = new List<NetworkObject>(manager.SpawnedObjects);
        foreach (var obj in objects) manager.RemoveReplica(obj.EntityId);
        positions.Clear();
        awaitingFirstClientCommand.Clear();
        OnStopped();
        nativeGhosts.Clear();
        frozen.Clear();
        // A failed handshake has no assigned session ID.
        if (!wasServer) SessionLeft?.Invoke(session);
        Stopped?.Invoke(wasServer, !wasServer);
    }

    // The module uses despawn for removal and a different path for migration.
    private bool RemoveFromWorld(EntityId id)
    {
        if (!manager.TryGet(id, out var replica)) return true;
        var owner = replica.AdmissionSession;
        bool player = replica.IsPlayerObject && owner.Value != 0;
        if (!TryDespawn(id)) return false;
        if (player) SessionLeft?.Invoke(owner);
        return true;
    }

    public bool TryDespawn(EntityId id)
    {
        if (!manager.TryGet(id, out var replica)) return true;
        bool publishGhostRemove = ghostHaloRadius > 0 && connection != null && !nativeGhosts.Contains(id);
        var ownerSession = replica.OwnerSession.Value;
        var authorityEpoch = replica.AuthorityEpoch;
        try
        {
            manager.RemoveReplica(id);
        }
        catch (Exception error)
        {
            Debug.LogError($"[AtlasNet] Unity despawn failed for entity {id.Value}, owner session {ownerSession}, " +
                $"worker {LocalWorkerId}, authority epoch {authorityEpoch}: {error.GetType().Name}: {error.Message}");
            throw;
        }
        if (publishGhostRemove)
            connection.Send(UnityShardBinaryCodec.OpGhostPublish,
                UnityShardBinaryCodec.EncodeGhostPublish(id.Value, UnityShardBinaryCodec.GhostRemove, Array.Empty<byte>()));
        positions.Remove(id);
        awaitingFirstClientCommand.Remove(id);
        OnReplicaRemoved(id);
        nativeGhosts.Remove(id);
        frozen.Remove(id);
        return true;
    }

    public void Despawn(NetworkObject obj) => TryDespawn(obj.EntityId);
    public TransportCapabilities GetTransportCapabilities(SessionId peer) => 0;
    public bool SetClientDebugRegionEnabled(NetworkObject ownedPlayer, bool enabled)
    {
        debugPlayer = enabled ? ownedPlayer : null;
        return !enabled || (IsClient && ownedPlayer && ownedPlayer.IsOwner);
    }
    public bool RequestLocalRegionForDebug() => false;
    public bool ShouldRenderWorkerCopyForDebug(NetworkObject obj) => false;

    public void StartHost() => throw new NotSupportedException("AtlasNet shards and clients start separately. Enable Editor Loopback to start a local host in Play Mode.");
    public void StartWorker() => StartServer();
    public NetworkObject Spawn(string prefabId, Vector3 position, Quaternion rotation, SessionId owner = default)
    {
        if (!manager.TryGetRegisteredPrefab(prefabId, out var prefab))
            throw new ArgumentException($"Unknown network prefab {prefabId}.", nameof(prefabId));
        return Spawn(prefab, position, rotation, owner);
    }

    public NetworkObject Spawn(NetworkObject prefab, Vector3 position, Quaternion rotation, SessionId owner = default)
    {
        if (!IsServer || !prefab) throw new InvalidOperationException("An active shard and registered prefab are required.");
        if (!manager.TryGetRegisteredPrefab(prefab.PrefabId, out var registered) || registered != prefab)
            throw new ArgumentException("The prefab is not registered on this shard.", nameof(prefab));

        ulong registration = ++nextRegistration;
        connection.Send(UnityShardBinaryCodec.OpRegister, UnityShardBinaryCodec.EncodeRegister(registration, position));

        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (IsRunning && timer.ElapsedMilliseconds < 5500)
        {
            if (!connection.TryReceive(out var response))
            {
                Thread.Sleep(1);
                continue;
            }

            if (response.Opcode != UnityShardBinaryCodec.OpRegistrationReply)
            {
                Handle(response);
                continue;
            }

            var (regId, entityId, err) = UnityShardBinaryCodec.DecodeRegistrationReply(response.Payload);
            if (regId != registration)
                throw new InvalidOperationException("Unexpected AtlasNet registration reply.");
            var id = new EntityId(entityId);
            if (id.Value == 0)
                throw new InvalidOperationException(string.IsNullOrEmpty(err) ? "AtlasNet rejected entity registration." : err);
            return manager.CreateReplica(prefab, id, owner, position, rotation, LocalWorkerId, 1);
        }
        throw new TimeoutException("AtlasNet entity registration did not complete.");
    }

    public void RequestSpawn(NetworkObject source, NetworkObject prefab, Vector3 position, Quaternion rotation, SessionId owner = default)
    {
        if (!CanSimulate(source))
            throw new InvalidOperationException("RequestSpawn requires a local authoritative source.");
        Spawn(prefab, position, rotation, owner);
    }

    public void ValidateNamedMessageRecipient(SessionId recipient)
    {
        if (!IsRunning) throw new InvalidOperationException("Named messages require an active session.");
        if (IsClient)
        {
            if (LocalSession.Value == 0) throw new InvalidOperationException("Wait for the client connection callback before sending named messages.");
            if (recipient != NetworkManager.ServerSessionId) throw new InvalidOperationException("Clients send named messages to the server.");
        }
    }

    public void SendNamedMessage(SessionId recipient, ulong messageId, byte[] payload, NetworkDelivery delivery)
    {
        ValidateNamedMessageRecipient(recipient);
        if (payload == null || payload.Length > MaxNamedMessagePayloadSize)
            throw new ArgumentException($"Named messages support at most {MaxNamedMessagePayloadSize} payload bytes on native shards.", nameof(payload));
        if (IsClient)
        {
            using var content = new NetWriter();
            content.Write(messageId);
            content.WriteBytes(payload);
            QueueClientCommand(AdapterBehaviour, NamedMessageMethod, content.ToArray(), delivery);
            return;
        }
        if (recipient == NetworkManager.ServerSessionId)
        {
            manager.DispatchNamedMessage(NetworkManager.ServerSessionId, messageId, payload);
            return;
        }
        NetworkObject anchor = manager.GetPlayerObject(recipient);
        if (anchor == null || !CanSimulate(anchor))
        {
            anchor = null;
            foreach (var obj in manager.SpawnedObjects)
                if (CanSimulate(obj)) { anchor = obj; break; }
        }
        if (anchor == null) throw new InvalidOperationException("No active shard entity is available to send a named message.");
        using var writer = new NetWriter();
        writer.Write(messageId);
        writer.WriteBytes(payload);
        Publish(anchor, NamedMessageSignal, writer, recipient, transientRpc: delivery != NetworkDelivery.ReliableOrdered);
    }

    private void ReceiveNamedMessageCommand(SessionId sender, byte[] arguments)
    {
        if (sender.Value == 0 || arguments == null || arguments.Length < sizeof(ulong) + sizeof(int)) return;
        using var reader = new NetReader(arguments);
        ulong messageId = reader.ReadULong();
        byte[] payload = reader.ReadBytes();
        if (reader.HasRemaining || payload.Length > MaxNamedMessagePayloadSize) return;
        manager.DispatchNamedMessage(sender, messageId, payload);
    }

    public void DisconnectClient(SessionId session, string reason = null)
    {
        if (!IsServer) throw new InvalidOperationException("Only an authoritative shard can disconnect a client.");
        if (session.Value == 0) throw new ArgumentException("A valid client session is required.", nameof(session));
        // Only the admission shard can revoke command processing. Sending a
        // notice from an arbitrary entity would leave the session authorized.
        NetworkObject anchor = null;
        foreach (var obj in manager.SpawnedObjects)
            if (obj.AdmissionSession == session && CanSimulate(obj)) { anchor = obj; break; }
        if (!anchor) throw new InvalidOperationException("DisconnectClient must run on the shard simulating the connected player.");
        anchor.RevokeAdmission();
        using var writer = new NetWriter();
        writer.Write(reason ?? "Disconnected by server.");
        Publish(anchor, DisconnectSignal, writer, session);
    }

    public void HideFrom(NetworkObject obj, SessionId session) => SetReplicaVisibility(obj, session, false);
    public void ShowTo(NetworkObject obj, SessionId session) => SetReplicaVisibility(obj, session, true);

    public bool TrySetParent(NetworkObject obj, EntityId parentId, bool worldPositionStays)
    {
        if (!obj || !CanSimulate(obj)) return false;
        manager.SetBackendReplicaParent(obj.EntityId, parentId, worldPositionStays);
        using var writer = new NetWriter();
        WriteEntityHeader(writer, obj);
        writer.Write(parentId);
        writer.Write(worldPositionStays);
        Publish(obj, ParentSignal, writer);
        return true;
    }

    public void ChangeOwnership(NetworkObject obj, SessionId newOwner)
    {
        if (!obj || !CanSimulate(obj))
            throw new InvalidOperationException("ChangeOwnership requires an authoritative entity on this shard.");
        if (obj.OwnerSession == newOwner) return;
        if (obj.AdmissionSession.Value != 0)
            throw new InvalidOperationException("The connected player is bound to its session. Transfer ownership of a separate gameplay object instead.");
        manager.SetBackendReplicaOwner(obj.EntityId, newOwner);
        using var writer = new NetWriter();
        WriteEntityHeader(writer, obj);
        writer.Write(newOwner);
        Publish(obj, OwnershipSignal, writer);
        if (newOwner.Value != 0 && !IsObserver(obj)) PublishReplicaSnapshot(obj, newOwner);
    }

    private const uint VisibilitySignal = 0x41550C;
    private const uint OwnershipSignal = 0x41550D;
    private const uint NamedMessageSignal = 0x41550E;
    private const uint DisconnectSignal = 0x41550F;
    private const uint ParentSignal = 0x415510;

    // Replica presentation only. AtlasNet still controls spatial routing and permissions.
    private void SetReplicaVisibility(NetworkObject obj, SessionId session, bool visible)
    {
        if (!obj || !CanSimulate(obj) || session.Value == 0 || obj.OwnerSession == session)
            throw new InvalidOperationException("Select an authoritative object and a non-owner observer.");
        using var writer = new NetWriter();
        writer.Write(obj.EntityId);
        writer.Write(visible);
        Publish(obj, VisibilitySignal, writer, session);
        if (visible && !IsObserver(obj)) PublishReplicaSnapshot(obj, session);
    }

    // Private adapter protocol, carried by AtlasNet client signals.
    public const uint SnapshotSignal = 0x415501;
    public const uint VariableSignal = 0x415502;
    public const uint TransformSignal = 0x415503;
    public const uint AnimatorSignal = 0x415504;
    public const uint RpcSignal = 0x415505;
    public const uint SequencedRpcSignal = 0x41550B;
    private uint nextRpcSequence;

    private bool scaleInterestEnabled;
    private double spatialDeliveryRadius;

    internal byte[] CreateReadyPayload()
    {
        var source = manager.PlayerPrefab ? manager.PlayerPrefab.GetComponent<NetworkInterestSource>() : null;
        bool configured = source && source.enabled;
        scaleInterestEnabled = configured || Environment.GetEnvironmentVariable("ATLASNET_SCALE_INTEREST") == "1";
        spatialDeliveryRadius = 24;
        double interestRadius = 0;
        double exitPadding = 0;
        if (configured)
        {
            spatialDeliveryRadius = (double)source.Radius + source.ExitPadding;
            if (!double.IsFinite(spatialDeliveryRadius))
                throw new InvalidOperationException("Interest radius and exit padding must be finite.");
            interestRadius = source.Radius;
            exitPadding = source.ExitPadding;
        }
        ghostHaloRadius = manager.ShardGhostHaloRadius;
        bool hasGhostHalo = ghostHaloRadius > 0;
        return UnityShardBinaryCodec.EncodeReady(configured, interestRadius, exitPadding, hasGhostHalo, ghostHaloRadius);
    }

    public const uint ScalePoseBatchSignal = 0x41550A;
    // Global spectators need all poses. Group them by worker and tick without spatial filtering or rate reduction.
    private readonly bool batchBroadcastPoses = Environment.GetEnvironmentVariable("ATLASNET_BATCH_BROADCAST_POSES") == "1";
    private const float ScalePoseCellSize = 8f;
    private const int ScalePosesPerPacket = 16;
    private readonly Dictionary<Vector2Int, List<ScalePose>> scalePoseCells = new();

    private readonly struct ScalePose
    {
        public readonly NetworkObject Object;
        public readonly byte Behaviour;
        public readonly byte Flags;
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;
        public readonly Vector3 Scale;

        public ScalePose(NetworkObject obj, byte behaviour, byte flags, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Object = obj;
            Behaviour = behaviour;
            Flags = flags;
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }
    }

    private void QueueScalePose(ScalePose pose)
    {
        var cell = !scaleInterestEnabled ? Vector2Int.zero : new Vector2Int(Mathf.FloorToInt(pose.Position.x / ScalePoseCellSize),
            Mathf.FloorToInt(pose.Position.z / ScalePoseCellSize));
        if (!scalePoseCells.TryGetValue(cell, out var poses))
            scalePoseCells.Add(cell, poses = new List<ScalePose>(ScalePosesPerPacket));
        poses.Add(pose);
    }

    private void PublishScalePoseBatches()
    {
        foreach (var entry in scalePoseCells)
        {
            var poses = entry.Value;
            if (poses.Count == 0) continue;
            var center = new Vector3((entry.Key.x + .5f) * ScalePoseCellSize, 0,
                (entry.Key.y + .5f) * ScalePoseCellSize);
            // Cover the original interest circle of every pose in this cell.
            double radius = spatialDeliveryRadius + ScalePoseCellSize / Mathf.Sqrt(2);
            for (int start = 0; start < poses.Count; start += ScalePosesPerPacket)
            {
                int count = Mathf.Min(ScalePosesPerPacket, poses.Count - start);
                using var writer = new NetWriter();
                writer.Write(LocalWorkerId);
                writer.Write(Tick);
                writer.Write((byte)count);
                for (int i = start; i < start + count; ++i)
                {
                    var pose = poses[i];
                    writer.Write(pose.Object.EntityId);
                    writer.Write(pose.Object.AuthorityEpoch);
                    writer.Write(pose.Behaviour);
                    writer.Write(pose.Flags);
                    writer.Write(pose.Position);
                    writer.Write(pose.Rotation);
                    if ((pose.Flags & 4) != 0) writer.Write(pose.Scale);
                }
                if (!scaleInterestEnabled)
                {
                    // Each pose carries its own entity, epoch and tick. Independent packets in
                    // the same tick must not supersede one another in the ingress queue.
                    Publish(poses[start].Object, ScalePoseBatchSignal, writer, transientRpc: true);
                    continue;
                }
                connection.Send(UnityShardBinaryCodec.OpScalePoseBatch,
                    UnityShardBinaryCodec.EncodeScalePoseBatch(center, radius, writer.ToArray()));
            }
            poses.Clear();
        }
    }

    private static uint ScaleSendPhase(EntityId id, uint tickRate)
    {
        // Mix the time and counter bits so clients admitted together spread across ticks.
        ulong mixed = id.Value ^ (id.Value >> 13) ^ (id.Value >> 27);
        return (uint)(mixed % tickRate);
    }

    private bool IsObserver(NetworkObject obj) => observerPrefab && obj.PrefabId == observerPrefab.PrefabId;

    private void PublishSnapshot(NetworkObject obj)
    {
        if (obj.AdmissionSession.Value != 0 && !obj.AdmissionRevoked)
        {
            using var admission = new NetWriter();
            admission.Write(obj.AdmissionSession);
            admission.Write((byte)(SessionSupportsPing | (SupportsClientExtension ? SessionSupportsExtension : 0) | SessionSupportsOwnedObjects |
                (scaleInterestEnabled && !IsObserver(obj) ? SessionSupportsScaleInterest : 0)));
            admission.Write(obj.EntityId);
            admission.Write(GetAdmissionMetadata(obj));
            manager.WriteSessionSettings(admission);
            Publish(obj, SessionSignal, admission, obj.OwnerSession);
        }
        if (IsObserver(obj)) return;
        // Send the complete owner baseline first. The public baseline for this
        // tick is filtered, including when the object has no owner.
        if (obj.OwnerSession.Value != 0)
            foreach (var behaviour in obj.Behaviours)
                if (behaviour.HasOwnerOnlyState)
                {
                    PublishReplicaSnapshot(obj, obj.OwnerSession);
                    break;
                }
        PublishReplicaSnapshot(obj, default);
    }

    private void PublishReplicaSnapshot(NetworkObject obj, SessionId recipient)
    {
        using var writer = new NetWriter();
        WriteEntityHeader(writer, obj);
        // Empty keys are invalid prefab IDs and mark snapshots without a root pose.
        if (!obj.SynchronizeTransform) writer.Write(string.Empty);
        writer.Write(obj.PrefabId);
        writer.Write(obj.OwnerSession);
        if (obj.SynchronizeTransform)
        {
            writer.Write(obj.SimulationPosition);
            writer.Write(obj.SimulationRotation);
        }
        writer.WriteBytes(manager.CaptureReplicaSnapshot(obj.EntityId, recipient));
        writer.Write(Tick);
        if (obj.ParentEntityId.Value != 0) writer.Write(obj.ParentEntityId);
        byte[] bytes = Publish(obj, SnapshotSignal, writer, recipient, spatialRadius: scaleInterestEnabled ? spatialDeliveryRadius : 0);
        if (ghostHaloRadius > 0 && recipient.Value == 0 && connection != null)
            connection.Send(UnityShardBinaryCodec.OpGhostPublish,
                UnityShardBinaryCodec.EncodeGhostPublish(obj.EntityId.Value, UnityShardBinaryCodec.GhostSnapshot, bytes));
    }

    private static void WriteEntityHeader(NetWriter writer, NetworkObject obj)
    {
        writer.Write(obj.EntityId);
        writer.Write(obj.SimulationWorker);
        writer.Write(obj.AuthorityEpoch);
    }

    private byte[] Publish(NetworkObject obj, uint signal, NetWriter writer, SessionId recipient = default, bool stateStream = false, double spatialRadius = 0, bool transientRpc = false)
    {
        byte[] bytes = writer.ToArray();
        if (bytes.Length > 4096)
            throw new InvalidOperationException($"AtlasNet signal {signal} exceeds the shard payload limit.");
        ulong seq = stateStream ? ((ulong)obj.AuthorityEpoch << 32) | Tick : 0;
        connection.Send(UnityShardBinaryCodec.OpSignal,
            UnityShardBinaryCodec.EncodeSignal(obj.EntityId.Value, signal, recipient.Value, seq,
                transientRpc, spatialRadius > 0, obj.transform.position, spatialRadius, bytes));
        return bytes;
    }

    public void SendVariable(NetworkBehaviour behaviour, ushort id, INetworkVariable value)
    {
        var obj = behaviour.NetworkObject;
        if (IsClient)
        {
            if (value.WritePermission != NetworkVariableWritePermission.Owner || !obj.IsOwner) return;
            using var clientPayload = new NetWriter();
            clientPayload.Write(obj.EntityId);
            clientPayload.Write(behaviour.BehaviourIndex);
            clientPayload.Write(id);
            using var content = new NetWriter();
            if (value is INetworkDeltaVariable delta) delta.WriteDelta(content);
            else value.Write(content);
            clientPayload.WriteBytes(content.ToArray());
            QueueClientCommand(AdapterBehaviour, OwnerVariableMethod, clientPayload.ToArray());
            return;
        }
        if (!CanSimulate(obj)) return;
        var recipient = value.ReadPermission == NetworkVariableReadPermission.Owner ? obj.OwnerSession : default;
        if (value.ReadPermission == NetworkVariableReadPermission.Owner && recipient.Value == 0) return;
        using var writer = new NetWriter();
        WriteEntityHeader(writer, obj);
        writer.Write(behaviour.BehaviourIndex);
        writer.Write(id);
        using var serverContent = new NetWriter();
        if (value is INetworkDeltaVariable serverDelta) serverDelta.WriteDelta(serverContent);
        else value.Write(serverContent);
        writer.WriteBytes(serverContent.ToArray());
        byte[] bytes = Publish(obj, VariableSignal, writer, recipient);
        if (ghostHaloRadius > 0 && recipient.Value == 0 && connection != null)
            connection.Send(UnityShardBinaryCodec.OpGhostPublish,
                UnityShardBinaryCodec.EncodeGhostPublish(obj.EntityId.Value, UnityShardBinaryCodec.GhostVariable, bytes));
    }

    public void SendRpc(NetworkBehaviour behaviour, RpcDestination destination, SessionId target, uint method, Action<NetWriter> write)
    {
        var obj = behaviour.NetworkObject;
        if (IsClient)
        {
            if (destination != RpcDestination.Authority || !obj.IsOwner || !behaviour.CanReceiveClientRpc(method, LocalSession)) return;
            var mode = behaviour.GetRpcDelivery(method);
            if (obj.EntityId == admissionEntity || (admissionEntity.Value == 0 && obj.IsPlayerObject))
                SendClientCommand(behaviour.BehaviourIndex, method, write, mode);
            else
                SendOwnedCommand(obj.EntityId, behaviour.BehaviourIndex, method, write, mode);
            return;
        }
        if (!CanSimulate(obj) || destination == RpcDestination.Authority) return;
        if (destination == RpcDestination.Target && target.Value == 0) return;
        using var writer = new NetWriter();
        WriteEntityHeader(writer, obj);
        writer.Write(behaviour.BehaviourIndex);
        writer.Write(method);
        writer.Write((byte)destination);
        var delivery = behaviour.GetRpcDelivery(method);
        if (delivery == NetworkDelivery.UnreliableSequenced)
            writer.Write(++nextRpcSequence);
        using var content = new NetWriter();
        write?.Invoke(content);
        writer.WriteBytes(content.ToArray());
        Publish(obj, delivery == NetworkDelivery.UnreliableSequenced ? SequencedRpcSignal : RpcSignal,
            writer, destination == RpcDestination.Target ? target : default,
            transientRpc: delivery != NetworkDelivery.ReliableOrdered);
    }

    public void SendAuthorityInteraction(NetworkObject source, NetworkBehaviour target, uint method, Action<NetWriter> write)
    {
        if (!source || !target || source.Manager != manager || target.NetworkManager != manager ||
            !CanSimulate(source) || !target.IsSpawned)
            throw new InvalidOperationException("The interaction requires a local authoritative source and a spawned target.");

        var targetObject = target.NetworkObject;
        using var payload = new NetWriter();
        write(payload);
        var arguments = payload.ToArray();
        if (CanSimulate(targetObject))
        {
            manager.DispatchBackendRpc(targetObject.EntityId, target.BehaviourIndex, method,
                arguments, default, RpcDestination.Authority);
            return;
        }

        SendRemoteAuthorityInteraction(source, targetObject.EntityId, target.BehaviourIndex, method, arguments);
    }

    protected void SendRemoteAuthorityInteraction(NetworkObject source, EntityId target, byte behaviour, uint method, byte[] arguments)
    {
        if (arguments.Length > 4096)
            throw new InvalidOperationException("Native authority interaction arguments exceed 4096 bytes.");
        connection.Send(UnityShardBinaryCodec.OpAuthorityInteraction,
            UnityShardBinaryCodec.EncodeAuthorityInteraction(source.EntityId.Value, target.Value, behaviour, method, arguments));
    }

    public void SendTransform(NetworkTransform component, byte flags, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        var obj = component.NetworkObject;
        if (!CanSimulate(obj)) return;
        bool scaleMotion = UsesSpatialPoseBatch(obj);
        bool stream = component.UseUnreliableDeltas && (flags & 8) == 0;
        bool batch = stream && !component.CompactDeltas && !component.UseHalfFloatPrecision && !component.UseQuaternionCompression;
        if (batch && batchBroadcastPoses && !scaleInterestEnabled && !scaleMotion)
        {
            QueueScalePose(new ScalePose(obj, component.BehaviourIndex, flags, position, rotation, scale));
            return;
        }
        const uint observerRate = 20;
        uint tickRate = (uint)manager.TickRate;
        ulong phasedTick = (ulong)Tick + ScaleSendPhase(obj.EntityId, tickRate);
        if (stream && scaleMotion && phasedTick * observerRate / tickRate ==
            (phasedTick - 1) * observerRate / tickRate) return;
        if (batch && scaleMotion && scaleInterestEnabled)
        {
            QueueScalePose(new ScalePose(obj, component.BehaviourIndex, flags, position, rotation, scale));
            return;
        }
        using var writer = new NetWriter();
        WriteEntityHeader(writer, obj);
        writer.Write(component.BehaviourIndex);
        AtlasNet.Native.TransformDelta.Write(writer, component, flags, position, rotation, scale);
        writer.Write(Tick);
        byte[] bytes = Publish(obj, TransformSignal, writer, stateStream: stream, spatialRadius: scaleInterestEnabled ? spatialDeliveryRadius : 0);
        if (ghostHaloRadius > 0 && connection != null)
            connection.Send(UnityShardBinaryCodec.OpGhostPublish,
                UnityShardBinaryCodec.EncodeGhostPublish(obj.EntityId.Value, UnityShardBinaryCodec.GhostTransform, bytes));
    }

    public void SendAnimator(NetworkAnimator component, byte[] payload)
    {
        var obj = component.NetworkObject;
        if (IsClient && component.Writer == AnimatorWriter.Owner && obj.IsOwner)
        {
            component.SendOwnerAnimation(payload);
            return;
        }
        if (!CanSimulate(obj)) return;
        using var writer = new NetWriter();
        WriteEntityHeader(writer, obj);
        writer.Write(component.BehaviourIndex);
        // Trigger payloads are discrete events. Replicate continuous state as a
        // complete sample so a newer packet can replace an older one safely.
        bool trigger = NetworkAnimator.IsTriggerEvent(payload);
        writer.WriteBytes(trigger ? payload : component.CaptureState());
        writer.Write(Tick);
        Publish(obj, AnimatorSignal, writer, stateStream: !trigger);
    }

    protected virtual bool UsesSpatialPoseBatch(NetworkObject obj) => false;
    protected virtual byte GetAdmissionMetadata(NetworkObject obj) => 0;
    protected virtual void OnShardCommand(NetworkObject obj, uint method, byte[] arguments) { }
    protected virtual void OnClientCommand(NetworkObject obj, uint method, byte[] arguments) { }
    protected virtual bool SupportsClientExtension => false;
    protected virtual void OnClientPoll(double now) { }
    protected virtual void OnReplicaRemoved(EntityId id) { }
    protected virtual void OnStopped() { }
}
