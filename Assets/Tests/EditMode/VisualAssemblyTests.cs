using System;
using System.IO;
using System.Linq;
using Game.Editor;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class VisualAssemblyTests
    {
        private const string k_Data = "Assets/MyAsset/Data/";
        private const string k_Source = k_Data + "FieldRoute/EngineerHi3D/Prefabs/EngineerChief.prefab";
        private const string k_Actor = k_Data + "PLACEHOLDER_DrillEngineer3D.prefab";
        private string _folder, _output, _template;

        [SetUp]
        public void SetUp()
        {
            _folder = "Assets/VisualAssemblyTests" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(_folder));
            _output = _folder + "/Sentinel.prefab";
            _template = AssetDatabase.GUIDToAssetPath("8d72baa093d74419a1b915c6daecb831");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { _folder }))
                File.Delete("Library/CaveVisuals/" + guid + ".json");
            AssetDatabase.DeleteAsset(_folder);
        }

        [Test]
        public void Create_SkinnedModel_AlignsFeetAndKeepsBodyAndAnchor()
        {
            var original = File.ReadAllBytes(_template);
            var input = File.ReadAllBytes(k_Source);
            var plan = VisualAssembly.Preview(_template, k_Source);
            Assert.False(File.Exists(_output));
            var saved = VisualAssembly.Create(_template, k_Source, _output);
            Assert.AreEqual((float)plan["before"]["height"], (float)saved["after"]["height"], .002f);
            Assert.AreEqual((float)plan["before"]["footY"], (float)saved["after"]["footY"], .002f);
            var result = AssetDatabase.LoadAssetAtPath<GameObject>(_output);
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(_template);
            Assert.AreEqual("Sentinel", result.name);
            Assert.AreEqual(template.transform.Find("ShotAnchor").localPosition, result.transform.Find("ShotAnchor").localPosition);
            Assert.AreEqual(template.GetComponent<Animator>().runtimeAnimatorController,
                result.GetComponentsInChildren<Animator>(true).Single().runtimeAnimatorController);
            Assert.NotNull(result.GetComponent<CharacterAnimationController>());
            var body = result.transform.Find("Body");
            Assert.IsTrue(body.GetComponentsInChildren<SkinnedMeshRenderer>().Any(r => r.bones.Length > 0 &&
                r.bones.All(b => b != null && b.IsChildOf(body)) && r.rootBone.IsChildOf(body)));
            Assert.That((string)saved["pose"], Does.EndWith("/Idle.anim"));
            var leftArm = body.GetComponentsInChildren<Transform>().Single(t => t.name == "LeftUpperArm");
            var hand = body.GetComponentsInChildren<Transform>().Single(t => t.name == "LeftHand");
            Assert.Less(hand.position.y, leftArm.position.y - .15f, "T ポーズのまま保存しない");
            Assert.IsTrue(original.SequenceEqual(File.ReadAllBytes(_template)));
            Assert.IsTrue(input.SequenceEqual(File.ReadAllBytes(k_Source)));
            Assert.Throws<InvalidOperationException>(() => VisualAssembly.Create(_template, k_Source, _output));
        }

        [Test]
        public void Preview_BindPoseRequiresExplicitOptOutOfHumanoidIdle()
        {
            var bind = VisualAssembly.Preview(_template, k_Source, "bind");
            Assert.AreEqual("bind", (string)bind["pose"]);
            Assert.Greater((float)bind["after"]["width"], (float)VisualAssembly.Preview(_template, k_Source)["after"]["width"]);
            Assert.Throws<InvalidOperationException>(() => VisualAssembly.Create(_template, k_Source, _output,
                "Assets/Animations/ExpeditionMock3D/PLACEHOLDER_ExpeditionBody3D_Idle.anim"));
            Assert.False(File.Exists(_output));
        }

        [Test]
        public void Create_StaticModel_CanUseNewTemplateAgain()
        {
            string second = _folder + "/Second.prefab";
            VisualAssembly.Create(_template, k_Data + "GoblinEngineer3D/Body.prefab", _output);
            var saved = VisualAssembly.Create(_output, k_Source, second);
            Assert.AreEqual((float)saved["before"]["height"], (float)saved["after"]["height"], .002f);
            var result = AssetDatabase.LoadAssetAtPath<GameObject>(second);
            Assert.AreEqual(1, result.transform.Find("Body").childCount);
        }

        [Test]
        public void Create_DisabledPlaybackCannotProvideCombatMotion()
        {
            string disabled = _folder + "/Disabled.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(_template);
            try
            {
                root.GetComponent<CharacterAnimationController>().enabled = false;
                Assert.NotNull(PrefabUtility.SaveAsPrefabAsset(root, disabled));
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            Assert.Throws<InvalidOperationException>(() => VisualAssembly.Create(disabled, k_Source, _output));
            Assert.False(File.Exists(_output));
        }

        [Test]
        public void Create_GameplayComponentsOrBadDestination_RejectsBeforeWriting()
        {
            Assert.Throws<InvalidOperationException>(() => VisualAssembly.Create(_template, k_Actor, _output));
            Assert.Throws<InvalidOperationException>(() => VisualAssembly.Create(k_Actor, k_Source, _output));
            Assert.Throws<InvalidOperationException>(() => VisualAssembly.Create(_template, k_Source, _folder + "/../Unsafe.prefab"));
            Assert.False(File.Exists(_output));
        }
    }
}
