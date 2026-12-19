using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class SpatialNetworking : NetworkBehaviour
    {
        // Call on the target replica from the worker simulating the source.
        public void HitFrom(NetworkObject source)
        {
            if (!IsSpawned || !IsServer || !source || !source.HasAuthority ||
                source.Manager != NetworkManager) return;

            SendAuthorityFrom(source, nameof(ReceiveHitRpc), source.EntityId.Value);
        }

        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Server)]
        private void ReceiveHitRpc(ulong sourceId)
        {
            if (!HasAuthority) return;
            // Validate game rules here. The source might be outside this worker's interest.
            Debug.Log($"Hit from {sourceId} on worker {NetworkObject.SimulationWorker}");
        }

        public bool CanSimulateHere(AtlasNet.EntityId id) =>
            IsSpawned && NetworkManager.TryGet(id, out var replica) && replica.HasAuthority;
    }
}
