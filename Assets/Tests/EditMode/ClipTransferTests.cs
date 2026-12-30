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
    public sealed class ClipTransferTests
    {
        private const string k_Route = "Assets/MyAsset/Data/FieldRoute/";
        private const string k_Engineer = k_Route + "EngineerHi3D/Prefabs/EngineerChief.prefab";
        private const string k_Walk = k_Route + "EngineerHi3D/Motion/Walk.anim";
        private const string k_Ghost = k_Route + "GhostKnightHi3D/Prefabs/GhostKnight.prefab";
        private const string k_Idle = "Assets/Animations/ExpeditionMock3D/PLACEHOLDER_ExpeditionBody3D_Idle.anim";
        private string _folder;
        private string Output => _folder + "/Moved.anim";
        private string Source => _folder + "/Source.anim";
        private string Target => _folder + "/Model.prefab";

        [SetUp]
        public void SetUp()
        {
            string name = "ClipTransferTests_" + Guid.NewGuid().ToString("N");
            Assert.IsNotEmpty(AssetDatabase.CreateFolder("Assets", name));
            _folder = "Assets/" + name;
        }

        [TearDown]
        public void TearDown()
        {
            if (_folder != null) { AssetDatabase.DeleteAsset(_folder); }
        }

        private static string Plan(string clip, string target, JObject paths = null) => new JObject
        {
            ["clip"] = clip, ["target"] = target, ["paths"] = paths ?? new JObject()
        }.ToString();

        private void Fixture(params string[] paths)
        {
            GameObject model = new GameObject("Model", typeof(Animator));
            try
            {
                foreach (string path in new[] { "Rig/Hand", "RigA/Finger", "RigB/Finger" })
                {
                    Transform parent = model.transform;
                    foreach (string part in path.Split('/'))
                    {
                        Transform child = new GameObject(part).transform;
                        child.SetParent(parent, false);
                        parent = child;
                    }
                    parent.gameObject.AddComponent<SpriteRenderer>();
                }
                Assert.NotNull(PrefabUtility.SaveAsPrefabAsset(model, Target));
            }
            finally { Object.DestroyImmediate(model); }
            AnimationClip clip = new AnimationClip { frameRate = 30 };
            for (int i = 0; i < paths.Length; i++)
            {
                var binding = EditorCurveBinding.FloatCurve(paths[i], typeof(Transform), "m_LocalPosition.x");
                AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Linear(0, i, 1, i + 1));
            }
            AnimationUtility.SetAnimationEvents(clip, new[] { new AnimationEvent { time = .5f, functionName = "Cue", intParameter = 7 } });
            AssetDatabase.CreateAsset(clip, Source);
        }

        [Test]
        public void Preview_RealHumanoid_WalkNeedsValidAvatar()
        {
            JObject result = ClipTransfer.Preview(Plan(k_Walk, k_Ghost));
            Assert.IsTrue((bool)result["valid"], result.ToString());
            Assert.IsTrue((bool)result["humanMotion"]);
            Assert.IsFalse((bool)ClipTransfer.Preview(Plan(k_Walk, "Assets/MyAsset/Data/GoblinEngineer3D/Body.prefab"))["valid"]);
        }

        [Test]
        public void Preview_HumanoidWithHandAnimation_FindsMissingFingers()
        {
            const string ghostWalk = k_Route + "GhostKnightHi3D/Motion/Walk.anim";
            JObject report = ClipTransfer.Preview(Plan(ghostWalk, k_Engineer));
            Assert.IsFalse((bool)report["valid"], report.ToString());
            StringAssert.Contains("Index", report["errors"].ToString());
        }

        [Test]
        public void Preview_HumanoidAvatarDoesNotProveItsBonesExist()
        {
            var model = PrefabUtility.LoadPrefabContents(k_Engineer);
            try
            {
                model.GetComponent<Animator>().avatar = AssetDatabase.LoadAssetAtPath<GameObject>(k_Ghost)
                    .GetComponent<Animator>().avatar;
                Assert.NotNull(PrefabUtility.SaveAsPrefabAsset(model, Target));
            }
            finally { PrefabUtility.UnloadPrefabContents(model); }
            var report = ClipTransfer.Preview(Plan(k_Route + "GhostKnightHi3D/Motion/Walk.anim", Target));
            Assert.IsFalse((bool)report["valid"]);
            StringAssert.Contains("Index", report["errors"].ToString());
            Assert.Throws<InvalidOperationException>(() => VisualAssembly.Preview(
                AssetDatabase.GUIDToAssetPath("8d72baa093d74419a1b915c6daecb831"), Target,
                k_Route + "GhostKnightHi3D/Motion/Idle.anim"));
        }

        [Test]
        public void Verify_UnsavedOutputCannotConfirmDiskState()
        {
            Fixture("Rig/Hand");
            string plan = Plan(Source, Target);
            ClipTransfer.Create(plan, Output);
            EditorUtility.SetDirty(AssetDatabase.LoadAssetAtPath<AnimationClip>(Output));
            Assert.Throws<InvalidOperationException>(() => ClipTransfer.Verify(plan, Output));
        }

        [Test]
        public void Preview_ExplicitRoot_UsesPathsRelativeToThatNodeAndValidatesLocalId()
        {
            Fixture("Hand");
            JObject plan = JObject.Parse(Plan(Source, Target));
            plan["root"] = "Rig";
            plan["localId"] = (string)CaveAgent.Inspect(Source).Single(item => (string)item["type"] == "AnimationClip")["localId"];
            JObject result = ClipTransfer.Preview(plan.ToString());
            Assert.IsTrue((bool)result["valid"], result.ToString());
            Assert.AreEqual("exact", (string)result["mappings"][0]["mode"]);
            plan["localId"] = "0";
            Assert.Throws<InvalidOperationException>(() => ClipTransfer.Preview(plan.ToString()));
        }

        [Test]
        public void Create_ExchangingTwoPaths_KeepsBothSourceCurves()
        {
            Fixture("RigA/Finger", "RigB/Finger");
            string plan = Plan(Source, Target, new JObject { ["RigA/Finger"] = "RigB/Finger", ["RigB/Finger"] = "RigA/Finger" });
            ClipTransfer.Create(plan, Output);
            AnimationClip saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(Output);
            foreach (var binding in AnimationUtility.GetCurveBindings(saved).Where(b => b.propertyName == "m_LocalPosition.x"))
            {
                float expected = binding.path == "RigA/Finger" ? 1 : 0;
                Assert.AreEqual(expected, AnimationUtility.GetEditorCurve(saved, binding).Evaluate(0));
            }
        }

        [Test]
        public void Create_RealPlaceholder_UsesExplicitMappingAndPreservesOriginal()
        {
            byte[] original = File.ReadAllBytes(k_Idle);
            Assert.IsFalse((bool)ClipTransfer.Preview(Plan(k_Idle, k_Engineer))["valid"]);
            string plan = Plan(k_Idle, k_Engineer, new JObject { ["Body"] = "Rig" });
            ClipTransfer.Create(plan, Output);
            JObject checkedClip = ClipTransfer.Verify(plan, Output);
            Assert.IsTrue((bool)checkedClip["valid"]);
            AnimationClip saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(Output);
            Assert.IsTrue(AnimationUtility.GetCurveBindings(saved).All(b => b.path == "Rig"));
            Assert.AreEqual(AssetDatabase.LoadAssetAtPath<AnimationClip>(k_Idle).isLooping, saved.isLooping);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(k_Idle));
            Assert.Throws<InvalidOperationException>(() => ClipTransfer.Create(plan, Output));
        }

        [Test]
        public void Create_UniqueLeaf_MovesFloatAndObjectCurvesAndPreservesEvents()
        {
            Fixture("Old/Hand");
            AnimationClip source = AssetDatabase.LoadAssetAtPath<AnimationClip>(Source);
            Sprite icon = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/MyAsset/UI/ExpeditionMenuArt/Items.png");
            Assert.NotNull(icon);
            var sprite = EditorCurveBinding.PPtrCurve("Old/Hand", typeof(SpriteRenderer), "m_Sprite");
            AnimationUtility.SetObjectReferenceCurve(source, sprite, new[] { new ObjectReferenceKeyframe { time = 0, value = icon } });
            AssetDatabase.SaveAssetIfDirty(source);
            string plan = Plan(Source, Target);
            JObject report = ClipTransfer.Create(plan, Output);
            Assert.AreEqual("Rig/Hand", (string)report["mappings"][0]["to"]);
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(Output);
            Assert.AreEqual(30, clip.frameRate);
            Assert.AreEqual(7, AnimationUtility.GetAnimationEvents(clip).Single().intParameter);
            var binding = AnimationUtility.GetObjectReferenceCurveBindings(clip).Single();
            Assert.AreEqual("Rig/Hand", binding.path);
            Assert.AreEqual(icon, AnimationUtility.GetObjectReferenceCurve(clip, binding).Single().value);
            var position = AnimationUtility.GetCurveBindings(clip).Single(b => b.propertyName == "m_LocalPosition.x");
            Assert.AreEqual("Rig/Hand", position.path);
            Assert.AreEqual(.5f, AnimationUtility.GetEditorCurve(clip, position).Evaluate(.5f), 1e-5);
            AnimationUtility.SetEditorCurve(clip, position, AnimationCurve.Linear(0, 2, 1, 3));
            AssetDatabase.SaveAssetIfDirty(clip);
            Assert.Throws<InvalidOperationException>(() => ClipTransfer.Verify(plan, Output));
        }

        [Test]
        public void Preview_AmbiguousLeaf_ListsCandidatesAndAcceptsExplicitPath()
        {
            Fixture("Old/Finger");
            JObject result = ClipTransfer.Preview(Plan(Source, Target));
            Assert.IsFalse((bool)result["valid"]);
            StringAssert.Contains("RigA/Finger", result.ToString());
            StringAssert.Contains("RigB/Finger", result.ToString());
            Assert.IsTrue((bool)ClipTransfer.Preview(Plan(Source, Target,
                new JObject { ["Old/Finger"] = "RigB/Finger" }))["valid"]);
        }

        [Test]
        public void Create_CollidingMappingsOrUnknownSource_RefusesBeforeSaving()
        {
            Fixture("Hand", "Rig/Hand");
            string plan = Plan(Source, Target);
            Assert.IsFalse((bool)ClipTransfer.Preview(plan)["valid"]);
            Assert.Throws<InvalidOperationException>(() => ClipTransfer.Create(plan, Output));
            Assert.IsFalse(File.Exists(Output));
            Assert.IsFalse(File.Exists(Output + ".meta"));
            string typo = Plan(Source, Target, new JObject { ["Hand"] = "RigA/Finger", ["typo"] = "RigB/Finger" });
            Assert.IsFalse((bool)ClipTransfer.Preview(typo)["valid"]);
        }

        [Test]
        public void Preview_MissingComponent_DoesNotAcceptTransformAlone()
        {
            Fixture("Hand");
            AnimationClip source = AssetDatabase.LoadAssetAtPath<AnimationClip>(Source);
            var binding = EditorCurveBinding.FloatCurve("Hand", typeof(Light), "m_Intensity");
            AnimationUtility.SetEditorCurve(source, binding, AnimationCurve.Linear(0, 0, 1, 1));
            AssetDatabase.SaveAssetIfDirty(source);
            JObject report = ClipTransfer.Preview(Plan(Source, Target));
            Assert.IsFalse((bool)report["valid"]);
            StringAssert.Contains("Light", report["errors"].ToString());
        }

        [TestCase("Assets/../Moved.anim")]
        [TestCase("Assets/StreamingAssets/Moved.anim")]
        [TestCase("Assets/Moved.prefab")]
        [TestCase(k_Idle)]
        public void Create_RejectsUnsafeOrExistingOutput(string path)
        {
            string plan = Plan(k_Idle, k_Engineer, new JObject { ["Body"] = "Rig" });
            Assert.Throws<InvalidOperationException>(() => ClipTransfer.Create(plan, path));
        }
    }
}
