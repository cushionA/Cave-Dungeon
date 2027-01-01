#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionDebug3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator Dock_TimedGate_BothLeversRaiseTheDoorAndLightsCountDown()
        {
            yield return Jump("dock");
            Transform dock = FindInWorld<PressurePlate3D>().transform.root;
            Lever3D[] controls = dock.GetComponentsInChildren<Lever3D>()
                .Where(lever => lever.name == "時限門を開く").OrderByDescending(lever => lever.transform.position.z).ToArray();
            Assert.AreEqual(2, controls.Length);
            PassageGate3D timed = dock.GetComponentsInChildren<PassageGate3D>().Single(g => g.transform.localPosition.x > 0);
            Transform door = dock.Cast<Transform>().Single(t => t.name == "[PLACEHOLDER] Gate" && t.localPosition.x > 0);
            Transform[] lamps = dock.Cast<Transform>().Where(t => t.name == "[PLACEHOLDER] Lantern" && t.localPosition.x > 0).ToArray();
            Assert.AreEqual(5, lamps.Length);
            float closed = door.position.y;
            foreach (Lever3D lever in controls)
            {
                ExpeditionSavePoint3D.PlaceKnight(_knight, lever.transform.position + Vector3.up * .04f, Quaternion.identity);
                for (int i = 0; i < 6; i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsTrue(lever.GetComponent<NpcInteraction3D>().TryInteract(_knight));
                Assert.IsTrue(timed.IsOpen);
                Assert.IsTrue(lamps.All(lamp => lamp.gameObject.activeSelf));
                yield return new WaitForSeconds(.85f);
                Assert.Greater(door.position.y, closed + 2f);
                Assert.That(lamps.Count(lamp => lamp.gameObject.activeSelf), Is.InRange(1, 4));
                if (lever == controls[1]) { break; }
                yield return new WaitForSeconds(2.6f);
                Assert.IsFalse(timed.IsOpen);
                Assert.IsTrue(lamps.All(lamp => !lamp.gameObject.activeSelf));
                Assert.That(door.position.y, Is.EqualTo(closed).Within(.01f));
            }
            yield return Jump("camp");
            yield return Jump("dock");
            Assert.IsFalse(timed.IsOpen);
        }

        [UnityTest]
        public IEnumerator Dock_SluiceStairs_ReturnToBothBanksBeforeRefilling()
        {
            yield return Jump("dock");
            WaterLevel3D sluice = FindInWorld<WaterLevel3D>();
            Vector3 origin = sluice.transform.root.position;
            Lever3D[] levers = sluice.transform.root.GetComponentsInChildren<Lever3D>()
                .Where(lever => lever.name == "水門を切り替える").OrderBy(lever => lever.transform.position.z).ToArray();
            Assert.AreEqual(2, levers.Length);
            Assert.IsFalse(sluice.AtSecond);
            yield return Operate(levers[0]);
            Assert.IsTrue(sluice.AtSecond);
            ExpeditionSavePoint3D.PlaceKnight(_knight, origin + new Vector3(7, -1.5f, 8), Quaternion.identity);
            for (int i = 0; i < 10; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.That(_knight.Motor.FeetPosition.y, Is.EqualTo(origin.y - 1.6f).Within(.12f));
            sluice.Toggle();
            Assert.IsFalse(sluice.IsMoving);
            yield return Operate(levers[1]);
            Assert.IsFalse(sluice.AtSecond);
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(_knight.gameObject.scene.path, "dock.drained"));

            IEnumerator Operate(Lever3D lever)
            {
                Vector3 point = lever.transform.position + Vector3.up * .04f;
                ExpeditionSavePoint3D.PlaceKnight(_knight, point, Quaternion.identity);
                CharacterActor3D sister = FindInWorld<ExpeditionSummonDeployment3D>().GetComponent<CharacterActor3D>();
                ExpeditionSavePoint3D.PlaceKnight(sister, point + Vector3.right * 2f, Quaternion.identity);
                for (int i = 0; i < 6; i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsTrue(lever.GetComponent<NpcInteraction3D>().TryInteract(_knight));
                Assert.IsTrue(sluice.IsMoving);
                yield return new WaitUntil(() => !sluice.IsMoving, System.TimeSpan.FromSeconds(5),
                    () => Assert.Fail("水位の切り替えが終わらない"));
            }
        }

        [UnityTest]
        public IEnumerator Dock_WestApproachSkipsTheArcher_OnlyOneAppearsOnTheStern()
        {
            yield return Jump("dock");
            GameObject dock = SceneManager.GetActiveScene().GetRootGameObjects().Single(root => root.name == "Dock rehearsal");
            Transform post = dock.GetComponentInChildren<OrdinaryEnemySpawner3D>().transform;
            Vector3 origin = dock.transform.position + Vector3.up * .04f;
            ExpeditionSavePoint3D.PlaceKnight(_knight, origin + new Vector3(-5, 0, 8), Quaternion.identity);
            yield return new WaitForSeconds(.3f);
            Assert.IsEmpty(post.GetComponentsInChildren<CharacterActor3D>());
            ExpeditionSavePoint3D.PlaceKnight(_knight, origin + new Vector3(0, 0, 3), Quaternion.identity);
            yield return new WaitForFixedUpdate();
            ExpeditionSavePoint3D.PlaceKnight(_knight, origin + new Vector3(0, 0, 6), Quaternion.identity);
            yield return new WaitForSeconds(.55f);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(_knight.gameObject.scene.path, "dock.stern"));
            Assert.AreEqual(1, post.GetComponentsInChildren<CharacterActor3D>().Length);
            yield return Jump("camp");
            Assert.IsFalse(dock.activeSelf);
            yield return Jump("dock");
            Assert.IsTrue(dock.activeSelf);
        }

        [UnityTest]
        public IEnumerator Dock_EngineerHoldsPlate_InsideLeverLetsTheKnightCallEveryoneBack()
        {
            Run("allies");
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("goblin-engineer", 1) }));
            ExpeditionSummonDeployment3D group = FindInWorld<ExpeditionSummonDeployment3D>();
            Assert.IsTrue(group.TryDeployConfirmed());
            yield return Jump("dock");
            List<ExpeditionSummonDeployment3D.DeployedSummon> summons = new();
            group.CopyActiveSummons(summons);
            Assert.IsTrue(MultiLockTargeting3D.TryGetActor(summons.Single().Actor, out CharacterActor3D engineer));
            PressurePlate3D plate = FindInWorld<PressurePlate3D>();
            BoxCollider pad = plate.GetComponent<BoxCollider>();
            Vector3 contact = pad.bounds.center + Vector3.up * pad.bounds.extents.y;
            ExpeditionSavePoint3D.PlaceKnight(_knight, contact + new Vector3(2, .04f, 1), Quaternion.identity);
            ExpeditionSavePoint3D.PlaceKnight(engineer, contact + Vector3.up * .04f, Quaternion.identity);
            Assert.IsTrue(group.TryIssueExplorationOrder(_knight, BroadcastAction.DefendPoint,
                position: contact, surface: pad));
            yield return new WaitForSeconds(.3f);
            Assert.AreEqual(1, plate.Occupants);
            Assert.AreSame(pad, engineer.Motor.Ground.Surface);
            Transform warehouse = plate.transform.root;
            PassageGate3D gate = warehouse.GetComponentsInChildren<PassageGate3D>().First();
            Assert.IsTrue(gate.IsOpen);
            Lever3D latch = warehouse.GetComponentsInChildren<Lever3D>().Single(lever => lever.name == "門を固定する");
            ExpeditionSavePoint3D.PlaceKnight(_knight, latch.transform.position + Vector3.up * .04f, Quaternion.identity);
            Assert.IsTrue(latch.GetComponent<NpcInteraction3D>().TryInteract(_knight));
            Assert.IsTrue(group.TryIssueExplorationOrder(_knight, BroadcastAction.Rally));
            yield return new WaitUntil(() => plate.Occupants == 0, System.TimeSpan.FromSeconds(5),
                () => Assert.Fail("Engineer stayed on the plate."));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(gate.IsOpen);
            Assert.IsTrue(GameManager.Flags.GetLocalFlag(_knight.gameObject.scene.path, "dock.hold"));
            Vector3 home = warehouse.position;
            ExpeditionSavePoint3D.PlaceKnight(_knight, home + new Vector3(2, -3.6f, 7), Quaternion.identity);
            yield return new WaitUntil(() => _knight.Motor.IsGrounded
                && (_knight.Motor.FeetPosition - home).sqrMagnitude < .5f
                && (engineer.Motor.FeetPosition - home).sqrMagnitude < 12f
                && (group.GetComponent<CharacterActor3D>().Motor.FeetPosition - home).sqrMagnitude < 12f,
                System.TimeSpan.FromSeconds(4), () => Assert.Fail("工兵とシスターが復帰地点に合流しない"));
            Assert.IsTrue(gate.IsOpen);
        }

        [UnityTest]
        public IEnumerator Dock_FromStreamedPassage_FallsBackToDockAndReunitesAfterClimbing()
        {
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, _mouse);
            yield return Jump("passage");
            yield return Jump("dock");
            Scene world = SceneManager.GetActiveScene();
            GameObject dock = world.GetRootGameObjects().Single(root => root.name == "Dock rehearsal");
            Assert.AreEqual(2, dock.GetComponentsInChildren<Ladder3D>().Length);
            Assert.AreEqual(2, dock.GetComponentsInChildren<RotatingBridge3D>().Length);
            Assert.AreEqual(2, dock.GetComponentsInChildren<Hazard3D>().Length);
            Assert.IsNotNull(dock.GetComponentInChildren<WaterLevel3D>());
            Assert.IsNotNull(dock.GetComponentInChildren<PressurePlate3D>());
            Assert.IsNotNull(dock.GetComponentInChildren<PushCrate3D>());
            Vector3 start = _knight.Motor.FeetPosition;
            ExpeditionSavePoint3D.PlaceKnight(_knight, start + new Vector3(2f, -3.6f, 7f), Quaternion.identity);
            for (int i = 0; i < 8; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That((_knight.Motor.FeetPosition - start).sqrMagnitude, Is.LessThan(.3f));
            Assert.That(_knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(world));

            NpcInteraction3D lower = dock.GetComponentsInChildren<NpcInteraction3D>()
                .Single(point => point.name == "Fixed ladder bottom");
            ExpeditionSavePoint3D.PlaceKnight(_knight, lower.transform.position + Vector3.up * .04f, Quaternion.identity);
            for (int i = 0; i < 8; i++) { yield return new WaitForFixedUpdate(); }
            string prompt = _knight.GetComponent<PlayerCharacterInput3D>().GetInteractionPrompt(out _);
            StringAssert.Contains("はしごを登る", prompt);
            SetKeys(Key.E);
            yield return new WaitForSecondsRealtime(InputSystem.settings.defaultHoldTime + .1f);
            SetKeys();
            yield return new WaitForFixedUpdate();
            Assert.IsNotNull(_knight.Motor.Ladder);
            yield return new WaitUntil(() => _knight.Motor.Ladder == null, System.TimeSpan.FromSeconds(5),
                () => Assert.Fail("The knight did not dismount."));
            for (int i = 0; i < 10; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(_knight.Motor.IsGrounded);
            Assert.That(_knight.Motor.FeetPosition.y, Is.EqualTo(start.y).Within(.2f));
            CharacterActor3D sister = world.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ExpeditionSummonDeployment3D>())
                .Single().GetComponent<CharacterActor3D>();
            Assert.That((sister.Motor.FeetPosition - _knight.Motor.FeetPosition).sqrMagnitude, Is.LessThan(16f));
            yield return Jump("camp");
        }
    }
}
#endif
