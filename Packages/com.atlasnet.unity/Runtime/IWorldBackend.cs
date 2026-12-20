using System;
using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;

namespace AtlasNet
{
    /// <summary>Optional late-frame send flush for backend adapters.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface IFlushableWorldBackend { void FlushSend(); }

    /// <summary>Optional transport metrics and presentation clock for backend adapters.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface IWorldBackendTelemetry
    {
        float TickInterpolation { get; }
        bool TryGetPeerMetrics(SessionId session, out long sent, out float ping);
    }

    // Semantic Unity/backend boundary, not a native ABI or a transport interface.
    // All operations and callbacks execute on Unity's main thread. A native bridge
    // must drain its inbound queue from PollAndTick before invoking Unity lifecycle code.
    public interface IWorldBackend
    {
        bool IsServer { get; }
        bool IsClient { get; }
        bool IsHost { get; }
        bool IsRunning { get; }
        IWorldStateStore WorldState { get; }
        bool SupportsNamedMessages { get; }
        int MaxNamedMessagePayloadSize { get; }
        SessionId LocalSession { get; }
        uint Tick { get; }
        int TrackedEntityCount { get; }
        int RemoteClientCount { get; }
        TransportCapabilities GetTransportCapabilities(SessionId peer);
        int ObserverCopies { get; }
        long BytesSent { get; }
        long BytesSentLastTick { get; }
        long AllocatedBytesLastTick { get; }
        double LastTickMilliseconds { get; }
        bool IsWorker { get; }
        ulong LocalWorkerId { get; }
        int WorkerCount { get; }
        int PendingHandoffCount { get; }
        int LocalAuthorityCount { get; }
        int GhostCount { get; }
        Func<SessionId, Vector3> PlayerSpawnPosition { get; set; }
        event Action<SessionId> SessionJoined;
        event Action<SessionId> SessionLeft;
        event Action ServerStarted;
        event Action<bool, bool> Stopped;
        void ValidateNamedMessageRecipient(SessionId recipient);
        void SendNamedMessage(SessionId recipient, ulong messageId, byte[] payload, NetworkDelivery delivery);
        void DisconnectClient(SessionId session, string reason = null);
        void PollAndTick(float deltaTime);
        void ValidateRegistry();
        void StartServer();
        void StartHost();
        void StartClient();
        void StartWorker();
        void Stop();
        NetworkObject Spawn(string prefabId, Vector3 position, Quaternion rotation, SessionId owner = default);
        NetworkObject Spawn(NetworkObject prefab, Vector3 position, Quaternion rotation, SessionId owner = default);
        void RequestSpawn(NetworkObject source, NetworkObject prefab, Vector3 position, Quaternion rotation, SessionId owner = default);
        void Despawn(NetworkObject obj);
        bool TryDespawn(EntityId id);
        void HideFrom(NetworkObject obj, SessionId session);
        void ShowTo(NetworkObject obj, SessionId session);
        void ChangeOwnership(NetworkObject obj, SessionId newOwner);
        bool TrySetParent(NetworkObject obj, EntityId parentId, bool worldPositionStays);
        bool CanSimulate(NetworkObject obj);
        void SendVariable(NetworkBehaviour behaviour, ushort id, INetworkVariable value);
        void SendRpc(NetworkBehaviour behaviour, RpcDestination destination, SessionId target, uint method, Action<NetWriter> write);
        void SendAuthorityInteraction(NetworkObject source, NetworkBehaviour target, uint method, Action<NetWriter> write);
        void SendTransform(NetworkTransform component, byte flags, Vector3 position, Quaternion rotation, Vector3 scale);
        void SendAnimator(NetworkAnimator component, byte[] payload);
    }
    /// <summary>Optional region visualization. Never used to determine authority.</summary>
    public interface IShardDiagnostics
    {
        IReadOnlyList<Vector2> LocalRegion { get; }
        int LocalRegionVersion { get; }
        IReadOnlyList<Vector2> ClientDebugRegion { get; }
        EntityId ClientDebugRegionEntity { get; }
        ulong ClientDebugRegionWorker { get; }
        uint ClientDebugRegionEpoch { get; }
        int ClientDebugRegionVersion { get; }
        bool SetClientDebugRegionEnabled(NetworkObject ownedPlayer, bool enabled);
        bool RequestLocalRegionForDebug();
        bool ShouldRenderWorkerCopyForDebug(NetworkObject obj);
    }

}
