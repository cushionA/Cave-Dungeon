#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredGrip_KeyboardSwitchAndMouseGuard_ShowTheEquippedSwordGrip()
        {
            using var routing = new ModalTestInput();
            Keyboard keyboard = AddDeviceBeforeLoad<Keyboard>();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            var loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            var animator = knight.AnimationController.GetComponent<Animator>();
            Transform left = knight.transform.Find("Knight pose/Left arm/Gauntlet");
            Transform right = knight.transform.Find("Knight pose/Right arm/Gauntlet");
            Transform sword = knight.transform.Find("Knight pose/Right arm/Sword");
            Assert.IsTrue(sword.gameObject.activeInHierarchy);
            Assert.IsFalse(knight.transform.Find("Knight pose/Left arm/Practice shield").gameObject.activeInHierarchy);

            yield return Guard(GripMode.OneHanded);
            yield return SwitchGrip();
            yield return Guard(GripMode.TwoHanded);
            yield return SwitchGrip();
            yield return Guard(GripMode.OneHanded);

            IEnumerator SwitchGrip()
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.G));
                InputSystem.Update();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
            }

            IEnumerator Guard(GripMode grip)
            {
                Assert.AreEqual(grip, loadout.CurrentGrip);
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right, true));
                InputSystem.Update();
                yield return WaitForPose("Guard");
                Assert.IsTrue(GameManager.Data.GetDefenseState(knight.Actor.Hash).isGuarding);
                float separation = Vector3.Distance(left.position, right.position);
                if (grip == GripMode.OneHanded)
                {
                    Assert.That(separation, Is.GreaterThan(0.4f));
                    Vector3 tip = knight.transform.InverseTransformPoint(sword.Find("Point").position);
                    Vector3 shoulder = knight.transform.InverseTransformPoint(right.parent.position);
                    Vector3 guardHand = knight.transform.InverseTransformPoint(left.position);
                    Assert.Greater(guardHand.z, shoulder.z + 0.25f, "Block in front with the free arm.");
                    Assert.Greater(tip.y, shoulder.y, "Raise the blade above the shoulder to block.");
                    Assert.Greater(tip.x, shoulder.x, "Keep the one-handed blade visible on the right.");
                }
                else
                {
                    Assert.That(separation, Is.InRange(0.10f, 0.23f));
                }
                InputSystem.QueueStateEvent(mouse, new MouseState());
                InputSystem.Update();
                yield return WaitForPose("Idle");
            }

            WaitUntil WaitForPose(string state) => new WaitUntil(
                () => !animator.IsInTransition(0) && animator.GetCurrentAnimatorStateInfo(0).IsName(state),
                System.TimeSpan.FromSeconds(3), () => Assert.Fail($"Expected {state} for {loadout.CurrentGrip}"));
        }

        [UnityTest]
        public IEnumerator AuthoredGrip_KeyboardHeavyAndMouseGuardUseDistinctActionsWithoutShield()
        {
            using var routing = new ModalTestInput();
            Keyboard keyboard = AddDeviceBeforeLoad<Keyboard>();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var player = knight.GetComponent<PlayerInput>();
            player.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            int owner = knight.Actor.Hash;
            var execution = GameManager.Actions.Execution;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.X));
            InputSystem.Update();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(execution.GetPrimary(owner, out ActionExecution heavy));
            Assert.AreEqual(25, heavy.definition.staminaCost);
            for (int i = 0; i < 60 && execution.TryGetInstance(heavy.instanceId, out _); i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsFalse(execution.TryGetInstance(heavy.instanceId, out _));

            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right, true));
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Q));
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(execution.GetPrimary(owner, out ActionExecution art));
            Assert.AreEqual(5, art.definition.mpCost);
            Assert.AreEqual(12, art.definition.staminaCost);
        }

        [UnityTest]
        public IEnumerator AuthoredGrip_RightStickScalesSwordDamageAndWeaponChangeOrLoadRestoresOneHandedAttack()
        {
            using ModalTestInput routing = new ModalTestInput();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            Keyboard keyboard = AddDeviceBeforeLoad<Keyboard>();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerInput player = knight.GetComponent<PlayerInput>();
            player.SwitchCurrentControlScheme("Gamepad", pad);
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            int hash = knight.Actor.Hash;
            Assert.IsTrue(loadout.TryAssignWeapon(1, 4202));
            Assert.IsTrue(loadout.TrySelectWeaponSlot(1));
            int crossbowAttack = Slash();

            // 仮の剣にはSTR補正がないため、このシーンの装備候補だけに複製を差し込む。
            PlayerCombatLoadout3D.WeaponOption sword = loadout.Weapons.Single(item => item.ItemId == 4201);
            EquipmentDefinition original = sword.Equipment;
            EquipmentDefinition scaled = Object.Instantiate(original);
            const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
            FieldInfo equipment = typeof(PlayerCombatLoadout3D.WeaponOption).GetField("equipment", fields);
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(
                CharacterBelong.Enemy, CharacterFeature.Minion, maxHp: 5000);
            CharacterActor3D target = TestSceneHelper.CreateActor3D(info, knight.transform.position + Vector3.forward * 2f);
            try
            {
                EquipmentStatModifiers modifiers = scaled.StatModifiers;
                modifiers.attributes.str = 20;
                modifiers.attackBonus.slash = 100;
                modifiers.strengthScaling = 1f;
                typeof(EquipmentDefinition).GetField("_statModifiers", fields).SetValue(scaled, modifiers);
                equipment.SetValue(sword, scaled);
                Assert.IsTrue(loadout.TrySelectWeaponSlot(0));
                yield return null;
                int strength = GameManager.Data.GetAttributes(hash).str;
                int oneHanded = Slash();
                int twoHanded = oneHanded + strength / 2;
                Assert.Greater(twoHanded, oneHanded);
                Assert.IsNotNull(GameManager.Saves.Save(0));
                int damage = Strike();
                Assert.Greater(damage, 0);

                yield return SwitchGrip();
                AssertSword(GripMode.TwoHanded, twoHanded);
                int boosted = Strike();
                TestContext.WriteLine($"STR {strength}, slash {oneHanded} -> {Slash()}, damage {damage} -> {boosted}");
                Assert.Greater(boosted, damage);

                player.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.G));
                InputSystem.Update();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                AssertSword(GripMode.OneHanded, oneHanded);
                Assert.AreEqual(damage, Strike());

                player.SwitchCurrentControlScheme("Gamepad", pad);
                yield return SwitchGrip();
                AssertSword(GripMode.TwoHanded, twoHanded);
                Assert.IsTrue(loadout.TrySelectWeaponSlot(1));
                Assert.AreEqual(GripMode.OneHanded, GameManager.Data.GetEquipmentStatus(hash).gripMode);
                Assert.AreEqual(crossbowAttack, Slash());
                Assert.IsTrue(loadout.TrySelectWeaponSlot(0));
                AssertSword(GripMode.OneHanded, oneHanded);

                yield return SwitchGrip();
                AssertSword(GripMode.TwoHanded, twoHanded);
                Assert.IsTrue(GameManager.Saves.Load(0));
                yield return null;
                AssertSword(GripMode.OneHanded, oneHanded);

                void AssertSword(GripMode grip, int expected)
                {
                    Assert.AreEqual(4201, loadout.CurrentWeaponId);
                    Assert.AreEqual(grip, GameManager.Data.GetEquipmentStatus(hash).gripMode);
                    Assert.AreEqual(strength, GameManager.Data.GetAttributes(hash).str);
                    Assert.AreEqual(expected, Slash());
                }
            }
            finally
            {
                equipment.SetValue(sword, original);
                Object.Destroy(scaled);
                Object.Destroy(target.gameObject);
                Object.Destroy(info);
            }

            int Slash() => GameManager.Data.GetCombatStats(hash).attack.slash;

            int Strike()
            {
                AttackMotionData motion = CombatDataHelper.BuildMotionData(loadout.ResolveWeaponAttack());
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(hash, motion, GameManager.Data,
                    GameManager.Actors, out AttackContext context));
                DamageData hit = CombatDataHelper.BuildDamageData(hash, target.Actor.Hash, motion, context.AttackStats);
                context.ApplyTo(ref hit, target.Actor);
                return target.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, knight.transform.position).totalDamage;
            }

            IEnumerator SwitchGrip()
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightStick));
                InputSystem.Update();
                yield return new WaitForSecondsRealtime(.42f);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
            }
        }
    }
}
#endif
