using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class EncounterCombat3DPlayTests
    {
        private enum RangedCover { Clear, WalkableSides, NarrowFloor, FixedStation }

        [UnityTest]
        public IEnumerator RangedMob_WhenItsShotHitsAWall_ChangesPositionBeforeHittingTheTarget()
            => CheckRangedMobAgainstCover(RangedCover.WalkableSides);

        [UnityTest]
        public IEnumerator RangedMob_WhenItsShotHasAClearPath_HitsFromItsOriginalPosition()
            => CheckRangedMobAgainstCover(RangedCover.Clear);

        [UnityTest]
        public IEnumerator RangedMob_WhenCoverHasNoWalkableSide_KeepsItsOriginalAttackBehavior()
            => CheckRangedMobAgainstCover(RangedCover.NarrowFloor);

        [UnityTest]
        public IEnumerator RangedMob_WhenAssignedToAFixedStation_AttacksWithoutLeavingItsPost()
            => CheckRangedMobAgainstCover(RangedCover.FixedStation);

        private IEnumerator CheckRangedMobAgainstCover(RangedCover cover)
        {
            bool hasWall = cover != RangedCover.Clear;
            bool expectsHit = cover is RangedCover.Clear or RangedCover.WalkableSides;
            float floorWidth = cover == RangedCover.NarrowFloor ? 0.9f : 12f;
            Surface("Floor", Vector3.down * 0.25f, new Vector3(floorWidth, 0.5f, 12f), Quaternion.identity);
            if (hasWall)
            {
                Surface("Shot obstruction", new Vector3(0f, 0.8f, 1.6f), new Vector3(1.2f, 1.6f, 0.2f), Quaternion.identity);
            }

            CharacterActor3D shooter = Actor("Ranged mob", Vector3.up * 0.04f, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 3.2f), CharacterBelong.Ally, CharacterFeature.Player);
            shooter.gameObject.layer = LayerMask.NameToLayer("Enemy");
            knight.gameObject.layer = LayerMask.NameToLayer("Player");
            EncounterCombat3D battle = new GameObject("Ranged attack encounter").AddComponent<EncounterCombat3D>();
            Set(battle, "knight", knight);
            LayerMask ground = LayerMask.GetMask("Ground");
            Set(battle, "obstructionLayers", ground);
            Set(battle, "approachGroundLayers", ground);
            Transform station = null;
            if (cover == RangedCover.FixedStation)
            {
                station = At("Fixed firing post", Vector3.zero);
                Set(battle, "enemyFrontStation", station);
            }

            AttackInfo shot = CreateMeleeAttack();
            shot.attack3D.shape = AttackShape3D.Projectile;
            shot.attack3D.localCenter = new Vector3(0f, 0.8f, 0.15f);
            shot.attack3D.projectileRadius = 0.08f;
            shot.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Straight, speed = 10f, lifetime = 2f,
            };
            EncounterCombatant3D member = Member(shooter, 0);
            Set(member, "attack", shot);
            Set(member, "attackRange", 6f);
            Assert.IsTrue(battle.Register(member));
            Assert.IsTrue(battle.ReportContact(shooter, knight));

            Vector3 initialFeet = shooter.Motor.FeetPosition;
            int targetHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            int shotsStarted = 0;
            Vector3 firstAttackFeet = default;
            Vector3 secondAttackFeet = default;
            using System.IDisposable started = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                if (notice.kind != ActionSignalKind.Started || notice.execution.ownerRef != shooter.Actor
                    || notice.execution.targetRef != knight.Actor) { return; }
                shotsStarted++;
                if (shotsStarted == 1) { firstAttackFeet = shooter.Motor.FeetPosition; }
                if (shotsStarted == 2) { secondAttackFeet = shooter.Motor.FeetPosition; }
            });

            bool firstShotWasInFlight = false;
            bool firstShotRetired = false;
            float deadline = Time.fixedTime + 4f;
            while (Time.fixedTime < deadline)
            {
                yield return new WaitForFixedUpdate();
                if (!firstShotRetired && shotsStarted == 1 && GameManager.Projectiles3D.ActiveCount > 0)
                {
                    firstShotWasInFlight = true;
                    Assert.That(shooter.Motor.FeetPosition.x, Is.EqualTo(initialFeet.x).Within(0.05f));
                }
                else if (!firstShotRetired && firstShotWasInFlight && GameManager.Projectiles3D.ActiveCount == 0)
                {
                    firstShotRetired = true;
                    if (hasWall) { Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, Is.EqualTo(targetHp)); }
                }
                if (expectsHit && GameManager.Data.GetVitals(knight.Actor.Hash).currentHp < targetHp
                    || !expectsHit && shotsStarted >= 3) { break; }
            }

            Assert.IsTrue(firstShotWasInFlight);
            Assert.That(firstAttackFeet.x, Is.EqualTo(initialFeet.x).Within(0.05f));
            if (cover == RangedCover.WalkableSides)
            {
                Assert.IsTrue(firstShotRetired);
                Assert.That(shotsStarted, Is.EqualTo(2), "The shot after the obstruction should reach the target.");
                Assert.That(Mathf.Abs(secondAttackFeet.x - initialFeet.x), Is.GreaterThan(1f));
            }
            else if (cover == RangedCover.Clear)
            {
                Assert.That(shotsStarted, Is.EqualTo(1));
                Assert.That(shooter.Motor.FeetPosition.x, Is.EqualTo(initialFeet.x).Within(0.05f));
            }
            else
            {
                Assert.IsTrue(firstShotRetired);
                Assert.That(shotsStarted, Is.GreaterThanOrEqualTo(3));
                Assert.That(secondAttackFeet.x, Is.EqualTo(initialFeet.x).Within(0.05f));
                Assert.That(shooter.Motor.FeetPosition.x, Is.EqualTo(initialFeet.x).Within(0.05f));
            }
            if (station != null) { Assert.That(battle.GetAssignedStation(shooter), Is.SameAs(station)); }
            int remainingHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            if (expectsHit) { Assert.That(remainingHp, Is.LessThan(targetHp)); }
            else { Assert.That(remainingHp, Is.EqualTo(targetHp)); }
        }
    }
}
