using System;
using UnityEngine;

namespace AtlasNet
{
    [AddComponentMenu("AtlasNet/Network Object")]
    [DisallowMultipleComponent]
    public sealed class NetworkObject : MonoBehaviour
    {
        // Generated from the prefab asset's Unity identity in the editor. This is a
        // lookup key shared by builds, not the runtime identity of a spawned entity.
        [SerializeField, HideInInspector] private string prefabId;
        [SerializeField, Tooltip("Send the root position and rotation when a native client creates this replica. NetworkTransform channels remain independent.")]
        private bool synchronizeTransform = true;
        public bool SynchronizeTransform => synchronizeTransform;
        public bool IsOwnedByServer => IsSpawned && OwnerSession.Value == 0;
        public bool IsGhost => IsSpawned && Manager.IsServer && SimulationWorker != Manager.LocalWorkerId;
        private NetworkBehaviour[] behaviours;
        private bool completedSpawn;
        private Rigidbody body;
        public string PrefabId
        {
            get
            {
#if UNITY_EDITOR
                RefreshPrefabId();
#endif
                return prefabId;
            }
        }
        public EntityId EntityId { get; private set; }
        public SessionId OwnerSession { get; private set; }
        /// <summary>Local development worker currently simulating this entity. Zero is the first server.</summary>
        public ulong SimulationWorker { get; private set; }
        /// <summary>Increases on every committed simulation-authority transfer.</summary>
        public uint AuthorityEpoch { get; private set; }
        public NetworkManager Manager { get; private set; }
        public bool IsSpawned => Manager != null;
        public bool IsOwner => IsSpawned && Manager.IsClient && OwnerSession == Manager.LocalSession;
        public bool IsPlayerObject => IsSpawned && OwnerSession.Value != 0 && Manager.PlayerPrefab &&
            Manager.PlayerPrefab.prefabId == prefabId && !string.IsNullOrEmpty(prefabId);
        public bool IsLocalPlayer => IsPlayerObject && IsOwner;

        public NetworkObject SpawnAsPlayerObject(SessionId owner, NetworkManager manager = null)
        {
            manager ??= NetworkManager.Singleton;
            if (!manager) throw new InvalidOperationException("A running NetworkManager is required.");
            return manager.SpawnPlayerObject(this, owner);
        }

        public void NetworkShow(SessionId session) => RequireAuthority().ShowTo(this, session);
        public void NetworkHide(SessionId session) => RequireAuthority().HideFrom(this, session);

        private NetworkManager RequireAuthority()
        {
            if (!HasAuthority) throw new InvalidOperationException("Visibility requires simulation authority.");
            return Manager;
        }

        public bool HasAuthority => IsSpawned && Manager.CanSimulate(this);
        internal NetworkBehaviour[] Behaviours => behaviours;
        internal bool HasCompletedSpawn => completedSpawn;
        internal Vector3 SimulationPosition => body && !body.isKinematic ? body.position : transform.position;
        internal Quaternion SimulationRotation => body && !body.isKinematic ? body.rotation : transform.rotation;

#if UNITY_EDITOR
        private void OnValidate() => RefreshPrefabId();

        private void RefreshPrefabId()
        {
            // Prefab instances inherit their source key; scene objects are not
            // registered spawnable prefabs. Only the asset gets a generated key.
            if (!UnityEditor.PrefabUtility.IsPartOfPrefabAsset(this)) return;
            var globalId = UnityEditor.GlobalObjectId.GetGlobalObjectIdSlow(this);
            if (globalId.identifierType == 0) return; // Asset not saved yet.
            string generated = globalId.ToString();
            if (prefabId == generated) return;
            prefabId = generated;
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif

        internal void Initialize(NetworkManager manager, EntityId id, SessionId owner, bool deferSpawnCallbacks = false)
        {
            if (IsSpawned) throw new InvalidOperationException("NetworkObject was already spawned");
            Manager = manager;
            EntityId = id;
            OwnerSession = owner;
            body = GetComponent<Rigidbody>();
            behaviours = GetComponents<NetworkBehaviour>();
            if (behaviours.Length > byte.MaxValue)
                throw new InvalidOperationException("Too many NetworkBehaviours on one object");
            for (int i = 0; i < behaviours.Length; i++) behaviours[i].Initialize(this, (byte)i);
            if (!deferSpawnCallbacks) CompleteSpawn();
        }

        internal void CompleteSpawn()
        {
            completedSpawn = true;
            foreach (var behaviour in behaviours)
            {
                behaviour.OnNetworkSpawn();
                if (!completedSpawn) return;
            }
            foreach (var behaviour in behaviours)
            {
                behaviour.InvokeNetworkPostSpawn();
                if (!completedSpawn) return;
            }
        }

        internal void SetSimulationAuthority(ulong worker, uint epoch)
        {
            if (epoch < AuthorityEpoch) throw new InvalidOperationException($"Stale authority epoch for entity {EntityId}");
            if (completedSpawn && epoch == AuthorityEpoch && worker != SimulationWorker)
                throw new InvalidOperationException($"Conflicting authority at epoch {epoch} for entity {EntityId}");
            bool changed = SimulationWorker != worker || AuthorityEpoch != epoch;
            SimulationWorker = worker;
            AuthorityEpoch = epoch;
            if (changed && completedSpawn)
                NotifySimulationAuthorityChanged();
        }

        internal void NotifySimulationAuthorityChanged()
        {
            if (completedSpawn)
                foreach (var behaviour in behaviours) behaviour.OnSimulationAuthorityChanged();
        }

        internal void WriteHandoff(NetWriter writer)
        {
            writer.Write(SimulationPosition);
            writer.Write(SimulationRotation);
            WriteSnapshot(writer, OwnerSession);
            foreach (var behaviour in behaviours)
            {
                using (var state = new NetWriter())
                {
                    behaviour.WriteHandoff(state);
                    writer.WriteBytes(state.ToArray());
                }
            }
        }

        internal void ReadHandoff(NetReader reader)
        {
            Vector3 position = reader.ReadVector3();
            Quaternion rotation = reader.ReadQuaternion();
            transform.SetPositionAndRotation(position, rotation);
            if (body)
            {
                body.position = position;
                body.rotation = rotation;
            }
            ReadSnapshot(reader);
            foreach (var behaviour in behaviours)
            {
                using (var state = new NetReader(reader.ReadBytes()))
                {
                    behaviour.ReadHandoff(state);
                    if (state.HasRemaining)
                        throw new InvalidOperationException($"Extra handoff state for {behaviour.GetType().Name}");
                }
            }
        }

        internal void WriteOwnerState(NetWriter writer)
        {
            writer.Write((byte)behaviours.Length);
            foreach (var behaviour in behaviours) behaviour.WriteOwnerState(writer);
        }

        internal void ReadOwnerState(NetReader reader)
        {
            int count = reader.ReadByte();
            if (count != behaviours.Length)
                throw new InvalidOperationException($"Owner-state behaviour count differs for entity {EntityId}");
            foreach (var behaviour in behaviours) behaviour.ReadOwnerState(reader);
        }

        internal void Shutdown()
        {
            if (completedSpawn)
            {
                completedSpawn = false;
                foreach (var behaviour in behaviours) behaviour.OnNetworkPreDespawn();
                foreach (var behaviour in behaviours) behaviour.OnNetworkDespawn();
            }
            Manager = null;
        }

        public void Despawn()
        {
            if (!IsSpawned) throw new InvalidOperationException("Object is not spawned");
            Manager.Despawn(this);
        }

        internal void WriteSnapshot(NetWriter writer, SessionId reader)
        {
            writer.Write((byte)behaviours.Length);
            foreach (var behaviour in behaviours)
            {
                writer.Write(behaviour.GetType().FullName);
                using (var data = new NetWriter())
                {
                    behaviour.WriteSnapshot(data, reader, true);
                    writer.WriteBytes(data.ToArray());
                }
            }
        }

        internal void ReadSnapshot(NetReader reader, Func<NetworkBehaviour, byte> select = null)
        {
            int count = reader.ReadByte();
            if (count != behaviours.Length)
                throw new InvalidOperationException($"Behaviour count differs for prefab {prefabId}: local {behaviours.Length}, remote {count}");
            for (int i = 0; i < count; i++)
            {
                string typeName = reader.ReadString();
                if (typeName != behaviours[i].GetType().FullName)
                    throw new InvalidOperationException($"Behaviour {i} differs for prefab {prefabId}: local {behaviours[i].GetType().FullName}, remote {typeName}");
                byte[] data = reader.ReadBytes();
                byte channels = select?.Invoke(behaviours[i]) ?? byte.MaxValue;
                if (channels != 0)
                    using (var content = new NetReader(data)) behaviours[i].ReadSnapshot(content, channels);
            }
        }
    }
}
