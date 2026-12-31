#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using TravelState = Game.Runtime.Elevator3D.TravelState;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionDebug3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator Elevator_CallFromBothLandings_LeavesTheCallerOnTheFixedFloor()
        {
            Elevator3D lift = PrepareElevator();
            foreach (string id in new[] { "elevator-top", "elevator" })
            {
                yield return Jump(id);
                Vector3 start = _knight.Motor.FeetPosition;
                Collider floor = _knight.Motor.Ground.Surface;
                Vector3 shaft = id == "elevator" ? Vector3.forward : Vector3.back;
                bool Blocked() => Physics.Raycast(start + Vector3.up, shaft, 2f, LayerMask.GetMask("Default", "Ground"),
                    QueryTriggerInteraction.Ignore);
                Assert.IsTrue(Blocked());
                yield return HoldLever("呼ぶ");
                Assert.IsTrue(lift.IsMoving);
                Assert.IsTrue(Blocked());
                yield return WaitForStop(lift);
                Assert.IsFalse(Blocked());
                Assert.AreEqual(id == "elevator" ? TravelState.AtStart : TravelState.AtEnd, lift.State);
                Assert.That(lift.Platform.bounds.max.y, Is.EqualTo(floor.bounds.max.y).Within(.001f));
                Assert.AreSame(floor, _knight.Motor.Ground.Surface);
                Assert.That((_knight.Motor.FeetPosition - start).sqrMagnitude, Is.LessThan(.01f));
            }
        }

        [UnityTest]
        public IEnumerator Elevator_WalkOnAndReturn_CarriesKnightSisterDeployedSummonAndEnemy()
        {
            Elevator3D lift = PrepareElevator();
            Run("allies");
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("goblin-engineer", 1) }));
            ExpeditionSummonDeployment3D deployment = FindInWorld<ExpeditionSummonDeployment3D>();
            Assert.IsTrue(deployment.TryDeployConfirmed());
            List<ExpeditionSummonDeployment3D.DeployedSummon> summons = new();
            deployment.CopyActiveSummons(summons);
            Assert.IsTrue(MultiLockTargeting3D.TryGetActor(summons.Single().Actor, out CharacterActor3D engineer));
            CharacterActor3D sister = deployment.GetComponent<CharacterActor3D>();
            CharacterActor3D enemy = _knight.gameObject.scene.GetRootGameObjects()
                .Single(root => root.name == "[PLACEHOLDER] Reflection drill caster").GetComponent<CharacterActor3D>();

            yield return Jump("elevator");
            yield return WalkTo(lift.Platform.transform.position.z);
            Vector3 deck = lift.Platform.transform.position;
            ExpeditionSavePoint3D.PlaceKnight(enemy, deck + new Vector3(-2.4f, .04f, 2.4f), Quaternion.identity);
            yield return new WaitForSeconds(.5f);

            CharacterActor3D[] party = { _knight, sister, engineer, enemy };
            foreach (CharacterActor3D rider in party) { CheckRider(lift, rider); }
            foreach (TravelState destination in new[] { TravelState.AtEnd, TravelState.AtStart })
            {
                yield return HoldLever("動かす");
                Assert.IsTrue(lift.IsMoving, lift.State.ToString());
                Assert.IsFalse(lift.GetComponentsInChildren<Lever3D>(true)
                    .Any(lever => lever.GetComponentInParent<Elevator3D>() == lift && lever.IsReady));
                float limit = Time.fixedTime + 5f;
                while (lift.IsMoving && Time.fixedTime < limit)
                {
                    yield return new WaitForFixedUpdate();
                    foreach (CharacterActor3D rider in party) { CheckRider(lift, rider); }
                }
                Assert.AreEqual(destination, lift.State);
                Assert.That(lift.Platform.bounds.max.y, Is.EqualTo(destination == TravelState.AtEnd ? 4f : 0f).Within(.001f));
            }
        }

        [UnityTest]
        public IEnumerator Elevator_ArriveUpstairs_CanWalkOffOntoTheUpperLanding() => CrossElevator(true);

        [UnityTest]
        public IEnumerator Elevator_CallUpstairs_CanRideDownAndExitOnFoot() => CrossElevator(false);

        private IEnumerator CrossElevator(bool ascending)
        {
            Elevator3D lift = PrepareElevator();
            yield return Jump(ascending ? "elevator" : "elevator-top");
            if (!ascending)
            {
                yield return HoldLever("呼ぶ");
                yield return WaitForStop(lift);
                Assert.AreEqual(TravelState.AtEnd, lift.State);
            }
            yield return WalkTo(lift.Platform.transform.position.z);
            CheckRider(lift, _knight);
            yield return HoldLever("動かす");
            yield return WaitForStop(lift);
            Assert.AreEqual(ascending ? TravelState.AtEnd : TravelState.AtStart, lift.State);
            string destination = ascending ? "elevator-top" : "elevator";
            yield return WalkTo(_debug.Stations.Single(point => point.id == destination).feet.z);
            Collider landing = _knight.Motor.Ground.Surface;
            Assert.IsNotNull(landing);
            Assert.AreNotSame(lift.Platform, landing);
            Assert.That(landing.bounds.max.y, Is.EqualTo(lift.Platform.bounds.max.y).Within(.001f));
        }

        [UnityTest]
        public IEnumerator Elevator_JumpDuringAscent_LeavesTheDeckThenLandsAgain()
        {
            Elevator3D lift = PrepareElevator();
            yield return Jump("elevator");
            yield return WalkTo(lift.Platform.transform.position.z);
            yield return HoldLever("動かす");
            Assert.AreEqual(TravelState.ToEnd, lift.State);

            SetKeys(Key.Space);
            yield return new WaitForSecondsRealtime(.35f);
            SetKeys(Key.W, Key.Space);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_knight.Motor.HasRunUp(_knight.Actor));
            float start = _knight.Motor.FeetPosition.y;
            SetKeys(Key.W, Key.Space, Key.C);
            yield return new WaitForFixedUpdate();
            SetKeys();
            Assert.IsFalse(_knight.Motor.IsGrounded);
            float peak = start;
            while (!_knight.Motor.IsGrounded && lift.IsMoving)
            {
                peak = Mathf.Max(peak, _knight.Motor.FeetPosition.y);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(peak - start, Is.EqualTo(_knight.Definition.jumpHeight).Within(.15f));
            CheckRider(lift, _knight);
            Assert.IsTrue(lift.IsMoving);
            yield return WaitForStop(lift);
            CheckRider(lift, _knight);
        }

        [UnityTest]
        public IEnumerator Elevator_HorizontalArrival_RevealsDiagonalLiftForHiddenChamberRoundTrip()
        {
            Elevator3D first = PrepareElevator();
            yield return Jump("elevator-top");
            Elevator3D shuttle = first.GetComponentsInChildren<Elevator3D>().SingleOrDefault(lift => lift != first);
            Assert.IsNotNull(shuttle, "上階の水平移動台");
            Elevator3D secret = first.GetComponentsInChildren<Elevator3D>(true).Single(lift => lift != first && lift != shuttle);
            Assert.IsFalse(secret.isActiveAndEnabled);
            yield return WalkTo(shuttle.Platform.transform.position.z);
            yield return RideTo(shuttle, new Vector3(0, 0, 8), secret);

            Assert.IsTrue(secret.isActiveAndEnabled);
            Assert.IsTrue(secret.IsMoving);
            yield return WaitForStop(secret);
            Vector3 transfer = shuttle.Platform.transform.position + Vector3.forward * 11f;
            Assert.That(Vector3.Distance(transfer, secret.Platform.transform.position), Is.LessThan(.001f));

            yield return WalkTo(transfer.z);
            yield return RideTo(secret, new Vector3(-5, 3, 8));
            yield return WalkTo(secret.Platform.transform.position.z + 4.5f);
            Assert.AreEqual("Hidden chamber", _knight.Motor.Ground.Surface.name);

            // 折り返しはシスターの脇を通り、台の中央へ戻る。
            Vector3 deck = secret.Platform.transform.position;
            yield return WalkTo(deck.x - 1.3f, sideways: true);
            yield return WalkTo(deck.z);
            yield return WalkTo(deck.x, sideways: true);
            yield return RideTo(secret, new Vector3(5, -3, -8));
            yield return WalkTo(shuttle.Platform.transform.position.z);
            yield return RideTo(shuttle, new Vector3(0, 0, -8));
            yield return WalkTo(_debug.Stations.Single(point => point.id == "elevator-top").feet.z);
            Assert.AreEqual("Upper landing", _knight.Motor.Ground.Surface.name);
        }

        [UnityTest]
        public IEnumerator Elevator_LinkedDepartures_StartTogetherAndIgnoreCyclesAndReversals()
        {
            Elevator3D vertical = PrepareElevator();
            Elevator3D horizontal = vertical.GetComponentsInChildren<Elevator3D>().Single(lift => lift != vertical);
            ElevatorStop3D StartOf(Elevator3D lift) => lift.GetComponentsInChildren<ElevatorStop3D>()
                .Single(stop => stop.transform.position == lift.Platform.transform.position);

            int starts = 0;
            ElevatorStop3D first = StartOf(vertical);
            first.OnDeparture.AddListener(() => starts++);
            first.OnDeparture.AddListener(horizontal.MoveToEnd);
            StartOf(horizontal).OnDeparture.AddListener(vertical.MoveToEnd);

            vertical.MoveToStart();
            Assert.AreEqual(0, starts);
            vertical.MoveToEnd();
            Assert.AreEqual(1, starts);
            Assert.AreEqual(TravelState.ToEnd, vertical.State);
            Assert.AreEqual(TravelState.ToEnd, horizontal.State);
            yield return new WaitForFixedUpdate();
            vertical.MoveToStart();
            horizontal.MoveToStart();
            yield return WaitForStop(vertical);
            yield return WaitForStop(horizontal);
            Assert.AreEqual(TravelState.AtEnd, vertical.State);
            Assert.AreEqual(TravelState.AtEnd, horizontal.State);
            vertical.MoveToEnd();
            Assert.IsFalse(vertical.IsMoving);
            Assert.AreEqual(1, starts);
        }

        private IEnumerator RideTo(Elevator3D lift, Vector3 travel, Elevator3D locked = null)
        {
            CharacterActor3D sister = FindInWorld<ExpeditionSummonDeployment3D>().GetComponent<CharacterActor3D>();
            CheckRider(lift, _knight);
            Vector3 start = lift.Platform.transform.position;
            Vector3 relative = _knight.Motor.FeetPosition - start;
            yield return HoldLever("動かす");
            Assert.IsTrue(lift.IsMoving);
            float limit = Time.fixedTime + 6f;
            while (lift.IsMoving && Time.fixedTime < limit)
            {
                if (locked != null) { Assert.IsFalse(locked.isActiveAndEnabled); }
                CheckRider(lift, _knight);
                CheckRider(lift, sister);
                Vector3 point = lift.Platform.transform.position;
                Assert.That(Vector3.Cross(point - start, travel.normalized).magnitude, Is.LessThan(.001f));
                Assert.That((_knight.Motor.FeetPosition - point - relative).magnitude, Is.LessThan(.08f));
                yield return new WaitForFixedUpdate();
            }
            Assert.IsFalse(lift.IsMoving);
            Assert.That(Vector3.Distance(start + travel, lift.Platform.transform.position), Is.LessThan(.001f));
            CheckRider(lift, _knight);
        }

        private T FindInWorld<T>() where T : Component => _knight.gameObject.scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>()).Single();

        private Elevator3D PrepareElevator()
        {
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Keyboard&Mouse", _keyboard, _mouse);
            Elevator3D lift = _knight.gameObject.scene.GetRootGameObjects()
                .Select(root => root.GetComponent<Elevator3D>()).Single(component => component != null);
            Assert.AreEqual(TravelState.AtStart, lift.State);
            return lift;
        }

        private static void CheckRider(Elevator3D lift, CharacterActor3D rider)
        {
            Assert.IsTrue(rider.IsAlive, rider.name);
            Assert.AreSame(lift.Platform, rider.Motor.Ground.Surface, $"{rider.name} {rider.Motor.FeetPosition} {lift.State}");
            Assert.That(rider.Motor.FeetPosition.y, Is.EqualTo(lift.Platform.bounds.max.y).Within(.1f), rider.name);
        }

        private static WaitUntil WaitForStop(Elevator3D lift) => new(() => !lift.IsMoving,
            System.TimeSpan.FromSeconds(6), () => Assert.Fail(lift.State.ToString()));

        private IEnumerator WalkTo(float target, bool sideways = false)
        {
            yield return null;
            float Position() => sideways ? _knight.Motor.FeetPosition.x : _knight.Motor.FeetPosition.z;
            float direction = Mathf.Sign(target - Position());
            Key positive = sideways ? Key.D : Key.W;
            Key negative = sideways ? Key.A : Key.S;
            SetKeys(direction > 0 ? positive : negative);
            InputAction move = _knight.GetComponent<PlayerInput>().currentActionMap.FindAction("Move", true);
            Assert.AreEqual((sideways ? Vector2.right : Vector2.up) * direction, move.ReadValue<Vector2>());
            float limit = Time.fixedTime + 4f;
            while ((target - Position()) * direction > 0f && Time.fixedTime < limit)
            {
                yield return new WaitForFixedUpdate();
            }
            SetKeys();
            yield return new WaitForFixedUpdate();
            Assert.That(Position(), Is.EqualTo(target).Within(.25f), _knight.Motor.FeetPosition.ToString());
        }

        private void SetKeys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
            InputSystem.Update();
        }

        private IEnumerator HoldLever(string action)
        {
            string prompt = _knight.GetComponent<PlayerCharacterInput3D>().GetInteractionPrompt(out bool lever);
            Assert.IsTrue(lever, prompt);
            StringAssert.Contains(action, prompt);
            SetKeys(Key.E);
            yield return new WaitForSecondsRealtime(InputSystem.settings.defaultHoldTime + .1f);
            SetKeys();
            yield return new WaitForFixedUpdate();
        }
    }
}
#endif
