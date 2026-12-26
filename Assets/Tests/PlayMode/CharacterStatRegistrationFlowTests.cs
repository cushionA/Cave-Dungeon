using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public class CharacterStatRegistrationFlowTests
    {
        private readonly List<Object> _created = new List<Object>();

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null) { Object.Destroy(_created[i]); }
            }
            _created.Clear();
            yield return null;
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private CharacterActor3D CreateActor(CharacterBelong belong, CharacterFeature feature)
        {
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
            info.initialLevel = 7;
            info.baseAttributes = new StatModifier { str = 5, intel = 8, vit = 4, mnd = 6 };
            _created.Add(info);
            CharacterActor3D actor = TestSceneHelper.CreateActor3D(info, Vector3.zero);
            _created.Add(actor.gameObject);
            return actor;
        }

        [UnityTest]
        public IEnumerator Unregister_FromEquipCallback_PreservesBodyUntilCommittedRemoval()
        {
            CharacterActor3D actor = CreateActor(CharacterBelong.Ally, CharacterFeature.Player);
            yield return null;
            ActorRef original = actor.Actor;
            int definitions = GameManager.Actions.Execution.DefinitionCount;
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { activeMotionDuration = 1f };
            _created.Add(motion);
            Assert.IsTrue(GameManager.Actions.PlayMotion(original.Hash, motion, out long instance));
            Assert.Throws<System.InvalidOperationException>(() => GameManager.Equipment.Equip(original.Hash,
                new ReentrantEquipment()));
            Assert.AreEqual(original, actor.Actor);
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(instance, out _));
            Assert.IsTrue(GameManager.TryGetCharacterBody(actor.Body, out ActorRef body));
            Assert.AreEqual(original, body);
            Assert.Throws<System.FormatException>(() => GameManager.Instance.UnregisterCharacter(original.Hash));
            Assert.IsFalse(GameManager.Actions.Execution.TryGetInstance(instance, out _));
            Assert.AreEqual(definitions, GameManager.Actions.Execution.DefinitionCount);
            Assert.IsFalse(GameManager.TryGetCharacterBody(actor.Body, out _));
            Assert.IsFalse(GameManager.IsCharacterValid(original.Hash));
            actor.enabled = false;
            actor.enabled = true;
            Assert.IsTrue(GameManager.TryGetCharacterBody(actor.Body, out body));
            Assert.AreEqual(actor.Actor, body);
            Assert.AreNotEqual(original, body);
        }

        private sealed class ReentrantEquipment : IEquippable
        {
            public EquipSlot Slot => EquipSlot.Core;
            public int Weight => 1;
            public AbilityFlag GrantedFlags => AbilityFlag.None;
            public StatusEffectApplicationData[] OnHitEffects => System.Array.Empty<StatusEffectApplicationData>();
            public void OnEquip(int ownerHash) => GameManager.Instance.UnregisterCharacter(ownerHash);
            public void OnUnequip(int ownerHash) => throw new System.FormatException();
        }

        [UnityTest]
        public IEnumerator CharacterStats_RuntimeFactions_UseTheSameRegistrationAndGrowthPath()
        {
            CharacterActor3D player = CreateActor(CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D enemy = CreateActor(CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D companion = CreateActor(CharacterBelong.Ally, CharacterFeature.Companion);
            yield return null;
            CharacterActor3D[] actors = { player, enemy, companion };
            LevelUpLogic growth = new LevelUpLogic(7);
            growth.AddExp(700);
            Assert.IsTrue(growth.AllocatePoint(StatType.Vit));
            Assert.IsTrue(growth.AllocatePoint(StatType.Mnd));

            foreach (CharacterActor3D actor in actors)
            {
                int hash = actor.ObjectHash;
                Assert.AreEqual(7, GameManager.Data.GetVitals(hash).level);
                Assert.AreEqual(100, GameManager.Data.GetVitals(hash).maxHp);
                Assert.AreEqual(8, GameManager.Data.GetAttributes(hash).intel);
                GameManager.Data.GetResources(hash).currentMp = 13.5f;

                GameManager.Instance.ApplyCharacterGrowth(hash, growth.Growth);

                Assert.AreEqual(8, GameManager.Data.GetGrowth(hash).level);
                Assert.AreEqual(110, GameManager.Data.GetVitals(hash).maxHp);
                Assert.AreEqual(55, GameManager.Data.GetVitals(hash).maxMp);
                Assert.AreEqual(13.5f, GameManager.Data.GetVitals(hash).currentMp);
                Assert.AreEqual(5, GameManager.Data.GetAttributes(hash).vit);
            }
        }

        [UnityTest]
        public IEnumerator CharacterStats_WhenReregistered_RestoresAuthoredBasisAndInitialGrowth()
        {
            CharacterActor3D actor = CreateActor(CharacterBelong.Enemy, CharacterFeature.Minion);
            yield return null;
            int hash = actor.ObjectHash;
            GameManager.Instance.ApplyCharacterGrowth(hash, new CharacterGrowth
            {
                level = 10, allocatedStats = new StatModifier { vit = 3, mnd = 2 },
            });
            GameManager.Data.GetResources(hash).currentHp = 1;
            GameManager.Data.GetResources(hash).currentMp = 0.5f;

            actor.gameObject.SetActive(false);
            Assert.IsFalse(GameManager.IsCharacterValid(hash));
            actor.gameObject.SetActive(true);

            Assert.IsTrue(GameManager.IsCharacterValid(hash));
            Assert.AreEqual(7, GameManager.Data.GetGrowth(hash).level);
            Assert.AreEqual(0, GameManager.Data.GetGrowth(hash).allocatedStats.vit);
            Assert.AreEqual(100, GameManager.Data.GetBaseStats(hash).maxHp);
            Assert.AreEqual(100, GameManager.Data.GetVitals(hash).maxHp);
            Assert.AreEqual(100, GameManager.Data.GetVitals(hash).currentHp);
            Assert.AreEqual(50f, GameManager.Data.GetVitals(hash).currentMp);
            Assert.AreEqual(4, GameManager.Data.GetAttributes(hash).vit);
            yield break;
        }

        [UnityTest]
        public IEnumerator CharacterStats3D_WhenGrowthIsApplied_UpdatesLiveVitalsAndResetsOnNewGeneration()
        {
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo();
            info.initialLevel = 3;
            _created.Add(info);
            GameObject root = new GameObject("3D growth actor");
            root.SetActive(false);
            _created.Add(root);
            CharacterActor3D actor = root.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(info);
            root.SetActive(true);
            yield return null;

            ActorRef owner = actor.Actor;
            LevelUpLogic levelUp = new LevelUpLogic(GameManager.Data.GetGrowth(owner.Hash).level);
            Assert.AreEqual(3, levelUp.Level);
            Assert.AreEqual(1, levelUp.AddExp(levelUp.GetExpForNextLevel()));
            Assert.IsTrue(levelUp.AllocatePoint(StatType.Vit));
            Assert.IsTrue(levelUp.AllocatePoint(StatType.Mnd));
            GameManager.Data.GetResources(owner.Hash).currentHp = 64;
            GameManager.Data.GetResources(owner.Hash).currentMp = 12.5f;
            GameManager.Instance.ApplyCharacterGrowth(owner.Hash, levelUp.Growth);

            Assert.AreEqual(owner, actor.Actor);
            Assert.AreEqual(4, GameManager.Data.GetVitals(owner.Hash).level);
            Assert.AreEqual(110, GameManager.Data.GetVitals(owner.Hash).maxHp);
            Assert.AreEqual(55, GameManager.Data.GetVitals(owner.Hash).maxMp);
            Assert.AreEqual(64, GameManager.Data.GetVitals(owner.Hash).currentHp);
            Assert.AreEqual(12.5f, GameManager.Data.GetVitals(owner.Hash).currentMp);

            actor.enabled = false;
            actor.enabled = true;
            Assert.AreNotEqual(owner, actor.Actor);
            Assert.AreEqual(3, GameManager.Data.GetGrowth(owner.Hash).level);
            Assert.AreEqual(0, GameManager.Data.GetGrowth(owner.Hash).allocatedStats.vit);
            Assert.AreEqual(100, GameManager.Data.GetVitals(owner.Hash).currentHp);
            Assert.AreEqual(50f, GameManager.Data.GetVitals(owner.Hash).currentMp);
        }
    }
}
