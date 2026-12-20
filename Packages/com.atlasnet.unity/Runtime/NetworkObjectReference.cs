using System;
using UnityEngine;

namespace AtlasNet
{
    /// <summary>Serializable reference to a spawned NetworkObject by its stable EntityId.
    /// In AtlasNet, TryGet returns false when the entity is absent or outside this peer's interest.</summary>
    public struct NetworkObjectReference : INetworkSerializable, IEquatable<NetworkObjectReference>
    {
        private EntityId entityId;

        public EntityId EntityId => entityId;
        public ulong NetworkObjectId => entityId.Value;
        public bool IsNull => entityId.Value == 0;

        public NetworkObjectReference(EntityId entityId)
        {
            this.entityId = entityId;
        }

        public NetworkObjectReference(NetworkObject networkObject)
        {
            if (networkObject == null)
            {
                entityId = default;
                return;
            }
            if (!networkObject.IsSpawned)
                throw new ArgumentException($"{nameof(NetworkObjectReference)} can only be created from spawned {nameof(NetworkObject)}s.");
            entityId = networkObject.EntityId;
        }

        public NetworkObjectReference(GameObject gameObject)
        {
            if (gameObject == null)
            {
                entityId = default;
                return;
            }
            var networkObject = gameObject.GetComponent<NetworkObject>();
            if (networkObject == null)
                throw new ArgumentException($"Cannot create {nameof(NetworkObjectReference)} from {nameof(GameObject)} without a {nameof(NetworkObject)} component.");
            if (!networkObject.IsSpawned)
                throw new ArgumentException($"{nameof(NetworkObjectReference)} can only be created from spawned {nameof(NetworkObject)}s.");
            entityId = networkObject.EntityId;
        }

        public bool TryGet(out NetworkObject networkObject, NetworkManager networkManager = null)
        {
            networkObject = Resolve(this, networkManager);
            return networkObject != null;
        }

        public bool TryGet<T>(out T component, NetworkManager networkManager = null) where T : Component
        {
            if (TryGet(out var networkObject, networkManager))
                return networkObject.TryGetComponent(out component);
            component = null;
            return false;
        }

        private static NetworkObject Resolve(NetworkObjectReference reference, NetworkManager networkManager)
        {
            if (reference.entityId.Value == 0) return null;
            var manager = networkManager != null ? networkManager : NetworkManager.Singleton;
            if (manager != null && manager.TryGet(reference.entityId, out var obj))
                return obj;
            return null;
        }

        public void NetworkSerialize(NetBufferSerializer serializer)
        {
            serializer.SerializeValue(ref entityId);
        }

        public bool Equals(NetworkObjectReference other) => entityId.Equals(other.entityId);
        public override bool Equals(object obj) => obj is NetworkObjectReference other && Equals(other);
        public override int GetHashCode() => entityId.GetHashCode();
        public override string ToString() => IsNull ? "Null" : entityId.ToString();

        public static bool operator ==(NetworkObjectReference left, NetworkObjectReference right) => left.Equals(right);
        public static bool operator !=(NetworkObjectReference left, NetworkObjectReference right) => !left.Equals(right);

        public static implicit operator NetworkObject(NetworkObjectReference reference) => Resolve(reference, null);
        public static implicit operator NetworkObjectReference(NetworkObject networkObject) => new NetworkObjectReference(networkObject);
        public static implicit operator GameObject(NetworkObjectReference reference)
        {
            var networkObject = Resolve(reference, null);
            return networkObject != null ? networkObject.gameObject : null;
        }
        public static implicit operator NetworkObjectReference(GameObject gameObject) => new NetworkObjectReference(gameObject);
        public static implicit operator EntityId(NetworkObjectReference reference) => reference.entityId;
        public static implicit operator NetworkObjectReference(EntityId id) => new NetworkObjectReference(id);
    }
}
