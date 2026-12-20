using System;
using System.Collections.Generic;
using System.Reflection;

namespace AtlasNet
{
    public interface INetworkVariable
    {
        NetworkVariableReadPermission ReadPermission { get; }
        NetworkVariableWritePermission WritePermission { get; }
        void Write(NetWriter writer);
        void Read(NetReader reader);
    }

    public enum NetworkVariableReadPermission { Everyone, Owner }
    public enum NetworkVariableWritePermission { Server, Owner }

    /// <summary>A persistent value. The server keeps its current value for new observers.</summary>
    [Serializable]
    public sealed class NetworkVariable<T> : INetworkVariableInternal
    {
        private NetworkBehaviour behaviour;
        private ushort id;
        [UnityEngine.SerializeField] private T value;
        [UnityEngine.SerializeField] private NetworkVariableReadPermission readPermission = NetworkVariableReadPermission.Everyone;
        [UnityEngine.SerializeField] private NetworkVariableWritePermission writePermission = NetworkVariableWritePermission.Server;
        public NetworkVariableReadPermission ReadPermission => readPermission;
        public NetworkVariableWritePermission WritePermission => writePermission;
        public T Value
        {
            get
            {
                if (behaviour != null && behaviour.IsSpawned && readPermission == NetworkVariableReadPermission.Owner &&
                    !behaviour.HasAuthority && !behaviour.IsOwner)
                    throw new InvalidOperationException($"Only the owner can read {behaviour.GetType().Name} variable {id}");
                return value;
            }
            set => Set(value);
        }
        public event Action<T, T> Changed;
        public event Action<T, T> OnValueChanged
        {
            add => Changed += value;
            remove => Changed -= value;
        }

        public NetworkVariable() : this(default) { }
        public NetworkVariable(T initial, NetworkVariableReadPermission readPerm = NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission writePerm = NetworkVariableWritePermission.Server)
        {
            value = initial;
            readPermission = readPerm;
            writePermission = writePerm;
        }

        internal NetworkVariable(NetworkBehaviour behaviour, ushort id, T initial)
        {
            value = initial;
            readPermission = NetworkVariableReadPermission.Everyone;
            writePermission = NetworkVariableWritePermission.Server;
            Bind(behaviour, id);
        }

        void INetworkVariableInternal.Bind(NetworkBehaviour owner, ushort variableId) => Bind(owner, variableId);

        internal void Bind(NetworkBehaviour owner, ushort variableId)
        {
            if (behaviour != null && behaviour != owner)
                throw new InvalidOperationException("A NetworkVariable cannot be shared by multiple behaviours");
            behaviour = owner;
            id = variableId;
        }

        public void Set(T next)
        {
            if (behaviour == null || behaviour.NetworkObject == null || !behaviour.IsSpawned)
                throw new InvalidOperationException("Cannot modify NetworkVariable before the NetworkObject is spawned. Initialize it at declaration or modify it in OnNetworkSpawn() or later (not Awake/Start).");
            bool allowed = writePermission == NetworkVariableWritePermission.Server
                ? behaviour.HasAuthority : behaviour.IsOwner;
            if (!allowed)
                throw new InvalidOperationException($"Only {writePermission} can write {behaviour.GetType().Name} variable {id}");
            if (EqualityComparer<T>.Default.Equals(value, next)) return;
            Apply(next);
            behaviour.NetworkObject.Manager.SendVariable(behaviour, id, this);
        }

        private void Apply(T next)
        {
            if (EqualityComparer<T>.Default.Equals(value, next)) return;
            T old = value;
            value = next;
            Changed?.Invoke(old, next);
        }

        void INetworkVariable.Write(NetWriter writer) => NetValueCodec<T>.Write(writer, value);
        void INetworkVariable.Read(NetReader reader) => Apply(NetValueCodec<T>.Read(reader));
    }

    /// <summary>Attach to the same GameObject as NetworkObject.</summary>
    public abstract class NetworkBehaviour : UnityEngine.MonoBehaviour
    {
        private sealed class RpcEntry
        {
            public readonly MethodInfo Method;
            public readonly uint Id;
            public readonly SendTo SendTo;
            public readonly RpcDestination Destination;
            public readonly RpcInvokePermission Permission;
            public readonly NetworkDelivery Delivery;
            public readonly bool HasTarget;
            public readonly bool HasSender;
            public readonly int FirstPayloadParameter;
            public readonly int PayloadCount;
            public readonly Type[] PayloadTypes;
            public readonly int TotalParameterCount;

            public RpcEntry(MethodInfo method, RpcAttribute attribute)
            {
                Method = method;
                SendTo = attribute.Target;
                Destination = RpcMethods.DestinationOf(SendTo);
                Permission = attribute.InvokePermission;
                Delivery = (NetworkDelivery)attribute.Delivery;
                Id = RpcMethods.IdOf(method);
                var parameters = method.GetParameters();
                TotalParameterCount = parameters.Length;
                HasTarget = SendTo == SendTo.SpecifiedInParams;
                HasSender = Destination == RpcDestination.Authority &&
                    parameters.Length > 0 && parameters[parameters.Length - 1].ParameterType == typeof(SessionId);
                FirstPayloadParameter = HasTarget ? 1 : 0;
                PayloadCount = TotalParameterCount - FirstPayloadParameter - (HasSender ? 1 : 0);
                PayloadTypes = new Type[PayloadCount];
                for (int i = 0; i < PayloadCount; i++)
                    PayloadTypes[i] = parameters[i + FirstPayloadParameter].ParameterType;
            }
        }

        private sealed class BehaviourTypeSchema
        {
            public readonly FieldInfo[] VariableFields;
            public readonly string[] VariableDeclaringNames;
            public readonly Dictionary<uint, MethodInfo> RpcMethodsById;
            public readonly Dictionary<uint, RpcEntry> RpcsById;
            public readonly Dictionary<string, RpcEntry> RpcsByName;

            public BehaviourTypeSchema(Type type)
            {
                var hierarchy = new List<Type>();
                for (var current = type; current != null && current != typeof(NetworkBehaviour); current = current.BaseType)
                    hierarchy.Add(current);
                hierarchy.Reverse();

                var fields = new List<FieldInfo>();
                var names = new List<string>();
                foreach (var declaringType in hierarchy)
                {
                    var declared = declaringType.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    Array.Sort(declared, (a, b) => string.CompareOrdinal(a.Name, b.Name));
                    foreach (var field in declared)
                    {
                        if (!typeof(INetworkVariable).IsAssignableFrom(field.FieldType)) continue;
                        fields.Add(field);
                        names.Add(declaringType.Name);
                    }
                }
                VariableFields = fields.ToArray();
                VariableDeclaringNames = names.ToArray();

                RpcMethodsById = new Dictionary<uint, MethodInfo>();
                RpcsById = new Dictionary<uint, RpcEntry>();
                RpcsByName = new Dictionary<string, RpcEntry>(StringComparer.Ordinal);
                var seen = new HashSet<MethodInfo>();
                for (var current = type; current != null && current != typeof(NetworkBehaviour); current = current.BaseType)
                {
                    foreach (var method in current.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        var attribute = method.GetCustomAttribute<RpcAttribute>();
                        if (attribute == null) continue;
                        var baseDef = method.GetBaseDefinition();
                        if (!seen.Add(baseDef)) continue;
                        RpcMethods.Validate(method, attribute.Target);
                        var entry = new RpcEntry(method, attribute);
                        if (RpcsById.ContainsKey(entry.Id))
                            throw new InvalidOperationException($"RPC ID collision on {type.Name}.{method.Name}");
                        RpcsById.Add(entry.Id, entry);
                        RpcMethodsById.Add(entry.Id, method);
                        // Store null sentinel on overload collision so callers get an ambiguity error.
                        if (RpcsByName.ContainsKey(method.Name)) RpcsByName[method.Name] = null;
                        else RpcsByName[method.Name] = entry;
                    }
                }
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, BehaviourTypeSchema> SchemaCache =
            new System.Collections.Concurrent.ConcurrentDictionary<Type, BehaviourTypeSchema>();

        private BehaviourTypeSchema schema;
        private readonly Dictionary<ushort, INetworkVariable> variables = new Dictionary<ushort, INetworkVariable>();
        private Dictionary<uint, MethodInfo> rpcMethods = new Dictionary<uint, MethodInfo>();
        private bool schemaBound;
        private string pendingRpcBody;
        public NetworkObject NetworkObject { get; private set; }
        public NetworkManager NetworkManager => NetworkObject?.Manager;
        public bool IsSpawned => NetworkObject != null && NetworkObject.IsSpawned;
        public bool IsServer => NetworkManager != null && NetworkManager.IsServer;
        public bool IsClient => NetworkManager != null && NetworkManager.IsClient;
        public bool IsHost => IsServer && IsClient;
        internal virtual bool SupportsPredictedPose => false;
        public bool HasAuthority => NetworkObject != null && NetworkObject.HasAuthority;
        public bool IsPlayerObject => NetworkObject != null && NetworkObject.IsPlayerObject;
        public bool IsOwnedByServer => NetworkObject != null && NetworkObject.IsOwnedByServer;
        public bool IsGhost => NetworkObject != null && NetworkObject.IsGhost;
        public bool IsLocalPlayer => NetworkObject != null && NetworkObject.IsLocalPlayer;
        public bool IsOwner => NetworkObject != null && NetworkObject.IsOwner;
        public EntityId EntityId => IsSpawned ? NetworkObject.EntityId : default;
        public SessionId OwnerSession => IsSpawned ? NetworkObject.OwnerSession : default;
        public ulong SimulationShardId => IsSpawned ? NetworkObject.SimulationShardId : default;
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public ulong SimulationWorker => SimulationShardId;
        public uint AuthorityEpoch => IsSpawned ? NetworkObject.AuthorityEpoch : default;
        /// <summary>Replication slot of this behaviour on its spawned object.</summary>
        public byte BehaviourIndex { get; private set; }

        internal void Initialize(NetworkObject networkObject, byte index)
        {
            NetworkObject = networkObject;
            BehaviourIndex = index;
            if (schemaBound)
            {
                foreach (var pair in variables)
                    if (pair.Value is INetworkDeltaVariable collection) collection.Bind(this, pair.Key);
            }
            if (!schemaBound)
            {
                schema = SchemaCache.GetOrAdd(GetType(), t => new BehaviourTypeSchema(t));
                rpcMethods = schema.RpcMethodsById;
                BindDeclaredVariables();
                schemaBound = true;
            }
        }

        private void BindDeclaredVariables()
        {
            ushort id = 1;
            var fields = schema.VariableFields;
            var declaringNames = schema.VariableDeclaringNames;
            for (int i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                var raw = field.GetValue(this);
                if (!(raw is INetworkVariable variable))
                    throw new InvalidOperationException($"Initialize network variable field {declaringNames[i]}.{field.Name} when declaring it");
                if (variables.ContainsKey(id)) throw new InvalidOperationException($"Duplicate variable ID {id}");
                if (variable is INetworkVariableInternal bindable)
                    bindable.Bind(this, id);
                else
                    throw new InvalidOperationException($"Network variable {declaringNames[i]}.{field.Name} must implement INetworkVariableInternal");
                variables.Add(id++, variable);
            }
        }

        private RpcEntry ResolveRpcByName(string name)
        {
            if (schema == null || !schema.RpcsByName.TryGetValue(name, out var entry))
                return null;
            if (entry == null)
                throw new InvalidOperationException($"Overloaded RPC name {name} is ambiguous");
            return entry;
        }

        protected NetworkVariable<T> RegisterVariable<T>(ushort id, T initial)
        {
            if (variables.ContainsKey(id)) throw new InvalidOperationException($"Duplicate variable ID {id}");
            var variable = new NetworkVariable<T>(this, id, initial);
            variables.Add(id, variable);
            return variable;
        }

        /// <summary>Low-level RPC send helper. Gameplay code normally calls an attributed RPC method directly.</summary>
        protected void SendRpc(string method, params object[] arguments) => SendNamedRpc(default, method, arguments, false);
        protected void SendRpc(SessionId target, string method, params object[] arguments) => SendNamedRpc(target, method, arguments, true);

        /// <summary>Send a server-only authority RPC on this entity from another authoritative entity.
        /// Useful when an authoritative projectile intersects a replica owned by a different worker.</summary>
        protected void SendAuthorityFrom(NetworkObject source, string name, params object[] arguments)
        {
            if (!IsSpawned || source == null || !source.HasAuthority || !NetworkManager.IsServer)
                throw new InvalidOperationException("A server-authoritative source is required for an entity interaction");
            var entry = ResolveRpcByName(name);
            if (entry == null || entry.SendTo != SendTo.Authority || entry.Permission != RpcInvokePermission.Server)
                throw new InvalidOperationException($"{name} must be a server-only authority RPC");
            if (arguments == null) arguments = Array.Empty<object>();
            if (arguments.Length != entry.PayloadCount) throw new ArgumentException($"{name} expects {entry.PayloadCount} RPC arguments");
            NetworkManager.SendAuthorityInteraction(source, this, entry.Id, writer =>
            {
                for (int i = 0; i < entry.PayloadCount; i++) RpcMethods.Write(writer, entry.PayloadTypes[i], arguments[i]);
            });
        }

        private void SendNamedRpc(SessionId target, string name, object[] arguments, bool hasExplicitTarget)
        {
            if (NetworkObject == null || !NetworkObject.IsSpawned)
                throw new InvalidOperationException($"Cannot send {name} before {GetType().Name} is spawned");
            if (arguments == null) arguments = Array.Empty<object>();
            var entry = ResolveRpcByName(name);
            if (entry == null) throw new InvalidOperationException($"No [Rpc] method named {name} on {GetType().Name}");
            if (hasExplicitTarget != entry.HasTarget)
                throw new InvalidOperationException($"RPC {name} requires {(entry.HasTarget ? "an explicit target" : "no explicit target")}");
            if (entry.SendTo == SendTo.Owner) target = OwnerSession;
            if (arguments.Length != entry.PayloadCount) throw new ArgumentException($"{name} expects {entry.PayloadCount} RPC arguments");
            NetworkObject.Manager.SendRpc(this, entry.Destination, target, entry.Id, writer =>
            {
                for (int i = 0; i < entry.PayloadCount; i++) RpcMethods.Write(writer, entry.PayloadTypes[i], arguments[i]);
            });
        }

        /// <summary>Used by generated RPC entry code to run a received method body without sending it again.</summary>
        protected bool EnterReceivedRpc(string method)
        {
            if (pendingRpcBody != method) return false;
            pendingRpcBody = null;
            return true;
        }

        public virtual void OnNetworkSpawn() { }
        /// <summary>Runs after every behaviour on this object has received OnNetworkSpawn.</summary>
        protected virtual void OnNetworkPostSpawn() { }
        internal void InvokeNetworkPostSpawn() => OnNetworkPostSpawn();
        /// <summary>Runs before any behaviour on this object receives OnNetworkDespawn.</summary>
        public virtual void OnNetworkPreDespawn() { }
        public virtual void OnNetworkDespawn() { }
        public virtual void OnNetworkTick() { }
        /// <summary>Called after a committed worker-authority change for an existing entity.</summary>
        public virtual void OnSimulationAuthorityChanged() { }
        /// <summary>Called on the client when it gains input ownership of an already-spawned entity.</summary>
        public virtual void OnGainedOwnership() { }
        /// <summary>Called on the client when it loses input ownership of an already-spawned entity.</summary>
        public virtual void OnLostOwnership() { }
        /// <summary>Called whenever OwnerSession changes on an already-spawned entity. Distinct from simulation authority.</summary>
        public virtual void OnOwnershipChanged(SessionId previousOwner, SessionId currentOwner) { }
        /// <summary>Called when this object's networked parent changes.</summary>
        public virtual void OnNetworkObjectParentChanged(NetworkObject parentNetworkObject) { }
        protected virtual void WriteExtraSnapshot(NetWriter writer) { }
        protected virtual void ReadExtraSnapshot(NetReader reader) { }
        // Reapply client-written channels after a worker handoff snapshot. Server-written
        // simulation state still comes from the source worker's handoff snapshot.
        internal virtual void WriteExtraOwnerState(NetWriter writer) { }
        internal virtual void ReadExtraOwnerState(NetReader reader) { }
        /// <summary>Optional simulation-only state transferred between local workers, not sent to observers.</summary>
        protected virtual void WriteHandoffState(NetWriter writer) { }
        protected virtual void ReadHandoffState(NetReader reader) { }
        internal void WriteHandoff(NetWriter writer) => WriteHandoffState(writer);
        internal void ReadHandoff(NetReader reader) => ReadHandoffState(reader);

        internal void ReceiveRpc(uint method, byte[] payload, SessionId sender, RpcDestination destination, SessionId target)
        {
            if (schema == null || !schema.RpcsById.TryGetValue(method, out var entry))
                throw new InvalidOperationException($"Unknown RPC {method} on {GetType().Name}; prefab versions may differ");
            if (entry.Destination != destination)
                throw new InvalidOperationException($"RPC {entry.Method.Name} cannot be received as {destination}");
            var arguments = entry.TotalParameterCount == 0 ? Array.Empty<object>() : new object[entry.TotalParameterCount];
            using (var reader = new NetReader(payload))
            {
                if (entry.HasTarget) arguments[0] = target;
                for (int i = 0; i < entry.PayloadCount; i++)
                    arguments[i + entry.FirstPayloadParameter] = RpcMethods.Read(reader, entry.PayloadTypes[i]);
                if (reader.HasRemaining) throw new InvalidOperationException($"Extra RPC payload for {entry.Method.Name}");
            }
            if (entry.HasSender) arguments[arguments.Length - 1] = sender;
            string previous = pendingRpcBody;
            pendingRpcBody = entry.Method.Name;
            try { entry.Method.Invoke(this, arguments); }
            finally { pendingRpcBody = previous; }
        }

        internal bool HasOwnerOnlyState
        {
            get
            {
                foreach (var value in variables.Values)
                    if (value.ReadPermission == NetworkVariableReadPermission.Owner) return true;
                return false;
            }
        }

        internal bool CanReceiveClientRpc(uint method, SessionId sender)
        {
            return sender.Value != 0 && sender == OwnerSession && schema != null &&
                schema.RpcsById.TryGetValue(method, out var rpc) &&
                rpc.Destination == RpcDestination.Authority &&
                (rpc.Permission == RpcInvokePermission.Owner || rpc.Permission == RpcInvokePermission.Everyone);
        }

        internal void WriteSnapshot(NetWriter writer)
        {
            WriteSnapshot(writer, default, false);
        }

        internal void WriteSnapshot(NetWriter writer, SessionId reader, bool filterPrivate)
        {
            bool includePrivate = !filterPrivate || (reader.Value != 0 && reader == OwnerSession);
            ushort count = 0;
            foreach (var pair in variables)
                if (includePrivate || pair.Value.ReadPermission == NetworkVariableReadPermission.Everyone)
                    count++;
            writer.Write(count);
            foreach (var pair in variables)
            {
                if (!includePrivate && pair.Value.ReadPermission == NetworkVariableReadPermission.Owner)
                    continue;
                writer.Write(pair.Key);
                using (var valueWriter = new NetWriter())
                {
                    pair.Value.Write(valueWriter);
                    writer.WriteBytes(valueWriter.ToArray());
                }
            }
            WriteExtraSnapshot(writer);
        }

        internal void ReadSnapshot(NetReader reader, byte channels = byte.MaxValue)
        {
            int count = reader.ReadUShort();
            for (int i = 0; i < count; i++)
            {
                ushort id = reader.ReadUShort();
                byte[] payload = reader.ReadBytes();
                if (!variables.TryGetValue(id, out var variable))
                    throw new InvalidOperationException($"Missing variable {id} on {GetType().Name}; prefab versions differ");
                using (var valueReader = new NetReader(payload)) variable.Read(valueReader);
            }
            ReadExtraSnapshotChannels(reader, channels);
        }

        internal virtual void ReadExtraSnapshotChannels(NetReader reader, byte channels) => ReadExtraSnapshot(reader);

        internal void WriteOwnerState(NetWriter writer)
        {
            ushort count = 0;
            foreach (var variable in variables.Values)
                if (variable.WritePermission == NetworkVariableWritePermission.Owner) count++;
            writer.Write(count);
            foreach (var pair in variables)
            {
                if (pair.Value.WritePermission != NetworkVariableWritePermission.Owner) continue;
                writer.Write(pair.Key);
                using (var value = new NetWriter())
                {
                    pair.Value.Write(value);
                    writer.WriteBytes(value.ToArray());
                }
            }
            using (var extra = new NetWriter())
            {
                WriteExtraOwnerState(extra);
                writer.WriteBytes(extra.ToArray());
            }
        }

        internal void ReadOwnerState(NetReader reader)
        {
            int count = reader.ReadUShort();
            int expected = 0;
            foreach (var variable in variables.Values)
                if (variable.WritePermission == NetworkVariableWritePermission.Owner) expected++;
            if (count != expected)
                throw new InvalidOperationException($"Owner variable count differs for {GetType().Name}");
            for (int i = 0; i < count; i++)
            {
                ushort id = reader.ReadUShort();
                byte[] payload = reader.ReadBytes();
                if (!variables.TryGetValue(id, out var variable) ||
                    variable.WritePermission != NetworkVariableWritePermission.Owner)
                    throw new InvalidOperationException($"Invalid owner variable {id} on {GetType().Name}");
                using (var value = new NetReader(payload))
                {
                    variable.Read(value);
                    if (value.HasRemaining) throw new InvalidOperationException($"Extra owner variable data for {GetType().Name}.{id}");
                }
            }
            using (var extra = new NetReader(reader.ReadBytes()))
            {
                ReadExtraOwnerState(extra);
                if (extra.HasRemaining) throw new InvalidOperationException($"Extra owner state for {GetType().Name}");
            }
        }

        internal void ReadVariable(ushort id, byte[] payload)
        {
            if (!variables.TryGetValue(id, out var variable))
                throw new InvalidOperationException($"Missing variable {id} on {GetType().Name}");
            using (var reader = new NetReader(payload))
            {
                if (variable is INetworkDeltaVariable delta) delta.ReadDelta(reader);
                else variable.Read(reader);
                if (reader.HasRemaining)
                    throw new InvalidOperationException($"Extra variable data for {GetType().Name} variable {id}");
            }
        }

        internal INetworkVariable GetVariable(ushort id)
        {
            if (!variables.TryGetValue(id, out var variable))
                throw new InvalidOperationException($"Missing variable {id} on {GetType().Name}");
            return variable;
        }

        internal IEnumerable<KeyValuePair<ushort, INetworkVariable>> VariableSchema => variables;

        internal IEnumerable<KeyValuePair<uint, MethodInfo>> RpcSchema => rpcMethods;

        public NetworkDelivery GetRpcDelivery(uint id)
        {
            if (schema == null || !schema.RpcsById.TryGetValue(id, out var entry))
                throw new InvalidOperationException($"Unknown RPC {id}");
            return entry.Delivery;
        }

        internal RpcInvokePermission GetRpcPermission(uint id)
        {
            if (schema == null || !schema.RpcsById.TryGetValue(id, out var entry))
                throw new InvalidOperationException($"Unknown RPC {id} on {GetType().Name}");
            return entry.Permission;
        }

        internal RpcDestination GetRpcDestination(uint id)
        {
            if (schema == null || !schema.RpcsById.TryGetValue(id, out var entry))
                throw new InvalidOperationException($"Unknown RPC {id} on {GetType().Name}");
            return entry.Destination;
        }
    }

    public enum RpcDestination : byte { Authority = 1, Observers = 2, Target = 3, Everyone = 4 }

    public enum SendTo { Authority, Observers, Owner, SpecifiedInParams, Everyone }
    public enum RpcInvokePermission { Server, Owner, Everyone }

    /// <summary>Marks an RPC. The IL post-processor turns calls into sends.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RpcAttribute : Attribute
    {
        public SendTo Target { get; }
        public RpcInvokePermission InvokePermission { get; set; } = RpcInvokePermission.Everyone;
        public RpcDelivery Delivery { get; set; } = RpcDelivery.Reliable;
        public RpcAttribute(SendTo target) => Target = target;
    }

    internal static class RpcMethods
    {
        internal static void Validate(MethodInfo method, SendTo target)
        {
            if (method.IsStatic || method.ReturnType != typeof(void) || method.IsGenericMethod)
                throw new InvalidOperationException($"RPC method {method.Name} must be an instance non-generic void method");
            if (!method.Name.EndsWith("Rpc", StringComparison.Ordinal))
                throw new InvalidOperationException($"RPC method {method.Name} must end with 'Rpc'");
            var parameters = method.GetParameters();
            if (target == SendTo.SpecifiedInParams &&
                (parameters.Length == 0 || parameters[0].ParameterType != typeof(SessionId)))
                throw new InvalidOperationException($"RPC {method.Name} needs a first SessionId target parameter");
            for (int i = 0; i < parameters.Length; i++)
            {
                Type type = parameters[i].ParameterType;
                if (target == SendTo.Authority && i == parameters.Length - 1 && type == typeof(SessionId)) continue;
                if (target == SendTo.SpecifiedInParams && i == 0) continue;
                if (NetValueCodec.IsSupported(type)) continue;
                throw new NotSupportedException($"RPC {method.Name} has unsupported parameter {parameters[i].Name} ({type.Name})");
            }
        }

        internal static SendTo? TargetOf(MethodInfo method)
        {
            return method.GetCustomAttribute<RpcAttribute>()?.Target;
        }

        internal static RpcDestination DestinationOf(SendTo target) => target switch
        {
            SendTo.Authority => RpcDestination.Authority,
            SendTo.Observers => RpcDestination.Observers,
            SendTo.Owner => RpcDestination.Target,
            SendTo.SpecifiedInParams => RpcDestination.Target,
            SendTo.Everyone => RpcDestination.Everyone,
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };

        internal static uint IdOf(MethodInfo method)
        {
            if (method.ReturnType != typeof(void) || method.IsGenericMethod)
                throw new InvalidOperationException($"RPC {method.Name} must be a non-generic void method");
            var declaringType = method.DeclaringType;
            if (declaringType.IsGenericType) declaringType = declaringType.GetGenericTypeDefinition();
            string signature = declaringType.FullName + "." + method.Name;
            foreach (var parameter in method.GetParameters())
            {
                if (parameter.IsOut || parameter.ParameterType.IsByRef)
                    throw new InvalidOperationException($"RPC {method.Name} cannot have ref or out parameters");
                signature += ":" + parameter.ParameterType.FullName;
            }
            uint hash = 2166136261;
            foreach (char letter in signature) hash = unchecked((hash ^ letter) * 16777619);
            return hash | 0x80000000;
        }

        internal static void Write(NetWriter writer, Type type, object value) => NetValueCodec.Write(writer, type, value);

        internal static object Read(NetReader reader, Type type) => NetValueCodec.Read(reader, type);
    }
}
