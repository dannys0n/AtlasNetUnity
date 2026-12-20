using System;
using System.Collections.Generic;
using UnityEngine;

namespace AtlasNet
{
    /// <summary>Customize spawning and destruction of registered network prefabs (for example object pooling), matching NGO's contract.</summary>
    public interface INetworkPrefabInstanceHandler
    {
        NetworkObject Instantiate(SessionId ownerClientId, Vector3 position, Quaternion rotation);
        void Destroy(NetworkObject networkObject);
    }

    /// <summary>Registers custom instantiate/destroy handlers per network prefab for pooling and reuse.</summary>
    public sealed class NetworkPrefabHandler
    {
        private readonly Dictionary<string, INetworkPrefabInstanceHandler> handlers =
            new Dictionary<string, INetworkPrefabInstanceHandler>(StringComparer.Ordinal);
        private readonly Dictionary<NetworkObject, INetworkPrefabInstanceHandler> activeInstances =
            new Dictionary<NetworkObject, INetworkPrefabInstanceHandler>();

        public bool AddHandler(GameObject prefab, INetworkPrefabInstanceHandler instanceHandler)
        {
            if (prefab == null) throw new ArgumentNullException(nameof(prefab));
            var networkObject = prefab.GetComponent<NetworkObject>();
            if (networkObject == null)
                throw new ArgumentException($"Prefab '{prefab.name}' does not have a {nameof(NetworkObject)} component.", nameof(prefab));
            return AddHandler(networkObject, instanceHandler);
        }

        public bool AddHandler(NetworkObject prefab, INetworkPrefabInstanceHandler instanceHandler)
        {
            if (prefab == null) throw new ArgumentNullException(nameof(prefab));
            return AddHandler(prefab.PrefabId, instanceHandler);
        }

        public bool AddHandler(string prefabId, INetworkPrefabInstanceHandler instanceHandler)
        {
            if (string.IsNullOrWhiteSpace(prefabId))
                throw new ArgumentException("A valid prefab ID is required.", nameof(prefabId));
            if (instanceHandler == null) throw new ArgumentNullException(nameof(instanceHandler));
            if (handlers.ContainsKey(prefabId)) return false;
            handlers.Add(prefabId, instanceHandler);
            return true;
        }

        public bool RemoveHandler(GameObject prefab)
        {
            if (prefab == null) return false;
            var networkObject = prefab.GetComponent<NetworkObject>();
            return networkObject != null && RemoveHandler(networkObject.PrefabId);
        }

        public bool RemoveHandler(NetworkObject prefab) => prefab != null && RemoveHandler(prefab.PrefabId);

        public bool RemoveHandler(string prefabId)
        {
            if (string.IsNullOrWhiteSpace(prefabId)) return false;
            return handlers.Remove(prefabId);
        }

        public bool HasHandler(NetworkObject prefab) => prefab != null && HasHandler(prefab.PrefabId);

        public bool HasHandler(string prefabId) =>
            !string.IsNullOrWhiteSpace(prefabId) && handlers.ContainsKey(prefabId);

        internal bool TryInstantiate(NetworkObject prefab, SessionId owner, Vector3 position, Quaternion rotation, out NetworkObject instance)
        {
            instance = null;
            if (prefab == null || string.IsNullOrWhiteSpace(prefab.PrefabId) ||
                !handlers.TryGetValue(prefab.PrefabId, out var handler))
                return false;

            instance = handler.Instantiate(owner, position, rotation);
            if (instance == null)
                throw new InvalidOperationException($"Prefab handler for '{prefab.name}' returned null.");
            if (instance.IsSpawned)
                throw new InvalidOperationException($"Prefab handler for '{prefab.name}' returned an already-spawned NetworkObject.");
            activeInstances[instance] = handler;
            return true;
        }

        internal bool TryDestroy(NetworkObject instance)
        {
            if (instance == null) return false;
            if (activeInstances.TryGetValue(instance, out var handler))
            {
                activeInstances.Remove(instance);
                handler.Destroy(instance);
                return true;
            }
            if (!string.IsNullOrWhiteSpace(instance.PrefabId) &&
                handlers.TryGetValue(instance.PrefabId, out handler))
            {
                handler.Destroy(instance);
                return true;
            }
            return false;
        }
    }
}
