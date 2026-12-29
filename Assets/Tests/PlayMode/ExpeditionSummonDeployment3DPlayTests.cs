using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionSummonDeployment3DPlayTests
    {
        private readonly List<ScriptableObject> _assets = new();
        private readonly List<ExpeditionSummonDeployment3D.DeployedSummon> _summons = new();
        private Scene _room;
        private ExpeditionSquad _squad;
        private ExpeditionSummonDeployment3D _deployment;
        private CharacterActor3D _scoutPrefab;
        private CharacterActor3D _guardPrefab;
        private Transform[] _positions;
        private BoxCollider _floor;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _room = SceneManager.CreateScene(nameof(ExpeditionSummonDeployment3DPlayTests),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            ExpeditionSquadRules rules = ScriptableObject.CreateInstance<ExpeditionSquadRules>();
            _assets.Add(rules);
            SetSerializedField(rules, "maxCount", 3);
            SetSerializedField(rules, "maxCost", 4);
            SetSerializedField(rules, "species", new[]
            {
                new ExpeditionSquad.Species("scout", 1),
                new ExpeditionSquad.Species("guard", 2)
            });

            GameObject world = new GameObject("Expedition game manager");
            world.SetActive(false);
            LevelStreamingController streaming = world.AddComponent<LevelStreamingController>();
            SetSerializedField(streaming, "persistentSceneName", k_PersistentOrderRoom);
            ExpeditionSquadManager roster = world.AddComponent<ExpeditionSquadManager>();
            SetSerializedField(roster, "rules", rules);
            world.AddComponent<GameManager>();
            world.SetActive(true);
            GameManager.Instance.enabled = false;
            _squad = roster.Squad;
            Assert.That(_squad, Is.Not.Null);
            Unlock("scout");
            Unlock("guard");
            Assert.That(_squad.TryConfirm(new[]
            {
                new ExpeditionSquad.Selection("scout", 2),
                new ExpeditionSquad.Selection("guard", 1)
            }), Is.True);

            _floor = CreateBox("Room floor", new Vector3(0f, -0.25f, 0f), new Vector3(14f, 0.5f, 14f));
            CharacterActor3D sister = CreateCharacter("Sister", new Vector3(0f, 0.04f, -4f), CharacterFeature.Companion);
            _deployment = sister.gameObject.AddComponent<ExpeditionSummonDeployment3D>();
            sister.gameObject.SetActive(true);
            _scoutPrefab = CreateCharacter("Scout template", Vector3.zero, CharacterFeature.Summon);
            _guardPrefab = CreateCharacter("Guard template", Vector3.zero, CharacterFeature.Summon);
            _positions = new[]
            {
                NewObject("Spawn 1", new Vector3(-2.5f, 0.02f, 1f)).transform,
                NewObject("Spawn 2", new Vector3(0f, 0.02f, 1f)).transform,
                NewObject("Spawn 3", new Vector3(2.5f, 0.02f, 1f)).transform
            };
            Configure();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_streamsOrderArea)
            {
                Scene area = SceneManager.GetSceneByPath(k_OrderAreaPath);
                if (area.isLoaded) { yield return SceneManager.UnloadSceneAsync(area); }
                _streamsOrderArea = false;
            }
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            if (_foreignOrderScene.isLoaded) { yield return SceneManager.UnloadSceneAsync(_foreignOrderScene); }
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            _summons.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Deployment_ConfirmedSpeciesAndAuthoredSlots_RegisterEachCopyAndJoinTheSceneEncounter()
        {
            EncounterCombat3D encounter = NewObject("Encounter", Vector3.zero).AddComponent<EncounterCombat3D>();
            encounter.enabled = false;
            _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            _guardPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            Configure(encounter);
            int before = GameManager.Data.Count;

            _deployment.DeployConfirmed();
            Assert.That(_deployment.ActiveCount, Is.EqualTo(3));
            Assert.That(GameManager.Data.Count, Is.EqualTo(before + 3));
            _deployment.CopyActiveSummons(_summons);
            Assert.That(_summons, Has.Count.EqualTo(3));
            HashSet<ActorRef> identities = new HashSet<ActorRef>();
            for (int i = 0; i < _summons.Count; i++)
            {
                ExpeditionSummonDeployment3D.DeployedSummon summon = _summons[i];
                Assert.That(summon.SpeciesId, Is.EqualTo(i == 2 ? "guard" : "scout"));
                Assert.That(summon.IsReinforcement, Is.False);
                Assert.That(identities.Add(summon.Actor), Is.True);
                CharacterActor3D unit = GetUnit(summon.Actor);
                Assert.That(unit.transform.position, Is.EqualTo(_positions[i].position));
                Assert.That(unit.gameObject.scene, Is.EqualTo(_room));
                Assert.That(GameManager.Data.GetFlags(summon.Actor.Hash).Belong, Is.EqualTo(CharacterBelong.Ally));
                Assert.That(encounter.Register(unit.GetComponent<EncounterCombatant3D>()), Is.False,
                    "An individually deployed combatant already belongs to the encounter.");
            }
            Assert.That(_deployment.TryDeployConfirmed(), Is.False);
            Assert.That(GameManager.Data.Count, Is.EqualTo(before + 3));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Deployment_WhenTwoSameSpeciesSummonsEnterCombat_SelectsSeparateTargets()
        {
            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 2) }), Is.True);
            EncounterCombat3D encounter = NewObject("Encounter", Vector3.zero).AddComponent<EncounterCombat3D>();
            EncounterCombatant3D template = _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            _assets.Add(motion);
            motion.info = new MotionInfo { preMotionDuration = 0.5f, activeMotionDuration = 0.15f, recoveryDuration = 0.2f };
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            _assets.Add(attack);
            attack.motion = motion;
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Melee,
                localCenter = new Vector3(0f, 0.9f, 1.8f),
                halfExtents = new Vector3(0.65f, 0.55f, 1.8f),
                targetLayers = Physics.DefaultRaycastLayers,
            };
            SetSerializedField(template, "attack", attack);
            SetSerializedField(template, "attackRange", 3.5f);

            // どちらの敵も攻撃範囲内に置き、各出現地点で最も近い敵を変える。
            Vector3 offset = Vector3.forward * 1.3f;
            CharacterActor3D firstEnemy = CreateCharacter("Enemy by first slot", _positions[0].position + offset,
                CharacterFeature.Minion, CharacterBelong.Enemy);
            CharacterActor3D secondEnemy = CreateCharacter("Enemy by second slot", _positions[1].position + offset,
                CharacterFeature.Minion, CharacterBelong.Enemy);
            firstEnemy.gameObject.SetActive(true);
            secondEnemy.gameObject.SetActive(true);
            Assert.That(encounter.Register(secondEnemy.gameObject.AddComponent<EncounterCombatant3D>()), Is.True);
            Assert.That(encounter.Register(firstEnemy.gameObject.AddComponent<EncounterCombatant3D>()), Is.True);

            Configure(encounter);
            _deployment.DeployConfirmed();
            _deployment.CopyActiveSummons(_summons);
            Assert.That(_summons, Has.Count.EqualTo(2));
            Assert.That(_summons[0].SpeciesId, Is.EqualTo("scout"));
            Assert.That(_summons[1].SpeciesId, Is.EqualTo("scout"));
            ActorRef firstSummon = _summons[0].Actor;
            ActorRef secondSummon = _summons[1].Actor;
            Assert.That(firstSummon, Is.Not.EqualTo(secondSummon));
            foreach (ActorRef summon in new[] { firstSummon, secondSummon })
            {
                encounter.ReportContact(GetUnit(summon), firstEnemy);
                encounter.ReportContact(GetUnit(summon), secondEnemy);
            }
            GameManager.Instance.enabled = true;

            ActionExecutionSystem execution = GameManager.Actions.Execution;
            ActionExecution firstAttack = default;
            ActionExecution secondAttack = default;
            bool firstStarted = false;
            bool secondStarted = false;
            bool simultaneous = false;
            for (int step = 0; step < 60; step++)
            {
                yield return new WaitForFixedUpdate();
                bool firstAttacking = execution.GetPrimary(firstSummon.Hash, out firstAttack);
                bool secondAttacking = execution.GetPrimary(secondSummon.Hash, out secondAttack);
                firstStarted |= firstAttacking;
                secondStarted |= secondAttacking;
                if (!firstAttacking || !secondAttacking) { continue; }
                simultaneous = true;
                break;
            }

            Assert.That(firstStarted, Is.True, "The first summon never started its primary attack.");
            Assert.That(secondStarted, Is.True, "The second summon never started its primary attack.");
            Assert.That(simultaneous, Is.True, "Both summons must hold active primary attacks in the same fixed step.");
            Assert.That(firstAttack.ownerRef, Is.EqualTo(firstSummon));
            Assert.That(firstAttack.targetRef, Is.EqualTo(firstEnemy.Actor));
            Assert.That(secondAttack.ownerRef, Is.EqualTo(secondSummon));
            Assert.That(secondAttack.targetRef, Is.EqualTo(secondEnemy.Actor));
        }

        [UnityTest]
        public IEnumerator DefeatRewards_WhenRegisteredSummonLandsKillingBlow_GrantsEachRewardOnce()
        {
            const int itemId = 5012;
            CharacterActor3D knight = CreateCharacter("Knight", new Vector3(0f, 0.04f, -2f), CharacterFeature.Player);
            PlayerProgression3D growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            SetSerializedField(growth, "summonDeployment", _deployment);
            knight.gameObject.SetActive(true);
            Configure(leader: knight);

            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            _deployment.CopyActiveSummons(_summons);
            Assert.That(_summons, Has.Count.EqualTo(1));
            ActorRef source = _summons[0].Actor;
            CharacterActor3D summon = GetUnit(source);
            Assert.That(summon.Actor, Is.EqualTo(source));
            Assert.That(GameManager.Data.GetFlags(source.Hash).Feature, Is.EqualTo(CharacterFeature.Summon));

            CharacterActor3D enemy = CreateCharacter("Item carrier", new Vector3(1f, 0.04f, -2f),
                CharacterFeature.Minion, CharacterBelong.Enemy);
            DefeatExperience3D reward = enemy.gameObject.AddComponent<DefeatExperience3D>();
            JsonUtility.FromJsonOverwrite(@"{
                ""experience"": 25, ""currencyMin"": 15, ""currencyMax"": 15,
                ""itemDrops"": [
                    { ""entry"": { ""itemId"": 5012, ""dropRate"": 1, ""minCount"": 1, ""maxCount"": 1 }, ""category"": 6, ""maxStack"": 10 }
                ]
            }", reward);
            enemy.gameObject.SetActive(true);
            yield return null;

            var experience = new List<(int characterHash, int amount)>();
            var currency = new List<(int amount, int newTotal)>();
            using IDisposable expEvents = GameManager.Events.OnExpGained.Subscribe(change => experience.Add(change));
            using IDisposable currencyEvents = GameManager.Events.OnCurrencyChanged.Subscribe(change => currency.Add(change));
            ActorRef defeated = enemy.Actor;
            Assert.That(GameManager.Actors.IsCurrent(source), Is.True);
            Assert.That(PlayerProgression3DPlayTests.Strike(summon, enemy).isKill, Is.True);
            Assert.That(growth.CurrentExp, Is.EqualTo(25));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(15));
            Assert.That(GameManager.Inventory.GetCount(itemId, ItemCategory.Material), Is.Zero);

            float distance = float.PositiveInfinity;
            Assert.That(WorldItemPickup3D.TryFindInteraction(knight, ref distance, out NpcInteraction3D pickup), Is.True);
            GameManager.Events.FireCharacterDeath(defeated, source);
            Assert.That(growth.CurrentExp, Is.EqualTo(25));
            Assert.That(GameManager.Currency.Balance, Is.EqualTo(15));
            CollectionAssert.AreEqual(new[] { (knight.Actor.Hash, 25) }, experience);
            CollectionAssert.AreEqual(new[] { (15, 15) }, currency);
            Assert.That(pickup.TryInteract(knight), Is.True);
            Assert.That(GameManager.Inventory.GetCount(itemId, ItemCategory.Material), Is.EqualTo(1));
            distance = float.PositiveInfinity;
            Assert.That(WorldItemPickup3D.TryFindInteraction(knight, ref distance, out _), Is.False);
        }

        private static readonly string[] s_ShotCases =
            { "alive", "dead", "delayed", "reused", "outsider", "reload", "slot", "reflected", "reflected-slot", "burst-dead", "burst-slot" };

        private static readonly string[] s_PoisonCases =
        {
            "ordinary", "alive", "dead", "dead-after-hit", "outsider", "reused", "reused-after-hit",
            "slot", "slot-after-hit", "reload", "reload-after-hit", "reflected", "reflected-slot",
            "burst-dead", "burst-slot",
        };

        [UnityTest]
        public IEnumerator SpellAllegiance_PoisonProjectile_KeepsCreditUntilLethalTick(
            [ValueSource(nameof(s_PoisonCases))] string scenario) => CheckShot(scenario, true);

        [UnityTest]
        public IEnumerator SpellAllegiance_SummonProjectile_AwardsOnlyTheFiringPartyOnce(
            [ValueSource(nameof(s_ShotCases))] string scenario) => CheckShot(scenario, false);

        private IEnumerator CheckShot(string scenario, bool poison)
        {
            bool reflected = scenario.StartsWith("reflected", StringComparison.Ordinal);
            bool burst = scenario.StartsWith("burst-", StringComparison.Ordinal);
            bool afterHit = scenario.EndsWith("-after-hit", StringComparison.Ordinal);
            string change = scenario.Replace("-after-hit", "").Replace("reflected-", "").Replace("burst-", "");
            var knight = CreateCharacter("Knight", new Vector3(0f, .04f, -1f), CharacterFeature.Player);
            var growth = knight.gameObject.AddComponent<PlayerProgression3D>();
            SetSerializedField(growth, "summonDeployment", _deployment);
            knight.gameObject.SetActive(true);
            Configure(leader: knight);
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            Assert.That(_summons, Has.Count.EqualTo(1));
            var shooter = GetUnit(_summons[0].Actor);
            if (scenario == "outsider")
            {
                shooter = CreateCharacter("Unaffiliated summon", new Vector3(2.5f, .04f, 1f), CharacterFeature.Summon);
                shooter.gameObject.SetActive(true);
            }
            var enemy = CreateCharacter("Item carrier", (reflected ? knight : shooter).transform.position + Vector3.forward * 4f,
                CharacterFeature.Minion, CharacterBelong.Enemy);
            var reward = enemy.gameObject.AddComponent<DefeatExperience3D>();
            JsonUtility.FromJsonOverwrite(@"{
                ""experience"": 25, ""currencyMin"": 15, ""currencyMax"": 15,
                ""itemDrops"": [
                    { ""entry"": { ""itemId"": 5012, ""dropRate"": 1, ""minCount"": 1, ""maxCount"": 1 }, ""category"": 6, ""maxStack"": 10 }
                ]
            }", reward);
            enemy.gameObject.SetActive(true);
            if (burst)
            {
                CharacterActor3D obstacle = CreateCharacter("Direct hit", enemy.transform.position - Vector3.forward * 1.1f,
                    CharacterFeature.Minion, CharacterBelong.Enemy);
                obstacle.gameObject.SetActive(true);
            }
            var shots = NewObject("Projectiles", Vector3.zero).AddComponent<ProjectileManager3D>();
            ((IGameSubManager)shots).Initialize(GameManager.Data, GameManager.Events);
            yield return null;
            Physics.SyncTransforms();
            GameManager.Instance.SimulationTick(Time.fixedDeltaTime, Time.fixedTime);
            ActorRef source = shooter.Actor;
            ActorRef victim = enemy.Actor;
            var deaths = new List<ActorRef>();
            using IDisposable subscription = GameManager.Events.OnCharacterDeathResolved.Subscribe(death =>
            {
                if (death.Dead == victim) { deaths.Add(death.Killer); }
            });
            if (change == "reload") { Assert.IsNotNull(GameManager.Saves.Save(0)); }
            if (reflected) { Assert.IsTrue(ProjectileReflectionShield3D.TryActivate(shooter, knight, 2f, .75f)); }

            var origin = reflected ? enemy : shooter;
            var target = reflected ? knight : enemy;
            var shape = new AttackProfile3D { shape = AttackShape3D.Projectile, projectileRadius = .08f,
                targetLayers = Physics.DefaultRaycastLayers };
            var magic = new MagicDefinition
            {
                magicType = MagicType.Attack,
                bulletProfile = new BulletProfile { moveType = BulletMoveType.Homing, speed = 12f, lifeTime = 2f,
                    explodeRadius = burst ? 2f : 0f, moveStartDelay = scenario == "delayed" ? .04f : 0f },
            };
            StatusEffectInfo effect = new StatusEffectInfo
            {
                effect = StatusEffectId.Poison, duration = .5f, tickInterval = .125f, tickDamage = 4000f,
            };
            if (scenario == "ordinary")
            {
                Assert.IsTrue(GameManager.StatusEffects.Apply(victim.Hash, effect, source.Hash));
            }
            else
            {
                StatusEffectApplicationData[] applications = poison ? new[]
                {
                    new StatusEffectApplicationData { mode = StatusEffectApplicationMode.Immediate, info = effect },
                } : null;
                AttackMotionData attack = new AttackMotionData { attackElement = Element.Slash, motionValue = poison ? 1f : 100f };
                AttackContext context = AttackContext.Capture(origin.Actor, new ElementalStatus { slash = 50 }, 1f,
                    GameManager.Data.GetFlags(origin.Actor.Hash).Belong, null, applications);
                Vector3 direction = reflected ? Vector3.back : Vector3.forward;
                Assert.IsTrue(shots.Spawn(_room, origin.Body.bounds.center + direction * .5f, direction,
                    shape, magic, attack, context, target.Actor));
                shots.SimulationTick(scenario == "delayed" ? .06f : .02f);
                Assert.AreEqual(1, shots.ActiveCount);
                if (!afterHit) { ChangeState(); }
                for (int i = 0; i < 60 && shots.ActiveCount > 0; i++) { shots.SimulationTick(.02f); }
            }
            if (poison)
            {
                Assert.IsTrue(enemy.IsAlive, "直撃では倒さない");
                Assert.IsEmpty(deaths);
                if (afterHit) { ChangeState(); }
                GameManager.StatusEffects.Tick(.125f);
            }
            Assert.IsFalse(enemy.IsAlive);
            CollectionAssert.AreEqual(new[] { source }, deaths);
            bool eligible = change is "ordinary" or "alive" or "dead" or "delayed" or "reflected";
            CheckRewards();
            GameManager.Events.FireCharacterDeath(victim, knight.Actor);
            CheckRewards();

            void ChangeState()
            {
                if (change == "dead" || change == "delayed")
                {
                    Assert.IsTrue(PlayerProgression3DPlayTests.Strike(enemy, shooter).isKill);
                    Assert.IsTrue(GameManager.Actors.IsCurrent(source));
                    Assert.IsFalse(shooter.IsAlive);
                }
                else if (change == "reused")
                {
                    shooter.gameObject.SetActive(false);
                    shooter.gameObject.SetActive(true);
                    Assert.AreEqual(source.Hash, shooter.Actor.Hash);
                    Assert.AreNotEqual(source, shooter.Actor);
                }
                else if (change == "reload")
                {
                    Assert.IsTrue(GameManager.Saves.Load(0));
                    Assert.AreEqual(source, shooter.Actor);
                }
                else if (change == "slot")
                {
                    int slot = GameManager.Saves.ActiveSlotIndex;
                    GameManager.Saves.SetActiveSlot(slot == 0 ? 1 : 0);
                    GameManager.Saves.SetActiveSlot(slot);
                }
            }

            void CheckRewards()
            {
                Assert.AreEqual(eligible ? 25 : 0, growth.CurrentExp);
                Assert.AreEqual(eligible ? 15 : 0, GameManager.Currency.Balance);
                Assert.AreEqual(eligible ? 1 : 0, Array.FindAll(_room.GetRootGameObjects(),
                    root => root.TryGetComponent(out WorldItemPickup3D _)).Length);
            }
        }

        [UnityTest]
        public IEnumerator Deployment_WhenAnyPrefabOrNativeSlotIsUnavailable_DoesNotPartiallyRegister()
        {
            int before = GameManager.Data.Count;
            int additions = 0;
            using IDisposable registrations = GameManager.Events.OnCharacterRegistered.Subscribe(_ => additions++);
            _deployment.ConfigureForTest(new[] { new ExpeditionSummonDeployment3D.SpeciesPrefab("scout", _scoutPrefab) },
                _positions, Physics.DefaultRaycastLayers);
            Assert.That(_deployment.TryDeployConfirmed(), Is.False);
            Assert.That(_deployment.ActiveCount, Is.Zero);
            Assert.That(GameManager.Data.Count, Is.EqualTo(before));
            Assert.That(additions, Is.Zero);

            Configure();
            BoxCollider wall = CreateBox("Blocked third slot", _positions[2].position + Vector3.up * 0.9f,
                new Vector3(1f, 2f, 1f));
            Assert.That(_deployment.TryDeployConfirmed(), Is.False);
            Assert.That(_deployment.ActiveCount, Is.Zero);
            Assert.That(GameManager.Data.Count, Is.EqualTo(before));
            Assert.That(additions, Is.Zero);
            Assert.That(_squad.ConfirmedCount, Is.EqualTo(3));

            wall.enabled = false;
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            Assert.That(additions, Is.EqualTo(3));
            Assert.That(_deployment.ActiveCount, Is.EqualTo(3));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Deployment_WhenAnIndividualReturnsOrDies_OlderHandlesCannotRemoveTheNewGeneration()
        {
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            _deployment.CopyActiveSummons(_summons);
            ActorRef old = _summons[0].Actor;
            ActorRef survivor = _summons[1].Actor;
            ActorRef fatality = _summons[2].Actor;
            CharacterActor3D reused = GetUnit(old);
            reused.gameObject.SetActive(false);
            reused.gameObject.SetActive(true);
            ActorRef current = reused.Actor;
            Assert.That(current.Hash, Is.EqualTo(old.Hash));
            Assert.That(current, Is.Not.EqualTo(old));
            Assert.That(_deployment.TryDismiss(old), Is.False);
            Assert.That(_deployment.ActiveCount, Is.EqualTo(3));

            Assert.That(_deployment.TryDismiss(current), Is.True);
            Assert.That(GameManager.Actors.IsCurrent(current), Is.False);
            GameManager.Data.GetResources(fatality.Hash).currentHp = 0;
            yield return null;
            yield return null;
            Assert.That(GameManager.Actors.IsCurrent(fatality), Is.False);
            Assert.That(GameManager.Actors.IsCurrent(survivor), Is.True);
            Assert.That(_deployment.ActiveCount, Is.EqualTo(1));
            Assert.That(_deployment.TryDeployConfirmed(), Is.False);
            Assert.That(_squad.ConfirmedCount, Is.EqualTo(3));
            Assert.That(GameManager.ExpeditionAid.IsUnlocked("scout"), Is.True);

            _deployment.DismissAll();
            Assert.That(_deployment.ActiveCount, Is.Zero);
            Assert.That(GameManager.Actors.IsCurrent(survivor), Is.False);
        }

#if UNITY_EDITOR
        private void ConfigureEngineerVisuals()
        {
            GameObject body = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/MyAsset/Data/GoblinEngineer3D/Body.prefab");
            Assert.That(body, Is.Not.Null);
            _deployment.ConfigureForTest(new[]
            {
                new ExpeditionSummonDeployment3D.SpeciesPrefab("scout", _scoutPrefab, body),
                new ExpeditionSummonDeployment3D.SpeciesPrefab("guard", _guardPrefab, body)
            }, _positions, Physics.DefaultRaycastLayers);
        }

        [UnityTest]
        public IEnumerator SummonVisual_WhenCasualtyIsRefilled_ReusesOnlyTheBodyAndKeepsSurvivor()
        {
            ConfigureEngineerVisuals();
            SetSerializedField(_deployment, "refillCasualties", true);
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 2) }));
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            ActorRef survivor = _summons[0].Actor;
            ActorRef casualty = _summons[1].Actor;
            CharacterActor3D fallen = GetUnit(casualty);
            MeshRenderer body = fallen.GetComponentInChildren<MeshRenderer>();
            Assert.IsNotNull(body);
            Assert.AreNotSame(body, GetUnit(survivor).GetComponentInChildren<MeshRenderer>());
            Assert.That(body.transform.localPosition, Is.EqualTo(new Vector3(0f, 0.81f, 0f)));
            int inventoryNotifications = 0;
            fallen.InventoryPickupFull += () => inventoryNotifications++;
            fallen.ReportInventoryPickupFull();
            fallen.gameObject.AddComponent<SphereCollider>().enabled = false;
            GameManager.Data.GetResources(survivor.Hash).currentHp = 1;
            GameManager.Data.GetResources(casualty.Hash).currentHp = 0;

            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            Assert.That(_summons, Has.Count.EqualTo(2));
            Assert.AreEqual(survivor, _summons[0].Actor);
            Assert.AreEqual(1, GameManager.Data.GetVitals(survivor.Hash).currentHp);
            ActorRef replacement = _summons[1].Actor;
            Assert.AreNotEqual(casualty, replacement);
            Assert.IsFalse(GameManager.Actors.IsCurrent(casualty));
            Assert.IsFalse(_deployment.TryDismiss(casualty));
            CharacterActor3D unit = GetUnit(replacement);
            Assert.AreNotSame(fallen, unit);
            Assert.AreSame(body, unit.GetComponentInChildren<MeshRenderer>());
            Assert.AreSame(body.transform, unit.VisualRoot);
            Assert.IsTrue(body.gameObject.activeInHierarchy);
            Assert.IsNull(unit.GetComponent<SphereCollider>());
            Assert.AreEqual(GameManager.Data.GetVitals(replacement.Hash).maxHp,
                GameManager.Data.GetVitals(replacement.Hash).currentHp);
            unit.ReportInventoryPickupFull();
            Assert.AreEqual(1, inventoryNotifications);
            yield return null;
            Assert.IsTrue(fallen == null);
        }

        [UnityTest]
        public IEnumerator SummonVisual_WhenAnInstanceHasExtraComponents_ReplacesItOnRedeployment()
        {
            ConfigureEngineerVisuals();
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            MeshRenderer modified = GetUnit(_summons[0].Actor).GetComponentInChildren<MeshRenderer>();
            modified.gameObject.AddComponent<BoxCollider>().enabled = false;
            _deployment.DismissAll();
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            MeshRenderer clean = GetUnit(_summons[0].Actor).GetComponentInChildren<MeshRenderer>();
            Assert.IsNotNull(clean);
            Assert.AreNotSame(modified, clean);
            Assert.IsNull(clean.GetComponent<BoxCollider>());
            yield return null;
            Assert.IsTrue(modified == null);
        }

        [UnityTest]
        public IEnumerator SummonVisual_WhenSpeciesShareATemplate_SeparatesTheirModelsAndReleasesBothOnExit()
        {
            ConfigureEngineerVisuals();
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            MeshRenderer parked = GetUnit(_summons[0].Actor).GetComponentInChildren<MeshRenderer>();
            _deployment.DismissAll();
            Assert.IsFalse(parked.gameObject.activeInHierarchy);
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("guard", 1) }));
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            MeshRenderer active = GetUnit(_summons[0].Actor).GetComponentInChildren<MeshRenderer>();
            Assert.AreNotSame(parked, active);
            Assert.IsTrue(active.gameObject.activeInHierarchy);

            _deployment.enabled = false;
            Assert.IsFalse(active.gameObject.activeInHierarchy);
            yield return null;
            Assert.IsTrue(parked == null);
            Assert.IsTrue(active == null);
        }
        [UnityTest]
        public IEnumerator SummonVisual_WhenParkedSpeciesExceedTheAvailableSlots_RetainsOneModelPerFreeSlot()
        {
            _positions = new[] { _positions[0] };
            ConfigureEngineerVisuals();
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            MeshRenderer scout = GetUnit(_summons[0].Actor).GetComponentInChildren<MeshRenderer>();
            _deployment.DismissAll();
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("guard", 1) }));
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            MeshRenderer guard = GetUnit(_summons[0].Actor).GetComponentInChildren<MeshRenderer>();
            _deployment.DismissAll();
            yield return null;
            Assert.AreEqual(1, (scout != null ? 1 : 0) + (guard != null ? 1 : 0));
        }
#endif

        [UnityTest]
        public IEnumerator SummonVisual_WhenSpeciesKeepsItsAuthoredHierarchy_ClonesTheWholePrefabEachTime()
        {
            GameObject authored = NewObject("Authored body", Vector3.zero);
            authored.transform.SetParent(_scoutPrefab.transform, false);
            authored.AddComponent<BoxCollider>().enabled = false;
            Assert.IsTrue(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }));
            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            Transform first = GetUnit(_summons[0].Actor).transform.Find("Authored body");
            Assert.IsNotNull(first);
            _deployment.DismissAll();

            Assert.IsTrue(_deployment.TryDeployConfirmed());
            _deployment.CopyActiveSummons(_summons);
            Transform next = GetUnit(_summons[0].Actor).transform.Find("Authored body");
            Assert.AreNotSame(first, next);
            Assert.IsNotNull(next.GetComponent<BoxCollider>());
            yield return null;
            Assert.IsTrue(first == null);
            Assert.IsTrue(authored != null);
        }

        [UnityTest]
        public IEnumerator Deployment_WhenCancelledDuringRegistration_RollsBackTheWholeGroupAndCanRetry()
        {
            int before = GameManager.Data.Count;
            using (GameManager.Events.OnCharacterRegistered.Subscribe(_ => _deployment.DismissAll()))
            {
                Assert.That(_deployment.TryDeployConfirmed(), Is.False);
            }
            Assert.That(GameManager.Data.Count, Is.EqualTo(before));
            Assert.That(_deployment.ActiveCount, Is.Zero);
            Assert.That(_squad.ConfirmedCount, Is.EqualTo(3));
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            Assert.That(_deployment.ActiveCount, Is.EqualTo(3));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Deployment_WhenReinforcementsShareSlots_RespectsOccupiedBodiesAndAttemptOwnership()
        {
            Transform extra = NewObject("Spawn 4", new Vector3(0f, 0.02f, 3.5f)).transform;
            _scoutPrefab.gameObject.layer = LayerMask.NameToLayer("Companion");
            _guardPrefab.gameObject.layer = LayerMask.NameToLayer("Companion");
            _deployment.ConfigureForTest(new[]
            {
                new ExpeditionSummonDeployment3D.SpeciesPrefab("scout", _scoutPrefab),
                new ExpeditionSummonDeployment3D.SpeciesPrefab("guard", _guardPrefab)
            }, new[] { _positions[0], _positions[1], _positions[2], extra }, 0);

            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            object attempt = new object();
            Assert.That(_deployment.TryDeployReinforcements(attempt, new[] { new ExpeditionSquad.Selection("guard", 1) }), Is.True);
            _deployment.CopyActiveSummons(_summons);
            Assert.That(_summons, Has.Count.EqualTo(4));
            ActorRef reinforcement = _summons[3].Actor;
            Assert.That(_summons[3].IsReinforcement, Is.True);
            Assert.That(GetUnit(reinforcement).transform.position, Is.EqualTo(extra.position));

            _deployment.DismissReinforcements(new object());
            Assert.That(_deployment.ActiveCount, Is.EqualTo(4));
            _deployment.DismissReinforcements(attempt);
            Assert.That(_deployment.ActiveCount, Is.EqualTo(3));
            Assert.That(GameManager.Actors.IsCurrent(reinforcement), Is.False);
            for (int i = 0; i < 3; i++)
            {
                Assert.That(GameManager.Actors.IsCurrent(_summons[i].Actor), Is.True);
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator NormalDeployment_WhenKnightWalks_FollowsAndHonorsMovementStatus()
        {
            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            CharacterActor3D knight = CreateCharacter("Knight", new Vector3(-2.5f, 0.04f, 2.4f), CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            Configure(leader: knight);
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            _deployment.CopyActiveSummons(_summons);
            ActorRef identity = _summons[0].Actor;
            CharacterActor3D scout = GetUnit(identity);

            for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.transform.position.z, Is.EqualTo(_positions[0].position.z).Within(0.05f));

            Assert.That(GameManager.StatusEffects.Apply(identity.Hash, new StatusEffectInfo
            {
                effect = StatusEffectId.Freeze, duration = 10f, maxStack = 1,
            }), Is.True);
            for (int i = 0; i < 36; i++)
            {
                knight.Motor.Simulate(Vector3.forward, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(scout.transform.position.z, Is.EqualTo(_positions[0].position.z).Within(0.05f));
            Assert.That(GameManager.StatusEffects.Remove(identity.Hash, StatusEffectId.Freeze), Is.True);

            for (int i = 0; i < 50; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.transform.position.z, Is.GreaterThan(_positions[0].position.z + 2f));
            Assert.That(knight.transform.position.z - scout.transform.position.z, Is.InRange(2.05f, 2.22f));
            Assert.That(scout.Motor.IsGrounded, Is.True);
            Assert.That(scout.Actor, Is.EqualTo(identity));
        }

        [UnityTest]
        public IEnumerator NormalDeployment_WithAuthoredDetour_WalksAroundWallAndCatchesKnight()
            => FollowAroundWall(blockDetour: false);

        [UnityTest]
        public IEnumerator NormalDeployment_WhenDetourIsBlocked_WaitsUntilDirectPathOpens()
            => FollowAroundWall(blockDetour: true);

        [UnityTest]
        public IEnumerator NormalDeployment_WithLeaderBeyondPlannerRange_StillFollowsAcrossOpenFloor()
            => FollowDistantLeader(hasGap: false);

        [UnityTest]
        public IEnumerator NormalDeployment_WithLeaderBeyondPlannerRange_StopsBeforeGap()
            => FollowDistantLeader(hasGap: true);

        private IEnumerator FollowDistantLeader(bool hasGap)
        {
            Vector3 spawn = _positions[0].position;
            int groundLayer = LayerMask.NameToLayer("Ground");
            _floor.gameObject.layer = groundLayer;
            if (hasGap)
            {
                _floor.transform.position = new Vector3(0f, -0.25f, -1.5f);
                _floor.size = new Vector3(14f, 0.5f, 8f);
                CreateBox("Far bank", new Vector3(0f, -0.25f, 18f), new Vector3(14f, 0.5f, 10f))
                    .gameObject.layer = groundLayer;
            }
            else { _floor.size = new Vector3(14f, 0.5f, 46f); }

            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            CharacterActor3D knight = CreateCharacter("Distant knight", new Vector3(spawn.x, 0.04f, 20f), CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            Configure(leader: knight);
            LayerMask ground = 1 << groundLayer;
            SetSerializedField(_deployment, "followGroundLayers", ground);
            SetSerializedField(_deployment, "followObstructionLayers", ground);
            SetSerializedField(_deployment, "followWaypoints", new[]
            {
                NewObject("Irrelevant rear waypoint", new Vector3(0f, 0f, -1f)).transform,
            });
            Physics.SyncTransforms();
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            _deployment.CopyActiveSummons(_summons);
            ActorRef identity = _summons[0].Actor;
            CharacterActor3D scout = GetUnit(identity);

            for (int step = 0; step < 10; step++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.FeetPosition.z, Is.GreaterThan(spawn.z + 0.25f));
            Assert.That(knight.Motor.FeetPosition.z - scout.Motor.FeetPosition.z, Is.GreaterThan(16f));

            int stepLimit = hasGap ? 40 : 230;
            for (int step = 0; step < stepLimit && knight.Motor.FeetPosition.z - scout.Motor.FeetPosition.z > 2.22f; step++)
            {
                yield return new WaitForFixedUpdate();
            }

            Vector3 feet = scout.Motor.FeetPosition;
            if (hasGap) { Assert.That(feet.z, Is.LessThan(2.1f)); }
            else { Assert.That(knight.Motor.FeetPosition.z - feet.z, Is.InRange(2.05f, 2.22f)); }
            Assert.That(feet.x, Is.EqualTo(spawn.x).Within(0.05f));
            Assert.That(scout.Motor.IsGrounded, Is.True);
            Assert.That(scout.Actor, Is.EqualTo(identity));
        }

        private IEnumerator FollowAroundWall(bool blockDetour)
        {
            const float wallZ = 3.6f;
            float startX = _positions[0].position.x;
            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            CharacterActor3D knight = CreateCharacter("Knight", new Vector3(startX, 0.04f, 6f), CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            Configure(leader: knight);

            int groundLayer = LayerMask.NameToLayer("Ground");
            _floor.gameObject.layer = groundLayer;
            BoxCollider wall = CreateBox("Wall across direct follow path", new Vector3(startX, 1.2f, wallZ),
                new Vector3(3f, 2.4f, 0.4f));
            wall.gameObject.layer = groundLayer;
            if (blockDetour)
            {
                BoxCollider gate = CreateBox("Gate across detour", new Vector3(0f, 1.2f, wallZ), new Vector3(2f, 2.4f, 0.4f));
                gate.gameObject.layer = groundLayer;
            }
            SetSerializedField(_deployment, "followGroundLayers", (LayerMask)(1 << groundLayer));
            SetSerializedField(_deployment, "followObstructionLayers", (LayerMask)(1 << groundLayer));
            SetSerializedField(_deployment, "followWaypoints", new[]
            {
                NewObject("Before wall", new Vector3(0f, 0f, 2.3f)).transform,
                NewObject("After wall", new Vector3(0f, 0f, 4.9f)).transform,
            });
            Physics.SyncTransforms();
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            _deployment.CopyActiveSummons(_summons);
            ActorRef identity = _summons[0].Actor;
            CharacterActor3D scout = GetUnit(identity);

            if (blockDetour)
            {
                for (int step = 0; step < 25; step++) { yield return new WaitForFixedUpdate(); }
                Assert.That(scout.Motor.FeetPosition.z, Is.EqualTo(_positions[0].position.z).Within(0.05f));
                Assert.That(scout.Motor.IsGrounded, Is.True);
                wall.enabled = false;
            }

            bool crossedWallLine = false;
            for (int step = 0; step < 125; step++)
            {
                Vector3 before = scout.Motor.FeetPosition;
                yield return new WaitForFixedUpdate();
                Vector3 feet = scout.Motor.FeetPosition;
                Assert.That(Vector3.Distance(before, feet), Is.LessThan(0.16f));
                if (!crossedWallLine && feet.z > wallZ)
                {
                    crossedWallLine = true;
                    if (blockDetour) { Assert.That(feet.x, Is.EqualTo(startX).Within(0.1f)); }
                    else { Assert.That(feet.x, Is.GreaterThan(-0.65f)); }
                }
                if (crossedWallLine && Vector3.Distance(feet, knight.Motor.FeetPosition) <= 2.22f) { break; }
            }

            Assert.That(crossedWallLine, Is.True, $"Scout feet {scout.Motor.FeetPosition}.");
            Assert.That(Vector3.Distance(scout.Motor.FeetPosition, knight.Motor.FeetPosition), Is.InRange(2.05f, 2.22f));
            Assert.That(scout.Motor.IsGrounded, Is.True);
            Assert.That(scout.Actor, Is.EqualTo(identity));
        }

        [UnityTest]
        public IEnumerator NormalDeployment_WhenLeaderIsLost_StopsFollowingAndStillFalls()
        {
            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            CharacterActor3D knight = CreateCharacter("Knight", new Vector3(-2.5f, 0.04f, 5f), CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            ActorRef originalLeader = knight.Actor;
            Configure(leader: knight);
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            _deployment.CopyActiveSummons(_summons);
            ActorRef identity = _summons[0].Actor;
            CharacterActor3D scout = GetUnit(identity);

            for (int i = 0; i < 6; i++) { yield return new WaitForFixedUpdate(); }
            float stoppedZ = scout.Motor.FeetPosition.z;
            Assert.That(stoppedZ, Is.GreaterThan(_positions[0].position.z + 0.2f));

            knight.gameObject.SetActive(false);
            for (int i = 0; i < 6; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.FeetPosition.z, Is.EqualTo(stoppedZ).Within(0.01f));

            knight.gameObject.SetActive(true);
            Assert.That(knight.Actor, Is.Not.EqualTo(originalLeader));
            for (int i = 0; i < 6; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.FeetPosition.z, Is.GreaterThan(stoppedZ + 0.2f));

            Object.Destroy(knight.gameObject);
            yield return null;
            Assert.That(knight == null, Is.True);
            scout.Body.Move(Vector3.up * 1.5f);
            Vector3 raised = scout.Motor.FeetPosition;
            for (int i = 0; i < 12; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.Motor.FeetPosition.y, Is.LessThan(raised.y - 0.2f));
            Assert.That(scout.Motor.FeetPosition.z, Is.EqualTo(raised.z).Within(0.01f));
            Assert.That(scout.Actor, Is.EqualTo(identity));
        }

        [UnityTest]
        public IEnumerator NormalDeployment_WhenFollowDistanceIsInvalid_WarnsOnceAndResumesAfterCorrection()
        {
            const string warning = "[ExpeditionSummonDeployment3D] 追従距離には0.1以上の有限値を設定してください。";
            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            CharacterActor3D knight = CreateCharacter("Knight", new Vector3(-2.5f, 0.04f, 5f), CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            Configure(leader: knight);
            SetSerializedField(_deployment, "followDistance", 0f);
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            _deployment.CopyActiveSummons(_summons);
            ActorRef identity = _summons[0].Actor;
            CharacterActor3D scout = GetUnit(identity);
            float spawnZ = scout.transform.position.z;

            int warnings = 0;
            void CountWarning(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && message == warning) { warnings++; }
            }

            Application.logMessageReceived += CountWarning;
            try
            {
                LogAssert.Expect(LogType.Warning, warning);
                for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }
                SetSerializedField(_deployment, "followDistance", float.NaN);
                for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }

                Assert.That(warnings, Is.EqualTo(1));
                Assert.That(scout.transform.position.z, Is.EqualTo(spawnZ).Within(0.05f));

                SetSerializedField(_deployment, "followDistance", 2.2f);
                for (int i = 0; i < 18; i++) { yield return new WaitForFixedUpdate(); }
                Assert.That(scout.transform.position.z, Is.GreaterThan(spawnZ + 0.5f));
                Assert.That(scout.Actor, Is.EqualTo(identity));
            }
            finally { Application.logMessageReceived -= CountWarning; }
        }

        [UnityTest]
        public IEnumerator NormalDeployment_WhenEncounterStopsDriving_ResumesOnlyNormalFollow()
        {
            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            CharacterActor3D knight = CreateCharacter("Knight", new Vector3(-2.5f, 0.04f, 5f), CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            EncounterCombat3D encounter = NewObject("Encounter", Vector3.zero).AddComponent<EncounterCombat3D>();
            _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            _guardPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            Configure(encounter, knight);
            Assert.That(_deployment.TryDeployConfirmed(), Is.True);
            object attempt = new object();
            Assert.That(_deployment.TryDeployReinforcements(attempt, new[] { new ExpeditionSquad.Selection("guard", 1) }), Is.True);
            _deployment.CopyActiveSummons(_summons);
            CharacterActor3D scout = GetUnit(_summons[0].Actor);
            CharacterActor3D reinforcement = GetUnit(_summons[1].Actor);
            float reinforcementStart = reinforcement.transform.position.z;

            for (int i = 0; i < 20; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.transform.position.z, Is.EqualTo(_positions[0].position.z).Within(0.05f));

            encounter.enabled = false;
            for (int i = 0; i < 30; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(scout.transform.position.z, Is.GreaterThan(_positions[0].position.z + 1f));
            Assert.That(reinforcement.transform.position.z, Is.EqualTo(reinforcementStart).Within(0.05f));
            _deployment.DismissReinforcements(attempt);
            Assert.That(reinforcement.Actor.IsValid, Is.False);
            Assert.That(scout.Actor, Is.EqualTo(_summons[0].Actor));
        }

        [UnityTest]
        public IEnumerator NormalDeployment_WhenEncounterStartsBetweenDrivers_ConsumesExactlyOneFixedStep()
            => CheckEncounterTransitionSteps(start: true);

        [UnityTest]
        public IEnumerator NormalDeployment_WhenEncounterStopsBetweenDrivers_ConsumesExactlyOneFixedStep()
            => CheckEncounterTransitionSteps(start: false);

        [UnityTest]
        public IEnumerator NormalDeployment_WithWaypoints_WhenEncounterStartsBetweenDrivers_ConsumesExactlyOneFixedStep()
            => CheckEncounterTransitionSteps(start: true, withWaypoints: true);

        private IEnumerator CheckEncounterTransitionSteps(bool start, bool withWaypoints = false)
        {
            const float moveSpeed = 3f;
            Vector3 spawn = _positions[0].position;
            Assert.That(_squad.TryConfirm(new[] { new ExpeditionSquad.Selection("scout", 1) }), Is.True);
            CharacterActor3D knight = CreateCharacter("Knight", spawn + Vector3.forward * 4f, CharacterFeature.Player);
            knight.gameObject.SetActive(true);
            EncounterSession3D session = NewObject("Group objective", Vector3.zero).AddComponent<EncounterSession3D>();
            ChallengeDefinition challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _assets.Add(challenge);
            challenge.SetForTest("handoff", "Group objective", ChallengeType.TimeAttack);
            session.ConfigureForTest(knight, challenge, EncounterTraits.GroupBattle);

            EncounterCombat3D encounter = NewObject("Group combat", Vector3.zero).AddComponent<EncounterCombat3D>();
            SetSerializedField(encounter, "knight", knight);
            SetSerializedField(encounter, "objective", session);
            EncounterCombatant3D combatant = _scoutPrefab.gameObject.AddComponent<EncounterCombatant3D>();
            SetSerializedField(combatant, "home", NewObject("Combat destination", spawn + Vector3.right * 4f).transform);
            SetSerializedField(_scoutPrefab.GetComponent<CharacterMotor3D>(), "moveSpeed", moveSpeed);
            Configure(encounter, knight);
            if (withWaypoints)
            {
                int groundLayer = LayerMask.NameToLayer("Ground");
                _floor.gameObject.layer = groundLayer;
                SetSerializedField(_deployment, "followGroundLayers", (LayerMask)(1 << groundLayer));
                SetSerializedField(_deployment, "followObstructionLayers", (LayerMask)(1 << groundLayer));
                SetSerializedField(_deployment, "followWaypoints",
                    new[] { NewObject("Follow waypoint", spawn + Vector3.forward * 1.4f).transform });
            }

            for (int ordering = 0; ordering < 2; ordering++)
            {
                // この固定更新の通常コールバックを終えてから、まだ未駆動の個体を同じ時刻に登録する。
                yield return new WaitForFixedUpdate();
                if (!start) { Assert.That(session.TryStartEncounter(), Is.True); }
                Assert.That(_deployment.TryDeployConfirmed(), Is.True);
                _deployment.CopyActiveSummons(_summons);
                CharacterActor3D scout = GetUnit(_summons[0].Actor);
                if (withWaypoints)
                {
                    for (int settle = 0; settle < 12 && !scout.Motor.IsGrounded; settle++)
                    {
                        scout.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                    }
                    Assert.That(scout.Motor.IsGrounded, Is.True);
                }
                Vector3 before = scout.transform.position;
                bool encounterFirst = ordering == 0;
                MonoBehaviour first = encounterFirst ? encounter : _deployment;
                MonoBehaviour second = encounterFirst ? _deployment : encounter;

                // 探索は+Z、集団戦は+Xへ進む。実際の移動量で0回・1回・2回を区別する。
                InvokeFixedStep(first);
                if (start) { Assert.That(session.TryStartEncounter(), Is.True); }
                else { session.AbortEncounter(); }
                Assert.That(session.IsRunning, Is.EqualTo(start));
                InvokeFixedStep(second);

                Vector3 actual = scout.transform.position - before;
                Vector3 direction = encounterFirst && !start ? Vector3.right : Vector3.forward;
                float expectedDistance = moveSpeed * Time.fixedDeltaTime;
                Assert.That(actual.x, Is.EqualTo(direction.x * expectedDistance).Within(0.005f),
                    $"start={start}, encounterFirst={encounterFirst} (X)");
                Assert.That(actual.z, Is.EqualTo(direction.z * expectedDistance).Within(0.005f),
                    $"start={start}, encounterFirst={encounterFirst} (Z)");

                session.AbortEncounter();
                _deployment.DismissAll();
            }
        }

        private static void InvokeFixedStep(MonoBehaviour controller)
        {
            MethodInfo fixedUpdate = controller.GetType().GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(fixedUpdate, Is.Not.Null);
            fixedUpdate.Invoke(controller, null);
        }

        private CharacterActor3D CreateCharacter(string name, Vector3 position, CharacterFeature feature, CharacterBelong side = CharacterBelong.Ally)
        {
            GameObject gameObject = NewObject(name, position);
            gameObject.SetActive(false);
            CharacterController body = gameObject.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.radius = 0.32f;
            body.center = Vector3.up * 0.9f;
            body.skinWidth = 0.04f;
            CharacterActor3D actor = gameObject.AddComponent<CharacterActor3D>();
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(side, feature);
            _assets.Add(info);
            actor.SetCharacterInfoForTest(info);
            return actor;
        }

        private GameObject NewObject(string name, Vector3 position)
        {
            GameObject gameObject = new GameObject(name);
            SceneManager.MoveGameObjectToScene(gameObject, _room);
            gameObject.transform.position = position;
            return gameObject;
        }

        private BoxCollider CreateBox(string name, Vector3 position, Vector3 size)
        {
            GameObject gameObject = NewObject(name, position);
            BoxCollider box = gameObject.AddComponent<BoxCollider>();
            box.size = size;
            return box;
        }

        private static CharacterActor3D GetUnit(ActorRef actor)
        {
            Assert.That(GameManager.Actors.IsCurrent(actor), Is.True);
            CharacterActor3D unit = GameManager.Data.GetManaged(actor.Hash) as CharacterActor3D;
            Assert.That(unit, Is.Not.Null);
            return unit;
        }

        private void Configure(EncounterCombat3D encounter = null, CharacterActor3D leader = null)
            => _deployment.ConfigureForTest(new[]
            {
                new ExpeditionSummonDeployment3D.SpeciesPrefab("scout", _scoutPrefab),
                new ExpeditionSummonDeployment3D.SpeciesPrefab("guard", _guardPrefab)
            }, _positions, Physics.DefaultRaycastLayers, encounter, leader);

        private static void Unlock(string species)
        {
            ExpeditionAidUnlocks.Completion[] events = { new ExpeditionAidUnlocks.Completion(species, species) };
            Assert.That(GameManager.ExpeditionAid.TryComplete(species, events), Is.True);
        }

        private static void SetSerializedField(Object instance, string fieldName, object value)
        {
            FieldInfo field = instance.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            field.SetValue(instance, value);
        }
    }
}
