#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator SentinelCrossbow_FiveShotsBeforeEntry_AreBlockedUntilBattleStarts()
            => CheckSentinelCrossbow(shotsBeforeEntry: 5);

        [UnityTest]
        public IEnumerator SentinelCrossbow_LethalFirstShotBeforeEntry_IsBlockedUntilBattleStarts()
            => CheckSentinelCrossbow(shotsBeforeEntry: 1, lethalFirstShot: true);

        [UnityTest]
        public IEnumerator SentinelCrossbow_NormalEntry_CompletesAndRewardsOnce()
            => CheckSentinelCrossbow(shotsBeforeEntry: 0);

        private IEnumerator CheckSentinelCrossbow(int shotsBeforeEntry, bool lethalFirstShot = false)
        {
            const string defeated = "expedition.mock.sentinel.defeated";
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sentinel = Find<CharacterActor3D>("[PLACEHOLDER] Cave Sentinel");
            BossEncounter3D encounter = Find<BossEncounter3D>("Cave Sentinel encounter");
            BoxCollider gate = Find<BoxCollider>("Sentinel arena north wall");
            Collider arena = Find<Collider>("Sentinel arena floor");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            // シスターの攻撃を混ぜず、配置済みの弩だけで撃破する。
            Find<CompanionController3D>("[PLACEHOLDER] Expedition sister").enabled = false;
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.IsTrue(loadout.TryEquipWeapon(4202));
            AttackInfo crossbow = loadout.ResolveWeaponAttack();
            Assert.AreEqual(AttackShape3D.Projectile, crossbow.attack3D.shape);

            yield return WalkForward(knight, 1f);
            yield return WaitForArea(GameManager.LevelStreaming, k_PassageA);
            yield return WalkForward(knight, 5.8f);
            yield return WaitForArea(GameManager.LevelStreaming, k_PassageB);
            yield return WalkForward(knight, 9.7f);
            ExpeditionSavePoint3D.PlaceKnight(knight, new Vector3(0f, .04f, 10.97f), Quaternion.identity);
            for (int i = 0; i < 10 && !knight.Motor.IsGrounded; i++)
            {
                knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.AreEqual(k_PassageB, knight.Motor.Ground.Surface.gameObject.scene.path);
            Assert.AreEqual(ChallengeState.Ready, encounter.Result.state);
            Assert.AreEqual(90, Health());
            if (lethalFirstShot) { GameManager.Data.GetResources(sentinel.Actor.Hash).currentHp = 1; }

            int starts = 0;
            List<ChallengeState> endings = new();
            List<int> rewards = new();
            encounter.Started += () => starts++;
            encounter.Ended += endings.Add;
            using System.IDisposable rewardListener = GameManager.Events.OnExpGained.Subscribe(reward =>
            {
                if (reward.characterHash == knight.Actor.Hash) { rewards.Add(reward.amount); }
            });
            AssertLocked();

            for (int i = 0; i < shotsBeforeEntry; i++)
            {
                int before = Health();
                yield return Shoot();
                Assert.AreEqual(before, Health(), $"開戦前の弩の{i + 1}発目で番人のHPが減った");
                Assert.AreEqual(ChallengeState.Ready, encounter.Result.state);
                Assert.Zero(starts);
                AssertLocked();
            }

            yield return WalkForward(knight, 14.03f);
            yield return new WaitForFixedUpdate();
            Assert.AreSame(arena, knight.Motor.Ground.Surface);
            Assert.IsTrue(encounter.IsRunning, "入場後に番人戦が開始されなかった");
            for (int i = 0; i < 10 && sentinel.IsAlive; i++)
            {
                // 番人が放った弾は、撃ち手をひるませても残る。着弾と騎士のひるみが終わってから狙う。
                int waited = 0;
                while (GameManager.Projectiles3D.CountNearbyHostileProjectiles(knight,
                           AIObservationContext.NearbyHostileProjectileRadius) > 0
                       || GameManager.Actions.Execution.IsGameplayActive(knight.Actor.Hash))
                {
                    Assert.Less(waited++, 180, "番人の反撃後に弩を撃てる状態へ戻らなかった");
                    yield return new WaitForFixedUpdate();
                }
                int before = Health();
                yield return Shoot();
                Assert.Less(Health(), before, "入場後の弩が番人に命中しなかった");
            }

            yield return null;
            Assert.IsFalse(sentinel.IsAlive);
            Assert.AreEqual(ChallengeState.Completed, encounter.Result.state);
            Assert.AreEqual(1, starts);
            CollectionAssert.AreEqual(new[] { ChallengeState.Completed }, endings);
            CollectionAssert.AreEqual(new[] { 150 }, rewards);
            Assert.AreEqual(150, knight.GetComponent<PlayerProgression3D>().CurrentExp);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(k_Mock, defeated));
            Assert.IsFalse(gate.gameObject.activeInHierarchy);
            Assert.IsTrue(GameManager.NextPlaythrough.CanBeginNext);

            yield return WalkNear(knight, sentinel.Motor.FeetPosition + Vector3.back);
            int potions = GameManager.Inventory.GetConsumableCount(4101);
            // Find はシーンに同名のオブジェクトが複数あっても失敗する。
            NpcInteraction3D loot = Find<NpcInteraction3D>("[PLACEHOLDER] Dropped item");
            Assert.IsTrue(loot.TryInteract(knight));
            Assert.IsFalse(loot.TryInteract(knight));
            Assert.AreEqual(potions + 1, GameManager.Inventory.GetConsumableCount(4101));

            int Health() => sentinel.IsAlive ? GameManager.Data.GetResources(sentinel.Actor.Hash).currentHp : 0;

            void AssertLocked()
            {
                Assert.IsEmpty(endings);
                Assert.IsEmpty(rewards);
                Assert.IsFalse(GameManager.Flags.GetLocalFlag(k_Mock, defeated));
                Assert.IsTrue(gate.gameObject.activeInHierarchy && gate.enabled);
                Assert.IsFalse(GameManager.NextPlaythrough.CanBeginNext);
            }

            IEnumerator Shoot()
            {
                Assert.IsTrue(GameManager.Actions.Execute3D(knight, crossbow, out long instance));
                bool fired = false;
                for (int step = 0; step < 180; step++)
                {
                    yield return new WaitForFixedUpdate();
                    bool inFlight = GameManager.Projectiles3D.HasShotForAction(instance);
                    fired |= inFlight;
                    if (inFlight || GameManager.Actions.Execution.TryGetInstance(instance, out _)) { continue; }
                    Assert.IsTrue(fired, "弩の矢が発射されなかった");
                    yield break;
                }
                Assert.Fail("弩の動作または飛翔が終了しなかった");
            }
        }
    }
}
#endif
