#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using static Game.Tests.PlayMode.SwordReachDiagnostics;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        private static readonly float[] s_CampControls = { 3.15f, 3.24f, 3.25f, 3.35f };

        // 野営地の通常のシミュレーションと装備を通す。試験側で移動や行動時計は進めない。
        [UnityTest]
        public IEnumerator DawnReach_StandingLightAtCamp([ValueSource(nameof(s_CampControls))] float distance)
        {
            using var routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            float oldDelta = Time.captureDeltaTime;
            var info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Enemy, CharacterFeature.Minion, 100);
            try
            {
                Time.captureDeltaTime = Time.fixedDeltaTime;
                PlaceAt(-12f);
                _knight.GetComponent<PlayerCharacterInput3D>().enabled = true;
                PlayerInput input = _knight.GetComponent<PlayerInput>();
                input.neverAutoSwitchControlSchemes = true;
                input.SwitchCurrentControlScheme("Gamepad", pad);
                yield return new WaitForFixedUpdate();
                for (int i = 0; i < 15 && !_knight.Motor.IsGrounded; i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsTrue(_knight.Motor.IsGrounded);
                Vector3 origin = _knight.transform.position;
                Quaternion facing = _knight.transform.rotation;
                AttackInfo attack = _knight.GetComponent<PlayerCombatLoadout3D>().ResolveWeaponAttack();
                Transform sword = _knight.transform.Find("Knight pose/Right arm/Sword");
                Vector3 position = origin + facing * Vector3.forward * distance;
                CharacterActor3D target = TestSceneHelper.CreateActor3D(info, position);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(target.gameObject, _entrance);
                target.gameObject.layer = LayerMask.NameToLayer("Enemy");
                CharacterController body = target.Body;
                body.height = 1.6f;
                body.radius = .3f;
                body.center = Vector3.up * .8f;
                Physics.SyncTransforms();
                int initial = GameManager.Data.GetVitals(target.Actor.Hash).currentHp;
                PadControl row = new()
                {
                    distance = distance, unity = Application.unityVersion, fixedDeltaTime = Time.fixedDeltaTime,
                    attackGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(attack)),
                    targetHeight = body.height, targetRadius = body.radius
                };
                string directory = System.Environment.GetEnvironmentVariable("CAVE_FEEL_DIR");
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightShoulder));
                int tick = 0;
                for (int wait = 0; wait < 60; ++wait)
                {
                    yield return new WaitForFixedUpdate();
                    if (!GameManager.Actions.Execution.GetPrimary(_knight.Actor.Hash, out ActionExecution action))
                    {
                        if (tick > 0) { break; }
                        continue;
                    }
                    if (tick == 0) { InputSystem.QueueStateEvent(pad, new GamepadState()); }
                    if (action.phase == AnimationPhase.Recovery) { break; }
                    ++tick;
                    int lost = initial - GameManager.Data.GetVitals(target.Actor.Hash).currentHp;
                    if (row.activeTick < 0 && action.phase == AnimationPhase.Active) { row.activeTick = tick; }
                    if (row.contactTick < 0 && lost > 0)
                    {
                        row.contactTick = tick;
                        if (distance == s_CampControls[0] && !string.IsNullOrEmpty(directory)
                            && !string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("CAVE_FEEL_CAPTURE")))
                        {
                            CaptureContact(Path.Combine(directory, "camp.png"), origin, facing, _knight.transform,
                                sword.Find("Blade"), body);
                        }
                    }
                    row.blade.Add(SampleBlade(sword.Find("Blade"), sword.Find("Point"), body, origin, facing,
                        tick, action.phase));
                }
                row.damage = initial - GameManager.Data.GetVitals(target.Actor.Hash).currentHp;
                row.advance = Vector3.Dot(_knight.transform.position - origin, facing * Vector3.forward);
                if (!string.IsNullOrEmpty(directory))
                {
                    string label = distance.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    File.WriteAllText(Path.Combine(directory, $"camp-{label}.json"), JsonUtility.ToJson(row));
                }
                Assert.Positive(row.activeTick);
                Assert.That(row.advance, Is.EqualTo(1f).Within(.03f));
                // 境界付近の二点は観測用。外側の対照だけを固定した回帰条件とする。
                if (distance == s_CampControls[0]) { Assert.Positive(row.damage); }
                if (distance == s_CampControls[s_CampControls.Length - 1]) { Assert.Zero(row.damage); }
            }
            finally
            {
                Time.captureDeltaTime = oldDelta;
                InputSystem.RemoveDevice(pad);
                Object.Destroy(info);
            }
        }
    }
}
#endif
