using System;
using System.IO;
using Game.Core;
using Game.Editor;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class Integration_PlaceholderBindingTests
    {
        private string _folder;
        private string _manifest;
        private string _oldClip;
        private string _newClip;
        private string _motion;
        private JObject _entry;

        [SetUp]
        public void SetUp()
        {
            _folder = "Assets/" + nameof(Integration_PlaceholderBindingTests) + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(_folder));
            _manifest = Path.GetTempFileName();
            _oldClip = _folder + "/PLACEHOLDER_Attack.anim";
            _newClip = _folder + "/Attack.anim";
            _motion = _folder + "/Swing.asset";
            AnimationClip old = new AnimationClip();
            AssetDatabase.CreateAsset(old, _oldClip);
            AssetDatabase.CreateAsset(new AnimationClip(), _newClip);
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info.activeClip = old;
            AssetDatabase.CreateAsset(motion, _motion);
            _entry = new JObject
            {
                ["id"] = "swing",
                ["feature"] = "Animation",
                ["type"] = "Animation",
                ["description"] = "攻撃の見た目",
                ["placeholder"] = _oldClip,
                ["path"] = _newClip,
                ["target"] = Target(_motion, "Swing", "MotionDefinition", "info.activeClip"),
                ["status"] = "pending"
            };
        }

        [TearDown]
        public void TearDown()
        {
            if (SceneManager.GetActiveScene().path == _folder + "/Harness.unity")
            {
                Scene harness = SceneManager.GetActiveScene();
                Scene empty = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(empty);
                EditorSceneManager.CloseScene(harness, true);
            }
            AssetDatabase.DeleteAsset(_folder);
            File.Delete(_manifest);
        }

        [Test]
        public void Bind_ClipOnMotion_ChangesOnlyRequestedEntryAndRemovesActiveMarker()
        {
            JObject other = new JObject { ["id"] = "other", ["status"] = "pending" };
            File.WriteAllText(_manifest, new JArray(_entry, other).ToString());
            PlaceholderBinding.Apply(_manifest, "swing");

            Assert.That(AssetDatabase.GetAssetPath(ActiveClip()), Is.EqualTo(_newClip));
            JArray result = JArray.Parse(File.ReadAllText(_manifest));
            Assert.That((string)result[0]["status"], Is.EqualTo("placed"));
            Assert.That(JToken.DeepEquals(result[1], other), Is.True);
            Assert.That(File.Exists(_oldClip), Is.False);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(_manifest, "swing"));
        }

        [TestCase("missing")]
        [TestCase("wrongType")]
        [TestCase("staleReference")]
        [TestCase("badPath")]
        [TestCase("missingProperty")]
        [TestCase("duplicate")]
        [TestCase("shared")]
        public void Bind_InvalidOrSharedEntry_PreservesOriginalAndManifest(string reason)
        {
            switch (reason)
            {
                case "missing": _entry["path"] = _folder + "/Absent.anim"; break;
                case "wrongType": _entry["path"] = _motion; break;
                case "staleReference": _entry["placeholder"] = _folder + "/PLACEHOLDER_Other.anim"; break;
                case "badPath": _entry["path"] = _folder + "/../" + Path.GetFileName(_folder) + "/Attack.anim"; break;
                case "missingProperty": _entry["target"]["property"] = "info.duration"; break;
                case "shared":
                    MotionDefinition other = ScriptableObject.CreateInstance<MotionDefinition>();
                    other.info.preMotionClip = ActiveClip();
                    AssetDatabase.CreateAsset(other, _folder + "/Other.asset");
                    break;
            }

            JArray entries = new JArray(_entry);
            if (reason == "duplicate") entries.Add(_entry.DeepClone());
            string original = entries.ToString();
            File.WriteAllText(_manifest, original);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(_manifest, "swing"));
            Assert.That(File.ReadAllText(_manifest), Is.EqualTo(original));
            Assert.That(AssetDatabase.GetAssetPath(ActiveClip()), Is.EqualTo(_oldClip));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Bind_MarkedObject_AssignsEmptyFieldAndPersistsCleanName(bool sceneFile)
        {
            string source = _folder + "/Rock.asset";
            AssetDatabase.CreateAsset(new Mesh(), source);
            string target = _folder + (sceneFile ? "/Room.unity" : "/Room.prefab");
            // バッチ起動直後の無題シーンには他のシーンを加算できない。
            if (sceneFile && string.IsNullOrEmpty(SceneManager.GetActiveScene().path))
            {
                if (!Application.isBatchMode) Assert.Ignore("開いている無題シーンを保存してから実行してください。");
                Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), _folder + "/Harness.unity"));
            }
            Scene scene = sceneFile
                ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive)
                : EditorSceneManager.NewPreviewScene();
            try
            {
                GameObject room = new GameObject("Room");
                SceneManager.MoveGameObjectToScene(room, scene);
                GameObject rock = new GameObject("[PLACEHOLDER] Rock", typeof(MeshFilter));
                SceneManager.MoveGameObjectToScene(rock, scene);
                rock.transform.SetParent(room.transform);
                GameObject child = new GameObject("Pebble", typeof(MeshFilter));
                SceneManager.MoveGameObjectToScene(child, scene);
                child.transform.SetParent(rock.transform);
                child.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(source);
                if (sceneFile) Assert.That(EditorSceneManager.SaveScene(scene, target), Is.True);
                else PrefabUtility.SaveAsPrefabAsset(room, target);
            }
            finally
            {
                if (sceneFile) EditorSceneManager.CloseScene(scene, true);
                else EditorSceneManager.ClosePreviewScene(scene);
            }

            _entry.Remove("placeholder");
            _entry["type"] = "Model";
            _entry["path"] = source;
            _entry["target"] = Target(target, "Room/[PLACEHOLDER] Rock", "MeshFilter", "m_Mesh");
            JObject placed = (JObject)_entry.DeepClone();
            placed["id"] = "pebble";
            placed["status"] = "placed";
            placed["target"]["object"] = "Room/[PLACEHOLDER] Rock/Pebble";
            JObject sibling = (JObject)_entry.DeepClone();
            sibling["id"] = "rocky";
            sibling["target"]["object"] = "Room/[PLACEHOLDER] Rocky";
            File.WriteAllText(_manifest, new JArray(_entry, placed, sibling).ToString());
            PlaceholderBinding.Apply(_manifest, "swing");

            Assert.That(SceneManager.GetSceneByPath(target).isLoaded, Is.False);
            if (sceneFile) scene = EditorSceneManager.OpenPreviewScene(target);
            try
            {
                GameObject root = sceneFile ? scene.GetRootGameObjects()[0] : AssetDatabase.LoadAssetAtPath<GameObject>(target);
                MeshFilter filter = root.transform.Find("Rock").GetComponent<MeshFilter>();
                Assert.That(AssetDatabase.GetAssetPath(filter.sharedMesh), Is.EqualTo(source));
                JArray manifest = JArray.Parse(File.ReadAllText(_manifest));
                Assert.That((string)manifest[0]["status"], Is.EqualTo("placed"));
                Assert.That((string)manifest[0]["target"]["object"], Is.EqualTo("Room/Rock"));
                Assert.That((string)manifest[1]["target"]["object"], Is.EqualTo("Room/Rock/Pebble"));
                Assert.IsTrue(JToken.DeepEquals(sibling, manifest[2]));
            }
            finally
            {
                if (sceneFile) EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private AnimationClip ActiveClip() => AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion).info.activeClip;

        private static JObject Target(string file, string path, string component, string property) =>
            new JObject { ["file"] = file, ["object"] = path, ["component"] = component, ["property"] = property };
    }
}
