using System;
using System.Linq;
using Game.Editor;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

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
        public void Compare_SameFbx_NoChangeInBounds()
        {
            const string model = k_Data + "FieldRoute/EngineerHi3D/Model/Engineer.fbx";
            JObject result = ModelComparison.Compare(model, model);
            Assert.IsTrue(result["after"]["renderers"].Any());
            Assert.AreEqual(0, (float)result["delta"]["footY"]);
            CollectionAssert.AreEqual(new float[3], result["delta"]["size"].Values<float>());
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
