using System.Linq;
using AtlasNet;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AtlasNetDemo.Tests
{
    public sealed class SampleShowcaseTests
    {
        [Test]
        public void ReferenceIsInactiveAndSelfContained()
        {
            const string root = "Assets/Samples/AtlasNet Unity/0.1.0/Developer Reference/";
            const string path = root + "Scenes/DeveloperReference.unity";
            Assert.IsEmpty(AssetDatabase.GetDependencies(path, true)
                .Where(p => p.StartsWith("Assets/") && !p.StartsWith(root)));
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var archive = scene.GetRootGameObjects().Single();
                Assert.IsFalse(archive.activeSelf);
                Assert.AreEqual(12, archive.transform.childCount);
                foreach (Transform topic in archive.transform)
                {
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(topic.gameObject);
                    Assert.IsNotNull(source, topic.name);
                    Assert.AreEqual(root + "Prefabs/" + topic.name + ".prefab", AssetDatabase.GetAssetPath(source));
                    Assert.IsFalse(PrefabUtility.HasPrefabInstanceAnyOverrides(topic.gameObject, false), topic.name);
                }
                foreach (string example in new[] { "ConnectionManagement", "AdvancedReplication",
                    "ReplicaFiltering", "SpatialNetworking", "NetworkingUtilities", "ProviderExamples" })
                {
                    var behaviour = archive.GetComponentsInChildren<MonoBehaviour>(true)
                        .Single(b => b && b.GetType().Name == example);
                    var fields = new SerializedObject(behaviour).GetIterator();
                    bool enter = true;
                    while (fields.NextVisible(enter))
                    {
                        enter = false;
                        if (fields.propertyType == SerializedPropertyType.ObjectReference)
                            Assert.IsNotNull(fields.objectReferenceValue, $"{example}.{fields.name}");
                    }
                }
                var manager = archive.GetComponentInChildren<NetworkManager>(true);
                Assert.IsNotNull(manager);
                Assert.AreEqual(PrefabAssetType.Variant, PrefabUtility.GetPrefabAssetType(manager.gameObject));
                var registry = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(root + "ReferencePrefabs.asset");
                var registered = archive.GetComponentsInChildren<NetworkObject>(true)
                    .Select(obj => PrefabUtility.GetCorrespondingObjectFromOriginalSource(obj)).ToArray();
                Assert.AreEqual(8, registered.Length);
                CollectionAssert.AreEquivalent(registered, registry.Prefabs);
                manager.ValidateRegistry();
                foreach (var child in archive.GetComponentsInChildren<Transform>(true))
                    Assert.Zero(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject), child.name);
                foreach (var component in typeof(NetworkObject).Assembly.GetExportedTypes()
                    .Where(t => !t.IsAbstract && typeof(MonoBehaviour).IsAssignableFrom(t)))
                    Assert.IsNotNull(archive.GetComponentInChildren(component, true), component.Name);
            }
            finally
            {
                if (opened) EditorSceneManager.CloseScene(scene, true);
            }
        }

        [TestCase("Starter Kit", "StarterKit")]
        [TestCase("Client Prediction", "ClientPrediction")]
        [TestCase("Native Soccer", "NativeSoccer")]
        public void SampleIsSelfContained(string folder, string sceneName)
        {
            var root = $"Assets/Samples/AtlasNet Unity/0.1.0/{folder}/";
            var path = $"{root}Scenes/{sceneName}.unity";
            var external = AssetDatabase.GetDependencies(path, true).Where(p =>
                p.StartsWith("Assets/") && !p.StartsWith(root) && !p.StartsWith("Assets/TextMesh Pro/"));
            Assert.IsEmpty(external);
            var scene = SceneManager.GetSceneByPath(path);
            bool opened = !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects();
                var manager = roots.SelectMany(r => r.GetComponentsInChildren<NetworkManager>(true)).Single();
                manager.ValidateRegistry();
                var player = manager.PlayerPrefab;
                Assert.IsNotNull(player);
                Assert.AreEqual(sceneName != "NativeSoccer", manager.UsesEditorLoopback);
                if (manager.UsesEditorLoopback)
                    Assert.IsTrue(new SerializedObject(manager).FindProperty("startLoopbackAutomatically").boolValue);
                var animator = player.GetComponentsInChildren<Animator>(true).Single();
                var sync = player.GetComponent<NetworkAnimator>();
                Assert.IsNotNull(sync);
                Assert.AreEqual(sceneName == "NativeSoccer" ? AnimatorWriter.Server : AnimatorWriter.Owner, sync.Writer);
                Assert.AreEqual(animator, new SerializedObject(sync).FindProperty("animator").objectReferenceValue);
                Assert.IsFalse(animator.applyRootMotion);
                var skin = animator.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
                var model = AssetDatabase.GetAssetPath(skin.sharedMesh);
                StringAssert.StartsWith(root, model);
                StringAssert.EndsWith("/Robot.fbx", model);
                Assert.IsNotEmpty(skin.bones);
                Assert.IsNotNull(skin.sharedMaterial);
                var clips = animator.runtimeAnimatorController.animationClips;
                bool soccer = sceneName == "NativeSoccer";
                var expected = soccer ? new[] { "RobotIdle", "RobotWalk", "RobotWaveArm" } : new[] { "RobotIdle", "RobotWalk" };
                CollectionAssert.AreEquivalent(expected, clips.Select(c => c.name));
                var controller = (UnityEditor.Animations.AnimatorController)animator.runtimeAnimatorController;
                CollectionAssert.AreEquivalent(soccer ? new[] { "Speed", "Wave" } : new[] { "Speed" },
                    controller.parameters.Select(parameter => parameter.name));
                Assert.AreEqual(soccer ? 2 : 1, controller.layers.Length);
                foreach (var clip in clips) Assert.AreEqual(model, AssetDatabase.GetAssetPath(clip));
                if (soccer)
                {
                    var pose = new SerializedObject(player.GetComponent<NetworkTransform>());
                    foreach (var axis in new[] { "positionWriter", "rotationWriter" })
                        Assert.AreEqual((int)TransformWriter.Server, pose.FindProperty(axis).intValue);
                    foreach (var pair in new[] { ("SoccerSession", "hudPrefab"), ("NativeSoccerLauncher", "remoteManagerPrefab") })
                    {
                        var component = manager.GetComponent(pair.Item1);
                        Assert.IsNotNull(component, pair.Item1);
                        var prefab = new SerializedObject(component).FindProperty(pair.Item2).objectReferenceValue as Component;
                        Assert.IsNotNull(prefab, pair.Item2);
                        StringAssert.StartsWith(root, AssetDatabase.GetAssetPath(prefab));
                        foreach (var child in prefab.GetComponentsInChildren<Transform>(true))
                            Assert.Zero(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject), child.name);
                    }
                }
                if (sceneName == "ClientPrediction")
                {
                    Assert.AreEqual(animator.transform, player.GetComponent<PredictedCharacterController>().VisualRoot);
                    Assert.IsNull(player.GetComponent<NetworkTransform>());
                }
                if (sceneName == "StarterKit")
                {
                    var pose = new SerializedObject(player.GetComponent<NetworkTransform>());
                    Assert.AreEqual((int)TransformWriter.Owner, pose.FindProperty("positionWriter").intValue);
                    Assert.AreEqual((int)TransformWriter.Owner, pose.FindProperty("rotationWriter").intValue);
                }
                foreach (var go in roots.Append(player.gameObject))
                    foreach (var child in go.GetComponentsInChildren<Transform>(true))
                        Assert.Zero(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject), child.name);
            }
            finally
            {
                if (opened) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
