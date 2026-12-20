using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class LifecycleExamples : NetworkBehaviour
    {
        public override void OnNetworkSpawn()
        {
            // IsOwner also covers other controlled objects, such as a vehicle.
            if (IsLocalPlayer) Debug.Log("Bind the camera to this player.");
            if (IsOwner) Debug.Log("Enable local input for this object.");
        }

        protected override void OnNetworkPostSpawn()
        {
            // Sibling components have finished their own OnNetworkSpawn setup.
            Debug.Log($"Entity {EntityId} spawned on shard {SimulationShardId}.");
        }

        public override void OnNetworkTick()
        {
            // IsServer alone does not identify the shard simulating this object.
            if (!HasAuthority) return;
            // Run authoritative simulation here.
        }

        public override void OnSimulationAuthorityChanged()
        {
            // Simulation moved to a different shard; OwnerSession stays unchanged.
            Debug.Log($"Shard {SimulationShardId}, epoch {AuthorityEpoch}");
        }

        public override void OnGainedOwnership() => Debug.Log("Local client gained input ownership.");
        public override void OnLostOwnership() => Debug.Log("Local client lost input ownership.");

        public override void OnOwnershipChanged(SessionId previousOwner, SessionId currentOwner)
        {
            // Input ownership (OwnerSession) is distinct from simulation authority (SimulationShardId).
            Debug.Log($"Owner changed: {previousOwner} -> {currentOwner}");
        }

        public override void OnNetworkObjectParentChanged(NetworkObject parentNetworkObject)
        {
            Debug.Log(parentNetworkObject ? $"Parented to {parentNetworkObject.EntityId}" : "Unparented.");
        }

        public override void OnNetworkPreDespawn()
        {
            // Read sibling state before any component tears it down.
        }

        public override void OnNetworkDespawn()
        {
            // Release any camera or UI references bound at spawn.
        }
    }
}
