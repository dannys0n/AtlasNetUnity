using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class SpatialNetworking : NetworkBehaviour
    {
        // Call on the target replica from the shard simulating the source.
        public void HitFrom(NetworkObject source)
        {
            if (!IsSpawned || !IsServer || !source || !source.HasAuthority ||
                source.Manager != NetworkManager) return;

            SendAuthorityFrom(source, nameof(ReceiveHitRpc), (NetworkObjectReference)source);
        }

        [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Server)]
        private void ReceiveHitRpc(NetworkObjectReference source)
        {
            if (!HasAuthority) return;
            // Validate game rules here. The source might be outside this shard's interest.
            bool local = source.TryGet(out var sourceObject, NetworkManager);
            Debug.Log($"Hit from {source.EntityId} (resident here: {local}) on shard {SimulationShardId}");
        }

        public bool CanSimulateHere(AtlasNet.EntityId id) =>
            IsSpawned && NetworkManager.TryGet(id, out var replica) && replica.HasAuthority;
    }
}
