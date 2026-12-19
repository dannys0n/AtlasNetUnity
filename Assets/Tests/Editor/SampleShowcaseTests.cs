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
                Assert.IsNotNull(player.GetComponentInChildren<Animator>());
                if (sceneName == "ClientPrediction")
                {
                    Assert.IsNotNull(player.GetComponent<PredictedCharacterController>().VisualRoot);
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
