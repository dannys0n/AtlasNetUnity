using System.Collections.Generic;
using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class SpawnExamples : NetworkBehaviour
    {
        [SerializeField] NetworkObject registeredPrefab;

        public NetworkObject SpawnAt(Vector3 position)
        {
            if (!HasAuthority) return null;
            return NetworkManager.Spawn(registeredPrefab, position, Quaternion.identity);
        }

        // The origin can move between shards. Persist a claim for one-time setup.
        public NetworkObject SpawnOnOriginShard(Vector3 position)
        {
            if (!NetworkManager || !NetworkManager.IsOriginShard) return null;
            return NetworkManager.Spawn(registeredPrefab, position, Quaternion.identity);
        }

        public void SetOwner(SessionId newOwner)
        {
            // For a separate prop, transfers input ownership (OwnerSession) without moving simulation authority.
            if (HasAuthority) NetworkObject.ChangeOwnership(newOwner);
        }

        public void ClearOwner()
        {
            if (HasAuthority) NetworkObject.RemoveOwnership();
        }

        public bool AttachTo(NetworkObject parent)
        {
            return HasAuthority && NetworkObject.TrySetParent(parent, worldPositionStays: true);
        }

        public bool Detach()
        {
            return HasAuthority && NetworkObject.TryRemoveParent(worldPositionStays: true);
        }

        public bool TryResolveBehaviour<T>(NetworkBehaviourReference reference, out T behaviour) where T : NetworkBehaviour
        {
            return reference.TryGet(out behaviour, NetworkManager);
        }

        public void SetVisibleTo(SessionId viewer, bool visible)
        {
            if (!HasAuthority) return;
            if (visible) NetworkObject.NetworkShow(viewer);
            else NetworkObject.NetworkHide(viewer);
        }

        // Register before spawning so spatial interest churn reuses pooled instances.
        public void RegisterPool(NetworkManager manager)
        {
            if (manager && registeredPrefab)
                manager.PrefabHandler.AddHandler(registeredPrefab, new SimplePrefabPool(registeredPrefab));
        }

        public void Remove()
        {
            if (HasAuthority) NetworkObject.Despawn();
        }

        private sealed class SimplePrefabPool : INetworkPrefabInstanceHandler
        {
            private readonly NetworkObject prefab;
            private readonly Queue<NetworkObject> pool = new();
            public SimplePrefabPool(NetworkObject prefab) => this.prefab = prefab;

            public NetworkObject Instantiate(SessionId ownerClientId, Vector3 position, Quaternion rotation)
            {
                var instance = pool.Count > 0 ? pool.Dequeue() : Object.Instantiate(prefab);
                instance.transform.SetPositionAndRotation(position, rotation);
                instance.gameObject.SetActive(true);
                return instance;
            }

            public void Destroy(NetworkObject networkObject)
            {
                networkObject.gameObject.SetActive(false);
                pool.Enqueue(networkObject);
            }
        }
    }
}
