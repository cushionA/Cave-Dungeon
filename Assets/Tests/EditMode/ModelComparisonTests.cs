using System;
using System.IO;
using System.Linq;
using Game.Editor;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class ModelComparisonTests
    {
        private const string k_Data = "Assets/MyAsset/Data/";
        private const string k_Body = k_Data + "GoblinEngineer3D/Body.prefab";
        private const string k_Template = k_Data + "PLACEHOLDER_GoblinEngineer3D.prefab";
        private const string k_Knight = k_Data + "PLACEHOLDER_Knight3D.prefab";
        private const string k_Ghost = k_Data + "FieldRoute/GhostKnightHi3D/Prefabs/GhostKnight.prefab";

        [Test]
        public void Compare_StaticBody_UsesAuthoredScaleAndOffsetAndKeepsTemplateAnchor()
        {
            JObject result = ModelComparison.Compare(k_Template, k_Body);
            Assert.AreEqual("visual-child", (string)result["mount"]);
            Assert.AreEqual("Visual", (string)result["before"]["visualRoot"]);
            Assert.AreEqual(0, (float)result["before"]["controller"]["footY"], 1e-5);
            Assert.AreEqual("before", (string)result["shotAnchorSource"]);
            Assert.AreEqual(.86, (float)result["shotAnchor"][1], 1e-5);
            Assert.AreEqual(1.62, (float)result["after"]["bounds"]["size"][1], 1e-4);
            Assert.AreEqual(0, (float)result["after"]["bounds"]["footY"], 1e-4);
        }

        [Test]
        public void Compare_AnimatedModel_ReportsGripsAndLostAnchorWithoutChangingPrefab()
        {
            GameObject ghost = AssetDatabase.LoadAssetAtPath<GameObject>(k_Ghost);
            int count = ghost.GetComponentsInChildren<Transform>(true).Length;
            bool dirty = EditorUtility.IsDirty(ghost);
            JObject result = ModelComparison.Compare(k_Knight, k_Ghost);
            Assert.AreEqual("actor-child", (string)result["mount"]);
            Assert.AreEqual(1, result["after"]["animators"].Count());
            Assert.IsTrue(result["after"]["anchors"].Any(a => (string)a["name"] == "RightGrip"));
            Assert.IsTrue(result["after"]["renderers"].Any(r => (int)r["bones"] > 0));
            Assert.AreEqual(JTokenType.Null, result["shotAnchor"].Type);
            StringAssert.Contains("ShotAnchor", result["warnings"].ToString());
            Assert.Greater((float)result["after"]["bounds"]["size"][1], 0);
            Assert.AreEqual((float)result["after"]["bounds"]["footY"] - (float)result["before"]["bounds"]["footY"],
                (float)result["delta"]["footY"], 1e-5);
            Assert.AreEqual(count, ghost.GetComponentsInChildren<Transform>(true).Length);
            Assert.AreEqual(dirty, EditorUtility.IsDirty(ghost));
        }

        [Test]
        public void Compare_Engineer_ReportsUnsupportedMovementParameterAndLostShotAnchor()
        {
            const string drill = k_Data + "PLACEHOLDER_DrillEngineer3D.prefab";
            const string chief = k_Data + "FieldRoute/EngineerHi3D/Prefabs/EngineerChief.prefab";
            JObject result = ModelComparison.Compare(drill, chief);
            JToken original = result["before"]["animators"].Single();
            JToken replacement = result["after"]["animators"].Single();
            Assert.IsNotNull(replacement["parameters"]);
            Assert.AreEqual("Float", (string)original["parameters"]["Speed"]);
            Assert.AreEqual("Bool", (string)replacement["parameters"]["IsWalking"]);
            Assert.IsNull(replacement["parameters"]["Speed"]);
            Assert.IsTrue(result["warnings"].Values<string>().Any(w =>
                w.Contains("after") && w.Contains("Speed") && w.Contains("Float") && w.Contains("IsWalking")));
            Assert.AreEqual(JTokenType.Null, result["shotAnchor"].Type);
            Assert.IsFalse(ModelComparison.Compare(drill, k_Body)["warnings"].Values<string>()
                .Any(w => w.Contains("Speed")));
            Assert.IsFalse(ModelComparison.Compare(drill, drill)["warnings"].Values<string>()
                .Any(w => w.Contains("Speed")));
        }

        [Test]
        public void Compare_SameFbx_NoChangeInBounds()
        {
            const string model = k_Data + "FieldRoute/EngineerHi3D/Model/Engineer.fbx";
            JObject result = ModelComparison.Compare(model, model);
            Assert.IsTrue(result["after"]["renderers"].Any());
            Assert.AreEqual(0, (float)result["delta"]["footY"]);
            CollectionAssert.AreEqual(new float[3], result["delta"]["size"].Values<float>());
        }

        [Test]
        public void Compare_PendingModelIds_ResolvesSavedHierarchyWithoutModifyingScene()
        {
            var rows = JArray.Parse(File.ReadAllText("designs/asset-manifest.json")).OfType<JObject>()
                .Where(row => (string)row["type"] == "Model" && (string)row["status"] == "pending"
                    && row["placeholder"] == null && row["target"]?["object"] != null);
            int count = SceneManager.sceneCount;
            foreach (JObject row in rows)
            {
                string file = (string)row["target"]["file"];
                if (SceneManager.GetSceneByPath(file).isLoaded) continue;
                string id = (string)row["id"];
                byte[] before = File.ReadAllBytes(file);
                JObject result = ModelComparison.Compare(id, k_Body);
                Assert.AreEqual(file, (string)result["before"]["path"], id);
                Assert.AreEqual((string)row["target"]["object"], (string)result["before"]["object"], id);
                Assert.AreEqual(count, SceneManager.sceneCount);
                Assert.IsTrue(File.ReadAllBytes(file).SequenceEqual(before), id);
            }
        }

        [TestCase("Assets/../Temp/Other.prefab")]
        [TestCase("Assets/Missing.prefab")]
        [TestCase("Assets/Scenes/ExpeditionMock3DScene.unity")]
        [TestCase("Packages/Model.fbx")]
        public void Compare_InvalidPath_RejectsUnsupportedAssets(string path)
        {
            Assert.Throws<InvalidOperationException>(() => ModelComparison.Compare(k_Template, path));
        }
    }
}
