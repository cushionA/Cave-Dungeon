#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        private static readonly int[] s_BurstReaches = { 4, 12, 20 };

        [UnityTest]
        public IEnumerator SentinelBurst_StationaryKnightAcrossSeam_ApproachesOntoGalleries(
            [ValueSource(nameof(s_BurstReaches))] int reach) => VerifyBurstAtCourtEntrance(reach, true);

        [UnityTest]
        public IEnumerator SentinelBurst_StationaryKnightOnCourt_HitsWithoutCrossingSeam(
            [ValueSource(nameof(s_BurstReaches))] int reach) => VerifyBurstAtCourtEntrance(reach, false);

        private IEnumerator VerifyBurstAtCourtEntrance(int reach, bool retreat)
        {
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            yield return LoadReach(reach);
            string path = Reach(reach);
            BossEncounter3D encounter = All<BossEncounter3D>(SceneManager.GetSceneByPath(path)).Single();
            float seam = (reach - 1) * k_Length + 380f;
            PlaceAt(seam + .65f);
            for (int tick = 0; tick < 60 && !encounter.IsRunning; tick++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.AreSame(_knight, encounter.ActiveKnight);
            Assert.AreEqual("Court", _knight.Motor.Ground.Surface.name);
            CharacterActor3D boss = encounter.ActiveBoss;
            Assert.AreEqual(AttackShape3D.GroundArea, boss.GetComponent<EncounterCombatant3D>().Attack.attack3D.shape);
            if (retreat) { yield return WalkTo(seam - .5f, path); }
            Collider floor = _knight.Motor.Ground.Surface;
            Assert.AreEqual(retreat ? "Galleries" : "Court", floor.name);

            int strikes = 0;
            using var actions = GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (change.kind == ActionSignalKind.Started && change.execution.ownerRef == boss.Actor)
                {
                    strikes++;
                }
            });
            bool hit = false;
            using var damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                if (change.result.attackerRef == boss.Actor && change.result.defenderRef == _knight.Actor
                    && change.result.hpLost > 0) { hit = true; }
            });
            for (int tick = 0; tick < 750 && !hit && strikes < 6; tick++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(hit, $"第{reach}区画で番人が{strikes}回行動。番人 {boss.Motor.FeetPosition}、騎士 {_knight.Motor.FeetPosition}");
            Assert.AreSame(floor, boss.Motor.Ground.Surface);
            Assert.AreSame(floor, _knight.Motor.Ground.Surface);
        }

        [UnityTest]
        public IEnumerator SentinelBurst_ApproachesStationaryKnightOutsideRadius() => VerifyBurst(4, 1.25f);

        [UnityTest]
        public IEnumerator SentinelBurst_HitsStationaryKnightAtRadius() => VerifyBurst(12, 1.15f);

        [UnityTest]
        public IEnumerator SentinelBurst_HitsStationaryKnightInsideRadius() => VerifyBurst(20, 1.05f);

        private IEnumerator VerifyBurst(int reach, float distance)
        {
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            yield return LoadReach(reach);
            BossEncounter3D encounter = All<BossEncounter3D>(SceneManager.GetSceneByPath(Reach(reach))).Single();
            PlaceAt((reach - 1) * k_Length + 410.5f);
            for (int step = 0; step < 60 && !encounter.IsRunning; step++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(encounter.IsRunning);
            CharacterActor3D boss = encounter.ActiveBoss;
            EncounterCombatant3D leader = boss.GetComponent<EncounterCombatant3D>();
            float radius = leader.Attack.attack3D.radius;
            Assert.AreEqual(1.15f, radius);
            Vector3 start = boss.Motor.FeetPosition;
            PlaceAt(start.z - distance, start.x);
            int hp = GameManager.Data.GetVitals(_knight.Actor.Hash).currentHp;
            for (int step = 0; step < 200 && GameManager.Data.GetVitals(_knight.Actor.Hash).currentHp == hp; step++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.Less(GameManager.Data.GetVitals(_knight.Actor.Hash).currentHp, hp);
            if (distance > radius) { Assert.Less(boss.Motor.FeetPosition.z, start.z); }
            Assert.AreEqual(radius, leader.AttackRange);
        }

        [UnityTest]
        public IEnumerator FourthReach_KnightSwordHitsStreamedBoss_SecondPhaseCallsOneGuard()
        {
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            yield return LoadReach(4);
            Scene court = SceneManager.GetSceneByPath(Reach(4));
            BossEncounter3D encounter = All<BossEncounter3D>(court).Single();
            PlaceAt(3 * k_Length + 410.5f);
            for (int step = 0; step < 60 && !encounter.IsRunning; step++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.AreSame(_knight, encounter.ActiveKnight);
            Assert.AreEqual(0, encounter.CurrentPhase);
            CharacterActor3D boss = encounter.ActiveBoss;
            Assert.AreEqual(court, boss.gameObject.scene);
            Assert.AreEqual(_entrance, _knight.gameObject.scene);
            CharacterActor3D guard = encounter.GetComponentsInChildren<CharacterActor3D>(true).Single(actor => actor != boss);
            Assert.IsFalse(guard.gameObject.activeInHierarchy);

            // 閾値直前から、実際の剣の判定で半分を割らせる。
            int before = GameManager.Data.GetVitalLimits(boss.ObjectHash).maxHp / 2 + 1;
            GameManager.Data.GetResources(boss.ObjectHash).currentHp = before;
            using SerializedObject input = new SerializedObject(_knight.GetComponent<PlayerCharacterInput3D>());
            AttackInfo sword = (AttackInfo)input.FindProperty("attack3D").objectReferenceValue;
            Assert.AreEqual(AttackShape3D.Melee, sword.attack3D.shape);
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, sword, out _));
            yield return new WaitUntil(() => guard.gameObject.activeInHierarchy,
                System.TimeSpan.FromSeconds(5), () => Assert.Fail("剣が番人に命中しても増援が現れませんでした。"));

            Assert.That(GameManager.Data.GetResources(boss.ObjectHash).currentHp, Is.InRange(1, before - 1));
            Assert.IsTrue(encounter.IsRunning);
            Assert.AreEqual(1, encounter.CurrentPhase);
            Assert.IsTrue(guard.IsAlive);
            Assert.IsTrue(encounter.GetComponent<EncounterCombat3D>().Drives(guard));
            Assert.IsTrue(IsClosed(court, "Warden seal"));

            // 増援を呼ぶ第2形態では、番人自身が射撃に切り替える。
            var leader = boss.GetComponent<EncounterCombatant3D>();
            Assert.AreEqual(AttackShape3D.Projectile, leader.Attack.attack3D.shape);
            Assert.Greater(leader.AttackRange, 1.15f);
        }
    }
}
#endif
