using System.Collections.Generic;
using System.Reflection;
using AtlasNet;
using Codec = AtlasNet.Native.UnityShardBinaryCodec;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace AtlasNetDemo.Tests
{
    public sealed class AlphaFeaturesTests
    {
        private sealed class PermissionProbe : NetworkBehaviour
        {
            private NetworkVariable<int> secret = new NetworkVariable<int>(42, NetworkVariableReadPermission.Owner);
            [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Server)]
            private void InternalRpc() { }
            [Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Owner)]
            private void InputRpc() { }
            [Rpc(SendTo.Observers)]
            private void DisplayRpc() { }
        }

        [Test]
        public void AdmissionAndOwnerPermissionsAreIndependentOfShardAuthority()
        {
            var manager = CreateManager(out var managerGo);
            var go = new GameObject("Permissions");
            try
            {
                var actor = go.AddComponent<NetworkObject>();
                var probe = go.AddComponent<PermissionProbe>();
                var owner = new SessionId(7);
                var other = new SessionId(9);
                actor.Initialize(manager, new AtlasNet.EntityId(1), owner, true);
                Assert.Throws<System.InvalidOperationException>(() => actor.BindAdmission(other));
                actor.BindAdmission(owner);
                Assert.Throws<System.InvalidOperationException>(() => actor.BindAdmission(owner));
                Assert.IsTrue(probe.HasOwnerOnlyState);
                int methods = 0;
                foreach (var rpc in probe.RpcSchema)
                {
                    methods++;
                    Assert.AreEqual(rpc.Value.Name == "InputRpc", probe.CanReceiveClientRpc(rpc.Key, owner));
                    Assert.IsFalse(probe.CanReceiveClientRpc(rpc.Key, other));
                }
                Assert.AreEqual(3, methods);
                Assert.IsFalse(probe.CanReceiveClientRpc(uint.MaxValue, owner));
                Assert.AreEqual(0, VariableCount(probe, default));
                Assert.AreEqual(0, VariableCount(probe, other));
                Assert.AreEqual(1, VariableCount(probe, owner));
                actor.RevokeAdmission();
                Assert.IsTrue(actor.AdmissionRevoked);
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(managerGo); }
        }

        [Test]
        public void OwnerlessObjectKeepsPrivateStateOnlyForMigration()
        {
            var go = new GameObject("Ownerless");
            try
            {
                var actor = go.AddComponent<NetworkObject>();
                var probe = go.AddComponent<PermissionProbe>();
                actor.Initialize(null, new AtlasNet.EntityId(2), default, true);
                Assert.AreEqual(0, VariableCount(probe, default));
                Assert.AreEqual(1, VariableCount(probe, default, false));
            }
            finally { Object.DestroyImmediate(go); }
        }

        private static int VariableCount(NetworkBehaviour component, SessionId recipient, bool filter = true)
        {
            using var writer = new NetWriter();
            component.WriteSnapshot(writer, recipient, filter);
            using var reader = new NetReader(writer.ToArray());
            return reader.ReadUShort();
        }

        private class BaseInheritedBehaviour : NetworkBehaviour
        {
            private NetworkVariable<int> baseSecret = new NetworkVariable<int>(7);
            private NetworkList<int> baseItems = new NetworkList<int>();

            public int GetBaseSecret() => baseSecret.Value;
            public NetworkList<int> GetBaseItems() => baseItems;

            [Rpc(SendTo.Authority)]
            private void BasePrivateRpc() { }
        }

        private sealed class DerivedInheritedBehaviour : BaseInheritedBehaviour
        {
            private NetworkVariable<int> childValue = new NetworkVariable<int>(3);
            private NetworkDictionary<int, int> childStats = new NetworkDictionary<int, int>();
            public int GainedCount;
            public int LostCount;
            public readonly List<(SessionId Prev, SessionId Next)> OwnerChanges = new List<(SessionId, SessionId)>();
            public readonly List<NetworkObject> ParentChanges = new List<NetworkObject>();

            public int GetChildValue() => childValue.Value;
            public NetworkDictionary<int, int> GetChildStats() => childStats;

            public override void OnGainedOwnership() => GainedCount++;
            public override void OnLostOwnership() => LostCount++;
            public override void OnOwnershipChanged(SessionId previousOwner, SessionId currentOwner) =>
                OwnerChanges.Add((previousOwner, currentOwner));
            public override void OnNetworkObjectParentChanged(NetworkObject parentNetworkObject) =>
                ParentChanges.Add(parentNetworkObject);
        }

        private sealed class TrackingPoolHandler : INetworkPrefabInstanceHandler
        {
            private readonly NetworkObject prefab;
            public int InstantiateCalls;
            public int DestroyCalls;
            public readonly Queue<NetworkObject> Pool = new Queue<NetworkObject>();

            public TrackingPoolHandler(NetworkObject prefab) => this.prefab = prefab;

            public NetworkObject Instantiate(SessionId ownerClientId, Vector3 position, Quaternion rotation)
            {
                InstantiateCalls++;
                var obj = Pool.Count > 0 ? Pool.Dequeue() : Object.Instantiate(prefab);
                obj.transform.SetPositionAndRotation(position, rotation);
                obj.gameObject.SetActive(true);
                return obj;
            }

            public void Destroy(NetworkObject networkObject)
            {
                DestroyCalls++;
                networkObject.gameObject.SetActive(false);
                Pool.Enqueue(networkObject);
            }
        }

        private static NetworkManager CreateManager(out GameObject root)
        {
            root = new GameObject("AlphaTestManager");
            var manager = root.AddComponent<NetworkManager>();
            var so = new SerializedObject(manager);
            so.FindProperty("editorLoopback").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            return manager;
        }

        private static void SetPrefabId(NetworkObject obj, string id)
        {
            typeof(NetworkObject).GetField("prefabId", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(obj, id);
        }

        [Test]
        public void InheritedPrivateVariablesListsAndRpcsBind()
        {
            var go = new GameObject("Inherited");
            try
            {
                var netObj = go.AddComponent<NetworkObject>();
                var derived = go.AddComponent<DerivedInheritedBehaviour>();
                var init = typeof(NetworkObject).GetMethod("Initialize", BindingFlags.NonPublic | BindingFlags.Instance);
                init.Invoke(netObj, new object[] { null, new AtlasNet.EntityId(1), new SessionId(0), true });

                var vars = (IDictionary<ushort, INetworkVariable>)typeof(NetworkBehaviour)
                    .GetField("variables", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(derived);
                Assert.AreEqual(4, vars.Count, "Base private variable, base private list, child variable, and child dictionary must all bind.");

                var rpcs = (IDictionary<uint, MethodInfo>)typeof(NetworkBehaviour)
                    .GetField("rpcMethods", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(derived);
                Assert.AreEqual(1, rpcs.Count, "Inherited private [Rpc] method must bind.");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void LoopbackBindsPlayerAndPreservesDisconnectReason()
        {
            var manager = CreateManager(out var root);
            var go = new GameObject("ConnectionActor");
            TrackingPoolHandler pool = null;
            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            try
            {
                var prefab = go.AddComponent<NetworkObject>();
                SetPrefabId(prefab, "test.actor");
                pool = new TrackingPoolHandler(prefab);
                manager.PrefabHandler.AddHandler(prefab, pool);
                var config = new SerializedObject(manager);
                var registry = new SerializedObject(list);
                var entries = registry.FindProperty("prefabs");
                entries.arraySize = 1;
                entries.GetArrayElementAtIndex(0).objectReferenceValue = prefab;
                registry.ApplyModifiedPropertiesWithoutUndo();
                var lists = config.FindProperty("networkPrefabsLists");
                lists.arraySize = 1;
                lists.GetArrayElementAtIndex(0).objectReferenceValue = list;
                config.FindProperty("playerPrefab").objectReferenceValue = prefab;
                config.ApplyModifiedPropertiesWithoutUndo();
                manager.StartHost();
                var actor = manager.LocalPlayer;
                Assert.IsNotNull(actor);
                Assert.AreEqual(manager.LocalSession, actor.AdmissionSession);
                Assert.Throws<System.InvalidOperationException>(() => actor.RemoveOwnership());
                manager.DisconnectClient(manager.LocalSession, "Maintenance");
                Assert.IsFalse(manager.IsRunning);
                Assert.AreEqual("Maintenance", manager.DisconnectReason);
                Assert.AreEqual(1, pool.DestroyCalls);
                Assert.AreEqual(default(SessionId), actor.AdmissionSession);
            }
            finally
            {
                manager.Stop();
                if (pool != null)
                    foreach (var instance in pool.Pool) Object.DestroyImmediate(instance.gameObject);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(list);
            }
        }

        [Test]
        public void OwnershipTransferRaisesCallbacks()
        {
            var manager = CreateManager(out var managerGo);
            var prefabGo = new GameObject("OwnedTestPrefab");
            var prefab = prefabGo.AddComponent<NetworkObject>();
            prefabGo.AddComponent<DerivedInheritedBehaviour>();
            SetPrefabId(prefab, "alpha.test.owned");

            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            var ls = new SerializedObject(list);
            var arr = ls.FindProperty("prefabs");
            arr.arraySize = 1;
            arr.GetArrayElementAtIndex(0).objectReferenceValue = prefab;
            ls.ApplyModifiedPropertiesWithoutUndo();

            var mso = new SerializedObject(manager);
            var lists = mso.FindProperty("networkPrefabsLists");
            lists.arraySize = 1;
            lists.GetArrayElementAtIndex(0).objectReferenceValue = list;
            mso.ApplyModifiedPropertiesWithoutUndo();

            var pool = new TrackingPoolHandler(prefab);
            manager.PrefabHandler.AddHandler(prefab, pool);

            try
            {
                manager.StartHost();
                var spawned = manager.Spawn(prefab, Vector3.zero, Quaternion.identity, default);
                var behaviour = spawned.GetComponent<DerivedInheritedBehaviour>();
                var reference = new NetworkObjectReference(spawned);
                Assert.IsTrue(reference.TryGet(out var resolved, manager) && resolved == spawned);

                spawned.ChangeOwnership(manager.LocalSession);
                Assert.AreEqual(manager.LocalSession, spawned.OwnerSession);
                Assert.AreEqual(1, behaviour.GainedCount);
                Assert.AreEqual(0, behaviour.LostCount);

                spawned.RemoveOwnership();
                Assert.AreEqual(default(SessionId), spawned.OwnerSession);
                Assert.AreEqual(1, behaviour.LostCount);
                Assert.AreEqual(2, behaviour.OwnerChanges.Count);

                spawned.Despawn();
                Assert.IsFalse(reference.TryGet(out _, manager));
            }
            finally
            {
                if (manager.IsRunning) manager.Stop();
                while (pool.Pool.Count > 0) Object.DestroyImmediate(pool.Pool.Dequeue().gameObject);
                Object.DestroyImmediate(prefabGo);
                Object.DestroyImmediate(managerGo);
                Object.DestroyImmediate(list);
            }
        }

        [Test]
        public void PrefabHandlerReusesPooledInstancesAcrossSpawns()
        {
            var manager = CreateManager(out var managerGo);
            var prefabGo = new GameObject("PoolTestPrefab");
            var prefab = prefabGo.AddComponent<NetworkObject>();
            prefabGo.AddComponent<DerivedInheritedBehaviour>();
            SetPrefabId(prefab, "alpha.test.pool");

            var pool = new TrackingPoolHandler(prefab);
            Assert.IsTrue(manager.PrefabHandler.AddHandler(prefab, pool));

            try
            {
                var first = manager.CreateReplica(prefab, new AtlasNet.EntityId(10), new SessionId(1), Vector3.zero, Quaternion.identity, 1, 5);
                Assert.AreEqual(1, pool.InstantiateCalls);
                Assert.AreEqual(5u, first.AuthorityEpoch);

                manager.RemoveReplica(new AtlasNet.EntityId(10));
                Assert.AreEqual(1, pool.DestroyCalls);
                Assert.AreEqual(0u, first.AuthorityEpoch, "Shutdown must reset AuthorityEpoch for pooling.");
                Assert.AreEqual(default(AtlasNet.EntityId), first.EntityId);
                Assert.AreEqual(default(SessionId), first.OwnerSession);

                var reused = manager.CreateReplica(prefab, new AtlasNet.EntityId(11), new SessionId(2), Vector3.one, Quaternion.identity, 2, 1);
                Assert.AreSame(first, reused, "Second spawn should reuse the pooled instance.");
                Assert.AreEqual(new AtlasNet.EntityId(11), reused.EntityId);
                Assert.AreEqual(new SessionId(2), reused.OwnerSession);
                Assert.AreEqual(1u, reused.AuthorityEpoch);
            }
            finally
            {
                manager.RemoveReplica(new AtlasNet.EntityId(11));
                while (pool.Pool.Count > 0) Object.DestroyImmediate(pool.Pool.Dequeue().gameObject);
                Object.DestroyImmediate(prefabGo);
                Object.DestroyImmediate(managerGo);
            }
        }

        [Test]
        public void ParentingAndBehaviourReferenceWorkIncludingDeferredParent()
        {
            var manager = CreateManager(out var managerGo);
            var prefabGo = new GameObject("ParentTestPrefab");
            var prefab = prefabGo.AddComponent<NetworkObject>();
            prefabGo.AddComponent<DerivedInheritedBehaviour>();
            SetPrefabId(prefab, "alpha.test.parent");

            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            var ls = new SerializedObject(list);
            var arr = ls.FindProperty("prefabs");
            arr.arraySize = 1;
            arr.GetArrayElementAtIndex(0).objectReferenceValue = prefab;
            ls.ApplyModifiedPropertiesWithoutUndo();

            var mso = new SerializedObject(manager);
            var lists = mso.FindProperty("networkPrefabsLists");
            lists.arraySize = 1;
            lists.GetArrayElementAtIndex(0).objectReferenceValue = list;
            mso.ApplyModifiedPropertiesWithoutUndo();

            var pool = new TrackingPoolHandler(prefab);
            manager.PrefabHandler.AddHandler(prefab, pool);

            try
            {
                manager.StartHost();
                var parent = manager.Spawn(prefab, Vector3.zero, Quaternion.identity, default);
                var child = manager.Spawn(prefab, Vector3.right, Quaternion.identity, default);
                var childBehaviour = child.GetComponent<DerivedInheritedBehaviour>();

                var bRef = new NetworkBehaviourReference(childBehaviour);
                Assert.IsTrue(bRef.TryGet<DerivedInheritedBehaviour>(out var resolved, manager) && resolved == childBehaviour);

                Assert.IsFalse(parent.TrySetParent(parent), "Self-parenting must fail.");
                Assert.IsTrue(child.TrySetParent(parent));
                Assert.AreEqual(parent.transform, child.transform.parent);
                Assert.AreEqual(parent.EntityId, child.ParentEntityId);
                Assert.AreEqual(1, childBehaviour.ParentChanges.Count);
                Assert.AreEqual(parent, childBehaviour.ParentChanges[0]);
                Assert.IsFalse(parent.TrySetParent(child), "Cyclic parenting must fail.");

                Assert.IsTrue(child.TryRemoveParent());
                Assert.IsNull(child.transform.parent);
                Assert.AreEqual(default(AtlasNet.EntityId), child.ParentEntityId);
                Assert.AreEqual(2, childBehaviour.ParentChanges.Count);
                Assert.IsNull(childBehaviour.ParentChanges[1]);

                // Deferred parent attachment when child receives ParentId before parent spawns.
                var lateParentId = new AtlasNet.EntityId(999);
                manager.SetBackendReplicaParent(child.EntityId, lateParentId, true);
                Assert.IsNull(child.transform.parent);
                var lateParent = manager.CreateReplica(prefab, lateParentId, default, Vector3.up, Quaternion.identity, 0, 0);
                Assert.AreEqual(lateParent.transform, child.transform.parent);
                Assert.AreEqual(lateParent, childBehaviour.ParentChanges[childBehaviour.ParentChanges.Count - 1]);

                var before = child.transform.position;
                manager.RemoveReplica(lateParentId);
                Assert.IsTrue(child.IsSpawned);
                Assert.IsNull(child.transform.parent);
                Assert.AreEqual(before, child.transform.position);
                var returned = manager.CreateReplica(prefab, lateParentId, default, Vector3.right, Quaternion.identity, 0, 1);
                Assert.AreEqual(returned.transform, child.transform.parent);
                Assert.AreEqual(before, child.transform.position);

                // Owner-friendly dictionary check while spawned with authority.
                childBehaviour.GetChildStats()[1] = 50;
                Assert.AreEqual(50, childBehaviour.GetChildStats()[1]);
            }
            finally
            {
                if (manager.IsRunning) manager.Stop();
                while (pool.Pool.Count > 0) Object.DestroyImmediate(pool.Pool.Dequeue().gameObject);
                Object.DestroyImmediate(prefabGo);
                Object.DestroyImmediate(managerGo);
                Object.DestroyImmediate(list);
            }
        }

        [Test]
        public void WorldStateWorksInEditorLoopback()
        {
            var manager = CreateManager(out var managerGo);
            try
            {
                manager.StartHost();
                Assert.IsNotNull(manager.WorldState);
                var write = manager.WorldState.SetStringAsync("phase", "lobby").GetAwaiter().GetResult();
                Assert.IsTrue(write.Succeeded);
                Assert.AreEqual("lobby", manager.WorldState.GetStringAsync("phase").GetAwaiter().GetResult());
                var casFail = manager.WorldState.CompareAndSetAsync("phase", new byte[] { 1 }, new byte[] { 2 }).GetAwaiter().GetResult();
                Assert.IsFalse(casFail.Succeeded);
                var casOk = manager.WorldState.CompareAndSetAsync("phase", System.Text.Encoding.UTF8.GetBytes("live"), System.Text.Encoding.UTF8.GetBytes("lobby")).GetAwaiter().GetResult();
                Assert.IsTrue(casOk.Succeeded);
                Assert.AreEqual("live", manager.WorldState.GetStringAsync("phase").GetAwaiter().GetResult());
                Assert.IsTrue(manager.WorldState.DeleteAsync("phase").GetAwaiter().GetResult());
                Assert.IsNull(manager.WorldState.GetStringAsync("phase").GetAwaiter().GetResult());
                Assert.AreEqual(2L, manager.WorldState.IncrementAsync("kills", 2).GetAwaiter().GetResult());
                Assert.AreEqual(1L, manager.WorldState.IncrementAsync("kills", -1).GetAwaiter().GetResult());

                manager.WorldState.SetStringAsync("temp", "gone").GetAwaiter().GetResult();
                manager.Stop();
                manager.StartHost();
                Assert.IsNull(manager.WorldState.GetStringAsync("temp").GetAwaiter().GetResult(), "Stop() must clear loopback WorldState.");
            }
            finally
            {
                if (manager.IsRunning) manager.Stop();
                Object.DestroyImmediate(managerGo);
            }
        }

        [Test]
        public void BinaryIpcV3CodecRoundTripsAllOpcodes()
        {
            var ready = AtlasNet.Native.UnityShardBinaryCodec.DecodeReady(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeReady(true, 12.5, 2.0, true, 6.25));
            Assert.AreEqual(3, ready.Version);
            Assert.IsTrue(ready.HasInterest);
            Assert.IsTrue(ready.HasGhostHalo);
            Assert.AreEqual(12.5, ready.InterestRadius, 1e-6);
            Assert.AreEqual(2.0, ready.ExitPadding, 1e-6);
            Assert.AreEqual(6.25, ready.GhostHaloRadius, 1e-6);

            var reply = AtlasNet.Native.UnityShardBinaryCodec.DecodeReply(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeReply(77UL, true, new byte[] { 9, 8, 7 }));
            Assert.AreEqual(77UL, reply.Request);
            Assert.IsTrue(reply.Ok);
            CollectionAssert.AreEqual(new byte[] { 9, 8, 7 }, reply.Snapshot);

            var xform = AtlasNet.Native.UnityShardBinaryCodec.DecodeTransform(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeTransform(42UL, new Vector3(1f, 2f, 3f)));
            Assert.AreEqual(42UL, xform.Entity);
            Assert.AreEqual(new Vector3(1f, 2f, 3f), xform.UnityPosition);

            var stateReq = AtlasNet.Native.UnityShardBinaryCodec.DecodeStateStoreRequest(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeStateStoreRequest(
                    9UL, AtlasNet.Native.UnityShardBinaryCodec.StateActionCas, "global:key",
                    new byte[] { 1, 2 }, true, new byte[] { 3, 4 }, 1500));
            Assert.AreEqual(9UL, stateReq.OpId);
            Assert.AreEqual(AtlasNet.Native.UnityShardBinaryCodec.StateActionCas, stateReq.Action);
            Assert.AreEqual("global:key", stateReq.Key);
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, stateReq.Value);
            Assert.IsTrue(stateReq.HasExpected);
            CollectionAssert.AreEqual(new byte[] { 3, 4 }, stateReq.Expected);
            Assert.AreEqual(1500L, stateReq.TtlMs);

            var stateRep = AtlasNet.Native.UnityShardBinaryCodec.DecodeStateStoreReply(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeStateStoreReply(9UL, true, false, System.Array.Empty<byte>(), "err"));
            Assert.AreEqual(9UL, stateRep.OpId);
            Assert.IsTrue(stateRep.Ok);
            Assert.IsFalse(stateRep.Found);
            Assert.AreEqual("err", stateRep.Error);

            var ghost = AtlasNet.Native.UnityShardBinaryCodec.DecodeGhostEvent(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeGhostEvent(
                    AtlasNet.Native.UnityShardBinaryCodec.GhostVariable, 55UL, 123456UL, new byte[] { 4, 5 }));
            Assert.AreEqual(AtlasNet.Native.UnityShardBinaryCodec.GhostVariable, ghost.Kind);
            Assert.AreEqual(55UL, ghost.Entity);
            Assert.AreEqual(123456UL, ghost.OwnerWorkerHash);
            CollectionAssert.AreEqual(new byte[] { 4, 5 }, ghost.Payload);


            var spawn = AtlasNet.Native.UnityShardBinaryCodec.DecodeSpawn(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeSpawn(3UL, 4UL, 5UL, "main", 1.5, 2.5, 3.5, new byte[] { 6 }, "userA"));
            Assert.AreEqual(3UL, spawn.Request);
            Assert.AreEqual(4UL, spawn.Client);
            Assert.AreEqual(5UL, spawn.Entity);
            Assert.AreEqual("main", spawn.World);
            Assert.AreEqual("userA", spawn.TicketUserId);
            CollectionAssert.AreEqual(new byte[] { 6 }, spawn.Admission);

            var cmds = AtlasNet.Native.UnityShardBinaryCodec.DecodeCommands(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeCommands(new[]
                {
                    new AtlasNet.Native.UnityShardBinaryCodec.CommandItem(11UL, 12UL, 1, 2, 3, 4, new byte[] { 7, 8 })
                }));
            Assert.AreEqual(1, cmds.Count);
            Assert.AreEqual(11UL, cmds[0].Entity);
            Assert.AreEqual(12UL, cmds[0].Sequence);
            CollectionAssert.AreEqual(new byte[] { 7, 8 }, cmds[0].Payload);

            var mig = AtlasNet.Native.UnityShardBinaryCodec.DecodeMigration(
                AtlasNet.Native.UnityShardBinaryCodec.EncodeMigration(
                    8UL, AtlasNet.Native.UnityShardBinaryCodec.MigPrepareRestore, 99UL, "00000000-0000-0000-0000-000000000001", new byte[] { 42 }));
            Assert.AreEqual(8UL, mig.Request);
            Assert.AreEqual(AtlasNet.Native.UnityShardBinaryCodec.MigPrepareRestore, mig.Operation);
            Assert.AreEqual(99UL, mig.Entity);
            CollectionAssert.AreEqual(new byte[] { 42 }, mig.Snapshot);

            using (var rw = new AtlasNet.Native.UnityShardBinaryCodec.BufferWriter())
            {
                rw.WriteBool(true);
                rw.WriteBool(true);
                rw.WriteI64(7);
                rw.WriteU64(3);
                rw.WriteU8(2);
                rw.WriteF64(-10.0); rw.WriteF64(double.NegativeInfinity); rw.WriteF64(0.0);
                rw.WriteF64(10.0); rw.WriteF64(double.PositiveInfinity); rw.WriteF64(0.0);
                rw.WriteU32(1);
                rw.WriteF64(1.0); rw.WriteF64(0.0); rw.WriteF64(0.0); rw.WriteF64(5.0); rw.WriteBool(true);
                var (ownsOrigin, shapeJson) = AtlasNet.Native.UnityShardBinaryCodec.DecodeRegionJson(rw.ToArray());
                Assert.IsTrue(ownsOrigin);
                StringAssert.Contains("\"id\":7", shapeJson);
                StringAssert.Contains("\"min\":[-10.0,null,0.0]", shapeJson);
                StringAssert.Contains("\"planes\":[{\"normal\":[1.0,0.0,0.0],\"offset\":5.0,\"exclusive\":true}]", shapeJson);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TicketIdentityFollowsNativeAdmissionAcrossHandoff(bool spectator)
        {
            // Loopback supplies the server role without an IPC socket. Exercise the real
            // native spawn, extract and restore handlers with separate transfer journals.
            var manager = CreateManager(out var root);
            var prefab = new GameObject("Admission").AddComponent<NetworkObject>();
            SetPrefabId(prefab, "alpha.test.admission");
            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            var settings = new SerializedObject(list);
            var entries = settings.FindProperty("prefabs");
            entries.arraySize = 1;
            entries.GetArrayElementAtIndex(0).objectReferenceValue = prefab;
            settings.ApplyModifiedPropertiesWithoutUndo();
            var config = new SerializedObject(manager);
            var lists = config.FindProperty("networkPrefabsLists");
            lists.arraySize = 1;
            lists.GetArrayElementAtIndex(0).objectReferenceValue = list;
            config.ApplyModifiedPropertiesWithoutUndo();
            var pool = new TrackingPoolHandler(prefab);
            manager.PrefabHandler.AddHandler(prefab, pool);
            var session = new SessionId(42);
            var entity = new AtlasNet.EntityId(123);
            const string subject = "issuer:account_42";
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var type = typeof(NativeShardBackend);
            var source = new NativeShardBackend(manager, prefab);
            var target = new NativeShardBackend(manager, prefab);
            var field = type.GetField("migration", flags);
            var send = (UnityShardMigration)field.GetValue(source);
            var receive = (UnityShardMigration)field.GetValue(target);
            string transfer = System.Guid.NewGuid().ToString();
            Codec.MigrationPacket Packet(byte op, byte[] data = null) =>
                new Codec.MigrationPacket(1, op, entity.Value, transfer, data);
            bool Join(string user) => (bool)type.GetMethod("SpawnPlayer", flags).Invoke(source, new object[] {
                new Codec.SpawnPacket(1, session.Value, entity.Value, "test", 0, 0, 0,
                    spectator ? NativeShardBackend.SpectatorAdmission : System.Array.Empty<byte>(), user) });
            try
            {
                manager.ConnectionData = System.Text.Encoding.UTF8.GetBytes(subject);
                manager.StartHost();
                Assert.IsFalse(manager.TryGetUserId(manager.LocalSession, out _));
                manager.playerPrefab = prefab;
                manager.ConnectionApprovalCallback = (request, response) => response.Approved = false;
                Assert.IsFalse(Join(subject));
                Assert.IsFalse(manager.TryGetUserId(session, out _));
                manager.ConnectionApprovalCallback = null;
                Assert.IsTrue(Join(subject));
                Assert.IsFalse(Join("different"));
                Assert.IsTrue(manager.TryGetUserId(session, out var id));
                Assert.AreEqual(subject, id);
                Assert.IsTrue(manager.TryGet(entity, out var actor));
                using (var publicState = new NetWriter())
                {
                    actor.WriteSnapshot(publicState, session);
                    StringAssert.DoesNotContain(subject, System.Text.Encoding.UTF8.GetString(publicState.ToArray()));
                }
                Assert.IsTrue(send.Handle(Packet(Codec.MigPrepareExtract), out _));
                Assert.IsTrue(send.Handle(Packet(Codec.MigAbortExtract), out _));
                Assert.IsTrue(manager.TryGetUserId(session, out id));
                Assert.AreEqual(subject, id);
                transfer = System.Guid.NewGuid().ToString();
                Assert.IsTrue(send.Handle(Packet(Codec.MigPrepareExtract), out var snapshot));
                Assert.IsTrue(send.Handle(Packet(Codec.MigCommitExtract), out _));
                Assert.IsFalse(manager.TryGetUserId(session, out _));
                Assert.IsTrue(receive.Handle(Packet(Codec.MigPrepareRestore, snapshot), out _));
                Assert.IsFalse(manager.TryGetUserId(session, out _));
                Assert.IsTrue(receive.Handle(Packet(Codec.MigCommitRestore), out _));
                Assert.IsTrue(manager.TryGetUserId(session, out id));
                Assert.AreEqual(subject, id);
                Assert.IsTrue(manager.TryGet(entity, out var restored));
                restored.RevokeAdmission();
                Assert.IsFalse(manager.TryGetUserId(session, out id));
                Assert.AreEqual(string.Empty, id);
                manager.RemoveReplica(entity);
                Assert.IsTrue(Join(""));
                Assert.IsFalse(manager.TryGetUserId(session, out _));
            }
            finally
            {
                manager.Stop();
                while (pool.Pool.Count > 0) Object.DestroyImmediate(pool.Pool.Dequeue().gameObject);
                Object.DestroyImmediate(prefab.gameObject);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(list);
            }
        }

        [Test]
        public void NativeBorderGhostLifecycleAndPromotion()
        {
            var managerGo = new GameObject("GhostTestManager");
            var manager = managerGo.AddComponent<NetworkManager>();
            var prefabGo = new GameObject("GhostTestPrefab");
            var prefab = prefabGo.AddComponent<NetworkObject>();
            SetPrefabId(prefab, "alpha.test.ghost");

            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            var ls = new SerializedObject(list);
            var arr = ls.FindProperty("prefabs");
            arr.arraySize = 1;
            arr.GetArrayElementAtIndex(0).objectReferenceValue = prefab;
            ls.ApplyModifiedPropertiesWithoutUndo();

            var mso = new SerializedObject(manager);
            var lists = mso.FindProperty("networkPrefabsLists");
            lists.arraySize = 1;
            lists.GetArrayElementAtIndex(0).objectReferenceValue = list;
            mso.FindProperty("editorLoopback").boolValue = false;
            mso.ApplyModifiedPropertiesWithoutUndo();

            var pool = new TrackingPoolHandler(prefab);
            manager.PrefabHandler.AddHandler(prefab, pool);
            manager.ValidatePrefabRegistry();

            var backend = new NativeShardBackend(manager, null);
            var localWorkerProp = typeof(NativeShardBackend).GetProperty("LocalWorkerId");
            localWorkerProp.SetValue(backend, 100UL);
            var handleGhost = typeof(NativeShardBackend).GetMethod("HandleGhostEvent", BindingFlags.NonPublic | BindingFlags.Instance);
            var migrationObj = typeof(NativeShardBackend).GetField("migration", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(backend);
            var migrationHandle = migrationObj.GetType().GetMethod("Handle", BindingFlags.Public | BindingFlags.Instance);

            try
            {
                const ulong ghostEntityId = 500UL;
                const ulong remoteWorker = 200UL;

                // Build a snapshot matching NativeShardBackend.PublishReplicaSnapshot layout.
                byte[] snapshotBytes;
                using (var w = new NetWriter())
                {
                    w.Write(new AtlasNet.EntityId(ghostEntityId));
                    w.Write(remoteWorker);
                    w.Write(2u);
                    w.Write(prefab.PrefabId);
                    w.Write(new SessionId(7));
                    w.Write(new Vector3(4f, 0f, 6f));
                    w.Write(Quaternion.identity);
                    w.WriteBytes(new byte[] { 0 });
                    w.Write(10u);
                    snapshotBytes = w.ToArray();
                }

                // 1) Enter border halo -> creates ghost replica.
                handleGhost.Invoke(backend, new object[] { AtlasNet.Native.UnityShardBinaryCodec.GhostSnapshot, ghostEntityId, remoteWorker, snapshotBytes });
                Assert.AreEqual(1, backend.GhostCount);
                Assert.AreEqual(0, backend.LocalAuthorityCount);
                Assert.IsTrue(manager.TryGet(new AtlasNet.EntityId(ghostEntityId), out var ghost));
                Assert.AreEqual(remoteWorker, ghost.SimulationWorker);

                // 2) Full UnityShardMigration prepare_restore + commit_restore promotes the ghost without duplicate spawn error.
                byte[] handoffState = manager.CaptureMigrationState(new AtlasNet.EntityId(ghostEntityId));
                byte[] restorePayload;
                using (var rw = new NetWriter())
                {
                    rw.Write(prefab.PrefabId);
                    rw.Write(new SessionId(7));
                    rw.Write(3u);
                    rw.WriteBytes(handoffState);
                    restorePayload = rw.ToArray();
                }
                const string transferUuid = "11111111-2222-3333-4444-555555555555";
                var prepareArgs = new object[]
                {
                    new AtlasNet.Native.UnityShardBinaryCodec.MigrationPacket(1UL, AtlasNet.Native.UnityShardBinaryCodec.MigPrepareRestore, ghostEntityId, transferUuid, restorePayload),
                    null
                };
                Assert.IsTrue((bool)migrationHandle.Invoke(migrationObj, prepareArgs), "prepare_restore must accept an entity that only exists locally as a border ghost.");
                var commitArgs = new object[]
                {
                    new AtlasNet.Native.UnityShardBinaryCodec.MigrationPacket(2UL, AtlasNet.Native.UnityShardBinaryCodec.MigCommitRestore, ghostEntityId, transferUuid, System.Array.Empty<byte>()),
                    null
                };
                Assert.IsTrue((bool)migrationHandle.Invoke(migrationObj, commitArgs), "commit_restore must promote the border ghost.");
                Assert.AreEqual(0, backend.GhostCount);
                Assert.AreEqual(1, backend.LocalAuthorityCount);
                Assert.IsTrue(manager.TryGet(new AtlasNet.EntityId(ghostEntityId), out var promoted));
                Assert.AreEqual(100UL, promoted.SimulationWorker);
                Assert.AreEqual(3u, promoted.AuthorityEpoch);

                // 3) GhostRemove on an already-promoted authoritative entity must NOT remove it.
                handleGhost.Invoke(backend, new object[] { AtlasNet.Native.UnityShardBinaryCodec.GhostRemove, ghostEntityId, remoteWorker, System.Array.Empty<byte>() });
                Assert.IsTrue(manager.TryGet(new AtlasNet.EntityId(ghostEntityId), out _));
            }
            finally
            {
                if (manager.TryGet(new AtlasNet.EntityId(500UL), out _))
                    manager.RemoveReplica(new AtlasNet.EntityId(500UL));
                while (pool.Pool.Count > 0) Object.DestroyImmediate(pool.Pool.Dequeue().gameObject);
                Object.DestroyImmediate(prefabGo);
                Object.DestroyImmediate(managerGo);
                Object.DestroyImmediate(list);
            }
        }

        [Test]
        public void BackendPlumbingAndCodecStayHiddenFromPublicApi()
        {
            var managerType = typeof(NetworkManager);
            Assert.IsNull(managerType.GetMethod("CreateReplica", BindingFlags.Public | BindingFlags.Instance), "CreateReplica must be hidden behind INetworkBackendHost.");
            Assert.IsNull(managerType.GetMethod("DispatchBackendRpc", BindingFlags.Public | BindingFlags.Instance), "DispatchBackendRpc must be hidden behind INetworkBackendHost.");
            Assert.IsNull(managerType.GetMethod("ReportTransportFailure", BindingFlags.Public | BindingFlags.Instance), "ReportTransportFailure must be hidden behind INetworkBackendHost.");
            Assert.IsTrue(typeof(INetworkBackendHost).IsAssignableFrom(managerType), "NetworkManager must implement INetworkBackendHost.");
            Assert.IsFalse(typeof(AtlasNet.Native.UnityShardBinaryCodec).IsPublic, "UnityShardBinaryCodec must be internal.");
            var hiddenAttr = System.Attribute.GetCustomAttribute(typeof(AtlasNet.Native.NativeReplicationSamples), typeof(System.ComponentModel.EditorBrowsableAttribute)) as System.ComponentModel.EditorBrowsableAttribute;
            Assert.IsNotNull(hiddenAttr, "NativeReplicationSamples must be hidden from IntelliSense.");
            Assert.AreEqual(System.ComponentModel.EditorBrowsableState.Never, hiddenAttr.State);
        }

        [Test]
        public void TickInterpolationAdvancesBetweenLoopbackTicks()
        {
            var manager = CreateManager(out var managerGo);
            try
            {
                manager.StartHost();
                var backendProp = typeof(NetworkManager).GetProperty("Backend", BindingFlags.NonPublic | BindingFlags.Instance);
                var backend = (IWorldBackend)backendProp.GetValue(manager);
                float halfTick = 0.5f / manager.TickRate;
                backend.PollAndTick(halfTick);
                float alpha = manager.TickInterpolation;
                Assert.Greater(alpha, 0.2f, "Loopback TickInterpolation must advance between ticks.");
                Assert.Less(alpha, 0.9f, "Loopback TickInterpolation must stay below 1 mid-tick.");
            }
            finally
            {
                if (manager.IsRunning) manager.Stop();
                Object.DestroyImmediate(managerGo);
            }
        }
    }
}
