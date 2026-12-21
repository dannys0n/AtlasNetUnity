using System;
using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;

namespace AtlasNet
{
    public enum ClientStartup { Manual, BrowserOnly, AllClients }
    public enum NetworkLogLevel { Full, Warnings, Errors, None }

    /// <summary>Unity component and gameplay API. Backend routing is an internal implementation detail.</summary>
    [AddComponentMenu("AtlasNet/Network Manager")]
    [DisallowMultipleComponent, RequireComponent(typeof(AtlasNetTransport))]
    public sealed partial class NetworkManager : MonoBehaviour, INetworkBackendHost
    {
        [SerializeField, InspectorName("Player Prefab")] internal NetworkObject playerPrefab;
        [SerializeField, InspectorName("Network Prefabs Lists")] internal NetworkPrefabsList[] networkPrefabsLists;
        [SerializeField, Range(10, 120)] internal int tickRate = 30;
        [SerializeField, Tooltip("AtlasNet messages only. Warnings includes errors; None suppresses explicit AtlasNet logging, not Unity engine diagnostics or thrown exceptions.")]
        private NetworkLogLevel logLevel = NetworkLogLevel.Warnings;
        public NetworkLogLevel LogLevel
        {
            get => logLevel;
            set
            {
                if (value < NetworkLogLevel.Full || value > NetworkLogLevel.None) throw new ArgumentOutOfRangeException(nameof(value));
                logLevel = value;
            }
        }
        public bool ShouldLog(LogType severity)
        {
            if (logLevel == NetworkLogLevel.None) return false;
            if (severity == LogType.Error || severity == LogType.Exception || severity == LogType.Assert) return true;
            if (severity == LogType.Warning) return logLevel <= NetworkLogLevel.Warnings;
            return logLevel == NetworkLogLevel.Full;
        }
        // Guard interpolated messages with ShouldLog at the call site to avoid formatting suppressed logs.
        public void Log(LogType severity, string message)
        {
            if (ShouldLog(severity)) Debug.unityLogger.Log(severity, (object)message, this);
        }
        [SerializeField] internal int port = 7777;
        [SerializeField] internal string localAddress = "127.0.0.1";
        internal readonly Dictionary<EntityId, NetworkObject> Replicas = new Dictionary<EntityId, NetworkObject>();
        [SerializeField] private WorldBackendProvider backendProvider;
        [SerializeField] private bool editorLoopback;
        [SerializeField] private bool startLoopbackAutomatically;
        [SerializeField] private ClientStartup autoConnectOnStartup;
        [SerializeField] private bool useBrowserHostAddress;
        private bool localClusterRequested;
        public bool UsesEditorLoopback => Application.isEditor && editorLoopback && !localClusterRequested;
        public ClientStartup AutoConnectOnStartup { get => autoConnectOnStartup; set => autoConnectOnStartup = value; }
        public bool UseBrowserHostAddress { get => useBrowserHostAddress; set => useBrowserHostAddress = value; }

        public static bool TryBrowserEndpoint(string url, out string host, out ushort port, out bool manual)
        {
            host = null;
            port = 0;
            manual = false;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var page) ||
                (page.Scheme != "http" && page.Scheme != "https")) return false;
            bool secure = page.Scheme == "https";
            host = page.Scheme + "://" + page.Host + (secure ? "/atlasnet" : "");
            port = secure ? (ushort)page.Port : (ushort)5921;
            manual = Array.IndexOf(page.Query.TrimStart('?').Split('&'), "join=manual") >= 0;
            return true;
        }

#if UNITY_EDITOR
        private const string LocalJoinKey = "AtlasNet.Local.ConnectEditor";
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterLocalJoinCleanup()
        {
            UnityEditor.EditorApplication.playModeStateChanged -= ClearLocalJoin;
            UnityEditor.EditorApplication.playModeStateChanged += ClearLocalJoin;
        }

        private static void ClearLocalJoin(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.EnteredEditMode)
                UnityEditor.SessionState.EraseBool(LocalJoinKey);
        }
#endif
        [SerializeField] private bool runInBackground = true;
        public bool RunInBackground => runInBackground;
        public static NetworkManager Singleton { get; private set; }
        private AtlasNetTransport transport;
        public AtlasNetTransport NetworkTransport => transport ? transport : transport = GetComponent<AtlasNetTransport>();
        [SerializeField] internal NetworkTransportProvider transportProvider;
        [SerializeField] internal ServerTransport serverTransport=ServerTransport.UdpAndWebSocket;
        [SerializeField] internal ClientTransport clientTransport=ClientTransport.Udp;
        [SerializeField] internal string listenAddress="0.0.0.0";
        private IWorldBackend backend;
        private bool backendUsesEditorLoopback;
        [SerializeField, Min(0), Tooltip("WebSocket inactivity timeout in milliseconds. Zero disables idle disconnects; configure before starting networking.")]
        private int webSocketDisconnectTimeoutMS = 30000;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public int WebSocketDisconnectTimeoutMS
        {
            get => webSocketDisconnectTimeoutMS;
            set
            {
                if (IsRunning) throw new InvalidOperationException("Configure the timeout before starting networking.");
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                webSocketDisconnectTimeoutMS = value;
            }
        }
        [SerializeField, Min(0), Tooltip("UDP inactivity timeout in milliseconds. Zero disables idle disconnects; configure before starting networking.")]
        private int udpDisconnectTimeoutMS = 30000;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public int UdpDisconnectTimeoutMS
        {
            get => udpDisconnectTimeoutMS;
            set
            {
                if (IsRunning) throw new InvalidOperationException("Configure the timeout before starting networking.");
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                udpDisconnectTimeoutMS = value;
            }
        }
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ServerTransport ServerConnection=>serverTransport;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ClientTransport ClientConnection=>clientTransport;
        public string Address => NetworkTransport ? NetworkTransport.Address : localAddress;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public string ListenAddress=>listenAddress;
        public int Port => NetworkTransport ? NetworkTransport.Port : port;
        // Configure before starting; serialized prefabs remain the normal workflow.
        public void ConfigureConnection(string address,int port,ClientTransport client=ClientTransport.Udp,ServerTransport server=ServerTransport.UdpAndWebSocket)
        {
            if(IsRunning)throw new InvalidOperationException("Stop networking before changing connection settings.");
            if(port<1||port>65535)throw new ArgumentOutOfRangeException(nameof(port));
            if (NetworkTransport) NetworkTransport.SetConnectionData(address, (ushort)port);
            localAddress=address;this.port=port;clientTransport=client;serverTransport=server;
        }
        public void SetBackend(WorldBackendProvider provider)
        {
            if(backend!=null&&backend.IsRunning)throw new InvalidOperationException("Stop networking before changing backend.");
            backend?.Stop();backend=null;backendProvider=provider;
        }
        public byte[] ConnectionData { get; set; }=Array.Empty<byte>();
        private IWorldBackend Backend
        {
            get
            {
                if (backend == null || (!backend.IsRunning && backendUsesEditorLoopback != UsesEditorLoopback))
                {
                    var spawnPosition = backend?.PlayerSpawnPosition;
                    backendUsesEditorLoopback = UsesEditorLoopback;
                    if (UsesEditorLoopback)
                    {
#if UNITY_EDITOR
                        backend = new EditorLoopbackBackend(this);
#else
                        throw new InvalidOperationException("Editor Loopback is unavailable in player builds.");
#endif
                    }
                    else if (backendProvider)
                        backend = backendProvider.CreateBackend(this);
                    else
#if ATLASNET_STANDALONE
                        throw new InvalidOperationException("Set a backend provider before starting standalone tests.");
#else
                        backend = new NativeShardBackend(this, null);
#endif
                    if(backend==null)throw new InvalidOperationException("Backend provider returned null.");
                    if (spawnPosition != null) backend.PlayerSpawnPosition = spawnPosition;
                    backend.SessionJoined += HandleSessionJoined;
                    backend.SessionLeft += HandleSessionLeft;
                    backend.ServerStarted += () => OnServerStarted?.Invoke();
                    backend.Stopped += HandleStopped;
                }
                return backend;
            }
        }

        public bool IsServer => Backend.IsServer;
        public bool IsClient => Backend.IsClient;
        public bool IsHost => Backend.IsHost;
        public bool IsRunning => Backend.IsRunning;
        public bool IsOriginShard => IsServer && !IsWorker;
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public bool IsOriginAuthority => IsOriginShard;
        public IWorldStateStore WorldState => Backend.WorldState;
        public bool SupportsNamedMessages => Backend.SupportsNamedMessages;
        internal int MaxNamedMessagePayloadSize => Backend.MaxNamedMessagePayloadSize;
        public SessionId LocalSession => Backend.LocalSession;
        public uint Tick => Backend.Tick;
        public int TrackedEntityCount => Backend.TrackedEntityCount;
        public int RemoteClientCount => Backend.RemoteClientCount;
        public TransportCapabilities GetTransportCapabilities(SessionId peer=default)=>Backend.GetTransportCapabilities(peer);
        public int ObserverCopies => Backend.ObserverCopies;
        public bool TryGetPeerMetrics(SessionId session, out long sent, out float ping)
        {
            if (backend is IWorldBackendTelemetry telemetry)
                return telemetry.TryGetPeerMetrics(session, out sent, out ping);
            sent = 0;
            ping = -1;
            return false;
        }

        public long BytesSent => Backend.BytesSent;
        public long BytesSentLastTick => Backend.BytesSentLastTick;
        public long AllocatedBytesLastTick => Backend.AllocatedBytesLastTick;
        public double LastTickMilliseconds => Backend.LastTickMilliseconds;
        [SerializeField, Range(0.5f, 16f), Tooltip("Soft budget in milliseconds per frame for shard IPC. Does not change the simulation tick rate.")]
        private float shardInboxBudgetMs = 4f;
        public float ShardInboxBudgetMs
        {
            get => Mathf.Clamp(shardInboxBudgetMs, 0.5f, 16f);
            set => shardInboxBudgetMs = Mathf.Clamp(value, 0.5f, 16f);
        }
        [SerializeField, Min(0f), Tooltip("Optional border halo radius (world units) for shard-to-shard ghost replication across neighboring AtlasNet regions. Zero disables ghosts.")]
        private float shardGhostHaloRadius;
        [SerializeField, Tooltip("Experimental. Simulate up to three contacting props with one driver. Requires a positive ghost halo on both shards.")]
        private bool delegatePhysicsContacts;
        public bool DelegatePhysicsContacts
        {
            get => delegatePhysicsContacts;
            set => delegatePhysicsContacts = value;
        }
        public float ShardGhostHaloRadius
        {
            get => Mathf.Max(0f, shardGhostHaloRadius);
            set => shardGhostHaloRadius = Mathf.Max(0f, value);
        }
        public int TickRate => tickRate;
        private float clientTickRateScale = 1f;
        internal float ClientTickRateScale
        {
            get => clientTickRateScale;
            set => clientTickRateScale = Mathf.Clamp(value, 0.95f, 1.05f);
        }
        // Only the local avatar drives the shared clock. Vehicles and other owned
        // entities can have very different input queue depths.
        private NetworkBehaviour clockSource;
        internal void UpdatePredictionClock(NetworkBehaviour source, int skew)
        {
            if (!source.IsLocalPlayer || source.HasAuthority || (clockSource && clockSource != source)) return;
            clockSource = source;
            int magnitude = Math.Abs(skew);
            clientTickRateScale = 1f - Math.Sign(skew) * (magnitude <= 1 ? 0f : magnitude >= 4 ? .04f : .015f);
        }

        internal void ReleasePredictionClock(NetworkBehaviour source)
        {
            if (clockSource != source) return;
            clockSource = null;
            clientTickRateScale = 1f;
        }

        internal float TickInterpolation => Backend is IWorldBackendTelemetry telemetry ? Mathf.Clamp01(telemetry.TickInterpolation) : 1f;
        public NetworkObject PlayerPrefab => playerPrefab;
        public int SpawnedCount => Replicas.Count;
        public IEnumerable<NetworkObject> SpawnedObjects => Replicas.Values;
        public Func<SessionId, Vector3> PlayerSpawnPosition
        {
            get => Backend.PlayerSpawnPosition;
            set => Backend.PlayerSpawnPosition = value;
        }
        [EditorBrowsable(EditorBrowsableState.Never)]
        public event Action<SessionId> SessionJoined;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public event Action<SessionId> SessionLeft;

        private void Awake()
        {
#if UNITY_EDITOR
            localClusterRequested = UnityEditor.SessionState.GetBool(LocalJoinKey, false);
            if (localClusterRequested) UnityEditor.SessionState.EraseBool(LocalJoinKey);
#endif
            ValidateRegistry();
            if (!Singleton) Singleton = this;
            if (runInBackground) Application.runInBackground = true;
        }
        private void Start()
        {
#if UNITY_EDITOR
            if (localClusterRequested)
            {
                if (!IsRunning)
                {
                    ConfigureConnection("127.0.0.1", 5919);
                    StartClient();
                }
                return;
            }
            if (UsesEditorLoopback)
            {
                if (startLoopbackAutomatically && !IsRunning) StartHost();
                return;
            }
#endif
#if UNITY_SERVER || UNITY_STANDALONE_LINUX
            var args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-atlasnet-socket") >= 0 && Array.IndexOf(args, "-atlasnet-shard") >= 0)
            {
                // Custom providers control their own worker startup.
                if (!backendProvider && !IsRunning) StartWorker();
                return;
            }
#endif
#if !UNITY_SERVER
            if (IsRunning) return;
            bool connect = autoConnectOnStartup == ClientStartup.AllClients;
#if UNITY_WEBGL && !UNITY_EDITOR
            if (TryBrowserEndpoint(Application.absoluteURL, out var host, out var port, out var manual))
            {
                if (useBrowserHostAddress)
                    NetworkTransport.SetWebSocketEndpoint(host, port, host.StartsWith("https:", StringComparison.Ordinal));
                connect = !manual && autoConnectOnStartup != ClientStartup.Manual;
            }
#endif
            if (connect) StartClient();
#endif
        }

        private void Update() => Backend.PollAndTick(Time.deltaTime);
        private void LateUpdate() => (backend as IFlushableWorldBackend)?.FlushSend();
        private void OnDestroy()
        {
            if (Singleton == this) Singleton = null;
            backend?.Stop();
        }

        public void ValidateRegistry() => Backend.ValidateRegistry();
        public void StartServer() => Backend.StartServer();
        public void StartHost() => Backend.StartHost();
        public void StartClient() => Backend.StartClient();
        public void StartWorker() => Backend.StartWorker();
        public void Stop() => Backend.Stop();
        public void Shutdown() => Stop();
        public NetworkObject Spawn(string prefabId, Vector3 position, Quaternion rotation, SessionId owner = default) => Backend.Spawn(prefabId, position, rotation, owner);
        public NetworkObject Spawn(NetworkObject prefab, Vector3 position, Quaternion rotation, SessionId owner = default) => Backend.Spawn(prefab, position, rotation, owner);
        public void RequestSpawn(NetworkObject source, NetworkObject prefab, Vector3 position, Quaternion rotation, SessionId owner = default) => Backend.RequestSpawn(source, prefab, position, rotation, owner);
        public void Despawn(NetworkObject obj) => Backend.Despawn(obj);
        /// <summary>Coordinator-only despawn, including entities whose Unity replica is resident on another worker.</summary>
        public bool TryDespawn(EntityId id) => Backend.TryDespawn(id);
        public void HideFrom(NetworkObject obj, SessionId session) => Backend.HideFrom(obj, session);
        public void ShowTo(NetworkObject obj, SessionId session) => Backend.ShowTo(obj, session);
        internal void ChangeOwnership(NetworkObject obj, SessionId newOwner) => Backend.ChangeOwnership(obj, newOwner);
        internal void SetBackendReplicaOwner(EntityId id, SessionId newOwner)
        {
            if (Replicas.TryGetValue(id, out var obj)) obj.SetOwnerSession(newOwner);
        }
        void INetworkBackendHost.SetBackendReplicaOwner(EntityId id, SessionId newOwner) => SetBackendReplicaOwner(id, newOwner);
        internal bool TrySetParent(NetworkObject obj, EntityId parentId, bool worldPositionStays) =>
            Backend.TrySetParent(obj, parentId, worldPositionStays);
        internal void SetBackendReplicaParent(EntityId id, EntityId parentId, bool worldPositionStays = true)
        {
            if (Replicas.TryGetValue(id, out var obj)) obj.ApplyParent(parentId, worldPositionStays, notify: true);
        }
        void INetworkBackendHost.SetBackendReplicaParent(EntityId id, EntityId parentId, bool worldPositionStays) => SetBackendReplicaParent(id, parentId, worldPositionStays);
        private readonly Dictionary<EntityId, (EntityId Parent, bool WorldPositionStays)> pendingParents =
            new Dictionary<EntityId, (EntityId, bool)>();
        internal void RegisterPendingParent(EntityId child, EntityId parent, bool worldPositionStays) =>
            pendingParents[child] = (parent, worldPositionStays);
        internal void ClearPendingParent(EntityId child) => pendingParents.Remove(child);
        internal void DetachReplicaChildren(NetworkObject parent)
        {
            // Interest eviction and migration of one entity must not destroy its children.
            for (int i = parent.transform.childCount - 1; i >= 0; --i)
            {
                var child = parent.transform.GetChild(i).GetComponent<NetworkObject>();
                if (!child || child.Manager != this || child.ParentEntityId != parent.EntityId) continue;
                child.transform.SetParent(null, true);
                RegisterPendingParent(child.EntityId, parent.EntityId, true);
            }
        }

        internal void ResolvePendingChildren(NetworkObject spawnedParent)
        {
            if (pendingParents.Count == 0) return;
            List<EntityId> ready = null;
            foreach (var pair in pendingParents)
            {
                if (pair.Value.Parent == spawnedParent.EntityId)
                    (ready ?? (ready = new List<EntityId>())).Add(pair.Key);
            }
            if (ready == null) return;
            foreach (var childId in ready)
            {
                var info = pendingParents[childId];
                pendingParents.Remove(childId);
                if (Replicas.TryGetValue(childId, out var child))
                    child.ApplyParent(info.Parent, info.WorldPositionStays, notify: true);
            }
        }
        internal bool CanSimulate(NetworkObject obj) => Backend.CanSimulate(obj);
        internal void SendVariable(NetworkBehaviour behaviour, ushort id, INetworkVariable value) => Backend.SendVariable(behaviour, id, value);
        internal void SendRpc(NetworkBehaviour behaviour, RpcDestination destination, SessionId target, uint method, Action<NetWriter> write) => Backend.SendRpc(behaviour, destination, target, method, write);
        internal void SendAuthorityInteraction(NetworkObject source, NetworkBehaviour target, uint method, Action<NetWriter> write) => Backend.SendAuthorityInteraction(source, target, method, write);
        internal void SendTransform(NetworkTransform component, byte flags, Vector3 position, Quaternion rotation, Vector3 scale) => Backend.SendTransform(component, flags, position, rotation, scale);
        internal void SendAnimator(NetworkAnimator component, byte[] payload) => Backend.SendAnimator(component, payload);
        public bool TryGet(EntityId id, out NetworkObject obj) => Replicas.TryGetValue(id, out obj);

        private readonly Dictionary<string, NetworkObject> prefabRegistry = new(StringComparer.Ordinal);
        private readonly List<NetworkObject> backendTickObjects = new();
        private NetworkPrefabHandler prefabHandler;
        /// <summary>Register custom Instantiate/Destroy handlers (e.g. object pools) for registered network prefabs.</summary>
        public NetworkPrefabHandler PrefabHandler => prefabHandler ?? (prefabHandler = new NetworkPrefabHandler());

        /// <summary>Resolve a prefab previously registered by ValidatePrefabRegistry.</summary>
        public bool TryGetRegisteredPrefab(string prefabId, out NetworkObject prefab)
            => prefabRegistry.TryGetValue(prefabId, out prefab);

        /// <summary>Run behaviour ticks once for this backend tick, after updating the backend clock.</summary>
        internal void TickBackendReplicas() => TickBackendReplicas(backendTickObjects);
        void INetworkBackendHost.TickBackendReplicas() => TickBackendReplicas();

        internal void TickBackendReplicas(List<NetworkObject> tickObjects)
        {
            tickObjects.Clear();
            tickObjects.AddRange(Replicas.Values);
            foreach (var obj in tickObjects)
                if (obj != null && obj.IsSpawned)
                    foreach (var behaviour in obj.Behaviours)
                        behaviour.OnNetworkTick();
        }

        /// <summary>Capture initial state filtered for the receiving session.</summary>
        internal byte[] CaptureReplicaSnapshot(EntityId id, SessionId recipient)
        {
            if (!Replicas.TryGetValue(id, out var obj))
                throw new InvalidOperationException($"No replica {id} to capture.");
            using var writer = new NetWriter();
            obj.WriteSnapshot(writer, recipient);
            return writer.ToArray();
        }
        byte[] INetworkBackendHost.CaptureReplicaSnapshot(EntityId id, SessionId recipient) => CaptureReplicaSnapshot(id, recipient);

        /// <summary>Refresh an existing replica from an authoritative backend snapshot.</summary>
        internal void ApplyBackendReplicaSnapshot(EntityId id, NetReader snapshot)
            => ApplyBackendReplicaSnapshot(id, snapshot, null);
        void INetworkBackendHost.ApplyBackendReplicaSnapshot(EntityId id, NetReader snapshot) => ApplyBackendReplicaSnapshot(id, snapshot);

        internal void ApplyBackendReplicaSnapshot(EntityId id, NetReader snapshot, Func<NetworkBehaviour, byte> select)
        {
            if (Replicas.TryGetValue(id, out var obj)) obj.ReadSnapshot(snapshot, select);
        }

        /// <summary>Apply a committed authority change after updating backend routing.</summary>
        internal void SetBackendReplicaAuthority(EntityId id, ulong worker, uint epoch)
        {
            if (Replicas.TryGetValue(id, out var obj)) obj.SetSimulationAuthority(worker, epoch);
        }
        void INetworkBackendHost.SetBackendReplicaAuthority(EntityId id, ulong worker, uint epoch) => SetBackendReplicaAuthority(id, worker, epoch);

        /// <summary>Apply a variable update after validating its sender and read permission.</summary>
        internal void DispatchBackendVariable(EntityId id, byte behaviour, ushort variable, byte[] payload)
            => GetReplicaBehaviour<NetworkBehaviour>(id, behaviour)?.ReadVariable(variable, payload);
        void INetworkBackendHost.DispatchBackendVariable(EntityId id, byte behaviour, ushort variable, byte[] payload) => DispatchBackendVariable(id, behaviour, variable, payload);

        /// <summary>Apply a pose relayed by the authoritative backend.</summary>
        internal void DispatchBackendTransform(EntityId id, byte behaviour, byte flags, Vector3 position, Quaternion rotation, Vector3 scale = default)
            => DispatchBackendTransform(id, behaviour, flags, position, rotation, scale, false);
        void INetworkBackendHost.DispatchBackendTransform(EntityId id, byte behaviour, byte flags, Vector3 position, Quaternion rotation, Vector3 scale) => DispatchBackendTransform(id, behaviour, flags, position, rotation, scale);

        internal void DispatchBackendTransform(EntityId id, byte behaviour, byte flags, Vector3 position,
            Quaternion rotation, Vector3 scale, bool snapPose)
        {
            if ((flags & ~7) != 0) throw new ArgumentOutOfRangeException(nameof(flags));
            GetReplicaBehaviour<NetworkTransform>(id, behaviour)?.AcceptServerState(flags, position, rotation, scale, snapPose);
        }

        /// <summary>Apply animation data relayed by the authoritative backend.</summary>
        internal void DispatchBackendAnimator(EntityId id, byte behaviour, byte[] payload)
            => GetReplicaBehaviour<NetworkAnimator>(id, behaviour)?.AcceptServerState(payload);
        void INetworkBackendHost.DispatchBackendAnimator(EntityId id, byte behaviour, byte[] payload) => DispatchBackendAnimator(id, behaviour, payload);

        private T GetReplicaBehaviour<T>(EntityId id, byte index) where T : NetworkBehaviour
        {
            if (!Replicas.TryGetValue(id, out var obj)) return null;
            if (index >= obj.Behaviours.Length || !(obj.Behaviours[index] is T behaviour))
                throw new InvalidOperationException($"Invalid backend behaviour index {index} for entity {id}.");
            return behaviour;
        }

        /// <summary>Validate and index the configured lists for backend adapter lookup.</summary>
        internal void ValidatePrefabRegistry()
        {
            prefabRegistry.Clear();
            if (networkPrefabsLists != null)
            {
                foreach (var list in networkPrefabsLists)
                {
                    if (list == null)
                        throw new InvalidOperationException("AtlasNet Network Prefabs Lists contains a missing list asset");
                    for (int prefabIndex = 0; prefabIndex < list.Prefabs.Count; prefabIndex++)
                    {
                        var prefab = list.Prefabs[prefabIndex];
                        if (prefab == null)
                            throw new InvalidOperationException($"AtlasNet Network Prefabs List '{list.name}' has a missing NetworkObject prefab at index {prefabIndex}");
                        if (string.IsNullOrWhiteSpace(prefab.PrefabId))
                            throw new InvalidOperationException($"AtlasNet prefab '{prefab.name}' in list '{list.name}' has no generated Prefab ID. Reimport or resave its prefab asset");
                        if (prefabRegistry.TryGetValue(prefab.PrefabId, out var existing))
                        {
                            if (existing == prefab) continue;
                            throw new InvalidOperationException($"Duplicate AtlasNet prefab ID '{prefab.PrefabId}' in Network Prefabs Lists");
                        }
                        prefabRegistry.Add(prefab.PrefabId, prefab);
                    }
                }
            }
            if (playerPrefab != null &&
                (!prefabRegistry.TryGetValue(playerPrefab.PrefabId, out var registeredPlayer) || registeredPlayer != playerPrefab))
                throw new InvalidOperationException($"AtlasNet Player Prefab '{playerPrefab.name}' must be registered in a Network Prefabs List assigned to NetworkManager");
            FingerprintRegistry();
        }

        // Native adapters deliver lifecycle notifications on Unity's main thread.
        // Keep GameObject ownership here so replacing routing does not replace the Unity component.
        private NetworkObject InstantiateReplica(NetworkObject prefab, SessionId owner, Vector3 position, Quaternion rotation)
        {
            if (prefabHandler != null && prefabHandler.TryInstantiate(prefab, owner, position, rotation, out var pooled))
                return pooled;
            return Instantiate(prefab, position, rotation);
        }

        internal NetworkObject CreateReplica(NetworkObject prefab, EntityId id, SessionId owner,
            Vector3 position, Quaternion rotation, ulong worker, uint epoch, NetReader snapshot = null, bool migration = false)
            => CreateReplica(prefab, id, owner, position, rotation, worker, epoch, snapshot, migration, null);
        void INetworkBackendHost.ValidatePrefabRegistry() => ValidatePrefabRegistry();
        NetworkObject INetworkBackendHost.CreateReplica(NetworkObject prefab, EntityId id, SessionId owner,
            Vector3 position, Quaternion rotation, ulong worker, uint epoch, NetReader snapshot, bool migration)
            => CreateReplica(prefab, id, owner, position, rotation, worker, epoch, snapshot, migration);

        // The dummy directory can retain newer variable deltas than its last full
        // worker snapshot. Apply those before gameplay's spawn callback, like NGO.
        internal NetworkObject CreateReplica(NetworkObject prefab, EntityId id, SessionId owner,
            Vector3 position, Quaternion rotation, ulong worker, uint epoch, NetReader snapshot, bool migration,
            Action<NetworkObject> initializeState)
        {
            if (Replicas.ContainsKey(id)) throw new InvalidOperationException($"Duplicate local replica {id}");
            var obj = InstantiateReplica(prefab, owner, position, rotation);
            try
            {
                obj.Initialize(this, id, owner, deferSpawnCallbacks: true);
                obj.SetSimulationAuthority(worker, epoch);
                if (snapshot != null) { if(migration)obj.ReadHandoff(snapshot);else obj.ReadSnapshot(snapshot); }
                Replicas.Add(id, obj);
                initializeState?.Invoke(obj);
                obj.CompleteSpawn();
                ResolvePendingChildren(obj);
                return obj;
            }
            catch
            {
                Replicas.Remove(id);
                DestroyReplicaObject(obj);
                throw;
            }
        }

        internal void DestroyReplicaObject(NetworkObject obj)
        {
            if (obj == null) return;
            if (obj.IsSpawned)
            {
                DetachReplicaChildren(obj);
                obj.Shutdown();
            }
            if (prefabHandler != null && prefabHandler.TryDestroy(obj)) return;
            obj.gameObject.SetActive(false);
            Destroy(obj.gameObject);
        }

        // Adapter API matching native extract/restore callbacks. Capturing does
        // not delete the source; the backend commits or rolls back residency.
        internal byte[] CaptureMigrationState(EntityId id)
        {
            if(!Replicas.TryGetValue(id,out var obj))throw new InvalidOperationException($"No replica {id} to capture.");
            using var writer=new NetWriter();obj.WriteHandoff(writer);return writer.ToArray();
        }
        byte[] INetworkBackendHost.CaptureMigrationState(EntityId id) => CaptureMigrationState(id);
        internal NetworkObject RestoreMigratedReplica(NetworkObject prefab,EntityId id,SessionId owner,ulong worker,uint epoch,byte[] payload)
        {
            using var reader=new NetReader(payload);
            return CreateReplica(prefab,id,owner,Vector3.zero,Quaternion.identity,worker,epoch,reader,migration:true);
        }
        NetworkObject INetworkBackendHost.RestoreMigratedReplica(NetworkObject prefab, EntityId id, SessionId owner, ulong worker, uint epoch, byte[] payload)
            => RestoreMigratedReplica(prefab, id, owner, worker, epoch, payload);
        internal void DispatchBackendRpc(EntityId id,byte behaviour,uint method,byte[] payload,SessionId sender,RpcDestination destination,SessionId target=default)
        {
            GetReplicaBehaviour<NetworkBehaviour>(id, behaviour)?.ReceiveRpc(method, payload, sender, destination, target);
        }
        void INetworkBackendHost.DispatchBackendRpc(EntityId id, byte behaviour, uint method, byte[] payload, SessionId sender, RpcDestination destination, SessionId target)
            => DispatchBackendRpc(id, behaviour, method, payload, sender, destination, target);

        internal void RemoveReplica(EntityId id)
        {
            pendingParents.Remove(id);
            if (!Replicas.TryGetValue(id, out var obj)) return;
            Replicas.Remove(id);
            DestroyReplicaObject(obj);
        }
        void INetworkBackendHost.RemoveReplica(EntityId id) => RemoveReplica(id);
    }
}
