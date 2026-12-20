using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace AtlasNet
{
    internal interface INetworkVariableInternal : INetworkVariable
    {
        void Bind(NetworkBehaviour owner, ushort variableId);
    }

    // Owner edits are optimistic. Reliable operations and periodic snapshots
    // can arrive on different streams, including during an authority handoff.
    internal struct CollectionRevision
    {
        private uint current;
        private bool initialized;

        internal void Advance()
        {
            current = unchecked(current + 1);
            initialized = true;
        }

        internal void Write(NetWriter writer) => writer.Write(current);

        internal bool Accept(NetReader reader)
        {
            if (reader.Remaining <= sizeof(uint))
                throw new InvalidOperationException("Truncated owner collection update.");
            bool full = reader.UnreadSpan[sizeof(uint)] == 0; // OpFull in both collection codecs
            uint incoming = reader.ReadUInt();
            int distance = unchecked((int)(incoming - current));
            if (initialized && (distance < 0 || (!full && distance != 1)))
            {
                // Each variable has a length-delimited reader. A later full
                // snapshot can repair a gap without applying an invalid index.
                reader.ReadRawBytes(reader.Remaining);
                return false;
            }
            current = incoming;
            initialized = true;
            return true;
        }
    }

    internal interface INetworkDeltaVariable : INetworkVariableInternal
    {
        void WriteDelta(NetWriter writer);
        void ReadDelta(NetReader reader);
    }

    /// <summary>Change notification payload for NetworkList, matching NGO's NetworkListEvent.</summary>
    public struct NetworkListEvent<T>
    {
        public enum EventType : byte
        {
            Add,
            Insert,
            Remove,
            RemoveAt,
            Value,
            Clear,
            Full
        }

        public EventType Type;
        public int Index;
        public T Value;
        public T PreviousValue;
    }

    /// <summary>A replicated list supporting delta updates and NGO-style change events.</summary>
    public sealed class NetworkList<T> : INetworkDeltaVariable, IEnumerable<T>
    {
        private const byte OpFull = 0;
        private const byte OpAdd = 1;
        private const byte OpInsert = 2;
        private const byte OpRemove = 3;
        private const byte OpRemoveAt = 4;
        private const byte OpValue = 5;
        private const byte OpClear = 6;

        public delegate void OnListChangedDelegate(NetworkListEvent<T> changeEvent);
        public event OnListChangedDelegate OnListChanged;

        private readonly List<T> items;
        private readonly NetworkVariableReadPermission readPermission;
        private readonly NetworkVariableWritePermission writePermission;
        private NetworkBehaviour behaviour;
        private ushort id;
        private CollectionRevision revision;
        private bool hasPendingDelta;
        private NetworkListEvent<T> pendingDelta;

        public NetworkVariableReadPermission ReadPermission => readPermission;
        public NetworkVariableWritePermission WritePermission => writePermission;

        public NetworkList() : this(null, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server) { }

        public NetworkList(IEnumerable<T> values = null,
            NetworkVariableReadPermission readPerm = NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission writePerm = NetworkVariableWritePermission.Server)
        {
            items = values != null ? new List<T>(values) : new List<T>();
            readPermission = readPerm;
            writePermission = writePerm;
        }

        void INetworkVariableInternal.Bind(NetworkBehaviour owner, ushort variableId)
        {
            if (behaviour != null && behaviour != owner)
                throw new InvalidOperationException("A NetworkList cannot be shared by multiple behaviours");
            behaviour = owner;
            id = variableId;
            revision = default;
        }

        private void EnsureReadAllowed()
        {
            if (behaviour != null && behaviour.IsSpawned && readPermission == NetworkVariableReadPermission.Owner &&
                !behaviour.HasAuthority && !behaviour.IsOwner)
                throw new InvalidOperationException($"Only the owner can read {behaviour.GetType().Name} list {id}");
        }

        private void EnsureWriteAllowed()
        {
            if (behaviour == null || behaviour.NetworkObject == null || !behaviour.IsSpawned)
                throw new InvalidOperationException("Cannot modify NetworkList before the NetworkObject is spawned. Initialize it at declaration or modify it in OnNetworkSpawn() or later (not Awake/Start).");
            bool allowed = writePermission == NetworkVariableWritePermission.Server
                ? behaviour.HasAuthority : behaviour.IsOwner;
            if (!allowed)
                throw new InvalidOperationException($"Only {writePermission} can write {behaviour.GetType().Name} list {id}");
        }

        private void PublishDelta(NetworkListEvent<T> changeEvent)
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
            OnListChanged?.Invoke(changeEvent);
        }

        public int Count
        {
            get
            {
                EnsureReadAllowed();
                return items.Count;
            }
        }

        public T this[int index]
        {
            get
            {
                EnsureReadAllowed();
                return items[index];
            }
            set
            {
                EnsureWriteAllowed();
                T previous = items[index];
                if (EqualityComparer<T>.Default.Equals(previous, value)) return;
                items[index] = value;
                PublishDelta(new NetworkListEvent<T>
                {
                    Type = NetworkListEvent<T>.EventType.Value,
                    Index = index,
                    Value = value,
                    PreviousValue = previous
                });
            }
        }

        public void Add(T item)
        {
            EnsureWriteAllowed();
            int index = items.Count;
            items.Add(item);
            PublishDelta(new NetworkListEvent<T>
            {
                Type = NetworkListEvent<T>.EventType.Add,
                Index = index,
                Value = item
            });
        }

        public void Insert(int index, T item)
        {
            EnsureWriteAllowed();
            items.Insert(index, item);
            PublishDelta(new NetworkListEvent<T>
            {
                Type = NetworkListEvent<T>.EventType.Insert,
                Index = index,
                Value = item
            });
        }

        public bool Remove(T item)
        {
            EnsureWriteAllowed();
            int index = items.IndexOf(item);
            if (index < 0) return false;
            T removed = items[index];
            items.RemoveAt(index);
            PublishDelta(new NetworkListEvent<T>
            {
                Type = NetworkListEvent<T>.EventType.Remove,
                Index = index,
                Value = removed
            });
            return true;
        }

        public void RemoveAt(int index)
        {
            EnsureWriteAllowed();
            T removed = items[index];
            items.RemoveAt(index);
            PublishDelta(new NetworkListEvent<T>
            {
                Type = NetworkListEvent<T>.EventType.RemoveAt,
                Index = index,
                Value = removed
            });
        }

        public void Clear()
        {
            EnsureWriteAllowed();
            if (items.Count == 0) return;
            items.Clear();
            PublishDelta(new NetworkListEvent<T>
            {
                Type = NetworkListEvent<T>.EventType.Clear
            });
        }

        public bool Contains(T item)
        {
            EnsureReadAllowed();
            return items.Contains(item);
        }

        public int IndexOf(T item)
        {
            EnsureReadAllowed();
            return items.IndexOf(item);
        }

        public List<T>.Enumerator GetEnumerator()
        {
            EnsureReadAllowed();
            return items.GetEnumerator();
        }

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        void INetworkVariable.Write(NetWriter writer)
        {
            if (writePermission == NetworkVariableWritePermission.Owner) revision.Write(writer);
            WriteContents(writer);
        }

        private void WriteContents(NetWriter writer)
        {
            writer.Write(OpFull);
            writer.Write(items.Count);
            for (int i = 0; i < items.Count; i++)
                NetValueCodec<T>.Write(writer, items[i]);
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
                case NetworkListEvent<T>.EventType.Add:
                    writer.Write(OpAdd);
                    NetValueCodec<T>.Write(writer, pendingDelta.Value);
                    break;
                case NetworkListEvent<T>.EventType.Insert:
                    writer.Write(OpInsert);
                    writer.Write(pendingDelta.Index);
                    NetValueCodec<T>.Write(writer, pendingDelta.Value);
                    break;
                case NetworkListEvent<T>.EventType.Remove:
                    writer.Write(OpRemove);
                    NetValueCodec<T>.Write(writer, pendingDelta.Value);
                    break;
                case NetworkListEvent<T>.EventType.RemoveAt:
                    writer.Write(OpRemoveAt);
                    writer.Write(pendingDelta.Index);
                    break;
                case NetworkListEvent<T>.EventType.Value:
                    writer.Write(OpValue);
                    writer.Write(pendingDelta.Index);
                    NetValueCodec<T>.Write(writer, pendingDelta.Value);
                    break;
                case NetworkListEvent<T>.EventType.Clear:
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
                        throw new InvalidOperationException($"Invalid NetworkList length {count}");
                    var incoming = new List<T>(count);
                    for (int i = 0; i < count; i++)
                        incoming.Add(NetValueCodec<T>.Read(reader));

                    if (incoming.Count == items.Count)
                    {
                        bool same = true;
                        var comparer = EqualityComparer<T>.Default;
                        for (int i = 0; i < items.Count; i++)
                        {
                            if (!comparer.Equals(items[i], incoming[i]))
                            {
                                same = false;
                                break;
                            }
                        }
                        if (same) return;
                    }

                    items.Clear();
                    items.AddRange(incoming);
                    OnListChanged?.Invoke(new NetworkListEvent<T>
                    {
                        Type = NetworkListEvent<T>.EventType.Full
                    });
                    break;
                }
                case OpAdd:
                {
                    T value = NetValueCodec<T>.Read(reader);
                    int index = items.Count;
                    items.Add(value);
                    OnListChanged?.Invoke(new NetworkListEvent<T>
                    {
                        Type = NetworkListEvent<T>.EventType.Add,
                        Index = index,
                        Value = value
                    });
                    break;
                }
                case OpInsert:
                {
                    int index = reader.ReadInt();
                    T value = NetValueCodec<T>.Read(reader);
                    if (index < 0 || index > items.Count)
                        throw new InvalidOperationException($"Invalid NetworkList insert index {index}");
                    items.Insert(index, value);
                    OnListChanged?.Invoke(new NetworkListEvent<T>
                    {
                        Type = NetworkListEvent<T>.EventType.Insert,
                        Index = index,
                        Value = value
                    });
                    break;
                }
                case OpRemove:
                {
                    T value = NetValueCodec<T>.Read(reader);
                    int index = items.IndexOf(value);
                    if (index < 0) return;
                    items.RemoveAt(index);
                    OnListChanged?.Invoke(new NetworkListEvent<T>
                    {
                        Type = NetworkListEvent<T>.EventType.Remove,
                        Index = index,
                        Value = value
                    });
                    break;
                }
                case OpRemoveAt:
                {
                    int index = reader.ReadInt();
                    if (index < 0 || index >= items.Count)
                        throw new InvalidOperationException($"Invalid NetworkList remove index {index}");
                    T removed = items[index];
                    items.RemoveAt(index);
                    OnListChanged?.Invoke(new NetworkListEvent<T>
                    {
                        Type = NetworkListEvent<T>.EventType.RemoveAt,
                        Index = index,
                        Value = removed
                    });
                    break;
                }
                case OpValue:
                {
                    int index = reader.ReadInt();
                    T value = NetValueCodec<T>.Read(reader);
                    if (index < 0 || index >= items.Count)
                        throw new InvalidOperationException($"Invalid NetworkList value index {index}");
                    T previous = items[index];
                    items[index] = value;
                    OnListChanged?.Invoke(new NetworkListEvent<T>
                    {
                        Type = NetworkListEvent<T>.EventType.Value,
                        Index = index,
                        Value = value,
                        PreviousValue = previous
                    });
                    break;
                }
                case OpClear:
                {
                    if (items.Count == 0) return;
                    items.Clear();
                    OnListChanged?.Invoke(new NetworkListEvent<T>
                    {
                        Type = NetworkListEvent<T>.EventType.Clear
                    });
                    break;
                }
                default:
                    throw new InvalidOperationException($"Unknown NetworkList operation {op}");
            }
        }
    }
}
