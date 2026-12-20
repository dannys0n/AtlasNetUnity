using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;

namespace AtlasNet
{
    /// <summary>Adapter-facing host callbacks implemented explicitly by <see cref="NetworkManager"/> so backend plumbing stays out of gameplay autocomplete.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface INetworkBackendHost
    {
        NetworkManager.ConnectionApprovalResponse EvaluateConnectionApproval(SessionId id, byte[] payload,
            bool isSpectator = false, bool requiresPlayerObject = true, string ticketUserId = null);
        void UpdateConnectedClients(IReadOnlyList<SessionId> sessions);
        void ReportDisconnectReason(string reason);
        void ReportTransportFailure(string reason);
        void DispatchNamedMessage(SessionId sender, ulong messageId, byte[] payload);
        void TickBackendReplicas();
        byte[] CaptureReplicaSnapshot(EntityId id, SessionId recipient);
        void ApplyBackendReplicaSnapshot(EntityId id, NetReader snapshot);
        void SetBackendReplicaAuthority(EntityId id, ulong worker, uint epoch);
        void SetBackendReplicaOwner(EntityId id, SessionId newOwner);
        void SetBackendReplicaParent(EntityId id, EntityId parentId, bool worldPositionStays = true);
        void DispatchBackendVariable(EntityId id, byte behaviour, ushort variable, byte[] payload);
        void DispatchBackendTransform(EntityId id, byte behaviour, byte flags, Vector3 position, Quaternion rotation, Vector3 scale = default);
        void DispatchBackendAnimator(EntityId id, byte behaviour, byte[] payload);
        void ValidatePrefabRegistry();
        NetworkObject CreateReplica(NetworkObject prefab, EntityId id, SessionId owner,
            Vector3 position, Quaternion rotation, ulong worker, uint epoch, NetReader snapshot = null, bool migration = false);
        byte[] CaptureMigrationState(EntityId id);
        NetworkObject RestoreMigratedReplica(NetworkObject prefab, EntityId id, SessionId owner, ulong worker, uint epoch, byte[] payload);
        void DispatchBackendRpc(EntityId id, byte behaviour, uint method, byte[] payload, SessionId sender, RpcDestination destination, SessionId target = default);
        void RemoveReplica(EntityId id);
    }
}
