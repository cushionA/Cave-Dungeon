using System;
using System.IO;
using System.Linq;
using Game.Editor;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Tests.EditMode
{
    public sealed class RigTransferTests
    {
        private const string k_Models = "Assets/MyAsset/Data/FieldRoute/";
        private const string k_Source = k_Models + "EngineerHi3D/Model/Engineer.fbx";
        private const string k_Target = k_Models + "EngineerHi3D/Prefabs/EngineerChief.prefab";
        private const string k_Ghost = k_Models + "GhostKnightHi3D/Model/GhostKnight.fbx";
        private string _folder;
        private string Output => _folder + "/Result.prefab";

        [SetUp]
        public void SetUp()
        {
            string name = nameof(RigTransferTests) + Guid.NewGuid().ToString("N");
            _folder = "Assets/" + name;
            AssetDatabase.CreateFolder("Assets", name);
        }

        [TearDown]
        public void TearDown() => AssetDatabase.DeleteAsset(_folder);

        [Test]
        public void Create_EngineerFbx_KeepsTargetRigControllerAndEquipment()
        {
            var inputs = new[] { k_Source, k_Target, k_Source + ".meta", k_Target + ".meta" }.ToDictionary(p => p, File.ReadAllBytes);
            JObject plan = RigTransfer.Preview(k_Source, k_Target);
            Assert.IsTrue((bool)plan["compatible"], plan.ToString());
            Assert.AreEqual("Rig/Hips", (string)plan["renderers"].Single()["rootBone"]);
            Assert.AreEqual("Humanoid", (string)plan["targetRig"]);
            Assert.IsFalse(File.Exists(Output));
            var target = AssetDatabase.LoadAssetAtPath<GameObject>(k_Target);
            var result = RigTransfer.Create(k_Source, k_Target, Output);
            Assert.AreEqual(Output, (string)result["output"]);
            var created = AssetDatabase.LoadAssetAtPath<GameObject>(Output);
            Assert.AreEqual(target.GetComponent<Animator>().avatar, created.GetComponent<Animator>().avatar);
            Assert.AreEqual(target.GetComponent<Animator>().runtimeAnimatorController, created.GetComponent<Animator>().runtimeAnimatorController);
            var skin = created.GetComponentInChildren<SkinnedMeshRenderer>();
            Assert.AreEqual(target.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial, skin.sharedMaterial);
            Assert.IsTrue(skin.rootBone.IsChildOf(created.transform));
            Assert.IsTrue(skin.bones.All(bone => bone.IsChildOf(created.transform)));
            Assert.IsTrue(created.GetComponentsInChildren<Transform>(true).Any(t => t.name == "PackSocket"));
            Assert.IsTrue(created.GetComponentsInChildren<MeshRenderer>(true).Any(t => t.name == "ToolPack"));
            foreach (var entry in inputs) Assert.IsTrue(entry.Value.SequenceEqual(File.ReadAllBytes(entry.Key)), entry.Key);
            var saved = File.ReadAllBytes(Output);
            Assert.Throws<InvalidOperationException>(() => RigTransfer.Create(k_Source, k_Target, Output));
            Assert.IsTrue(saved.SequenceEqual(File.ReadAllBytes(Output)));
        }

        [Test]
        public void Create_ReorderedMesh_BindsByPathInSourceOrder()
        {
            string source = Variant(skin =>
            {
                Mesh mesh = CloneMesh(skin);
                Transform[] bones = skin.bones;
                Matrix4x4[] poses = mesh.bindposes;
                int Swap(int index) => index == 0 ? 1 : index == 1 ? 0 : index;
                (bones[0], bones[1]) = (bones[1], bones[0]);
                (poses[0], poses[1]) = (poses[1], poses[0]);
                mesh.boneWeights = mesh.boneWeights.Select(w =>
                {
                    w.boneIndex0 = Swap(w.boneIndex0);
                    w.boneIndex1 = Swap(w.boneIndex1);
                    w.boneIndex2 = Swap(w.boneIndex2);
                    w.boneIndex3 = Swap(w.boneIndex3);
                    return w;
                }).ToArray();
                mesh.bindposes = poses;
                skin.bones = bones;
                EditorUtility.SetDirty(mesh);
                AssetDatabase.SaveAssetIfDirty(mesh);
            });
            JObject plan = RigTransfer.Create(source, k_Target, Output);
            Assert.AreEqual(1, (int)plan["renderers"].Single()["targetIndices"][0]);
            var skin = AssetDatabase.LoadAssetAtPath<GameObject>(Output).GetComponentInChildren<SkinnedMeshRenderer>();
            var old = AssetDatabase.LoadAssetAtPath<GameObject>(k_Target).GetComponentInChildren<SkinnedMeshRenderer>();
            Assert.AreNotEqual(skin.sharedMesh, old.sharedMesh);
            Assert.AreEqual(old.bones[1].name, skin.bones[0].name);
            Assert.AreEqual(old.bones[0].name, skin.bones[1].name);
            Assert.AreEqual(old.rootBone.name, skin.rootBone.name);
            Assert.IsTrue(skin.bones.All(bone => bone.IsChildOf(skin.transform.root)));
        }

        [Test]
        public void Preview_DifferentCharacter_ReportsUnmatchedPathsWithoutSaving()
        {
            Reject(k_Ghost, k_Target, "ExpeditionArmor");
        }

        [TestCase("missing", "bones")]
        [TestCase("duplicate", "重複")]
        [TestCase("root", "rootBone")]
        [TestCase("pose", "bindpose")]
        [TestCase("position", "Hips")]
        [TestCase("avatar", "Avatar")]
        [TestCase("child", "Animator はルート")]
        public void Create_IncompatibleRig_DiagnosesAndLeavesNoOutput(string fault, string message)
        {
            string target = Variant(skin =>
            {
                Transform[] bones = skin.bones;
                switch (fault)
                {
                    case "missing": bones[1] = null; skin.bones = bones; break;
                    case "duplicate": new GameObject(bones[1].name).transform.SetParent(bones[1].parent, false); break;
                    case "root": skin.rootBone = null; break;
                    case "position": skin.rootBone.localPosition += Vector3.up; break;
                    case "avatar": skin.transform.root.GetComponent<Animator>().avatar =
                        AssetDatabase.LoadAssetAtPath<GameObject>(k_Ghost).GetComponent<Animator>().avatar; break;
                    case "child":
                        Animator animator = skin.transform.root.GetComponent<Animator>();
                        Avatar avatar = animator.avatar;
                        Object.DestroyImmediate(animator);
                        skin.transform.root.Find("Rig").gameObject.AddComponent<Animator>().avatar = avatar;
                        break;
                    case "pose":
                        Mesh mesh = CloneMesh(skin);
                        Matrix4x4[] poses = mesh.bindposes;
                        poses[1] = Matrix4x4.Translate(Vector3.right) * poses[1];
                        mesh.bindposes = poses;
                        EditorUtility.SetDirty(mesh);
                        AssetDatabase.SaveAssetIfDirty(mesh);
                        break;
                }
            });
            Reject(k_Source, target, message);
        }

        private void Reject(string source, string target, string message)
        {
            var report = RigTransfer.Preview(source, target);
            Assert.IsFalse((bool)report["compatible"]);
            StringAssert.Contains(message, report["errors"].ToString());
            Assert.Throws<InvalidOperationException>(() => RigTransfer.Create(source, target, Output));
            Assert.IsFalse(File.Exists(Output));
            Assert.IsFalse(File.Exists(Output + ".meta"));
        }

        private Mesh CloneMesh(SkinnedMeshRenderer skin)
        {
            var mesh = Object.Instantiate(skin.sharedMesh);
            AssetDatabase.CreateAsset(mesh, _folder + "/Edited.asset");
            skin.sharedMesh = mesh;
            return mesh;
        }

        private string Variant(Action<SkinnedMeshRenderer> edit)
        {
            string path = _folder + "/Variant.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(k_Target);
            try
            {
                edit(root.GetComponentInChildren<SkinnedMeshRenderer>());
                PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
                Assert.IsTrue(saved);
                return path;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
