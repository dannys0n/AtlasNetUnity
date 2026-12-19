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

        public override void OnNetworkTick()
        {
            // IsServer alone does not identify the worker simulating this object.
            if (!HasAuthority) return;
            // Run authoritative simulation here.
        }

        public override void OnSimulationAuthorityChanged()
        {
            Debug.Log($"Worker {NetworkObject.SimulationWorker}, epoch {NetworkObject.AuthorityEpoch}");
        }

        public override void OnNetworkDespawn()
        {
            // Release any camera or UI references bound at spawn.
        }
    }
}
