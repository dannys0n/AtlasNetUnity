using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    // Place this on a scene object before connecting. A rejected replica cannot install its own filter.
    public sealed class ReplicaFiltering : MonoBehaviour
    {
        [SerializeField] NetworkManager manager;
        [SerializeField] NetworkObject optionalPrefab;
        [SerializeField] bool includeOptional = true;

        void OnEnable() => manager.ClientReplicaFilter = Include;

        void OnDisable()
        {
            if (manager && manager.ClientReplicaFilter == Include)
                manager.ClientReplicaFilter = null;
        }

        // Native client creation only. Owned objects bypass this filter.
        // Existing replicas, server interest and access permissions are unchanged.
        bool Include(NetworkObject prefab, AtlasNet.EntityId id, SessionId owner) =>
            includeOptional || prefab != optionalPrefab;
    }
}
