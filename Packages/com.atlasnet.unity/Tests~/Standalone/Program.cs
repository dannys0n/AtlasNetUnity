using System;
using System.Collections.Generic;
using AtlasNet;
using UnityEngine;

static class Program
{
    enum TestDamageKind : byte { Physical = 1, Fire = 2, Frost = 3 }

    struct TestNestedData : INetworkSerializable, IEquatable<TestNestedData>
    {
        public int Id;
        public float Power;

        public void NetworkSerialize(NetBufferSerializer serializer)
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref Power);
        }

        public bool Equals(TestNestedData other) => Id == other.Id && Power == other.Power;
        public override bool Equals(object obj) => obj is TestNestedData other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Id, Power);
    }

    struct TestHitPacket : INetworkSerializable, IEquatable<TestHitPacket>
    {
        public TestDamageKind Kind;
        public NetworkObjectReference Target;
        public TestNestedData Nested;
        public string Label;

        public void NetworkSerialize(NetBufferSerializer serializer)
        {
            serializer.SerializeValue(ref Kind);
            serializer.SerializeValue(ref Target);
            serializer.SerializeValue(ref Nested);
            serializer.SerializeValue(ref Label);
        }

        public bool Equals(TestHitPacket other) =>
            Kind == other.Kind && Target == other.Target && Nested.Equals(other.Nested) && Label == other.Label;
        public override bool Equals(object obj) => obj is TestHitPacket other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Kind, Target, Nested, Label);
    }

    sealed class DummyRpcBehaviour : NetworkBehaviour
    {
        [Rpc(SendTo.Authority)]
        public void TestPayloadRpc(AtlasNet.EntityId entity, SessionId senderRef, NetworkObjectReference objRef, TestDamageKind kind, TestHitPacket hit, SessionId injectedSender) { }
    }

    sealed class DummyPoolHandler : INetworkPrefabInstanceHandler
    {
        public NetworkObject Instantiate(SessionId ownerClientId, Vector3 position, Quaternion rotation) => null;
        public void Destroy(NetworkObject networkObject) { }
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void CheckThrows<TException>(Action action, string message) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new Exception(message);
    }

    static T RoundTrip<T>(T value)
    {
        using (var writer = new NetWriter())
        {
            NetValueCodec<T>.Write(writer, value);
            using (var reader = new NetReader(writer.ToArray()))
            {
                var result = NetValueCodec<T>.Read(reader);
                Check(!reader.HasRemaining, $"Trailing bytes after round-tripping {typeof(T).Name}");
                return result;
            }
        }
    }

    static void Main()
    {
        PredictionChecks.Run();
        var entity = new AtlasNet.EntityId(829381);
        var session = new SessionId(42);
        using (var writer = new NetWriter())
        {
            writer.Write(entity);
            writer.Write(session);
            writer.Write(new Vector3(1, 2, 3));
            writer.WriteBytes(new byte[] { 4, 5, 6 });
            using (var reader = new NetReader(writer.ToArray()))
            {
                Check(reader.ReadEntityId() == entity, "Entity ID round trip");
                Check(reader.ReadSessionId() == session, "Session ID round trip");
                Check(reader.ReadVector3() == new Vector3(1, 2, 3), "Vector round trip");
                Check(reader.ReadBytes().Length == 3, "Byte payload round trip");
                Check(!reader.HasRemaining, "Reader has unexpected trailing data");
            }
        }

        // Expanded NetValueCodec<T> types & INetworkSerializable round trips.
        Check(RoundTrip((byte)201) == 201, "byte round trip");
        Check(RoundTrip((sbyte)-42) == -42, "sbyte round trip");
        Check(RoundTrip((short)-12345) == -12345, "short round trip");
        Check(RoundTrip((ushort)54321) == 54321, "ushort round trip");
        Check(RoundTrip(-987654) == -987654, "int round trip");
        Check(RoundTrip(123456789u) == 123456789u, "uint round trip");
        Check(RoundTrip(-9876543210123L) == -9876543210123L, "long round trip");
        Check(RoundTrip(9876543210123UL) == 9876543210123UL, "ulong round trip");
        Check(RoundTrip(3.5f) == 3.5f, "float round trip");
        Check(RoundTrip(6.25d) == 6.25d, "double round trip");
        Check(RoundTrip(true), "bool round trip");
        Check(RoundTrip('Z') == 'Z', "char round trip");
        Check(RoundTrip("atlas") == "atlas", "string round trip");
        Check(RoundTrip(new Vector2(1, 2)) == new Vector2(1, 2), "Vector2 round trip");
        Check(RoundTrip(new Vector4(1, 2, 3, 4)) == new Vector4(1, 2, 3, 4), "Vector4 round trip");
        Check(RoundTrip(new Color(0.25f, 0.5f, 0.75f, 1f)) == new Color(0.25f, 0.5f, 0.75f, 1f), "Color round trip");
        var c32 = RoundTrip(new Color32(10, 20, 30, 40));
        Check(c32.r == 10 && c32.g == 20 && c32.b == 30 && c32.a == 40, "Color32 round trip");
        Check(RoundTrip(entity) == entity, "EntityId codec round trip");
        Check(RoundTrip(session) == session, "SessionId codec round trip");
        Check(RoundTrip(TestDamageKind.Frost) == TestDamageKind.Frost, "Enum codec round trip");

        var hitPacket = new TestHitPacket
        {
            Kind = TestDamageKind.Fire,
            Target = new NetworkObjectReference(entity),
            Nested = new TestNestedData { Id = 9, Power = 42.5f },
            Label = "fireball"
        };
        Check(RoundTrip(hitPacket).Equals(hitPacket), "INetworkSerializable nested struct round trip");

        // NetworkObjectReference behavior.
        NetworkObjectReference nullRef = default;
        Check(nullRef.IsNull && nullRef.NetworkObjectId == 0, "Default NetworkObjectReference is null");
        Check(!nullRef.TryGet(out _), "Null NetworkObjectReference TryGet returns false");
        NetworkObjectReference entityRef = entity;
        Check(!entityRef.IsNull && entityRef.EntityId == entity, "EntityId implicit conversion");
        Check(RoundTrip(entityRef) == entityRef, "NetworkObjectReference round trip");
        Check(!entityRef.TryGet(out _, null), "Unresolved NetworkObjectReference TryGet returns false");

        // NetworkBehaviourReference behavior.
        NetworkBehaviourReference nullBehaviourRef = default;
        Check(nullBehaviourRef.IsNull && !nullBehaviourRef.TryGet(out _), "Default NetworkBehaviourReference is null");
        var bRef = new NetworkBehaviourReference(entity, 2);
        Check(!bRef.IsNull && bRef.EntityId == entity && bRef.BehaviourIndex == 2, "NetworkBehaviourReference fields");
        Check(RoundTrip(bRef) == bRef, "NetworkBehaviourReference round trip");
        Check(!bRef.TryGet<DummyRpcBehaviour>(out _, null), "Unresolved NetworkBehaviourReference TryGet returns false");

        // Pooled NetWriter/NetReader UTF-8, slice, and buffer growth > 4 KiB.
        using (var w = new NetWriter(16))
        {
            string multiByte = "AtlasNet — ⚡ 世界 123";
            w.Write(multiByte);
            w.Write('é');
            byte[] large = new byte[5000];
            for (int i = 0; i < large.Length; i++) large[i] = (byte)(i & 255);
            w.WriteBytes(large);
            byte[] raw = w.ToArray();
            using (var r = new NetReader(raw))
            {
                Check(r.ReadString() == multiByte, "Pooled NetWriter UTF-8 string round trip");
                Check(r.ReadChar() == 'é', "Pooled NetWriter UTF-8 char round trip");
                using (var slice = r.ReadSlice())
                {
                    Check(slice.Length == 5000 && slice.ReadByte() == 0 && slice.ReadByte() == 1, "Pooled NetReader ReadSlice");
                }
                Check(!r.HasRemaining, "No trailing bytes after pooled NetReader tests");
            }
        }

        // NetworkDictionary pre-spawn guardrail, idempotent Full snapshot, and delta ops.
        var unspawnedDict = new NetworkDictionary<int, string>();
        CheckThrows<InvalidOperationException>(() => unspawnedDict.Add(1, "x"), "NetworkDictionary pre-spawn Add must throw");
        var srcDict = new NetworkDictionary<int, string>(new[] { new KeyValuePair<int, string>(1, "one"), new KeyValuePair<int, string>(2, "two") });
        var dstDict = new NetworkDictionary<int, string>();
        var dictEvents = new List<NetworkDictionaryEvent<int, string>>();
        dstDict.OnDictionaryChanged += e => dictEvents.Add(e);
        using (var w = new NetWriter())
        {
            ((INetworkVariable)srcDict).Write(w);
            byte[] fullDict = w.ToArray();
            using (var r = new NetReader(fullDict)) ((INetworkVariable)dstDict).Read(r);
            Check(dictEvents.Count == 1 && dictEvents[0].Type == NetworkDictionaryEvent<int, string>.EventType.Full && dstDict.Count == 2, "NetworkDictionary initial Full");
            using (var r = new NetReader(fullDict)) ((INetworkVariable)dstDict).Read(r);
            Check(dictEvents.Count == 1, "NetworkDictionary idempotent Full must not re-fire");
        }
        void ApplyDictOp(Action<NetWriter> write)
        {
            using var w = new NetWriter();
            write(w);
            using var r = new NetReader(w.ToArray());
            ((INetworkDeltaVariable)dstDict).ReadDelta(r);
        }
        ApplyDictOp(w => { w.Write((byte)1); w.Write(3); w.Write("three"); }); // Add
        Check(dstDict.Count == 3 && dstDict[3] == "three" && dictEvents[^1].Type == NetworkDictionaryEvent<int, string>.EventType.Add, "NetworkDictionary Add delta");
        ApplyDictOp(w => { w.Write((byte)2); w.Write(2); w.Write("TWO"); }); // Set
        Check(dstDict[2] == "TWO" && dictEvents[^1].Type == NetworkDictionaryEvent<int, string>.EventType.Set && dictEvents[^1].PreviousValue == "two", "NetworkDictionary Set delta");
        ApplyDictOp(w => { w.Write((byte)3); w.Write(1); }); // Remove
        Check(dstDict.Count == 2 && !dstDict.ContainsKey(1) && dictEvents[^1].Type == NetworkDictionaryEvent<int, string>.EventType.Remove, "NetworkDictionary Remove delta");
        ApplyDictOp(w => { w.Write((byte)4); }); // Clear
        Check(dstDict.Count == 0 && dictEvents[^1].Type == NetworkDictionaryEvent<int, string>.EventType.Clear, "NetworkDictionary Clear delta");

        // Pre-spawn mutation guardrails.
        var unspawnedVar = new NetworkVariable<int>(10);
        CheckThrows<InvalidOperationException>(() => unspawnedVar.Value = 20, "NetworkVariable pre-spawn write must throw");
        var unspawnedList = new NetworkList<int>();
        CheckThrows<InvalidOperationException>(() => unspawnedList.Add(1), "NetworkList pre-spawn Add must throw");

        // A snapshot may be older than an optimistic edit or overtake its reliable delta.
        var ownedList = new NetworkList<int>(writePerm: NetworkVariableWritePermission.Owner);
        var ownedMap = new NetworkDictionary<int, int>(writePerm: NetworkVariableWritePermission.Owner);
        void ReceiveCollection(INetworkVariable variable, uint revision, byte op, params int[] data)
        {
            using var writer = new NetWriter();
            writer.Write(revision);
            writer.Write(op);
            foreach (int value in data) writer.Write(value);
            using var reader = new NetReader(writer.ToArray());
            variable.Read(reader);
            Check(!reader.HasRemaining, "Collection reader consumed the entire update");
        }
        foreach (var collection in new INetworkVariable[] { ownedList, ownedMap })
        {
            ReceiveCollection(collection, 0, 0, 0);
            ReceiveCollection(collection, 1, 1, collection == ownedList ? new[] { 7 } : new[] { 7, 8 });
            ReceiveCollection(collection, 0, 0, 0);
            ReceiveCollection(collection, 1, 1, collection == ownedList ? new[] { 7 } : new[] { 7, 8 });
            ReceiveCollection(collection, 3, 1, collection == ownedList ? new[] { 9 } : new[] { 9, 10 });
        }
        Check(ownedList.Count == 1 && ownedList[0] == 7 && ownedMap.Count == 1 && ownedMap[7] == 8,
            "Ignore stale owner snapshots, duplicate deltas and gaps");
        ReceiveCollection(ownedList, 3, 0, 1, 9);
        ReceiveCollection(ownedMap, 3, 0, 1, 9, 10);
        Check(ownedList[0] == 9 && ownedMap[9] == 10, "Newer full snapshot repairs a gap");

        // NetworkList full snapshot idempotency and delta ops.
        var srcList = new NetworkList<int>(new[] { 10, 20, 30 });
        var dstList = new NetworkList<int>();
        var listEvents = new List<NetworkListEvent<int>>();
        dstList.OnListChanged += e => listEvents.Add(e);

        using (var w = new NetWriter())
        {
            ((INetworkVariable)srcList).Write(w);
            byte[] fullBytes = w.ToArray();
            using (var r = new NetReader(fullBytes)) ((INetworkVariable)dstList).Read(r);
            Check(listEvents.Count == 1 && listEvents[0].Type == NetworkListEvent<int>.EventType.Full, "Initial Full event");
            Check(dstList.Count == 3 && dstList[0] == 10 && dstList[2] == 30, "Initial Full contents");
            using (var r = new NetReader(fullBytes)) ((INetworkVariable)dstList).Read(r);
            Check(listEvents.Count == 1, "Idempotent Full snapshot must not re-fire OnListChanged");
        }

        // Apply every delta op wire encoding directly to dstList.
        void ApplyOp(Action<NetWriter> write)
        {
            using var w = new NetWriter();
            write(w);
            using var r = new NetReader(w.ToArray());
            ((INetworkDeltaVariable)dstList).ReadDelta(r);
        }

        ApplyOp(w => { w.Write((byte)1); w.Write(40); }); // Add
        Check(dstList.Count == 4 && dstList[3] == 40 && listEvents[^1].Type == NetworkListEvent<int>.EventType.Add, "NetworkList Add delta");
        ApplyOp(w => { w.Write((byte)2); w.Write(1); w.Write(15); }); // Insert
        Check(dstList.Count == 5 && dstList[1] == 15 && listEvents[^1].Type == NetworkListEvent<int>.EventType.Insert && listEvents[^1].Index == 1, "NetworkList Insert delta");
        ApplyOp(w => { w.Write((byte)5); w.Write(2); w.Write(25); }); // Value
        Check(dstList[2] == 25 && listEvents[^1].Type == NetworkListEvent<int>.EventType.Value && listEvents[^1].PreviousValue == 20 && listEvents[^1].Value == 25, "NetworkList Value delta");
        ApplyOp(w => { w.Write((byte)3); w.Write(15); }); // Remove
        Check(dstList.Count == 4 && !dstList.Contains(15) && listEvents[^1].Type == NetworkListEvent<int>.EventType.Remove, "NetworkList Remove delta");
        ApplyOp(w => { w.Write((byte)4); w.Write(0); }); // RemoveAt
        Check(dstList.Count == 3 && dstList[0] == 25 && listEvents[^1].Type == NetworkListEvent<int>.EventType.RemoveAt && listEvents[^1].Value == 10, "NetworkList RemoveAt delta");
        ApplyOp(w => { w.Write((byte)6); }); // Clear
        Check(dstList.Count == 0 && listEvents[^1].Type == NetworkListEvent<int>.EventType.Clear, "NetworkList Clear delta");

        // NetworkPrefabHandler registration/removal.
        var handler = new NetworkPrefabHandler();
        var pool = new DummyPoolHandler();
        Check(handler.AddHandler("prefab.test", pool), "AddHandler succeeds first time");
        Check(!handler.AddHandler("prefab.test", pool), "AddHandler rejects duplicate");
        Check(handler.HasHandler("prefab.test"), "HasHandler true");
        Check(handler.RemoveHandler("prefab.test"), "RemoveHandler true");
        Check(!handler.HasHandler("prefab.test"), "HasHandler false after removal");

        // RpcMethods validation with expanded parameter types.
        var rpcMethod = typeof(DummyRpcBehaviour).GetMethod(nameof(DummyRpcBehaviour.TestPayloadRpc));
        RpcMethods.Validate(rpcMethod, SendTo.Authority);
        using (var w = new NetWriter())
        {
            RpcMethods.Write(w, typeof(TestHitPacket), hitPacket);
            using (var r = new NetReader(w.ToArray()))
            {
                var decoded = (TestHitPacket)RpcMethods.Read(r, typeof(TestHitPacket));
                Check(decoded.Equals(hitPacket), "RpcMethods read/write INetworkSerializable");
            }
        }

        var ordering = new MessageSequence();
        var peer = new SessionId(20);
        Check(ordering.Accept(peer, 1, 10), "First sequence accepted");
        Check(!ordering.Accept(peer, 1, 9) && !ordering.Accept(peer, 1, 10), "Old and duplicate sequence rejected");
        Check(ordering.Accept(peer, 2, 1), "Independent streams do not suppress each other");
        Check(ordering.Accept(peer, 3, uint.MaxValue) && ordering.Accept(peer, 3, 0), "Sequence wraparound");
        ordering.Remove(peer);
        Check(ordering.Accept(peer, 1, 1), "Disconnect clears sequence state");
        Check(new RpcAttribute(SendTo.Authority).Delivery == RpcDelivery.Reliable, "RPCs default to reliable delivery");
        Check(new RpcAttribute(SendTo.Authority) { Delivery = RpcDelivery.Unreliable }.Delivery == RpcDelivery.Unreliable, "NGO-style delivery configuration");

        // InMemoryWorldStateStore: Get/Set/CAS/Delete/TTL/typed helpers.
        long fakeNowTicks = DateTime.UtcNow.Ticks;
        var store = new InMemoryWorldStateStore(() => fakeNowTicks);
        var miss = store.GetAsync("match:1").GetAwaiter().GetResult();
        Check(!miss.Found && miss.Value == null, "WorldState missing key returns Found=false");
        Check(store.SetStringAsync("match:1", "active").GetAwaiter().GetResult().Succeeded, "WorldState SetString succeeds");
        Check(store.GetStringAsync("match:1").GetAwaiter().GetResult() == "active", "WorldState GetString round-trips");
        Check(!store.CompareAndSetAsync("match:1", System.Text.Encoding.UTF8.GetBytes("nope"), null).GetAwaiter().GetResult().Succeeded, "WorldState CAS insert-if-absent fails when key exists");
        Check(store.CompareAndSetAsync("match:2", System.Text.Encoding.UTF8.GetBytes("created"), null).GetAwaiter().GetResult().Succeeded, "WorldState CAS insert-if-absent succeeds when missing");
        Check(!store.CompareAndSetAsync("match:1", System.Text.Encoding.UTF8.GetBytes("bad"), System.Text.Encoding.UTF8.GetBytes("wrong")).GetAwaiter().GetResult().Succeeded, "WorldState CAS rejects stale expected value");
        Check(store.CompareAndSetAsync("match:1", System.Text.Encoding.UTF8.GetBytes("ended"), System.Text.Encoding.UTF8.GetBytes("active")).GetAwaiter().GetResult().Succeeded, "WorldState CAS succeeds with matching expected value");
        Check(store.GetStringAsync("match:1").GetAwaiter().GetResult() == "ended", "WorldState CAS updated stored value");
        Check(store.SetValueAsync("hit:1", hitPacket, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult().Succeeded, "WorldState SetValue with TTL succeeds");
        var typed = store.GetValueAsync<TestHitPacket>("hit:1").GetAwaiter().GetResult();
        Check(typed.Found && typed.Value.Equals(hitPacket), "WorldState GetValue<T> round-trips");
        fakeNowTicks += TimeSpan.FromSeconds(6).Ticks;
        Check(!store.GetAsync("hit:1").GetAwaiter().GetResult().Found, "WorldState TTL expires entry");
        Check(store.DeleteAsync("match:1").GetAwaiter().GetResult(), "WorldState Delete returns true when present");
        Check(!store.DeleteAsync("match:1").GetAwaiter().GetResult(), "WorldState Delete returns false when absent");
        Check(store.IncrementAsync("score:red", 3).GetAwaiter().GetResult() == 3, "WorldState Increment initializes missing key");
        Check(store.IncrementAsync("score:red", -1).GetAwaiter().GetResult() == 2, "WorldState Increment supports negative decrement");
        store.Clear();
        Check(!store.GetAsync("match:2").GetAwaiter().GetResult().Found, "WorldState Clear removes all keys");
        Check(store.IncrementAsync("score:red", 5).GetAwaiter().GetResult() == 5, "WorldState Clear resets incremented keys");

        Console.WriteLine("AtlasNet codec, pooled buffer, dictionary, behaviour ref, list, pooling, sequencing, world state, and prediction checks passed.");
    }
}
