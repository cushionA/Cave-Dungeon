using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class PlayerCooperationInput3DPlayTests
    {
        private const int k_WarpItem = 4244;
        private GamepadState _warpPadState;

        private void EquipKnightWarp()
        {
            var warp = CreateSupport(k_WarpItem, StatusEffectId.None, startingOwned: true);
            SetField(warp, "effectKind", PlayerCombatLoadout3D.CooperationEffectKind.Warp);
            SetField(_loadout, "cooperationOptions", new[] { warp });
            SetField(_loadout, "startingCooperationId", k_WarpItem);
        }

        [UnityTest]
        public IEnumerator CooperationSteps_MissingMarkUsesBackupThenMissingTargetsUseCaster()
        {
            EquipKnightWarp();
            SetField(_companion, "followDistance", 10f);
            _companion.transform.position = Vector3.right * 2.5f;
            CharacterActor3D enemy = CreateWarpEnemy("Backup target", new Vector3(0f, 0f, 3f));
            enemy.transform.forward = Vector3.forward;
            Physics.SyncTransforms();
            yield return null;
            var selection = GameManager.CombatLoadout;
            Assert.IsTrue(selection.TrySetCooperationStep(0, new CooperationTargetStep
            {
                primary = CooperationTarget.LockedEnemy, backup = CooperationTarget.NearestEnemy
            }));
            Assert.IsTrue(selection.TrySetCooperationStep(1, new CooperationTargetStep
            {
                primary = CooperationTarget.LockedEnemy, backup = CooperationTarget.LockedEnemy
            }));
            Vector3 sister = _companion.GetComponent<CharacterActor3D>().Motor.FeetPosition;
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(_knight.Motor.FeetPosition.z, Is.GreaterThan(1f));
            Assert.That(_knight.Motor.FeetPosition.z, Is.LessThan(enemy.transform.position.z));
            float cooldownEnd = Time.fixedTime + _companion.CooperationCooldownRemaining;
            yield return WaitForSupportToFinish();
            var caster = _companion.GetComponent<CharacterActor3D>().Actor;
            float mp = GameManager.Data.GetVitals(caster.Hash).currentMp;
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.IsCooperating, Is.True);
            Assert.That(Vector3.Distance(_knight.Motor.FeetPosition, sister), Is.InRange(0.6f, 2.5f));
            Assert.That(GameManager.Data.GetVitals(caster.Hash).currentMp, Is.GreaterThanOrEqualTo(mp));
            Assert.That(Time.fixedTime + _companion.CooperationCooldownRemaining, Is.EqualTo(cooldownEnd).Within(0.001f));
            AssertHeldPosition(sister, _companion.GetComponent<CharacterActor3D>());
        }

        [UnityTest]
        public IEnumerator CooperationWarp_LowestHealthEnemy_UsesFirstVisibleCandidateInHealthOrder()
        {
            EquipKnightWarp();
            SetField(_companion, "followDistance", 10f);
            SetField(_companion, "obstructionLayers", (LayerMask)1);
            CharacterActor3D hidden = CreateWarpEnemy("Lowest HP behind cover", new Vector3(1.5f, 0f, 4f));
            CharacterActor3D visible = CreateWarpEnemy("Next lowest HP", new Vector3(5f, 0f, 4f));
            CreateWarpEnemy("Healthy but nearer", new Vector3(4f, 0f, 1f));
            GameObject wall = new GameObject("Cover for the lowest HP enemy");
            wall.transform.position = new Vector3(1.5f, 1f, 2f);
            wall.AddComponent<BoxCollider>().size = new Vector3(0.8f, 2f, 0.2f);
            yield return null;
            GameManager.Data.GetResources(hidden.Actor.Hash).currentHp = 1;
            GameManager.Data.GetResources(visible.Actor.Hash).currentHp = 2;
            Assert.IsTrue(GameManager.CombatLoadout.TrySetCooperationStep(0, new CooperationTargetStep
            {
                primary = CooperationTarget.LowestHealthEnemy, backup = CooperationTarget.Sister
            }));
            Physics.SyncTransforms();
            long beforeSelection = CompanionTactics3D.SightRaycastCount;
            Assert.IsTrue(_companion.TryCooperate(_knight));
            // 発動と開始通知後の再確認で、それぞれ騎士とHP上位2体だけを調べれば足りる。
            Assert.That(CompanionTactics3D.SightRaycastCount - beforeSelection, Is.LessThanOrEqualTo(6));
            Assert.That(_companion.IsCooperating, Is.True);
            Vector3 offset = _knight.Motor.FeetPosition - visible.Motor.FeetPosition;
            Assert.That(Vector3.Dot(offset, -visible.transform.forward), Is.InRange(0.5f, 2.5f));
            Assert.That(Mathf.Abs(Vector3.Dot(offset, visible.transform.right)), Is.LessThan(0.15f));
        }

        [UnityTest]
        public IEnumerator KnightWarp_TargetRevalidation_OnlyScansCurrentActors()
        {
            EquipKnightWarp();
            CharacterActor3D target = CreateWarpEnemy("Nearest", Vector3.forward * 3f);
            CharacterActor3D departing = CreateWarpEnemy("Departing", Vector3.right * 7f);
            yield return null;
            Assert.IsTrue(GameManager.CombatLoadout.TrySetCooperationStep(0, new CooperationTargetStep
            {
                primary = CooperationTarget.NearestEnemy,
                backup = CooperationTarget.Sister,
            }));
            ActorRef caster = _companion.GetComponent<CharacterActor3D>().Actor;
            using var listener = GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (change.kind == ActionSignalKind.Started && change.execution.ownerRef == caster)
                {
                    departing.enabled = false;
                }
            });

            TapKeyboard();
            yield return new WaitForFixedUpdate();

            Assert.IsTrue(_companion.IsCooperating);
            Assert.IsFalse(departing.enabled);
            List<int> candidates = (List<int>)typeof(CompanionController3D)
                .GetField("_cooperationCandidates", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_companion);
            CollectionAssert.AreEquivalent(new[] { _knight.Actor.Hash, caster.Hash, target.Actor.Hash }, candidates);
        }

        [UnityTest]
        public IEnumerator KnightWarp_NoEnemyLock_MovesOnlyTheKnightNextToTheSister()
        {
            EquipKnightWarp();
            SetField(_companion, "followDistance", 10f);
            _companion.transform.position = Vector3.right * 4f;
            Physics.SyncTransforms();
            yield return null;
            Assert.That(_loadout.CurrentCooperationId, Is.EqualTo(k_WarpItem));
            Assert.That(_adapter.MultiLockTargets, Is.Empty);
            Vector3 sister = _companion.GetComponent<CharacterActor3D>().Motor.FeetPosition;
            Vector3 departure = _knight.transform.position;
            ActorRef knight = _knight.Actor;

            TapKeyboard();
            yield return new WaitForFixedUpdate();

            Assert.That(_knight.Actor, Is.EqualTo(knight));
            Assert.That(Vector3.Distance(_knight.transform.position, departure), Is.GreaterThan(1.5f));
            float separation = Vector3.Distance(_knight.transform.position, sister);
            Assert.That(separation, Is.InRange(0.6f, 2.5f));
            AssertHeldPosition(sister, _companion.GetComponent<CharacterActor3D>());
            Assert.That(_knight.Body.enabled, Is.True);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);

            yield return WaitForSupportToFinish();
            ActorRef caster = _companion.GetComponent<CharacterActor3D>().Actor;
            GameManager.Data.GetResources(caster.Hash).currentMp = 25f;
            _companion.transform.position += Vector3.forward * 3f;
            Physics.SyncTransforms();
            Vector3 secondDeparture = _knight.Motor.FeetPosition;
            int starts = 0;
            bool nestedCast = false;
            using var listener = GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (change.kind != ActionSignalKind.Started || change.execution.ownerRef != caster) { return; }
                if (++starts == 1) { nestedCast = _companion.TryCooperate(_knight); }
            });

            TapKeyboard();
            yield return new WaitForFixedUpdate();

            Assert.AreEqual(1, starts);
            Assert.IsFalse(nestedCast);
            Assert.That(Vector3.Distance(_knight.Motor.FeetPosition, secondDeparture), Is.GreaterThan(1.5f));
            Assert.That(GameManager.Data.GetVitals(caster.Hash).currentMp, Is.EqualTo(13f).Within(0.15f));

            yield return WaitForSupportToFinish();
            _companion.transform.position = sister;
            Vector3 thirdDeparture = _knight.Motor.FeetPosition;
            Assert.IsTrue(new CoopWarpLanding3D().TryFind(_knight, _companion.GetComponent<CharacterActor3D>(),
                behind: false, out Pose safeLanding));
            Assert.That(Vector3.Distance(thirdDeparture, safeLanding.position), Is.GreaterThan(1.5f));
            // Keep MP at its cap so passive recovery does not mask a charge or refund.
            GameManager.Data.GetVitalLimits(caster.Hash).maxMp = 11;
            GameManager.Data.GetResources(caster.Hash).currentMp = 11f;
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
            float cooldownEnd = Time.fixedTime + _companion.CooperationCooldownRemaining;

            TapKeyboard();
            yield return new WaitForFixedUpdate();

            AssertHeldPosition(thirdDeparture, _knight);
            Assert.AreEqual(1, starts);
            Assert.IsFalse(_companion.IsCooperating);
            Assert.That(GameManager.Data.GetVitals(caster.Hash).currentMp, Is.EqualTo(11f));
            Assert.That(Time.fixedTime + _companion.CooperationCooldownRemaining, Is.EqualTo(cooldownEnd).Within(0.001f));
        }

        [UnityTest]
        public IEnumerator KnightWarp_TwoMarkedEnemies_MovesBehindTheFirstMarksCurrentFacing()
        {
            EquipKnightWarp();
            CharacterActor3D first = CreateWarpEnemy("First mark", new Vector3(0f, 0f, 4f));
            CharacterActor3D second = CreateWarpEnemy("Second mark", new Vector3(4f, 0f, 4f));
            ConfigureLockSpellAndCamera();
            yield return null;
            Assert.IsTrue(_loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            yield return MarkTwoEnemies(first, second);
            Vector3 sister = _companion.GetComponent<CharacterActor3D>().Motor.FeetPosition;

            TapWarpGamepad();
            first.transform.rotation = Quaternion.LookRotation(Vector3.left);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            Vector3 offset = _knight.Motor.FeetPosition - first.Motor.FeetPosition;
            Assert.That(Vector3.Dot(offset, -first.transform.forward), Is.GreaterThan(0.5f));
            Assert.That(Mathf.Abs(Vector3.Dot(offset, first.transform.right)), Is.LessThan(0.15f));
            Assert.That(offset.magnitude, Is.LessThan(2.5f));
            AssertHeldPosition(sister, _companion.GetComponent<CharacterActor3D>());
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
        }

        [UnityTest]
        public IEnumerator KnightWarp_ReleasingAndRemarkingTheSameEnemyBeforeFixedUpdate_InvalidatesTheQueuedWarp()
        {
            EquipKnightWarp();
            CharacterActor3D target = CreateWarpEnemy("Released mark", Vector3.forward * 4f);
            ConfigureLockSpellAndCamera();
            yield return null;
            Assert.IsTrue(_loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            Physics.SyncTransforms();
            SetWarpButton(GamepadButton.RightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);

            Vector3 departure = _knight.Motor.FeetPosition;
            TapWarpGamepad();
            SetWarpButton(GamepadButton.RightTrigger, false);
            Assert.That(_adapter.MultiLockTargets, Is.Empty);
            SetWarpButton(GamepadButton.RightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            yield return new WaitForFixedUpdate();

            AssertHeldPosition(departure, _knight);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Zero);
            Assert.IsFalse(_companion.IsCooperating);
        }

        [UnityTest]
        public IEnumerator KnightWarp_PaidRecastWhenFloorIsGone_LeavesMpAndCooldownIntact()
        {
            EquipKnightWarp();
            SetField(_companion, "followDistance", 10f);
            _companion.transform.position = Vector3.right * 4f;
            Physics.SyncTransforms();
            yield return null;
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
            yield return WaitForSupportToFinish();
            CharacterActor3D caster = _companion.GetComponent<CharacterActor3D>();
            GameManager.Data.GetResources(caster.Actor.Hash).currentMp = 25f;
            float cooldown = _companion.CooperationCooldownRemaining;
            Assert.That(cooldown, Is.Positive);
            _scene.GetRootGameObjects().Single(root => root.name == "Floor").GetComponent<BoxCollider>().enabled = false;
            Physics.SyncTransforms();
            Vector3 departure = _knight.Motor.FeetPosition;

            TapKeyboard();
            yield return new WaitForFixedUpdate();

            Assert.IsFalse(_companion.IsCooperating);
            Assert.That(Vector3.ProjectOnPlane(_knight.Motor.FeetPosition - departure, Vector3.up).magnitude,
                Is.LessThan(0.05f));
            Assert.That(GameManager.Data.GetVitals(caster.Actor.Hash).currentMp, Is.GreaterThanOrEqualTo(25f));
            Assert.That(_companion.CooperationCooldownRemaining, Is.LessThanOrEqualTo(cooldown));
        }

        [UnityTest]
        public IEnumerator KnightWarp_OccupiedSpaceBehindEnemy_RejectsEvenThoughTheMarkRemainsVisible()
        {
            EquipKnightWarp();
            CharacterActor3D target = CreateWarpEnemy("Enemy facing knight", Vector3.forward * 4f);
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            GameObject rock = new GameObject("Rock behind target");
            rock.transform.position = new Vector3(0f, 2f, 6.6f);
            rock.AddComponent<BoxCollider>().size = new Vector3(5f, 6f, 4.5f);
            ConfigureLockSpellAndCamera();
            yield return null;
            Assert.IsTrue(_loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            Physics.SyncTransforms();
            SetWarpButton(GamepadButton.RightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);

            Vector3 departure = _knight.Motor.FeetPosition;
            TapWarpGamepad();
            yield return new WaitForFixedUpdate();

            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            AssertHeldPosition(departure, _knight);
            Assert.That(_companion.CooperationCooldownRemaining, Is.Zero);
            Assert.IsFalse(_companion.IsCooperating);
        }

        [UnityTest]
        public IEnumerator KnightWarp_MarkedActorReplacedDuringPaidCastStart_DoesNotMoveOrPay()
        {
            EquipKnightWarp();
            CharacterActor3D target = CreateWarpEnemy("Marked enemy replaced on start", Vector3.forward * 3f);
            CharacterActor3D other = CreateWarpEnemy("Still marked enemy", new Vector3(7f, 0f, 3f));
            ConfigureLockSpellAndCamera();
            yield return null;
            TapWarpGamepad();
            yield return new WaitForFixedUpdate();
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
            yield return WaitForSupportToFinish();
            Assert.IsTrue(_loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            _input.camera.transform.position += Vector3.right * 2f;
            yield return MarkTwoEnemies(target, other);
            ActorRef mark = target.Actor;
            ActorRef caster = _companion.GetComponent<CharacterActor3D>().Actor;
            GameManager.Data.GetResources(caster.Hash).currentMp = 25f;
            Vector3 departure = _knight.Motor.FeetPosition;
            float cooldown = _companion.CooperationCooldownRemaining;
            long cast = 0;
            using var listener = GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (change.kind != ActionSignalKind.Started || change.execution.ownerRef != caster) { return; }
                cast = change.execution.instanceId;
                target.enabled = false;
                target.enabled = true;
            });

            TapWarpGamepad();
            yield return new WaitForFixedUpdate();

            Assert.That(cast, Is.Positive);
            Assert.AreNotEqual(mark, target.Actor);
            Assert.IsFalse(GameManager.Actions.Execution.TryGetInstance(cast, out _));
            Assert.IsFalse(_companion.IsCooperating);
            AssertHeldPosition(departure, _knight);
            Assert.That(GameManager.Data.GetVitals(caster.Hash).currentMp, Is.GreaterThanOrEqualTo(25f));
            Assert.That(_companion.CooperationCooldownRemaining, Is.LessThanOrEqualTo(cooldown));
        }

        [UnityTest]
        public IEnumerator KnightWarp_FirstMarkIsAlreadyDeadAtPress_UsesTheNextLiveMark()
        {
            EquipKnightWarp();
            CharacterActor3D dead = CreateWarpEnemy("Dies before the press", Vector3.forward * 4f);
            CharacterActor3D live = CreateWarpEnemy("Still alive", new Vector3(4f, 0f, 4f));
            ConfigureLockSpellAndCamera();
            yield return null;
            Assert.IsTrue(_loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            yield return MarkTwoEnemies(dead, live);
            GameManager.Data.GetResources(dead.Actor.Hash).currentHp = 0;

            TapWarpGamepad();
            yield return new WaitForFixedUpdate();

            Vector3 offset = _knight.Motor.FeetPosition - live.Motor.FeetPosition;
            Assert.That(Vector3.Dot(offset, -live.transform.forward), Is.GreaterThan(0.5f));
            Assert.That(Mathf.Abs(Vector3.Dot(offset, live.transform.right)), Is.LessThan(0.15f));
            Assert.That(offset.magnitude, Is.LessThan(2.5f));
            Assert.That(_companion.CooperationCooldownRemaining, Is.Positive);
        }

        [UnityTest]
        public IEnumerator CameraLock_WarpUsesTheFocusedEnemyWithoutAChargeAndRechecksThePress()
        {
            EquipKnightWarp();
            CharacterActor3D enemy = CreateWarpEnemy("Focused", Vector3.forward * 4f);
            ConfigureLockSpellAndCamera();
            yield return null;
            Assert.IsTrue(_loadout.TrySetWarpDestination(CooperationWarpDestination.BehindLockedEnemy));
            Physics.SyncTransforms();
            Toggle();
            Assert.AreEqual(enemy.Actor, _adapter.CameraLockTarget);
            Assert.IsEmpty(_adapter.MultiLockTargets);
            Vector3 start = _knight.Motor.FeetPosition;
            TapWarpGamepad();
            Toggle();
            Toggle();
            yield return new WaitForFixedUpdate();
            AssertHeldPosition(start, _knight);
            Assert.IsFalse(_companion.IsCooperating);
            TapWarpGamepad();
            yield return new WaitForFixedUpdate();
            Vector3 offset = _knight.Motor.FeetPosition - enemy.Motor.FeetPosition;
            Assert.That(Vector3.Dot(offset, -enemy.transform.forward), Is.GreaterThan(.5f));
            Assert.That(offset.magnitude, Is.LessThan(2.5f));

            void Toggle()
            {
                SetWarpButton(GamepadButton.RightStick, true);
                SetWarpButton(GamepadButton.RightStick, false);
            }
        }

        private IEnumerator MarkTwoEnemies(CharacterActor3D first, CharacterActor3D second)
        {
            Physics.SyncTransforms();
            SetWarpButton(GamepadButton.RightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { first.Actor, second.Actor }, _adapter.MultiLockTargets);
        }

        private CharacterActor3D CreateWarpEnemy(string name, Vector3 position)
        {
            CharacterActor3D enemy = CreateActor(name, position, CharacterFeature.Minion, CharacterBelong.Enemy);
            enemy.gameObject.layer = 8;
            enemy.gameObject.SetActive(true);
            return enemy;
        }

        private void ConfigureLockSpellAndCamera()
        {
            const int lockSpellId = 7390;
            Camera camera = new GameObject("Warp aiming camera").AddComponent<Camera>();
            camera.transform.position = new Vector3(0f, 1.2f, -10f);
            camera.orthographic = true;
            camera.orthographicSize = 6f;
            camera.pixelRect = new Rect(0f, 0f, 640f, 480f);
            _input.camera = camera;
            _input.SwitchCurrentControlScheme("Gamepad", _pad);
            _warpPadState = new GamepadState();
            AttackInfo spell = CreateShieldTestProjectile();
            spell.category = AttackCategory.Magic;
            spell.multiLockRange = 12f;
            spell.lockRadiusRatio = .45f;
            spell.attack3D.targetLayers = 1 << 8;
            spell.attack3D.obstructionLayers = 1;
            var option = new PlayerCombatLoadout3D.SpellOption();
            SetField(option, "itemId", lockSpellId);
            SetField(option, "attack", spell);
            SetField(_loadout, "spells", new[] { option });
            const int weaponId = 4277;
            EquipmentDefinition catalyst = ScriptableObject.CreateInstance<EquipmentDefinition>();
            _combatSettings.Add(catalyst);
            SetField(catalyst, "_isCatalyst", true);
            SetField(catalyst, "_weaponActions", new WeaponActions { heavy = spell });
            PlayerCombatLoadout3D.WeaponOption weapon = new();
            SetField(weapon, "itemId", weaponId);
            SetField(weapon, "equipment", catalyst);
            SetField(weapon, "attack", CreateShieldTestProjectile());
            SetField(_loadout, "weapons", new[] { weapon });
            Assert.AreEqual(1, GameManager.Inventory.Add(weaponId, ItemCategory.Weapon, 1, 1));
            Assert.IsTrue(_loadout.TryEquipWeapon(weaponId));
            Assert.That(GameManager.Inventory.Add(lockSpellId, ItemCategory.PlayerMagic, 1, 1), Is.EqualTo(1));
            Assert.IsTrue(_loadout.TryAssignSpell(0, lockSpellId));
        }

        private static void AssertHeldPosition(Vector3 previousFeet, CharacterActor3D actor)
        {
            Vector3 delta = actor.Motor.FeetPosition - previousFeet;
            Assert.That(Vector3.ProjectOnPlane(delta, Vector3.up).magnitude, Is.LessThan(0.02f),
                $"Unexpected horizontal movement {delta}");
            // A CharacterController initially touching the floor can settle by one skin width.
            Assert.That(Mathf.Abs(delta.y), Is.LessThanOrEqualTo(actor.Body.skinWidth + 0.01f));
        }

        private void SetWarpButton(GamepadButton button, bool pressed)
        {
            if (button == GamepadButton.RightTrigger) { _warpPadState.rightTrigger = pressed ? 1f : 0f; }
            else { _warpPadState = _warpPadState.WithButton(button, pressed); }
            InputSystem.QueueStateEvent(_pad, _warpPadState);
            InputSystem.Update();
        }

        private void TapWarpGamepad()
        {
            SetWarpButton(GamepadButton.DpadRight, true);
            SetWarpButton(GamepadButton.DpadRight, false);
        }
    }
}
