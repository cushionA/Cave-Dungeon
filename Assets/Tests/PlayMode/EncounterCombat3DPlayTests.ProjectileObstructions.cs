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
        [UnityTest]
        public IEnumerator RangedMob_WhenItsShotHitsAWall_ChangesPositionBeforeHittingTheTarget()
            => CheckRangedMobAgainstCover(hasWall: true);

        [UnityTest]
        public IEnumerator RangedMob_WhenItsShotHasAClearPath_HitsFromItsOriginalPosition()
            => CheckRangedMobAgainstCover(hasWall: false);

        private IEnumerator CheckRangedMobAgainstCover(bool hasWall)
        {
            Surface("Floor", Vector3.down * 0.25f, new Vector3(12f, 0.5f, 12f), Quaternion.identity);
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
            for (int step = 0; step < 160 && GameManager.Data.GetVitals(knight.Actor.Hash).currentHp == targetHp; step++)
            {
                yield return new WaitForFixedUpdate();
                if (firstShotRetired) { continue; }
                if (shotsStarted == 1 && GameManager.Projectiles3D.ActiveCount > 0)
                {
                    firstShotWasInFlight = true;
                    Assert.That(shooter.Motor.FeetPosition.x, Is.EqualTo(initialFeet.x).Within(0.05f));
                }
                else if (firstShotWasInFlight && GameManager.Projectiles3D.ActiveCount == 0)
                {
                    firstShotRetired = true;
                    if (hasWall) { Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, Is.EqualTo(targetHp)); }
                }
            }

            Assert.IsTrue(firstShotWasInFlight);
            Assert.That(firstAttackFeet.x, Is.EqualTo(initialFeet.x).Within(0.05f));
            Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, Is.LessThan(targetHp));
            if (hasWall)
            {
                Assert.IsTrue(firstShotRetired);
                Assert.That(shotsStarted, Is.EqualTo(2), "The shot after the obstruction should reach the target.");
                Assert.That(Mathf.Abs(secondAttackFeet.x - initialFeet.x), Is.GreaterThan(1f));
            }
            else
            {
                Assert.That(shotsStarted, Is.EqualTo(1));
                Assert.That(shooter.Motor.FeetPosition.x, Is.EqualTo(initialFeet.x).Within(0.05f));
            }
        }
    }
}
