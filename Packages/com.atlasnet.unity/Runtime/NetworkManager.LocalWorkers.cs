using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;

namespace AtlasNet
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    public enum HandoffDebugState { None, Entering, Exiting }

    /// <summary>Optional local diagnostics; never used to decide authority.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface IHandoffDebugProvider
    {
        HandoffDebugState GetHandoffStateForDebug(NetworkObject obj);
    }

    public sealed partial class NetworkManager
    {
        public bool IsWorker => Backend.IsWorker;
        public ulong LocalShardId => Backend.LocalWorkerId;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ulong LocalWorkerId => LocalShardId;
        public int WorkerCount => Backend.WorkerCount;
        public int PendingHandoffCount => Backend.PendingHandoffCount;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public IReadOnlyList<Vector2> LocalRegion => (Backend as IShardDiagnostics)?.LocalRegion ?? System.Array.Empty<Vector2>();
        [EditorBrowsable(EditorBrowsableState.Never)]
        public int LocalRegionVersion => (Backend as IShardDiagnostics)?.LocalRegionVersion ?? default;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public IReadOnlyList<Vector2> ClientDebugRegion => (Backend as IShardDiagnostics)?.ClientDebugRegion ?? System.Array.Empty<Vector2>();
        [EditorBrowsable(EditorBrowsableState.Never)]
        public EntityId ClientDebugRegionEntity => (Backend as IShardDiagnostics)?.ClientDebugRegionEntity ?? default;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ulong ClientDebugRegionWorker => (Backend as IShardDiagnostics)?.ClientDebugRegionWorker ?? default;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public uint ClientDebugRegionEpoch => (Backend as IShardDiagnostics)?.ClientDebugRegionEpoch ?? default;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public int ClientDebugRegionVersion => (Backend as IShardDiagnostics)?.ClientDebugRegionVersion ?? default;
        public int LocalAuthorityCount => Backend.LocalAuthorityCount;
        public int GhostCount => Backend.GhostCount;

        [EditorBrowsable(EditorBrowsableState.Never)]
        public HandoffDebugState GetHandoffStateForDebug(NetworkObject obj)
            => Backend is IHandoffDebugProvider debug ? debug.GetHandoffStateForDebug(obj) : HandoffDebugState.None;

        [EditorBrowsable(EditorBrowsableState.Never)]
        public bool SetClientDebugRegionEnabled(NetworkObject ownedPlayer, bool enabled) => (Backend as IShardDiagnostics)?.SetClientDebugRegionEnabled(ownedPlayer, enabled) ?? false;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public bool RequestLocalRegionForDebug() => (Backend as IShardDiagnostics)?.RequestLocalRegionForDebug() ?? false;
        /// <summary>Include coordinator replicas held only for viewer interest in the local debug view. Does not change subscriptions.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public bool ShowViewerInterestForDebug { get; set; } = true;
        [EditorBrowsable(EditorBrowsableState.Never)]
        public bool ShouldRenderWorkerCopyForDebug(NetworkObject obj) => (Backend as IShardDiagnostics)?.ShouldRenderWorkerCopyForDebug(obj) ?? false;
    }
}
