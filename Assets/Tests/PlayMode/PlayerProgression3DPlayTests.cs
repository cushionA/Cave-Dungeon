using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed class PlayerProgression3DPlayTests
    {
        private readonly List<CharacterInfo> _definitions = new();
        private Scene _room;
        private string _savePath;

        [UnitySetUp]
        public IEnumerator CreateRoom()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager().GetComponent<GameManager>().enabled = false;
            _room = SceneManager.CreateScene(nameof(PlayerProgression3DPlayTests));
        }

        [UnityTearDown]
        public IEnumerator UnloadRoom()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (CharacterInfo definition in _definitions) { Object.Destroy(definition); }
            _definitions.Clear();
            TestSceneHelper.Cleanup();
            if (_savePath != null && Directory.Exists(_savePath)) { Directory.Delete(_savePath, true); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator LevelCap_CustomKnightUsesSameTotalAfterSlotRestore()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero);
            knight.Definition.statCaps = new[] { 1, 1, 1, 0, 1, 0 };
            PlayerProgression3D growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            yield return null;
            Assert.IsTrue(growth.TryAwardExploration("all", 2000));
            Assert.AreEqual(4, growth.Level);
            Assert.AreEqual(4, growth.AvailablePoints);
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Str));
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Mnd));
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual(4, growth.Level);
            Assert.AreEqual(3, growth.AvailablePoints);
            Assert.AreEqual(0, GameManager.PlayerLevel.GetExpForNextLevel());
            Assert.IsFalse(growth.TryAllocatePoint(StatType.Str));
        }

        [UnityTest]
        public IEnumerator Discovery_WhenEnteredTwiceAndRestored_GrantsExperienceAndStatsOnce()
        {
            GameObject floor = NewObject("Survey floor", Vector3.down * 0.25f);
            floor.layer = LayerMask.NameToLayer("Ground");
            floor.AddComponent<BoxCollider>().size = new Vector3(8f, 0.5f, 12f);
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player,
                new Vector3(0f, 0.04f, -4f));
            PlayerProgression3D growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            GameObject location = NewObject("Survey", Vector3.zero);
            ExplorationExperience3D discovery = location.AddComponent<ExplorationExperience3D>();
            SetField(discovery, "rewardId", "test-native-survey");
            SetField(discovery, "experience", 108);
            BoxCollider trigger = location.GetComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = Vector3.up;
            trigger.size = Vector3.one * 2f;
            Rigidbody anchor = location.GetComponent<Rigidbody>();
            anchor.isKinematic = true;
            anchor.useGravity = false;
            yield return new WaitForFixedUpdate();

            List<(int playerHash, int value)> awarded = new();
            List<(int playerHash, int value)> levelUps = new();
            using IDisposable experience = GameManager.Events.OnExpGained.Subscribe(value => awarded.Add(value));
            using IDisposable levels = GameManager.Events.OnLevelUp.Subscribe(value => levelUps.Add(value));
            SaveManager saves = GameManager.Saves;
            saves.SetSlotData(0, new SaveSlotData(0));
            yield return WalkTo(knight, 0f);

            Assert.AreEqual(2, growth.Level);
            Assert.AreEqual(8, growth.CurrentExp);
            Assert.AreEqual(200, growth.ExpForNextLevel);
            Assert.AreEqual(3, growth.AvailablePoints);
            Assert.AreEqual(2, GameManager.Data.GetVitals(knight.Actor.Hash).level);
            CollectionAssert.AreEqual(new[] { (knight.Actor.Hash, 108) }, awarded);
            CollectionAssert.AreEqual(new[] { (knight.Actor.Hash, 2) }, levelUps);

            Assert.IsTrue(growth.TryAllocatePoint(StatType.Vit));
            Assert.AreEqual(110, GameManager.Data.GetVitals(knight.Actor.Hash).maxHp);
            Assert.AreEqual(1, growth.AllocatedStats.vit);
            _savePath = Path.Combine(Path.GetTempPath(), "PlayerGrowth3D-" + Guid.NewGuid().ToString("N"));
            SaveDataStore disk = new SaveDataStore(_savePath);
            Assert.IsTrue(disk.TryWriteToDisk(saves.Save(1)));

            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual(1, growth.Level);
            Assert.AreEqual(100, GameManager.Data.GetVitals(knight.Actor.Hash).maxHp);

            SaveSlotData restored = disk.ReadFromDisk(1);
            Assert.IsNotNull(restored);
            saves.SetSlotData(1, restored);
            Assert.IsTrue(saves.Load(1));
            Assert.AreEqual(2, growth.Level);
            Assert.AreEqual(8, growth.CurrentExp);
            Assert.AreEqual(2, growth.AvailablePoints);
            Assert.AreEqual(110, GameManager.Data.GetVitals(knight.Actor.Hash).maxHp);
            yield return WalkTo(knight, -4f);
            yield return WalkTo(knight, 0f);
            Assert.AreEqual(8, growth.CurrentExp);
            Assert.That(awarded, Has.Count.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DefeatExperience_WhenDamageResolves_CreditsOnlyThePartyAndCurrentDefeatedGeneration()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero);
            PlayerProgression3D growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            CharacterActor3D sister = CreateActor("Sister", CharacterBelong.Ally, CharacterFeature.Companion, Vector3.left * 2f);
            SetField(growth, "companion", sister);
            CharacterActor3D outsider = CreateActor("Unaffiliated ally", CharacterBelong.Ally, CharacterFeature.Minion, Vector3.right * 2f);
            CharacterActor3D target = CreateActor("Sentinel", CharacterBelong.Enemy, CharacterFeature.Boss, Vector3.forward * 2f);
            DefeatExperience3D reward = target.gameObject.AddComponent<DefeatExperience3D>();
            SetField(reward, "experience", 25);
            CharacterActor3D separateTarget = CreateActor("Separate target", CharacterBelong.Enemy, CharacterFeature.Minion, Vector3.forward * 4f);
            DefeatExperience3D separateReward = separateTarget.gameObject.AddComponent<DefeatExperience3D>();
            SetField(separateReward, "experience", 40);
            SaveManager saves = GameManager.Saves;
            Assert.IsTrue(saves.Save(0).entries.TryGetValue(nameof(CurrencyManager), out object startingBalance));
            Assert.AreEqual(0, startingBalance);
            SetField(reward, "currencyMin", 15);
            SetField(reward, "currencyMax", 15);
            SetField(separateReward, "currencyMin", 40);
            SetField(separateReward, "currencyMax", 40);
            yield return null;

            List<(int amount, int total)> currency = new();
            using IDisposable rewards = GameManager.Events.OnCurrencyChanged.Subscribe(change => currency.Add(change));
            ActorRef defeated = target.Actor;
            GameManager.Events.FireCharacterDeath(defeated, knight.Actor);
            Assert.AreEqual(0, growth.CurrentExp, "An alive actor has no defeat reward.");
            Assert.IsTrue(Strike(outsider, separateTarget).isKill);
            GameManager.Events.FireCharacterDeath(separateTarget.Actor, knight.Actor);
            Assert.AreEqual(0, growth.CurrentExp, "An unaffiliated kill gives no player experience.");
            Assert.IsEmpty(currency);

            Assert.IsTrue(Strike(sister, target).isKill);
            GameManager.Events.FireCharacterDeath(defeated, knight.Actor);
            Assert.AreEqual(25, growth.CurrentExp);

            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            Assert.AreNotEqual(defeated, target.Actor);
            GameManager.Events.FireCharacterDeath(defeated, knight.Actor);
            Assert.AreEqual(25, growth.CurrentExp);
            Assert.IsTrue(Strike(knight, target).isKill);
            Assert.AreEqual(50, growth.CurrentExp);

            target.gameObject.SetActive(false);
            SetField(reward, "experience", 0);
            target.gameObject.SetActive(true);
            Assert.IsTrue(Strike(knight, target).isKill);
            Assert.AreEqual(50, growth.CurrentExp, "Currency rewards can be granted without experience.");
            CollectionAssert.AreEqual(new[] { (15, 15), (15, 30), (15, 45) }, currency);

            _savePath = Path.Combine(Path.GetTempPath(), "DefeatCurrency3D-" + Guid.NewGuid().ToString("N"));
            SaveDataStore disk = new SaveDataStore(_savePath);
            SaveSlotData earned = saves.Save(1);
            Assert.AreEqual(45, earned.entries[nameof(CurrencyManager)]);
            Assert.IsTrue(disk.TryWriteToDisk(earned));
            saves.SetSlotData(0, new SaveSlotData(0));
            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual(0, saves.Save(0).entries[nameof(CurrencyManager)]);
            saves.SetSlotData(1, disk.ReadFromDisk(1));
            Assert.IsTrue(saves.Load(1));
            Assert.AreEqual(45, saves.Save(1).entries[nameof(CurrencyManager)]);
            Assert.AreEqual(50, growth.CurrentExp);
        }

        [UnityTest]
        public IEnumerator DefeatExperience_DuringHandover_OnlyTheSuccessorSettlesEachGeneration()
        {
            CharacterActor3D former = CreateActor("Former", CharacterBelong.Ally, CharacterFeature.Player, Vector3.left * 2f, true);
            CharacterActor3D current = CreateActor("Current", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero, true);
            CharacterActor3D enemy = CreateActor("Carrier", CharacterBelong.Enemy, CharacterFeature.Minion, Vector3.forward);
            DefeatExperience3D reward = enemy.gameObject.AddComponent<DefeatExperience3D>();
            JsonUtility.FromJsonOverwrite(@"{
                ""experience"":150, ""currencyMin"":15, ""currencyMax"":15,
                ""itemDrops"":[{""entry"":{""itemId"":5012, ""dropRate"":1, ""minCount"":1, ""maxCount"":1},
                    ""category"":3, ""maxStack"":4}]
            }", reward);
            yield return null;
            List<(int, int)> owners = new List<(int, int)>();
            using IDisposable exp = GameManager.Events.OnExpGained.Subscribe(value => owners.Add(value));
            PlayerProgression3D old = former.GetComponent<PlayerProgression3D>();
            Assert.IsTrue(Strike(current, enemy).isKill);
            GameManager.Events.FireCharacterDeath(enemy.Actor, former.Actor);
            GameManager.Events.FireCharacterDeath(enemy.Actor, current.Actor);
            CollectionAssert.AreEqual(new[] { (current.Actor.Hash, 150) }, owners);
            Assert.AreEqual(1, GameManager.Data.GetGrowth(former.Actor.Hash).level);
            Assert.AreEqual(2, GameManager.Data.GetGrowth(current.Actor.Hash).level);
            Assert.AreEqual(15, GameManager.Currency.Balance);
            Assert.AreEqual(1, CountDrops());
            Assert.IsFalse(old.TryAwardExploration("foreign", 100));
            Assert.IsFalse(old.TryAllocatePoint(StatType.Vit));

            // 順序を反転しても、旧個体の再接続で進行管理を奪えない。
            old.enabled = false;
            old.enabled = true;
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            Assert.IsTrue(Strike(current, enemy).isKill);
            GameManager.Events.FireCharacterDeath(enemy.Actor, current.Actor);
            CollectionAssert.AreEqual(new[] { (current.Actor.Hash, 150), (current.Actor.Hash, 150) }, owners);
            Assert.AreEqual(30, GameManager.Currency.Balance);
            Assert.AreEqual(2, CountDrops());
        }

        private static readonly string[] s_HandoverDisables =
            { nameof(CharacterActor3D), nameof(PlayerProgression3D), nameof(GameObject) };

        private static void SetSuccessorEnabled(CharacterActor3D current, string disabled, bool enabled)
        {
            if (disabled == nameof(CharacterActor3D)) { current.enabled = enabled; }
            else if (disabled == nameof(PlayerProgression3D)) { current.GetComponent<PlayerProgression3D>().enabled = enabled; }
            else { current.gameObject.SetActive(enabled); }
        }

        [UnityTest]
        public IEnumerator DefeatExperience_WhenSuccessorLeaves_RemainingKnightResumesProgression(
            [ValueSource(nameof(s_HandoverDisables))] string disabled)
        {
            CharacterActor3D former = CreateActor("Former", CharacterBelong.Ally, CharacterFeature.Player, Vector3.left * 2f, true);
            CharacterActor3D current = CreateActor("Current", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero, true);
            CharacterActor3D enemy = CreateActor("Carrier", CharacterBelong.Enemy, CharacterFeature.Minion, Vector3.forward);
            SetField(enemy.gameObject.AddComponent<DefeatExperience3D>(), "experience", 25);
            yield return null;
            PlayerProgression3D first = former.GetComponent<PlayerProgression3D>();
            PlayerProgression3D second = current.GetComponent<PlayerProgression3D>();
            Assert.IsTrue(second.TryAwardExploration("before", 100));
            Assert.AreEqual(1, GameManager.Data.GetGrowth(former.Actor.Hash).level);

            SetSuccessorEnabled(current, disabled, false);
            Assert.AreEqual(former.Actor, GameManager.Events.ProgressionOwner);
            Assert.AreEqual(2, GameManager.Data.GetGrowth(former.Actor.Hash).level);
            Assert.IsTrue(first.TryAllocatePoint(StatType.Vit));
            Assert.IsTrue(first.TryAwardExploration("after", 10));
            Assert.IsTrue(Strike(former, enemy).isKill);
            Assert.AreEqual(35, first.CurrentExp);

            SetSuccessorEnabled(current, disabled, true);
            Assert.AreEqual(current.Actor, GameManager.Events.ProgressionOwner);
            Assert.AreEqual(1, GameManager.Data.GetGrowth(current.Actor.Hash).allocatedStats.vit);
            Assert.IsFalse(first.TryAllocatePoint(StatType.Vit));
            GameManager.Events.FireCharacterDeath(enemy.Actor, current.Actor);
            Assert.AreEqual(35, second.CurrentExp);
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            Assert.IsTrue(Strike(current, enemy).isKill);
            Assert.AreEqual(60, second.CurrentExp);
        }

        [UnityTest]
        public IEnumerator NativeKnightGrant_WhenSuccessorLeaves_PermanentAbilitiesFollowProgression(
            [ValueSource(nameof(s_HandoverDisables))] string disabled)
        {
            CharacterActor3D former = CreateActor("Former", CharacterBelong.Ally, CharacterFeature.Player, Vector3.left * 2f, true);
            CharacterActor3D current = CreateActor("Current", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero, true);
            yield return null;
            int formerHash = former.Actor.Hash;
            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(current.Actor.Hash, AbilityFlag.GlideFloat));
            SetSuccessorEnabled(current, disabled, false);

            Assert.AreEqual(AbilityFlag.GlideFloat, GameManager.Data.GetFlags(formerHash).AbilityFlags);
            Assert.IsTrue(GameManager.Stats.CanGrantPermanentAbilityFlags(formerHash, AbilityFlag.AirDash));
            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(formerHash, AbilityFlag.AirDash));
            GameManager.Saves.Save(0);
            SetSuccessorEnabled(current, disabled, true);
            Assert.AreEqual(AbilityFlag.None, GameManager.Data.GetFlags(formerHash).AbilityFlags);
            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(current.Actor.Hash, AbilityFlag.DoubleJump));
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual(AbilityFlag.GlideFloat | AbilityFlag.AirDash, GameManager.Data.GetFlags(current.Actor.Hash).AbilityFlags);
        }

        [UnityTest]
        public IEnumerator DefeatExperience_DamageSubscriberFailsAndNextLoads_DoesNotPayTheOtherSlot()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero, true);
            CharacterActor3D enemy = CreateActor("Carrier", CharacterBelong.Enemy, CharacterFeature.Minion, Vector3.forward);
            DefeatExperience3D reward = enemy.gameObject.AddComponent<DefeatExperience3D>();
            SetField(reward, "experience", 25);
            SetField(reward, "currencyMin", 15);
            SetField(reward, "currencyMax", 15);
            yield return null;
            SaveManager saves = GameManager.Saves;
            saves.Save(1);
            saves.Save(0);
            GameEvents events = GameManager.Events;
            bool loaded = false;
            int beforeLoad = -1, deaths = 0, lateRewards = 0;
            using IDisposable xp = events.OnExpGained.Subscribe(_ => lateRewards++);
            using IDisposable money = events.OnCurrencyChanged.Subscribe(_ => lateRewards++);
            void Fail(DamageResult result, int attacker, int defender) => throw new InvalidOperationException("hit-observer");
            void Switch(DamageResult result, int attacker, int defender)
            {
                beforeLoad = GameManager.Currency.Balance;
                loaded = saves.Load(1);
            }
            using IDisposable sub = events.OnCharacterDeathResolved.Subscribe(_ => deaths++);
            events.OnDamageDealtEvent += Fail;
            events.OnDamageDealtEvent += Switch;
            try
            {
                LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("hit-observer"));
                Assert.IsTrue(Strike(knight, enemy).isKill);
                Assert.AreEqual(1, deaths);
                Assert.AreEqual(15, beforeLoad);
                Assert.Zero(lateRewards);
                Assert.IsTrue(loaded);
                Assert.AreEqual(0, GameManager.Currency.Balance);
                Assert.AreEqual(0, knight.GetComponent<PlayerProgression3D>().CurrentExp);
            }
            finally
            {
                events.OnDamageDealtEvent -= Fail;
                events.OnDamageDealtEvent -= Switch;
            }
        }

        [UnityTest]
        public IEnumerator Discovery_FlagObserverLoads_OnlyTheOriginalSlotReceivesExperience()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero, true);
            yield return null;
            PlayerProgression3D progression = knight.GetComponent<PlayerProgression3D>();
            GameManager.Saves.Save(1);
            GameManager.Saves.Save(0);
            int beforeLoad = -1;
            bool loaded = false;
            void Switch()
            {
                GameManager.Flags.Changed -= Switch;
                beforeLoad = progression.CurrentExp;
                loaded = GameManager.Saves.Load(1);
            }
            GameManager.Flags.Changed += Switch;
            try
            {
                Assert.IsTrue(progression.TryAwardExploration("seen", 25));
                Assert.IsTrue(loaded);
                Assert.AreEqual(25, beforeLoad);
                Assert.AreEqual(0, progression.CurrentExp);
            }
            finally { GameManager.Flags.Changed -= Switch; }
        }

        [UnityTest]
        public IEnumerator DefeatExperience_WhenDamageResolvesDuringSlotApply_DoesNotChangeRestoredRewards()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero);
            PlayerProgression3D progression = knight.gameObject.AddComponent<PlayerProgression3D>();
            CharacterActor3D target = CreateActor("Sentinel", CharacterBelong.Enemy, CharacterFeature.Boss, Vector3.forward * 2f);
            DefeatExperience3D reward = target.gameObject.AddComponent<DefeatExperience3D>();
            SetField(reward, "experience", 25);
            SetField(reward, "currencyMin", 15);
            SetField(reward, "currencyMax", 15);
            yield return null;

            SaveManager saves = GameManager.Saves;
            ActorRef oldTarget = target.Actor;
            var trigger = new LoadTrigger(() =>
            {
                Assert.IsTrue(saves.IsApplyingLoad);
                Assert.IsTrue(Strike(knight, target).isKill);
            });
            saves.Register(trigger);
            GameManager.Currency.Add(9);
            Assert.IsNotNull(saves.Save(0));
            GameManager.Currency.Add(23);

            List<(int amount, int total)> currency = new();
            using IDisposable notifications = GameManager.Events.OnCurrencyChanged.Subscribe(change => currency.Add(change));
            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual(9, GameManager.Currency.Balance);
            Assert.AreEqual(0, progression.CurrentExp);
            Assert.IsEmpty(currency);
            saves.Unregister(trigger);

            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            Assert.AreNotEqual(oldTarget, target.Actor);
            GameManager.Events.FireCharacterDeath(oldTarget, knight.Actor);
            Assert.AreEqual(9, GameManager.Currency.Balance);
            Assert.IsTrue(Strike(knight, target).isKill);
            Assert.AreEqual(24, GameManager.Currency.Balance);
            Assert.AreEqual(25, progression.CurrentExp);
            CollectionAssert.AreEqual(new[] { (15, 24) }, currency);
        }

        private sealed class LoadTrigger : ISaveable
        {
            private readonly Action _onDeserialize;

            public LoadTrigger(Action onDeserialize) => _onDeserialize = onDeserialize;
            public string SaveId => nameof(LoadTrigger);
            public object Serialize() => true;
            public void Deserialize(object data) => _onDeserialize();
        }

        [UnityTest]
        public IEnumerator DefenseGrowth_WhenAllocatedAndRestored_ChangesNativePhysicalAndElementalHits()
        {
            const int baseDefense = 23;
            const int grownDefense = 108;
            const Element baseWeakPoints = Element.Strike | Element.Pierce | Element.Thunder | Element.Light | Element.Dark;
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero);
            CharacterInfo definition = knight.Definition;
            knight.gameObject.SetActive(false);
            definition.maxHp = 1000;
            definition.baseDefense = new ElementalStatus { slash = 10, fire = 13 };
            typeof(CharacterInfo).GetField("physicalDefensePerVit")?.SetValue(definition, 11);
            typeof(CharacterInfo).GetField("elementalDefensePerMnd")?.SetValue(definition, 13);
            PlayerProgression3D growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            knight.gameObject.SetActive(true);
            CharacterActor3D enemy = CreateActor("Attacker", CharacterBelong.Enemy, CharacterFeature.Minion, Vector3.forward * 2f);
            yield return null;

            SaveManager saves = GameManager.Saves;
            AssertDefenseObservation(baseDefense, baseWeakPoints);
            Assert.IsNotNull(saves.Save(0));
            Assert.IsTrue(growth.TryAwardExploration("defense-growth", 100));
            int initialPhysical = Hit(Element.Slash, new ElementalStatus { slash = 60 });
            int initialElemental = Hit(Element.Fire, new ElementalStatus { fire = 60 });
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Vit));
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Mnd));
            int owner = knight.Actor.Hash;
            Assert.AreEqual(21, GameManager.Data.GetCombatStats(owner).defense.slash);
            Assert.AreEqual(26, GameManager.Data.GetCombatStats(owner).defense.fire);
            AssertDefenseObservation(grownDefense, Element.None);
            int grownPhysical = Hit(Element.Slash, new ElementalStatus { slash = 60 });
            int grownElemental = Hit(Element.Fire, new ElementalStatus { fire = 60 });
            Assert.Less(grownPhysical, initialPhysical);
            Assert.Less(grownElemental, initialElemental);
            _savePath = Path.Combine(Path.GetTempPath(), "DefenseGrowth3D-" + Guid.NewGuid().ToString("N"));
            SaveDataStore disk = new SaveDataStore(_savePath);
            Assert.IsTrue(disk.TryWriteToDisk(saves.Save(1)));

            Assert.IsTrue(saves.Load(0));
            AssertDefenseObservation(baseDefense, baseWeakPoints);
            Assert.AreEqual(initialPhysical, Hit(Element.Slash, new ElementalStatus { slash = 60 }));
            Assert.AreEqual(initialElemental, Hit(Element.Fire, new ElementalStatus { fire = 60 }));
            SaveSlotData restored = disk.ReadFromDisk(1);
            Assert.IsNotNull(restored);
            saves.SetSlotData(1, restored);
            Assert.IsTrue(saves.Load(1));
            AssertDefenseObservation(grownDefense, Element.None);
            Assert.AreEqual(grownPhysical, Hit(Element.Slash, new ElementalStatus { slash = 60 }));
            Assert.AreEqual(grownElemental, Hit(Element.Fire, new ElementalStatus { fire = 60 }));

            void AssertDefenseObservation(int expectedDefense, Element expectedWeakPoints)
            {
                ActorRef actor = knight.Actor;
                SoACharaDataDic data = GameManager.Data;
                ref readonly CombatValues combat = ref data.GetCombatValues(actor.Hash);
                Assert.IsTrue(GameManager.Spatial.TryGetSampled(actor, out ActorPose3D pose, out _, out _));
                AIActorObservation observation = AIActorObservation.CaptureFromSummary(actor, pose, data.GetVitals(actor.Hash),
                    data.GetActorCombatSummary(actor.Hash), data.GetFlags(actor.Hash));
                Assert.AreEqual(expectedDefense, combat.defense.Total);
                Assert.AreEqual(expectedDefense, observation.defensePower);
                Assert.AreEqual(combat.attack.Total, observation.attackPower);
                Assert.AreEqual(expectedWeakPoints, observation.weakPoints);
            }

            int Hit(Element element, ElementalStatus damage)
            {
                int hash = knight.Actor.Hash;
                GameManager.Data.GetResources(hash).currentHp = GameManager.Data.GetVitalLimits(hash).maxHp;
                GameManager.Data.GetFlags(hash).ActState = ActState.Neutral;
                CombatStats enemyCombat = GameManager.Data.GetCombatStats(enemy.Actor.Hash);
                enemyCombat.attack = damage;
                GameManager.Data.SetCombatStats(enemy.Actor.Hash, enemyCombat);
                DamageResult result = Strike(enemy, knight, element, motionValue: 1f);
                Assert.IsFalse(result.isKill, "A defense probe must leave the knight alive.");
                return result.totalDamage;
            }
        }

        [UnityTest]
        public IEnumerator DefeatItems_WhenPartyKills_PicksUpRolledRowsAndRestoresRewardsTogether()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero);
            PlayerProgression3D growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            CharacterActor3D target = CreateActor("Item carrier", CharacterBelong.Enemy, CharacterFeature.Minion, Vector3.forward);
            DefeatExperience3D reward = target.gameObject.AddComponent<DefeatExperience3D>();
            JsonUtility.FromJsonOverwrite(@"{
                ""experience"": 25, ""currencyMin"": 15, ""currencyMax"": 15,
                ""itemDrops"": [
                    { ""entry"": { ""itemId"": 5012, ""dropRate"": 1, ""minCount"": 1, ""maxCount"": 1 }, ""category"": 6, ""maxStack"": 10 },
                    { ""entry"": { ""itemId"": 5012, ""dropRate"": 1, ""minCount"": 2, ""maxCount"": 2 }, ""category"": 3, ""maxStack"": 4 },
                    { ""entry"": { ""itemId"": 5012, ""dropRate"": 1, ""minCount"": 1, ""maxCount"": 1 }, ""category"": 3, ""maxStack"": 4 },
                    { ""entry"": { ""itemId"": 5013, ""dropRate"": 0, ""minCount"": 1, ""maxCount"": 1 }, ""category"": 6, ""maxStack"": 10 }
                ]
            }", reward);
            SaveManager saves = GameManager.Saves;
            saves.SetSlotData(0, new SaveSlotData(0));
            InventoryManager inventory = GameManager.Inventory;
            inventory.Add(5011, ItemCategory.Material, InventoryManager.k_MaxSlotCount - 1, 1);
            inventory.Add(5012, ItemCategory.Consumable, 1, 4);
            yield return null;

            ActorRef generation = target.Actor;
            Assert.IsTrue(Strike(knight, target).isKill);
            GameManager.Events.FireCharacterDeath(generation, knight.Actor);
            Assert.AreEqual(25, growth.CurrentExp);
            Assert.AreEqual(15, GameManager.Currency.Balance);
            Assert.AreEqual(0, inventory.GetCount(5012, ItemCategory.Material));
            Assert.AreEqual(1, inventory.GetCount(5012, ItemCategory.Consumable), "The drop stays in the room until picked up.");
            Assert.AreEqual(1, CountDrops());

            NpcInteraction3D pickup = FindDrop(knight);
            Assert.IsNotNull(pickup);
            Assert.IsTrue(pickup.TryInteract(knight), "The consumable fits in its stack even when the first drop row cannot fit.");
            Assert.AreEqual(0, inventory.GetCount(5012, ItemCategory.Material));
            Assert.AreEqual(4, inventory.GetCount(5012, ItemCategory.Consumable));
            Assert.AreSame(pickup, FindDrop(knight));
            Assert.AreEqual(1, inventory.Remove(5011, 1));
            Assert.IsTrue(pickup.TryInteract(knight));
            Assert.AreEqual(1, inventory.GetCount(5012, ItemCategory.Material));
            Assert.AreEqual(0, inventory.GetCount(5013, ItemCategory.Material));
            Assert.IsNull(FindDrop(knight));

            Assert.IsNotNull(saves.Save(1));
            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual(0, inventory.GetCount(5012));
            Assert.AreEqual(0, GameManager.Currency.Balance);
            Assert.IsTrue(saves.Load(1));
            Assert.AreEqual(1, inventory.GetCount(5012, ItemCategory.Material));
            Assert.AreEqual(4, inventory.GetCount(5012, ItemCategory.Consumable));
            Assert.AreEqual(15, GameManager.Currency.Balance);
            Assert.AreEqual(25, growth.CurrentExp);
            Assert.IsNull(FindDrop(knight));
        }

        [UnityTest]
        public IEnumerator DefeatItems_WhenExperienceLoadsAnotherSlot_DiscardsPriorDropAndAllowsNewGeneration()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero);
            PlayerProgression3D growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            CharacterActor3D target = CreateActor("Item carrier", CharacterBelong.Enemy, CharacterFeature.Minion, Vector3.forward);
            DefeatExperience3D reward = target.gameObject.AddComponent<DefeatExperience3D>();
            JsonUtility.FromJsonOverwrite(@"{
                ""experience"": 25, ""currencyMin"": 15, ""currencyMax"": 15,
                ""itemDrops"": [
                    { ""entry"": { ""itemId"": 5012, ""dropRate"": 1, ""minCount"": 1, ""maxCount"": 1 }, ""category"": 6, ""maxStack"": 10 }
                ]
            }", reward);
            SaveManager saves = GameManager.Saves;
            saves.SetSlotData(1, new SaveSlotData(1));
            yield return null;

            bool sawDrop = false;
            bool loaded = false;
            ActorRef prior = target.Actor;
            using (GameManager.Events.OnExpGained.Subscribe(_ =>
            {
                sawDrop = FindDrop(knight) != null;
                loaded = saves.Load(1);
            }))
            {
                Assert.IsTrue(Strike(knight, target).isKill);
            }
            Assert.IsTrue(sawDrop);
            Assert.IsTrue(loaded);
            Assert.IsNull(FindDrop(knight));
            Assert.AreEqual(0, GameManager.Currency.Balance);
            Assert.AreEqual(0, growth.CurrentExp);
            yield return null;
            Assert.AreEqual(0, CountDrops());

            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            Assert.AreNotEqual(prior, target.Actor);
            GameManager.Events.FireCharacterDeath(prior, knight.Actor);
            Assert.AreEqual(0, CountDrops());
            Assert.IsTrue(Strike(knight, target).isKill);
            Assert.AreEqual(1, CountDrops());
            Assert.IsNotNull(FindDrop(knight));
        }

        private int CountDrops() => Array.FindAll(_room.GetRootGameObjects(), root => root.TryGetComponent(out WorldItemPickup3D _)).Length;

        private static NpcInteraction3D FindDrop(CharacterActor3D knight)
        {
            float distance = float.PositiveInfinity;
            WorldItemPickup3D.TryFindInteraction(knight, ref distance, out NpcInteraction3D pickup);
            return pickup;
        }

        [UnityTest]
        public IEnumerator NativeKnightGrant_LoadDropsRetiredBitsAndPreservesActiveAbilities()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player,
                Vector3.zero, withProgression: true);
            SaveManager saves = GameManager.Saves;
            SaveSlotData old = new SaveSlotData(0);
            old.entries["PermanentPlayerAbilities"] = 3u | 4u | 32u;
            saves.SetSlotData(0, old);
            Assert.IsTrue(saves.Load(0));
            AbilityFlag expected = AbilityFlag.DoubleJump | AbilityFlag.GlideFloat;
            Assert.AreEqual(expected, GameManager.Data.GetFlags(knight.Actor.Hash).AbilityFlags);
            Assert.AreEqual((uint)expected, saves.Save(1).entries["PermanentPlayerAbilities"]);
            yield return null;
        }

        [UnityTest]
        public IEnumerator NativeKnightGrant_RestoresOnlyTheLoadedSlotsAbilitiesForTheCurrentActor()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player,
                Vector3.zero, withProgression: true);
            CharacterActor3D bystander = CreateActor("Bystander", CharacterBelong.Ally, CharacterFeature.Player,
                Vector3.right * 2f);
            ActorRef original = knight.Actor;
            SaveManager saves = GameManager.Saves;
            saves.SetSlotData(0, new SaveSlotData(0));
            _savePath = Path.Combine(Path.GetTempPath(), "PlayerAbility3D-" + Guid.NewGuid().ToString("N"));
            SaveDataStore disk = new SaveDataStore(_savePath);

            EquipmentDefinition core = ScriptableObject.CreateInstance<EquipmentDefinition>();
            try
            {
                CharacterBaseStats basis = GameManager.Data.GetBaseStats(original.Hash);
                basis.abilityFlags = AbilityFlag.Swim;
                GameManager.Data.SetBaseStats(original.Hash, basis);
                SetField(core, "_slot", EquipSlot.Core);
                SetField(core, "_grantedFlags", AbilityFlag.GlideFloat | AbilityFlag.AirDash);
                GameManager.Equipment.Equip(original.Hash, core);

                Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(bystander.Actor.Hash, AbilityFlag.AirDash));
                Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(original.Hash, AbilityFlag.GlideFloat));
                Assert.IsFalse(GameManager.Stats.GrantAbilityFlags(original.Hash, AbilityFlag.GlideFloat));
                Assert.IsTrue(disk.TryWriteToDisk(saves.Save(1)));

                Assert.IsTrue(saves.Load(0), "旧スロットもロードできる");
                Assert.AreEqual(AbilityFlag.Swim | AbilityFlag.GlideFloat | AbilityFlag.AirDash,
                    GameManager.Data.GetFlags(original.Hash).AbilityFlags);
                Assert.AreSame(core, GameManager.Equipment.Unequip(original.Hash, EquipSlot.Core));
                Assert.AreEqual(AbilityFlag.Swim, GameManager.Data.GetFlags(original.Hash).AbilityFlags);

                Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(original.Hash, AbilityFlag.DoubleJump));
                saves.Save(2);
                SaveSlotData restored = disk.ReadFromDisk(1);
                Assert.IsNotNull(restored);
                saves.SetSlotData(1, restored);
                Assert.IsTrue(saves.Load(1));
                Assert.AreEqual(AbilityFlag.Swim | AbilityFlag.GlideFloat,
                    GameManager.Data.GetFlags(original.Hash).AbilityFlags);

                foreach (object invalid in new object[] { "invalid", -1L, (long)uint.MaxValue + 1 })
                {
                    var broken = new SaveSlotData(0);
                    broken.entries["PermanentPlayerAbilities"] = invalid;
                    saves.SetSlotData(0, broken);
                    LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(
                        @"\[SaveManager\].*スロットの事前検証に失敗しました"));
                    Assert.IsFalse(saves.Load(0));
                    Assert.AreEqual(AbilityFlag.Swim | AbilityFlag.GlideFloat,
                        GameManager.Data.GetFlags(original.Hash).AbilityFlags);
                }

                knight.gameObject.SetActive(false);
                CharacterActor3D replacement = CreateActor("Replacement knight", CharacterBelong.Ally,
                    CharacterFeature.Player, Vector3.zero, withProgression: true);
                Assert.AreNotEqual(original, replacement.Actor);
                Assert.IsFalse(GameManager.Actors.IsCurrent(original));
                Assert.AreEqual(AbilityFlag.GlideFloat, GameManager.Data.GetFlags(replacement.Actor.Hash).AbilityFlags);
                Assert.AreEqual(AbilityFlag.AirDash, GameManager.Data.GetFlags(bystander.Actor.Hash).AbilityFlags);
                Assert.IsTrue(saves.Load(2));
                Assert.AreEqual(AbilityFlag.DoubleJump, GameManager.Data.GetFlags(replacement.Actor.Hash).AbilityFlags);
                yield return null;
            }
            finally { Object.Destroy(core); }
        }

        [UnityTest]
        public IEnumerator NativeKnightGrant_HandsOffWhenTheSuccessorRegistersBeforeThePreviousKnightLeaves()
        {
            CharacterActor3D previous = CreateActor("Previous knight", CharacterBelong.Ally,
                CharacterFeature.Player, Vector3.zero, withProgression: true);
            ActorRef previousRef = previous.Actor;
            CharacterBaseStats basis = GameManager.Data.GetBaseStats(previousRef.Hash);
            basis.abilityFlags = AbilityFlag.Swim;
            GameManager.Data.SetBaseStats(previousRef.Hash, basis);
            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(previousRef.Hash, AbilityFlag.GlideFloat));
            GameManager.Saves.Save(0);

            CharacterActor3D successor = CreateActor("Successor knight", CharacterBelong.Ally,
                CharacterFeature.Player, Vector3.right * 2f, withProgression: true);
            ActorRef successorRef = successor.Actor;
            Assert.IsTrue(GameManager.Actors.IsCurrent(previousRef));
            Assert.AreNotEqual(previousRef, successorRef);
            Assert.AreEqual(AbilityFlag.GlideFloat, GameManager.Data.GetFlags(successorRef.Hash).AbilityFlags);
            Assert.AreEqual(AbilityFlag.Swim, GameManager.Data.GetFlags(previousRef.Hash).AbilityFlags);
            Assert.Throws<ArgumentException>(() => GameManager.Instance.RegisterCharacter(previous, _definitions[0]));
            Assert.IsFalse(GameManager.Stats.GrantAbilityFlags(successorRef.Hash, AbilityFlag.GlideFloat));

            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(previousRef.Hash, AbilityFlag.AirDash));
            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(successorRef.Hash, AbilityFlag.DoubleJump));
            previous.gameObject.SetActive(false);
            Assert.IsFalse(GameManager.Actors.IsCurrent(previousRef));
            Assert.IsTrue(GameManager.Stats.GrantAbilityFlags(successorRef.Hash, AbilityFlag.AirDash));
            GameManager.Saves.Save(1);

            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual(AbilityFlag.GlideFloat, GameManager.Data.GetFlags(successorRef.Hash).AbilityFlags);
            Assert.IsTrue(GameManager.Saves.Load(1));
            Assert.AreEqual(AbilityFlag.GlideFloat | AbilityFlag.DoubleJump | AbilityFlag.AirDash,
                GameManager.Data.GetFlags(successorRef.Hash).AbilityFlags);
            yield return null;
        }

        [UnityTest]
        public IEnumerator AttackCapture_WhenTechniqueScalesWithIntel_AddsAllocatedIntelToAuthoredBase()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, Vector3.zero,
                withProgression: true);
            PlayerProgression3D growth = knight.GetComponent<PlayerProgression3D>();
            yield return null;
            int hash = knight.ObjectHash;
            AttackMotionData motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Fire };
            ElementalStatus authored = new ElementalStatus { fire = 40 };
            AttackAttributeScaling scaling = new AttackAttributeScaling { intelligence = 5f };

            Assert.IsTrue(growth.TryAwardExploration("test-attack-intel-scaling", 108));
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Intel));
            int intel = GameManager.Data.GetAttributes(hash).intel;
            Assert.Greater(intel, 0);

            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(hash, motion, authored,
                GameManager.Data, GameManager.Actors, out AttackContext plain));
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(hash, motion, authored,
                GameManager.Data, GameManager.Actors, out AttackContext scaled, null, null, scaling));

            int expectedGain = EquipmentStatCalculator.CalculateScaledAttack(40, 5f, intel) - 40;
            Assert.Greater(expectedGain, 0);
            Assert.AreEqual(plain.AttackStats.fire + expectedGain, scaled.AttackStats.fire,
                "技の基礎値だけが INT 係数で伸び、成長分などの加算は係数なしの時と同じ");
            Assert.AreEqual(plain.AttackStats.slash, scaled.AttackStats.slash, "基礎値のない属性は変わらない");

            int before = scaled.AttackStats.fire;
            Assert.IsTrue(growth.TryAllocatePoint(StatType.Intel));
            Assert.AreEqual(before, scaled.AttackStats.fire, "発動時に捕捉した値は後の能力値変更で変わらない");
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(hash, motion, authored,
                GameManager.Data, GameManager.Actors, out AttackContext recaptured, null, null, scaling));
            Assert.Greater(recaptured.AttackStats.fire, before, "次の発動では上がった INT を読む");
        }

        private CharacterActor3D CreateActor(string title, CharacterBelong belong, CharacterFeature feature, Vector3 position,
            bool withProgression = false)
        {
            GameObject owner = NewObject(title, position);
            owner.SetActive(false);
            if (feature == CharacterFeature.Player) { owner.layer = LayerMask.NameToLayer("Player"); }
            CharacterController body = owner.AddComponent<CharacterController>();
            body.height = 1.6f;
            body.center = Vector3.up * 0.8f;
            body.radius = 0.3f;
            CharacterInfo definition = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
            _definitions.Add(definition);
            CharacterActor3D actor = owner.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(definition);
            if (withProgression) { owner.AddComponent<PlayerProgression3D>(); }
            owner.SetActive(true);
            return actor;
        }

        private GameObject NewObject(string title, Vector3 position)
        {
            GameObject root = new GameObject(title);
            SceneManager.MoveGameObjectToScene(root, _room);
            root.transform.position = position;
            return root;
        }

        private static IEnumerator WalkTo(CharacterActor3D actor, float destinationZ)
        {
            float direction = Mathf.Sign(destinationZ - actor.transform.position.z);
            for (int step = 0; step < 100 && direction * (destinationZ - actor.transform.position.z) > 0.1f; step++)
            {
                actor.Motor.Simulate(Vector3.forward * direction, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(actor.transform.position.z, Is.EqualTo(destinationZ).Within(0.12f));
            yield return new WaitForFixedUpdate();
        }

        internal static DamageResult Strike(CharacterActor3D source, CharacterActor3D defender, Element element = Element.Slash, float motionValue = 100f)
        {
            AttackMotionData motion = new AttackMotionData { attackElement = element, motionValue = motionValue };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(source.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext captured));
            DamageData hit = CombatDataHelper.BuildDamageData(source.ObjectHash, defender.ObjectHash, motion, captured.AttackStats);
            captured.ApplyTo(ref hit, defender.Actor);
            return defender.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, source.transform.position);
        }

        private static void SetField(object owner, string field, object value) => owner.GetType()
            .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(owner, value);
    }
}
