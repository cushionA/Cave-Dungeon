using System;
using System.IO;
using System.Linq;
using Game.Editor;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class ExpeditionAuthoringTests
    {
        private const string k_Reach = "Assets/Scenes/LongExpedition/Reach02.unity";
        private string _folder;
        private Scene _scene;

        [SetUp]
        public void SetUp()
        {
            _folder = "Assets/Authoring_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(_folder));
            string path = _folder + "/Reach02.unity";
            Assert.IsTrue(AssetDatabase.CopyAsset(k_Reach, path));
            _scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        }

        [TearDown]
        public void TearDown()
        {
            if (_scene.IsValid()) { EditorSceneManager.CloseScene(_scene, true); }
            AssetDatabase.DeleteAsset(_folder);
        }

        private GameObject Root(string name) => _scene.GetRootGameObjects().Single(g => g.name == name);

        [Test]
        public void Preview_DoesNotOverwriteLocalChanges()
        {
            Transform floor = Root("Court").transform;
            floor.localScale += Vector3.right;
            var marker = new GameObject("Hand placed");
            SceneManager.MoveGameObjectToScene(marker, _scene);
            Assert.IsTrue(EditorSceneManager.SaveScene(_scene));
            byte[] before = File.ReadAllBytes(_scene.path);
            var plan = ReachFloorPlan.Preview(_scene);
            StringAssert.Contains("Court", plan.ToString());
            Assert.AreSame(marker, Root("Hand placed"));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_scene.path));
        }

        [Test]
        public void Duplicate_AssignsANewIdWithoutChangingTheOriginal()
        {
            var pickup = _scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<WorldItemPickup3D>(true)).First();
            string Id(WorldItemPickup3D obj) => new SerializedObject(obj).FindProperty("placementId").stringValue;
            string original = Id(pickup);
            var copy = ExpeditionProps.Duplicate(pickup);
            Assert.IsNotEmpty(Id(copy));
            Assert.AreNotEqual(original, Id(copy));
            Assert.AreEqual(original, Id(pickup));
        }

        [Test]
        public void Engineer_IsWalkingAloneDoesNotDriveSpeed()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/MyAsset/Data/FieldRoute/EngineerHi3D/Prefabs/EngineerChief.prefab");
            var report = VisualProfile.Inspect(model);
            StringAssert.Contains("Speed", report.ToString());
            Assert.AreEqual("Bool", (string)report["parameters"]["IsWalking"]);
            Assert.IsFalse((bool)report["valid"]);
        }

        private string Variant(string name, bool adjust = false)
        {
            string path = _folder + "/" + name + ".prefab";
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(k_Parent), _scene);
            try
            {
                if (adjust)
                {
                    var anchor = instance.transform.Find("Visual/ShotAnchor");
                    anchor.localPosition += Vector3.up;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(anchor);
                }
                PrefabUtility.SaveAsPrefabAsset(instance, path, out bool saved);
                Assert.IsTrue(saved);
                return path;
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        [Test]
        public void FloorPlan_AppliesOnlyGeneratedValuesAndPreservesVariantAndIds()
        {
            var enemy = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Variant("Opponent")), _scene);
            enemy.transform.position = new Vector3(2, 3, 4);
            PrefabUtility.RecordPrefabInstancePropertyModifications(enemy.transform);
            var marker = new GameObject("Hand placed");
            SceneManager.MoveGameObjectToScene(marker, _scene);
            var floor = Root("Court").transform;
            var pickup = _scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<WorldItemPickup3D>(true)).First();
            string id = new SerializedObject(pickup).FindProperty("placementId").stringValue;
            var position = floor.localPosition;
            floor.localPosition += Vector3.right;
            Assert.IsTrue(EditorSceneManager.SaveScene(_scene));
            string path = _scene.path;
            string guid = AssetDatabase.AssetPathToGUID(path);
            var plan = ReachFloorPlan.Preview(_scene);
            Assert.AreEqual(1, plan.Count);
            plan.Apply();
            Assert.AreEqual(position, floor.localPosition);
            Assert.IsTrue(EditorSceneManager.SaveScene(_scene));
            var saved = File.ReadAllBytes(path);
            EditorSceneManager.CloseScene(_scene, true);
            _scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            Assert.NotNull(Root("Hand placed"));
            Assert.IsTrue(_scene.GetRootGameObjects().Any(o => o.transform.position == new Vector3(2, 3, 4)
                && PrefabUtility.GetPrefabAssetType(o) == PrefabAssetType.Variant));
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(path));
            Assert.IsTrue(_scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<WorldItemPickup3D>(true))
                .Any(p => new SerializedObject(p).FindProperty("placementId").stringValue == id));
            var again = ReachFloorPlan.Preview(_scene);
            Assert.Zero(again.Count);
            again.Apply();
            Assert.IsFalse(_scene.isDirty);
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(path));
        }

        [Test]
        public void FloorPlan_SecondFloorConflictRollsBackFirstAndDiskChangeStopsApply()
        {
            var court = Root("Court").transform;
            var crossing = Root("Crossing").transform;
            court.localScale += Vector3.right;
            crossing.localScale += Vector3.left;
            Assert.IsTrue(EditorSceneManager.SaveScene(_scene));
            var before = court.localScale;
            var plan = ReachFloorPlan.Preview(_scene);
            Assert.AreEqual(2, plan.Count);
            crossing.localScale += Vector3.right;
            Assert.IsFalse(_scene.isDirty);
            Assert.Throws<InvalidOperationException>(() => plan.Apply());
            Assert.AreEqual(before, court.localScale);
            Assert.IsTrue(EditorSceneManager.SaveScene(_scene));
            var stale = ReachFloorPlan.Preview(_scene);
            File.AppendAllText(_scene.path, "\n");
            Assert.Throws<InvalidOperationException>(() => stale.Apply());
            Assert.AreEqual(before, court.localScale);
        }

        [Test]
        public void Props_PresetsHaveUniqueIdsAndLinkedFlagsAndDetectDuplicateAndMissingConnections()
        {
            Scene previous = SceneManager.GetActiveScene();
            try
            {
                SceneManager.SetActiveScene(_scene);
                var chest = ExpeditionProps.Place(false);
                var relay = ExpeditionProps.Place(true);
                var lever = relay.GetComponentInChildren<Lever3D>(true);
                Assert.AreSame(relay.GetComponent<ExpeditionFlagState3D>(), lever.OnPulled.GetPersistentTarget(0));
                Assert.AreEqual("MarkGlobalFlag", lever.OnPulled.GetPersistentMethodName(0));
                var copy = ExpeditionProps.Duplicate(chest.GetComponent<WorldItemPickup3D>());
                var messages = ExpeditionProps.Diagnose(_scene);
                Assert.IsFalse(messages.Any(m => m.Contains("重複")));
                Assert.IsTrue(messages.Any(m => m.Contains("IsOn")));
                Assert.IsTrue(messages.Any(m => m.Contains("IsOpen")));
                Assert.IsTrue(messages.Any(m => m.Contains("LootAnchor")));
                using var flag = new SerializedObject(lever);
                flag.FindProperty("onPulled.m_PersistentCalls.m_Calls.Array.data[0].m_Arguments.m_StringArgument").stringValue = "wrong.flag";
                flag.ApplyModifiedPropertiesWithoutUndo();
                Assert.IsTrue(ExpeditionProps.Diagnose(_scene).Any(m => m.Contains("wrong.flag")));
                using var data = new SerializedObject(copy);
                data.FindProperty("placementId").stringValue = new SerializedObject(chest.GetComponent<WorldItemPickup3D>())
                    .FindProperty("placementId").stringValue;
                data.ApplyModifiedPropertiesWithoutUndo();
                Assert.IsTrue(ExpeditionProps.Diagnose(_scene).Any(m => m.Contains("重複")));
                data.FindProperty("placementId").stringValue = "";
                data.ApplyModifiedPropertiesWithoutUndo();
                Assert.IsTrue(ExpeditionProps.Diagnose(_scene).Any(m => m.Contains("空欄")));
            }
            finally { SceneManager.SetActiveScene(previous); }
        }

        [Test]
        public void Profile_RefusesOtherActorWithSameEmptySkeleton()
        {
            var root = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(k_Parent), _scene);
            using var data = new SerializedObject(root.GetComponent<CharacterActor3D>());
            data.FindProperty("characterInfo").objectReferenceValue = null;
            data.ApplyModifiedPropertiesWithoutUndo();
            string path = _folder + "/Unrelated.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            Assert.IsTrue(saved);
            byte[] before = File.ReadAllBytes(path);
            Assert.Throws<InvalidOperationException>(() => VisualProfile.Plan(k_Source, path));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
        }

        private const string k_Parent = "Assets/MyAsset/Data/PLACEHOLDER_GoblinEngineer3D.prefab";
        private const string k_Source = "Assets/MyAsset/Data/PLACEHOLDER_DrillEngineer3D.prefab";

        [Test]
        public void Profile_TwoVariantsKeepOverridesAndSkipReapplication()
        {
            var parent = File.ReadAllBytes(k_Parent);
            foreach (bool adjust in new[] { false, true })
            {
                string path = Variant(adjust ? "Local" : "Inherited", adjust);
                byte[] before = File.ReadAllBytes(path);
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var anchor = root.transform.Find("Visual/ShotAnchor").localPosition;
                string motor = EditorJsonUtility.ToJson(root.GetComponent<CharacterMotor3D>());
                var plan = VisualProfile.Plan(k_Source, path);
                Assert.IsTrue((bool)plan["diagnostics"]["valid"], plan.ToString());
                Assert.IsTrue((bool)plan["fields"].Single(x => (string)x["property"] == "attackMotions")["change"]);
                Assert.AreEqual(adjust, (bool)plan["fields"].Single(x => (string)x["property"] == "m_LocalPosition")["override"]);
                CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
                Assert.IsTrue((bool)VisualProfile.Apply(k_Source, path, (string)plan["revision"])["saved"]);
                root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.AreEqual(anchor, root.transform.Find("Visual/ShotAnchor").localPosition);
                Assert.AreEqual(motor, EditorJsonUtility.ToJson(root.GetComponent<CharacterMotor3D>()));
                using var data = new SerializedObject(root.GetComponent<CharacterActor3D>());
                Assert.AreEqual(1, data.FindProperty("attackMotions").arraySize);
                Assert.IsFalse(VisualProfile.Plan(k_Source, path)["fields"].Any(f => (bool)f["change"]));
                Assert.Throws<InvalidOperationException>(() => VisualProfile.Apply(k_Source, path, (string)plan["revision"]));
            }
            CollectionAssert.AreEqual(parent, File.ReadAllBytes(k_Parent));
        }

        [Test]
        public void Profile_RejectsRootMotionVisualCollidersAndMisplacedShotAnchor()
        {
            var root = PrefabUtility.LoadPrefabContents(k_Source);
            try
            {
                Assert.IsTrue((bool)VisualProfile.Inspect(root)["valid"]);
                var visual = root.transform.Find("Visual");
                visual.GetComponent<Animator>().applyRootMotion = true;
                visual.gameObject.AddComponent<BoxCollider>();
                visual.Find("ShotAnchor").localPosition = Vector3.back;
                var report = VisualProfile.Inspect(root);
                Assert.IsFalse((bool)report["valid"]);
                var errors = report["issues"].Where(issue => (string)issue["severity"] == "runtime-invalid")
                    .Select(issue => (string)issue["rule"]);
                CollectionAssert.IsSubsetOf(new[] { "ROOT", "BODY", "SHOT" }, errors);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        [Test]
        public void Profile_MissingMotionAndExtraAnimatorKeepOriginal()
        {
            string path = Variant("Unchanged");
            byte[] before = File.ReadAllBytes(path);
            var broken = PrefabUtility.LoadPrefabContents(k_Source);
            try
            {
                using var data = new SerializedObject(broken.GetComponent<CharacterActor3D>());
                data.FindProperty("attackMotions.Array.data[0].motion").objectReferenceValue = null;
                data.ApplyModifiedPropertiesWithoutUndo();
                broken.AddComponent<Animator>();
                var inspection = VisualProfile.Inspect(broken);
                Assert.IsFalse((bool)inspection["valid"]);
                StringAssert.Contains("MOTION", inspection.ToString());
                StringAssert.Contains("ANIMATOR", inspection.ToString());
                string source = _folder + "/Broken.prefab";
                PrefabUtility.SaveAsPrefabAsset(broken, source);
                Assert.Throws<InvalidOperationException>(() => VisualProfile.Plan(source, path));
                Assert.Throws<InvalidOperationException>(() => VisualProfile.Plan(k_Source, k_Parent));
                CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
            }
            finally { PrefabUtility.UnloadPrefabContents(broken); }
        }
    }
}
