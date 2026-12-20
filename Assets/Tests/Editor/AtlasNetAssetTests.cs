using AtlasNet;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AtlasNetDemo.Tests
{
    public sealed class AtlasNetAssetTests
    {
        private const string Sample = "Assets/Tests/Fixtures/00 Shared/";

        [Test]
        public void UnsignedRpcPrimitivesPreserveEntityIdsAndEpochs()
        {
            var codec = typeof(NetworkBehaviour).Assembly.GetType("AtlasNet.RpcMethods", true);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            var write = codec.GetMethod("Write", flags); var read = codec.GetMethod("Read", flags);
            using var writer = new NetWriter();
            write.Invoke(null, new object[] { writer, typeof(ulong), ulong.MaxValue });
            write.Invoke(null, new object[] { writer, typeof(uint), uint.MaxValue });
            using var reader = new NetReader(writer.ToArray());
            Assert.AreEqual(ulong.MaxValue, read.Invoke(null, new object[] { reader, typeof(ulong) }));
            Assert.AreEqual(uint.MaxValue, read.Invoke(null, new object[] { reader, typeof(uint) }));
            Assert.IsFalse(reader.HasRemaining);
        }

        [Test]
        public void IdentityAndPayloadRoundTrip()
        {
            var entity = new AtlasNet.EntityId(829381);
            var session = new SessionId(42);
            using (var writer = new NetWriter())
            {
                writer.Write(entity);
                writer.Write(session);
                writer.Write(new Vector3(1, 2, 3));
                using (var reader = new NetReader(writer.ToArray()))
                {
                    Assert.AreEqual(entity, reader.ReadEntityId());
                    Assert.AreEqual(session, reader.ReadSessionId());
                    Assert.AreEqual(new Vector3(1, 2, 3), reader.ReadVector3());
                }
            }
        }

        [Test]
        public void VariableAndRpcPermissionsMatchDeclaredDefaults()
        {
            var serverValue = new NetworkVariable<int>(7);
            Assert.AreEqual(NetworkVariableReadPermission.Everyone, serverValue.ReadPermission);
            Assert.AreEqual(NetworkVariableWritePermission.Server, serverValue.WritePermission);

            var ownerValue = new NetworkVariable<Quaternion>(Quaternion.identity,
                NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
            Assert.AreEqual(NetworkVariableWritePermission.Owner, ownerValue.WritePermission);

            var rpc = new RpcAttribute(SendTo.Everyone)
            {
                InvokePermission = RpcInvokePermission.Owner
            };
            Assert.AreEqual(SendTo.Everyone, rpc.Target);
            Assert.AreEqual(RpcInvokePermission.Owner, rpc.InvokePermission);
        }

        [Test]
        public void NetworkRigidbodyRequiresMatchingPoseWritersAndMakesReplicaKinematic()
        {
            var gameObject = new GameObject("Network Rigidbody Test");
            try
            {
                gameObject.AddComponent<NetworkObject>();
                var body = gameObject.AddComponent<Rigidbody>();
                body.interpolation = RigidbodyInterpolation.Interpolate;
                var networkTransform = gameObject.AddComponent<NetworkTransform>();
                var networkRigidbody = gameObject.AddComponent<NetworkRigidbody>();

                // Owner-written rotation is the ordinary player default, but not
                // a valid source for one server-simulated physics body.
                Assert.Throws<System.InvalidOperationException>(() => networkRigidbody.OnNetworkSpawn());

                var serializedTransform = new SerializedObject(networkTransform);
                serializedTransform.FindProperty("rotationWriter").enumValueIndex = (int)TransformWriter.Server;
                serializedTransform.ApplyModifiedPropertiesWithoutUndo();
                networkRigidbody.OnNetworkSpawn();
                Assert.IsTrue(body.isKinematic);
                Assert.AreEqual(RigidbodyInterpolation.None, body.interpolation);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void RegistryRejectsMissingPrefabWithClearError()
        {
            var gameObject = new GameObject("Registry validation test");
            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            try
            {
                var listData = new SerializedObject(list);
                listData.FindProperty("prefabs").arraySize = 1;
                listData.ApplyModifiedPropertiesWithoutUndo();
                var manager = gameObject.AddComponent<NetworkManager>();
                var data = new SerializedObject(manager);
                var entries = data.FindProperty("networkPrefabsLists");
                entries.arraySize = 1;
                entries.GetArrayElementAtIndex(0).objectReferenceValue = list;
                data.ApplyModifiedPropertiesWithoutUndo();
                var error = Assert.Throws<System.InvalidOperationException>(() => manager.ValidateRegistry());
                StringAssert.Contains("missing NetworkObject prefab", error.Message);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
                Object.DestroyImmediate(list);
            }
        }

        [Test]
        public void PlayerPrefabMustAppearInAssignedList()
        {
            var gameObject = new GameObject("Player registration test");
            try
            {
                var manager = gameObject.AddComponent<NetworkManager>();
                var player = AssetDatabase.LoadAssetAtPath<NetworkObject>(Sample + "Prefabs/ClientCrossServerPlayer.prefab");
                Assert.IsNotNull(player);
                var data = new SerializedObject(manager);
                data.FindProperty("playerPrefab").objectReferenceValue = player;
                data.ApplyModifiedPropertiesWithoutUndo();
                var error = Assert.Throws<System.InvalidOperationException>(() => manager.ValidateRegistry());
                StringAssert.Contains("must be registered in a Network Prefabs List", error.Message);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void ClientCannotCanonicallySpawn()
        {
            var gameObject = new GameObject("Spawn permission test");
            var backend = ScriptableObject.CreateInstance<LegacyDemoBackendProvider>();
            try
            {
                var manager = gameObject.AddComponent<NetworkManager>();
                manager.SetBackend(backend);
                var error = Assert.Throws<System.InvalidOperationException>(() =>
                    manager.Spawn("anything", Vector3.zero, Quaternion.identity));
                StringAssert.Contains("canonically spawn", error.Message);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
                Object.DestroyImmediate(backend);
            }
        }
    }
}

