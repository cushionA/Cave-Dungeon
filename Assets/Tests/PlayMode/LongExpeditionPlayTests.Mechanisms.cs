#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator ReachMechanisms_DrainThenWalkDownAndBackUp() => CrossWaterway(1);

        [UnityTest]
        public IEnumerator ReachMechanisms_LowerDrawbridgeThenWalkAcross() => CrossWaterway(2);

        [UnityTest]
        public IEnumerator ReachMechanisms_TurnSwingBridgeThenWalkAcross() => CrossWaterway(4);

        [UnityTest]
        public IEnumerator ReachMechanisms_FallDuringDrainReturnsToTheQuay()
        {
            yield return LoadReach(1);
            Scene scene = SceneManager.GetSceneByPath(Reach(1));
            Pull(All<Lever3D>(scene).Single(l => l.name == "South winch"));
            WaterLevel3D drive = All<WaterLevel3D>(scene).Single();
            Assert.IsTrue(drive.IsMoving);
            // 水位が変化している間に柵を越え、水面より低い所まで落ちた場合。
            ExpeditionSavePoint3D.PlaceKnight(_knight, drive.transform.position + Vector3.down, Quaternion.identity);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.Greater(Mathf.Abs(_knight.Motor.FeetPosition.z - drive.transform.position.z), 5f);
            yield return new WaitForSeconds(2.3f);
            Assert.IsTrue(drive.AtSecond);
        }

        [UnityTest]
        public IEnumerator ReachMechanisms_FishMarketDrainBeyondTheHighWalk() => CrossWaterway(34, true);

        [UnityTest]
        public IEnumerator ReachMechanisms_IceBridgeBeyondTheHighWalk() => CrossWaterway(63, true);

        private IEnumerator CrossWaterway(int number, bool late = false)
        {
            yield return LoadReach(number);
            Scene scene = SceneManager.GetSceneByPath(Reach(number));
            TwoStopMechanism3D drive = All<TwoStopMechanism3D>(scene).Single();
            LongExpeditionRoute route = LongExpeditionRoute.Get(number);
            float x = (late ? route.Second : route.First) * LongExpeditionRoute.Step;
            float z = (number - 1) * k_Length + (late ? 290 : 110);
            Pull(All<Lever3D>(scene).Single(l => l.name == "Handle" && l.transform.position.x == x
                && Mathf.Abs(z - l.transform.position.z - (late ? 70 : 30)) < 1f));
            yield return null;
            yield return null;
            Assert.IsFalse(drive.AtSecond);
            Assert.IsFalse(IsClosed(scene, late ? "Drawgate" : "Sluice"));

            // 橋の脇から落ちても同じ区画の岸へ復帰する。
            if (drive is RotatingBridge3D)
            {
                PlaceAt(z - 8, x + 5);
                yield return new WaitForFixedUpdate();
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
                PlaceAt(z, x + 7);
                for (int i = 0; i < 60 && _knight.Motor.FeetPosition.z > z - 5; i++)
                {
                    _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                    yield return new WaitForFixedUpdate();
                }
                Assert.Less(_knight.Motor.FeetPosition.z, z - 5, "落水から岸へ戻れません");
            }

            Pull(All<Lever3D>(scene).Single(l => l.name == "South winch"));
            Assert.IsTrue(drive.IsMoving);
            yield return new WaitUntil(() => drive.AtSecond, System.TimeSpan.FromSeconds(6),
                () => Assert.Fail("対岸に接続できません"));
            PlaceAt(z - 7, x);
            float lowest = 0;
            for (int i = 0; i < 350 && _knight.Motor.FeetPosition.z < z + 7; i++)
            {
                _knight.Motor.Simulate(Vector3.forward, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
                lowest = Mathf.Min(lowest, _knight.Motor.FeetPosition.y);
            }
            Assert.That(_knight.Motor.FeetPosition.z, Is.EqualTo(z + 7).Within(.2f));
            Assert.That(_knight.Motor.FeetPosition.y, Is.EqualTo(0f).Within(.15f));
            Assert.That(lowest, Is.EqualTo(drive is WaterLevel3D ? -2f : 0f).Within(.2f));
            yield return WalkTo(z + 12, Reach(number));
            yield return new WaitForSeconds(.5f);
            PlaceAt(-12f);
            Assert.IsTrue(_streaming.RequestAreaLoad(_streaming.Orchestrator.PersistentScene));
            yield return UnloadReach(number);
            yield return LoadReach(number);
            scene = SceneManager.GetSceneByPath(Reach(number));
            drive = All<TwoStopMechanism3D>(scene).Single();
            Assert.IsTrue(drive.AtSecond);
            PlaceAt(z + 12, x);
            yield return new WaitForSeconds(.5f);
            Pull(All<Lever3D>(scene).Single(l => l.name == "North winch"));
            Assert.IsTrue(drive.IsMoving, "対岸から再操作できません");
            yield return new WaitForSeconds(2.3f);
            Assert.IsFalse(drive.AtSecond);
        }

        [UnityTest]
        public IEnumerator ReachMechanisms_CratesHoldTheDoorUntilItIsLatchedFromInside()
        {
            yield return LoadReach(6);
            Scene scene = SceneManager.GetSceneByPath(Reach(6));
            PushCrate3D crate = All<PushCrate3D>(scene).Single();
            PressurePlate3D plate = All<PressurePlate3D>(scene).Single();
            PassageGate3D gate = All<PassageGate3D>(scene).Single();
            Vector3 start = crate.transform.position;
            PlaceAt(start.z - 1.2f, start.x);
            Assert.IsFalse(gate.IsOpen);
            for (int i = 0; i < 250 && crate.transform.position.z < start.z + 3.4f; i++)
            {
                _knight.Motor.SimulatePlayerStep(Vector3.forward, false, Time.fixedDeltaTime, _knight, GameManager.Actions);
                yield return new WaitForFixedUpdate();
            }
            PlaceAt(start.z - 1, start.x + 2);
            yield return new WaitForFixedUpdate();
            Assert.That(crate.transform.position.z, Is.EqualTo(plate.transform.position.z).Within(.2f));
            Assert.AreEqual(1, plate.Occupants);
            Assert.IsTrue(gate.IsOpen);
            yield return WalkTo(start.z + 9, Reach(6));
            Pull(All<Lever3D>(scene).Single(l => l.name == "North winch"));
            Pull(All<Lever3D>(scene).Single(l => l.name == "South winch"));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(start, crate.transform.position);
            Assert.AreEqual(0, plate.Occupants);
            Assert.IsTrue(gate.IsOpen);
        }

        [UnityTest]
        public IEnumerator ReachMechanisms_CollapseLeavesALadderAndAnUpperBypass()
        {
            yield return LoadReach(3);
            Scene scene = SceneManager.GetSceneByPath(Reach(3));
            BreakableSurface3D span = All<BreakableSurface3D>(scene).Single();
            Vector3 at = span.transform.position;
            PlaceAt(at.z, at.x);
            for (int i = 0; i < 170 && _knight.Motor.FeetPosition.y > -2.3f; ++i)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(span.IsBroken);
            Assert.That(_knight.Motor.FeetPosition.y, Is.EqualTo(-2.4f).Within(.15f));
            NpcInteraction3D foot = All<NpcInteraction3D>(scene).Single(n => n.name == "Foot" && n.transform.position.x < at.x);
            ExpeditionSavePoint3D.PlaceKnight(_knight, foot.transform.position, Quaternion.identity);
            _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            Assert.IsTrue(foot.TryInteract(_knight));
            yield return new WaitForSeconds(2);
            Assert.That(_knight.Motor.FeetPosition.y, Is.EqualTo(0).Within(.15f));
            PlaceAt(at.z - 7, at.x - 7);
            yield return WalkTo(at.z + 7, Reach(3));
            NpcInteraction3D rope = All<NpcInteraction3D>(scene).Single(n => n.name == "Landing" && n.transform.position.x > at.x);
            PlaceAt(rope.transform.position.z, rope.transform.position.x);
            _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            Assert.IsTrue(rope.TryInteract(_knight));
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(Reach(3), "reach.rope"));
        }

        [UnityTest]
        public IEnumerator ReachMechanisms_SentriesIgnoreTheBackApproach()
        {
            yield return LoadReach(7);
            float line = 6 * k_Length + 89;
            PlaceAt(line + 4);
            yield return new WaitForFixedUpdate();
            yield return WalkTo(line - 4, Reach(7));
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(Reach(7), "reach.sentries"));
            yield return WalkTo(line + 4, Reach(7));
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(Reach(7), "reach.sentries"));
        }

        [UnityTest]
        public IEnumerator ReachMechanisms_RestartExpiredGateAndReturnFromFarSide()
        {
            yield return LoadReach(16);
            Scene scene = SceneManager.GetSceneByPath(Reach(16));
            PassageGate3D gate = All<PassageGate3D>(scene).Single();
            Lever3D start = All<Lever3D>(scene).Single(l => l.name == "South winch");
            Pull(start);
            Assert.IsTrue(gate.IsOpen);
            yield return new WaitForSeconds(4.3f);
            Assert.IsFalse(gate.IsOpen);
            Pull(start);
            yield return WalkTo(gate.transform.position.z + 6, Reach(16));
            Pull(All<Lever3D>(scene).Single(l => l.name == "North winch"));
            Assert.Greater(gate.Remaining, 3f);
        }

        [UnityTest]
        public IEnumerator ReachMechanisms_MarshLeavesTheEastVergeSafe() => AvoidHazard(10);

        [UnityTest]
        public IEnumerator ReachMechanisms_FurnaceLeavesTheEastVergeSafe() => AvoidHazard(5);

        private IEnumerator AvoidHazard(int number)
        {
            yield return LoadReach(number);
            Scene scene = SceneManager.GetSceneByPath(Reach(number));
            Vector3 at = All<Hazard3D>(scene).Single().transform.position;
            int Health() => GameManager.Data.GetVitals(_knight.Actor.Hash).currentHp;
            int before = Health();
            PlaceAt(at.z, at.x + 8);
            yield return new WaitForSeconds(2.5f);
            Assert.AreEqual(before, Health());
            PlaceAt(at.z, at.x);
            yield return new WaitUntil(() => Health() < before, System.TimeSpan.FromSeconds(10),
                () => Assert.Fail("危険範囲を通っても被害がない"));
        }

        [UnityTest]
        public IEnumerator ReachMechanisms_BlastOpensTheWalledShortcut()
        {
            yield return LoadReach(9);
            Scene scene = SceneManager.GetSceneByPath(Reach(9));
            BreakableSurface3D wall = All<BreakableSurface3D>(scene).Single();
            Vector3 at = wall.transform.position;
            PlaceAt(at.z - 3, at.x);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(wall.IsBroken);
            BreakableSurface3D.ApplyBlast(scene, at + Vector3.back, 4);
            Assert.IsTrue(wall.IsBroken);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(Reach(9), "reach.breached"));
            yield return WalkTo(at.z + 3, Reach(9));
        }
    }
}
#endif
