using System;
using System.Collections;
using System.Collections.Generic;

namespace AtlasNet
{
    /// <summary>Change notification payload for NetworkDictionary.</summary>
    public struct NetworkDictionaryEvent<TKey, TValue>
    {
        public enum EventType : byte
        {
            Add,
            Set,
            Remove,
            Clear,
            Full
        }

        public EventType Type;
        public TKey Key;
        public TValue Value;
        public TValue PreviousValue;
    }

    /// <summary>A replicated key-value dictionary supporting delta updates and change events.</summary>
    public sealed class NetworkDictionary<TKey, TValue> : INetworkDeltaVariable, IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private const byte OpFull = 0;
        private const byte OpAdd = 1;
        private const byte OpSet = 2;
        private const byte OpRemove = 3;
        private const byte OpClear = 4;

        public delegate void OnDictionaryChangedDelegate(NetworkDictionaryEvent<TKey, TValue> changeEvent);
        public event OnDictionaryChangedDelegate OnDictionaryChanged;

        private readonly Dictionary<TKey, TValue> entries;
        private readonly NetworkVariableReadPermission readPermission;
        private readonly NetworkVariableWritePermission writePermission;
        private NetworkBehaviour behaviour;
        private ushort id;
        private CollectionRevision revision;
        private bool hasPendingDelta;
        private NetworkDictionaryEvent<TKey, TValue> pendingDelta;

        public NetworkVariableReadPermission ReadPermission => readPermission;
        public NetworkVariableWritePermission WritePermission => writePermission;

        public NetworkDictionary() : this(null, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server) { }

        public NetworkDictionary(IEnumerable<KeyValuePair<TKey, TValue>> values = null,
            NetworkVariableReadPermission readPerm = NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission writePerm = NetworkVariableWritePermission.Server)
        {
            entries = new Dictionary<TKey, TValue>();
            if (values != null)
            {
                foreach (var pair in values) entries[pair.Key] = pair.Value;
            }
            readPermission = readPerm;
            writePermission = writePerm;
        }

        void INetworkVariableInternal.Bind(NetworkBehaviour owner, ushort variableId)
        {
            if (behaviour != null && behaviour != owner)
                throw new InvalidOperationException("A NetworkDictionary cannot be shared by multiple behaviours");
            behaviour = owner;
            id = variableId;
            revision = default;
        }

        private void EnsureReadAllowed()
        {
            if (behaviour != null && behaviour.IsSpawned && readPermission == NetworkVariableReadPermission.Owner &&
                !behaviour.HasAuthority && !behaviour.IsOwner)
                throw new InvalidOperationException($"Only the owner can read {behaviour.GetType().Name} dictionary {id}");
        }

        private void EnsureWriteAllowed()
        {
            if (behaviour == null || behaviour.NetworkObject == null || !behaviour.IsSpawned)
                throw new InvalidOperationException("Cannot modify NetworkDictionary before the NetworkObject is spawned. Initialize it at declaration or modify it in OnNetworkSpawn() or later (not Awake/Start).");
            bool allowed = writePermission == NetworkVariableWritePermission.Server
                ? behaviour.HasAuthority : behaviour.IsOwner;
            if (!allowed)
                throw new InvalidOperationException($"Only {writePermission} can write {behaviour.GetType().Name} dictionary {id}");
        }

        private void PublishDelta(NetworkDictionaryEvent<TKey, TValue> changeEvent)
        {
            if (writePermission == NetworkVariableWritePermission.Owner) revision.Advance();
            pendingDelta = changeEvent;
            hasPendingDelta = true;
            try
            {
                behaviour.NetworkObject.Manager.SendVariable(behaviour, id, this);
            }
            finally
            {
                hasPendingDelta = false;
                pendingDelta = default;
            }
            // Nested edits from a listener must follow the edit that triggered it.
            OnDictionaryChanged?.Invoke(changeEvent);
        }

        public int Count
        {
            get
            {
                EnsureReadAllowed();
                return entries.Count;
            }
        }

        public Dictionary<TKey, TValue>.KeyCollection Keys
        {
            get
            {
                EnsureReadAllowed();
                return entries.Keys;
            }
        }

        public Dictionary<TKey, TValue>.ValueCollection Values
        {
            get
            {
                EnsureReadAllowed();
                return entries.Values;
            }
        }

        public TValue this[TKey key]
        {
            get
            {
                EnsureReadAllowed();
                return entries[key];
            }
            set
            {
                EnsureWriteAllowed();
                if (entries.TryGetValue(key, out var previous))
                {
                    if (EqualityComparer<TValue>.Default.Equals(previous, value)) return;
                    entries[key] = value;
                    PublishDelta(new NetworkDictionaryEvent<TKey, TValue>
                    {
                        Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Set,
                        Key = key,
                        Value = value,
                        PreviousValue = previous
                    });
                }
                else
                {
                    entries.Add(key, value);
                    PublishDelta(new NetworkDictionaryEvent<TKey, TValue>
                    {
                        Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Add,
                        Key = key,
                        Value = value
                    });
                }
            }
        }

        public void Add(TKey key, TValue value)
        {
            EnsureWriteAllowed();
            entries.Add(key, value);
            PublishDelta(new NetworkDictionaryEvent<TKey, TValue>
            {
                Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Add,
                Key = key,
                Value = value
            });
        }

        public bool Remove(TKey key)
        {
            EnsureWriteAllowed();
            if (!entries.TryGetValue(key, out var removed)) return false;
            entries.Remove(key);
            PublishDelta(new NetworkDictionaryEvent<TKey, TValue>
            {
                Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Remove,
                Key = key,
                Value = removed
            });
            return true;
        }

        public void Clear()
        {
            EnsureWriteAllowed();
            if (entries.Count == 0) return;
            entries.Clear();
            PublishDelta(new NetworkDictionaryEvent<TKey, TValue>
            {
                Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Clear
            });
        }

        public bool ContainsKey(TKey key)
        {
            EnsureReadAllowed();
            return entries.ContainsKey(key);
        }

        public bool TryGetValue(TKey key, out TValue value)
        {
            EnsureReadAllowed();
            return entries.TryGetValue(key, out value);
        }

        public Dictionary<TKey, TValue>.Enumerator GetEnumerator()
        {
            EnsureReadAllowed();
            return entries.GetEnumerator();
        }

        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        void INetworkVariable.Write(NetWriter writer)
        {
            if (writePermission == NetworkVariableWritePermission.Owner) revision.Write(writer);
            WriteContents(writer);
        }

        private void WriteContents(NetWriter writer)
        {
            writer.Write(OpFull);
            writer.Write(entries.Count);
            foreach (var pair in entries)
            {
                NetValueCodec<TKey>.Write(writer, pair.Key);
                NetValueCodec<TValue>.Write(writer, pair.Value);
            }
        }

        void INetworkDeltaVariable.WriteDelta(NetWriter writer)
        {
            if (!hasPendingDelta)
            {
                ((INetworkVariable)this).Write(writer);
                return;
            }
            if (writePermission == NetworkVariableWritePermission.Owner) revision.Write(writer);
            switch (pendingDelta.Type)
            {
                case NetworkDictionaryEvent<TKey, TValue>.EventType.Add:
                    writer.Write(OpAdd);
                    NetValueCodec<TKey>.Write(writer, pendingDelta.Key);
                    NetValueCodec<TValue>.Write(writer, pendingDelta.Value);
                    break;
                case NetworkDictionaryEvent<TKey, TValue>.EventType.Set:
                    writer.Write(OpSet);
                    NetValueCodec<TKey>.Write(writer, pendingDelta.Key);
                    NetValueCodec<TValue>.Write(writer, pendingDelta.Value);
                    break;
                case NetworkDictionaryEvent<TKey, TValue>.EventType.Remove:
                    writer.Write(OpRemove);
                    NetValueCodec<TKey>.Write(writer, pendingDelta.Key);
                    break;
                case NetworkDictionaryEvent<TKey, TValue>.EventType.Clear:
                    writer.Write(OpClear);
                    break;
                default:
                    WriteContents(writer);
                    break;
            }
        }

        void INetworkVariable.Read(NetReader reader) => ((INetworkDeltaVariable)this).ReadDelta(reader);

        void INetworkDeltaVariable.ReadDelta(NetReader reader)
        {
            if (writePermission == NetworkVariableWritePermission.Owner &&
                !revision.Accept(reader)) return;
            byte op = reader.ReadByte();
            switch (op)
            {
                case OpFull:
                {
                    int count = reader.ReadInt();
                    if (count < 0 || count > 65535)
                        throw new InvalidOperationException($"Invalid NetworkDictionary length {count}");
                    var incoming = new Dictionary<TKey, TValue>(count);
                    for (int i = 0; i < count; i++)
                    {
                        TKey key = NetValueCodec<TKey>.Read(reader);
                        TValue value = NetValueCodec<TValue>.Read(reader);
                        incoming[key] = value;
                    }
                    if (incoming.Count == entries.Count)
                    {
                        bool same = true;
                        var comparer = EqualityComparer<TValue>.Default;
                        foreach (var pair in incoming)
                        {
                            if (!entries.TryGetValue(pair.Key, out var existing) || !comparer.Equals(existing, pair.Value))
                            {
                                same = false;
                                break;
                            }
                        }
                        if (same) return;
                    }
                    entries.Clear();
                    foreach (var pair in incoming) entries[pair.Key] = pair.Value;
                    OnDictionaryChanged?.Invoke(new NetworkDictionaryEvent<TKey, TValue>
                    {
                        Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Full
                    });
                    break;
                }
                case OpAdd:
                {
                    TKey key = NetValueCodec<TKey>.Read(reader);
                    TValue value = NetValueCodec<TValue>.Read(reader);
                    entries[key] = value;
                    OnDictionaryChanged?.Invoke(new NetworkDictionaryEvent<TKey, TValue>
                    {
                        Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Add,
                        Key = key,
                        Value = value
                    });
                    break;
                }
                case OpSet:
                {
                    TKey key = NetValueCodec<TKey>.Read(reader);
                    TValue value = NetValueCodec<TValue>.Read(reader);
                    entries.TryGetValue(key, out var previous);
                    entries[key] = value;
                    OnDictionaryChanged?.Invoke(new NetworkDictionaryEvent<TKey, TValue>
                    {
                        Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Set,
                        Key = key,
                        Value = value,
                        PreviousValue = previous
                    });
                    break;
                }
                case OpRemove:
                {
                    TKey key = NetValueCodec<TKey>.Read(reader);
                    if (!entries.TryGetValue(key, out var removed)) return;
                    entries.Remove(key);
                    OnDictionaryChanged?.Invoke(new NetworkDictionaryEvent<TKey, TValue>
                    {
                        Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Remove,
                        Key = key,
                        Value = removed
                    });
                    break;
                }
                case OpClear:
                {
                    if (entries.Count == 0) return;
                    entries.Clear();
                    OnDictionaryChanged?.Invoke(new NetworkDictionaryEvent<TKey, TValue>
                    {
                        Type = NetworkDictionaryEvent<TKey, TValue>.EventType.Clear
                    });
                    break;
                }
                default:
                    throw new InvalidOperationException($"Unknown NetworkDictionary operation {op}");
            }
        }
    }
}
