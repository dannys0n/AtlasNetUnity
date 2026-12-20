using System;

namespace AtlasNet
{
    /// <summary>Serializable reference to a specific NetworkBehaviour on a spawned NetworkObject.
    /// In AtlasNet, TryGet returns false when the entity is absent or outside this peer's interest.</summary>
    public struct NetworkBehaviourReference : INetworkSerializable, IEquatable<NetworkBehaviourReference>
    {
        private EntityId entityId;
        private byte behaviourIndex;

        public EntityId EntityId => entityId;
        public ulong NetworkObjectId => entityId.Value;
        public byte BehaviourIndex => behaviourIndex;
        public bool IsNull => entityId.Value == 0;

        public NetworkBehaviourReference(EntityId entityId, byte behaviourIndex)
        {
            this.entityId = entityId;
            this.behaviourIndex = behaviourIndex;
        }

        public NetworkBehaviourReference(NetworkBehaviour behaviour)
        {
            if (behaviour == null)
            {
                entityId = default;
                behaviourIndex = 0;
                return;
            }
            if (!behaviour.IsSpawned)
                throw new ArgumentException($"{nameof(NetworkBehaviourReference)} can only be created from spawned {nameof(NetworkBehaviour)}s.");
            entityId = behaviour.EntityId;
            behaviourIndex = behaviour.BehaviourIndex;
        }

        public bool TryGet(out NetworkBehaviour behaviour, NetworkManager networkManager = null)
        {
            behaviour = Resolve(this, networkManager);
            return behaviour != null;
        }

        public bool TryGet<T>(out T behaviour, NetworkManager networkManager = null) where T : NetworkBehaviour
        {
            if (Resolve(this, networkManager) is T typed)
            {
                behaviour = typed;
                return true;
            }
            behaviour = null;
            return false;
        }

        private static NetworkBehaviour Resolve(NetworkBehaviourReference reference, NetworkManager networkManager)
        {
            if (reference.entityId.Value == 0) return null;
            var manager = networkManager != null ? networkManager : NetworkManager.Singleton;
            if (manager == null || !manager.TryGet(reference.entityId, out var obj)) return null;
            if (obj.Behaviours == null || reference.behaviourIndex >= obj.Behaviours.Length) return null;
            return obj.Behaviours[reference.behaviourIndex];
        }

        public void NetworkSerialize(NetBufferSerializer serializer)
        {
            serializer.SerializeValue(ref entityId);
            serializer.SerializeValue(ref behaviourIndex);
        }

        public bool Equals(NetworkBehaviourReference other) =>
            entityId.Equals(other.entityId) && behaviourIndex == other.behaviourIndex;
        public override bool Equals(object obj) => obj is NetworkBehaviourReference other && Equals(other);
        public override int GetHashCode() => unchecked((entityId.GetHashCode() * 397) ^ behaviourIndex);
        public override string ToString() => IsNull ? "Null" : $"{entityId}:{behaviourIndex}";

        public static bool operator ==(NetworkBehaviourReference left, NetworkBehaviourReference right) => left.Equals(right);
        public static bool operator !=(NetworkBehaviourReference left, NetworkBehaviourReference right) => !left.Equals(right);

        public static implicit operator NetworkBehaviour(NetworkBehaviourReference reference) => Resolve(reference, null);
        public static implicit operator NetworkBehaviourReference(NetworkBehaviour behaviour) => new NetworkBehaviourReference(behaviour);
    }
}
