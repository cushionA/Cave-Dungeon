#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using static Game.Tests.PlayMode.SwordReachDiagnostics;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [System.Serializable]
        private sealed class ReachPlan
        {
            public string attackGuid, planId;
            public float fixedDeltaTime;
            public ReachTrial[] trials;
        }

        [System.Serializable]
        private sealed class ReachTrial
        {
            public string id;
            public float distance, angle = 0, height = 0, reachDelta = 0, stepScale;
            public bool wall = false, visual;
        }

        [System.Serializable]
        private sealed class ReachResult
        {
            public string id, planId, attackGuid, unity, visualRevision;
            public float fixedDeltaTime, targetRadius, targetHeight, advance, front, contactAdvance;
            public int activeTick = -1, contactTick = -1, damage, recoveryTick = -1, endTick = -1;
            public List<BladeSample> blade = new();
        }

        // 通常の回帰試験では装備中の初段の近距離と射程外だけを確認。比較時もマスタを変更しない。
        [UnityTest, Timeout(600000)]
        public IEnumerator ActionFeel_EquippedLightMeasuresReach()
        {
            string directory = System.Environment.GetEnvironmentVariable("CAVE_FEEL_DIR");
            AttackInfo source = _loadout.ResolveWeaponAttack();
            Assert.AreSame(_loadout.ResolveWeaponActions().lightCombo[0], source);
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(source));
            bool export = !string.IsNullOrEmpty(directory);
            string revision = AssetDatabase.GetAssetDependencyHash(k_Mock).ToString();
            ReachPlan plan = export
                ? JsonUtility.FromJson<ReachPlan>(File.ReadAllText(Path.Combine(directory, "plan.json")))
                : new ReachPlan
                {
                    planId = "smoke", attackGuid = guid, fixedDeltaTime = Time.fixedDeltaTime,
                    trials = new[] {
                        new ReachTrial { id = "near", distance = 2f, stepScale = 1f, visual = true },
                        new ReachTrial { id = "far", distance = 4.5f, stepScale = 1f }
                    }
                };
            Assert.AreEqual(guid, plan.attackGuid, "試験計画と実際の装備の初段が異なる");
            Assert.That(plan.fixedDeltaTime, Is.EqualTo(Time.fixedDeltaTime).Within(.000001f));
            Assert.AreEqual(AttackShape3D.Melee, source.attack3D.shape);
            Assert.IsNotEmpty(plan.trials);

            Transform sword = _rightArm.Find("Sword");
            Transform blade = sword.Find("Blade"), tip = sword.Find("Point");
            Vector3 origin = _knight.transform.position;
            Quaternion facing = _knight.transform.rotation;
            int hash = _knight.Actor.Hash;
            float stamina = GameManager.Data.GetVitals(hash).currentStamina;
            _knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D target = CreateTarget(origin + facing * Vector3.forward * 3f, 10000);
            GameObject wall = new("Reach test wall");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(wall, _mock);
            wall.layer = LayerMask.NameToLayer("Ground");
            wall.transform.SetPositionAndRotation(origin + facing * new Vector3(0, 1, 1.35f), facing);
            wall.AddComponent<BoxCollider>().size = new Vector3(3f, 2f, .1f);
            wall.SetActive(false);

            // 登録時に判定のスナップショットが作られるため、条件の違う技を使い回さない。
            Dictionary<(float, float), AttackInfo> variants = new();
            float oldDelta = Time.captureDeltaTime;
            using StreamWriter writer = export ? new StreamWriter(Path.Combine(directory, "observations.jsonl"), false) : null;
            try
            {
                if (export) { Time.captureDeltaTime = Time.fixedDeltaTime; }
                foreach (ReachTrial trial in plan.trials)
                {
                    (float, float) key = (trial.reachDelta, trial.stepScale);
                    AttackInfo attack = source;
                    if (key != (0f, 1f) && !variants.TryGetValue(key, out attack))
                    {
                        attack = Object.Instantiate(source);
                        variants.Add(key, attack);
                        // 手元側の端は固定し、前端だけを変える。
                        attack.attack3D.localCenter.z += trial.reachDelta * .5f;
                        attack.attack3D.halfExtents.z += trial.reachDelta * .5f;
                        attack.movement.speed *= trial.stepScale;
                        Assert.Positive(attack.attack3D.halfExtents.z);
                        Assert.GreaterOrEqual(attack.movement.speed, 0f);
                    }
                    wall.SetActive(trial.wall);
                    ExpeditionSavePoint3D.PlaceKnight(_knight, origin, facing);
                    Vector3 offset = Quaternion.Euler(0, trial.angle, 0) * Vector3.forward * trial.distance;
                    target.Body.enabled = false;
                    target.transform.position = origin + facing * offset + Vector3.up * trial.height;
                    target.Body.enabled = true;
                    Physics.SyncTransforms();
                    GameManager.SampleCharacterSpatial(target);
                    GameManager.Data.GetResources(hash).currentStamina = stamina;
                    GameManager.Data.GetResources(target.Actor.Hash).currentHp = 10000;
                    _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                    Assert.IsTrue(_knight.Motor.IsGrounded, trial.id);
                    ReachResult result = new()
                    {
                        id = trial.id, planId = plan.planId, attackGuid = guid, unity = Application.unityVersion,
                        visualRevision = revision,
                        fixedDeltaTime = Time.fixedDeltaTime, targetRadius = target.Body.radius,
                        targetHeight = target.Body.height, front = attack.attack3D.localCenter.z + attack.attack3D.halfExtents.z
                    };
                    int initial = Hp(target);
                    int tick = 0;
                    void Contact(DamageResult damage, int from, int to)
                    {
                        if (from != hash || to != target.Actor.Hash || result.contactTick >= 0) { return; }
                        result.contactTick = tick;
                        result.contactAdvance = Vector3.Dot(_knight.transform.position - origin, facing * Vector3.forward);
                    }
                    GameManager.Events.OnDamageDealtEvent += Contact;
                    try
                    {
                        yield return new WaitForFixedUpdate();
                        Assert.IsTrue(GameManager.Actions.ExecutePlayerAttack3D(_knight, attack, false,
                            out long instance, isLightOpener: true), trial.id);
                        for (tick = 1; tick <= 150; ++tick)
                        {
                            if (GameManager.Actions.TryGetForwardAttackMotion3D(_knight.Actor, Time.fixedDeltaTime, out Vector3 velocity))
                            {
                                _knight.Motor.SimulateVelocityStep(velocity, Time.fixedDeltaTime, keepFacing: true);
                            }
                            _execution.Tick(Time.fixedDeltaTime);
                            GameManager.Actions.Tick();
                            GameManager.Actions.Present();
                            if (!_execution.TryGetInstance(instance, out ActionExecution action))
                            {
                                result.endTick = tick;
                                break;
                            }
                            if (action.phase == AnimationPhase.Active && result.activeTick < 0) { result.activeTick = tick; }
                            if (trial.visual && action.phase != AnimationPhase.Recovery)
                            {
                                yield return null;
                                Assert.IsTrue(_presentation.HasMotion(instance));
                                Assert.IsTrue(tip.gameObject.activeInHierarchy);
                                result.blade.Add(SampleBlade(blade, tip, target.Body, origin, facing, tick, action.phase));
                            }
                            if (action.phase == AnimationPhase.Recovery && result.recoveryTick < 0) { result.recoveryTick = tick; }
                            yield return new WaitForFixedUpdate();
                        }
                    }
                    finally { GameManager.Events.OnDamageDealtEvent -= Contact; }
                    Assert.Positive(result.endTick, trial.id);
                    Assert.Positive(result.activeTick, trial.id);
                    result.damage = initial - Hp(target);
                    result.advance = Vector3.Dot(_knight.transform.position - origin, facing * Vector3.forward);
                    if (export) { writer.WriteLine(JsonUtility.ToJson(result)); }
                    else
                    {
                        Assert.AreEqual(trial.id == "near", result.contactTick >= 0, trial.id);
                        Assert.AreEqual(trial.id == "near", result.damage > 0, trial.id);
                        if (trial.visual) { Assert.IsNotEmpty(result.blade); }
                    }
                }
            }
            finally
            {
                Time.captureDeltaTime = oldDelta;
                foreach (AttackInfo attack in variants.Values) { Object.Destroy(attack); }
            }
        }

        private static readonly float[] s_ReachControls = { 3.15f, 3.35f };

        // 装備の解決と入力側の踏み込みも通す。行動を進めずに固定更新だけ複数回流さない。
        [UnityTest]
        public IEnumerator ActionFeel_GamepadConfirmsStandingReach([ValueSource(nameof(s_ReachControls))] float distance)
        {
            Vector3 origin = _knight.transform.position;
            Quaternion facing = _knight.transform.rotation;
            Transform sword = _rightArm.Find("Sword");
            CharacterActor3D target = CreateTarget(origin + facing * Vector3.forward * distance);
            int initial = Hp(target);
            float oldDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = Time.fixedDeltaTime;
            try { yield return PressAndMeasure(distance, target, origin, facing, sword, initial); }
            finally { Time.captureDeltaTime = oldDelta; }
        }

        private IEnumerator PressAndMeasure(float distance, CharacterActor3D target, Vector3 origin, Quaternion facing,
            Transform sword, int initial)
        {
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.RightShoulder));
            for (int wait = 0; wait < 30 && !_execution.GetPrimary(_knight.Actor.Hash, out _); ++wait)
            {
                yield return new WaitForFixedUpdate();
            }
            long id = AnticipatingInstance();
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            PadControl row = new()
            {
                distance = distance, unity = Application.unityVersion, fixedDeltaTime = Time.fixedDeltaTime,
                attackGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(_loadout.ResolveWeaponAttack())),
                targetRadius = target.Body.radius, targetHeight = target.Body.height
            };
            for (int tick = 1; tick <= 20; tick++)
            {
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
                GameManager.Actions.Present();
                Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution action));
                if (action.phase == AnimationPhase.Recovery) { break; }
                if (action.phase == AnimationPhase.Active && row.activeTick < 0) { row.activeTick = tick; }
                if (Hp(target) < initial && row.contactTick < 0) { row.contactTick = tick; }
                // 自動入力が進める身体と手動で進める行動を 1:1 に保つ。次の物理更新で
                // 既に進んだ分だけ、前の描画姿勢を計測時の座標へ戻す。
                Vector3 position = _knight.transform.position;
                yield return new WaitForFixedUpdate();
                Vector3 motion = _knight.transform.position - position;
                row.blade.Add(SampleBlade(sword.Find("Blade"), sword.Find("Point"), target.Body,
                    origin, facing, tick, action.phase, motion));
                string capture = System.Environment.GetEnvironmentVariable("CAVE_FEEL_CAPTURE");
                if (tick == row.contactTick && !string.IsNullOrEmpty(capture))
                {
                    CaptureContact(capture, origin, facing, _knight.transform, sword.Find("Blade"), target.Body);
                }
            }
            row.damage = initial - Hp(target);
            row.advance = Vector3.Dot(_knight.transform.position - origin, facing * Vector3.forward);
            string directory = System.Environment.GetEnvironmentVariable("CAVE_FEEL_DIR");
            if (!string.IsNullOrEmpty(directory))
            {
                string label = distance.ToString(System.Globalization.CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(directory, $"pad-{label}.json"), JsonUtility.ToJson(row));
            }
            Assert.That(row.advance, Is.EqualTo(1f).Within(.03f));
            Assert.Positive(row.activeTick);
            Assert.AreEqual(distance == s_ReachControls[0], row.damage > 0, "静止初段の近側・遠側の回帰試験");
        }

        [System.Serializable]
        private sealed class DodgeProbe
        {
            public int inputTick, recoveryTick;
            public float remaining, window;
            public bool dodged;
        }

        private static readonly int[] s_DodgeOffsets = { -1, 0, 1 };

        // 物理ステップの丸めを含む実行中の残り時間と、押して離した入力の結果を突き合わせる。
        [UnityTest]
        public IEnumerator ActionFeel_OpenerDodgeBuffer([ValueSource(nameof(s_DodgeOffsets))] int offset)
        {
            yield return Press(GamepadButton.RightShoulder);
            long id = AnticipatingInstance();
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution strike));
            Assert.IsTrue(GameManager.Actions.TryGetAttackSettings(id, out AttackExecutionSettings settings));
            float dt = Time.fixedDeltaTime;
            float recovery = strike.definition.anticipationDuration + strike.definition.activeDuration;
            float window = settings.DodgeBufferBeforeRecovery;
            int boundary = Mathf.RoundToInt((recovery - window) / dt);
            int tick = boundary + offset;
            for (int i = 0; i < tick; ++i) { _execution.Tick(dt); }
            Assert.IsTrue(_execution.TryGetInstance(id, out strike));
            Assert.AreEqual(AnimationPhase.Active, strike.phase);
            float remaining = strike.definition.activeDuration - strike.phaseElapsed;
            yield return TapDodge(false);
            Assert.IsFalse(GameManager.Actions.IsDodging(_knight.Actor.Hash));
            int index = tick;
            while (strike.phase == AnimationPhase.Active && index < tick + Mathf.CeilToInt(recovery / dt) + 1)
            {
                _execution.Tick(dt);
                ++index;
                Assert.IsTrue(_execution.TryGetInstance(id, out strike));
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(AnimationPhase.Recovery, strike.phase);
            bool dodged = GameManager.Actions.IsDodging(_knight.Actor.Hash);
            string directory = System.Environment.GetEnvironmentVariable("CAVE_FEEL_DIR");
            if (!string.IsNullOrEmpty(directory))
            {
                DodgeProbe probe = new()
                {
                    inputTick = tick, recoveryTick = index, remaining = remaining, window = window, dodged = dodged
                };
                File.WriteAllText(Path.Combine(directory, $"dodge-{tick}.json"), JsonUtility.ToJson(probe));
            }
            // 境界ちょうどは浮動小数点の丸めも含めて報告し、前後の結果を回帰条件にする。
            if (offset != 0) { Assert.AreEqual(offset > 0, dodged); }
        }

    }

    internal static class SwordReachDiagnostics
    {
        [System.Serializable]
        internal struct BladeSample
        {
            public int tick;
            public Vector3 tip;
            public string phase;
            public float gap, forwardEdge;
        }

        [System.Serializable]
        internal sealed class PadControl
        {
            public string attackGuid, unity;
            public float distance, fixedDeltaTime, advance, targetRadius, targetHeight;
            public int activeTick = -1, contactTick = -1, damage;
            public List<BladeSample> blade = new();
        }

        // 元の標的は描画を持たない。接触済みの時点でだけ同じ大きさの表示用カプセルを置く。
        internal static void CaptureContact(string path, Vector3 origin, Quaternion facing, Transform knight, Transform blade,
            CharacterController body)
        {
            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            marker.GetComponent<Collider>().enabled = false;
            marker.transform.position = body.transform.TransformPoint(body.center);
            marker.transform.localScale = new Vector3(body.radius * 2, body.height * .5f, body.radius * 2);
            marker.GetComponent<Renderer>().sharedMaterial = blade.GetComponent<Renderer>().sharedMaterial;
            Camera camera = new GameObject("Reach side view").AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = 1.45f;
            camera.transform.SetPositionAndRotation(origin + facing * new Vector3(3.8f, 1.02f, 1.75f),
                facing * Quaternion.LookRotation(Vector3.left));
            camera.farClipPlane = 5.2f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.08f, .12f, .17f);
            RenderTexture previous = RenderTexture.active;
            RenderTexture buffer = RenderTexture.GetTemporary(1280, 720, 24, RenderTextureFormat.ARGB32);
            Texture2D frame = new(buffer.width, buffer.height, TextureFormat.RGB24, false);
            List<Renderer> hidden = new();
            try
            {
                foreach (Renderer other in Object.FindObjectsByType<Renderer>())
                {
                    if (other.forceRenderingOff || other.transform.IsChildOf(knight)
                        || other.gameObject == marker) { continue; }
                    other.forceRenderingOff = true;
                    hidden.Add(other);
                }
                camera.targetTexture = buffer;
                camera.Render();
                RenderTexture.active = buffer;
                frame.ReadPixels(new Rect(0, 0, buffer.width, buffer.height), 0, 0);
                File.WriteAllBytes(path, frame.EncodeToPNG());
            }
            finally
            {
                foreach (Renderer other in hidden) { if (other) { other.forceRenderingOff = false; } }
                camera.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(buffer);
                Object.Destroy(frame);
                Object.Destroy(camera.gameObject);
                Object.Destroy(marker);
            }
        }

        internal static BladeSample SampleBlade(Transform blade, Transform tip, CharacterController body,
            Vector3 origin, Quaternion facing, int tick, AnimationPhase phase, Vector3 motion = default)
        {
            Quaternion inverse = Quaternion.Inverse(facing);
            float edge = float.NegativeInfinity;
            // モックの刃と剣先は立方体。8隅の最大値で見た目の前端を求める。
            foreach (Transform part in new[] { blade, tip })
            {
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new((i & 1) - .5f, ((i >> 1) & 1) - .5f, ((i >> 2) & 1) - .5f);
                    edge = Mathf.Max(edge, (inverse * (part.TransformPoint(corner) - motion - origin)).z);
                }
            }
            return new BladeSample
            {
                tick = tick, phase = phase.ToString(), tip = inverse * (tip.position - motion - origin), forwardEdge = edge,
                gap = BladeGap(blade, tip, body, motion)
            };
        }

        // 刃の中心線と先端を標本化。描画メッシュ全体の交差や画面表示時刻とは区別する。
        private static float BladeGap(Transform blade, Transform tip, CharacterController body, Vector3 motion)
        {
            Vector3 centre = body.transform.TransformPoint(body.center);
            float halfAxis = body.height * .5f - body.radius;
            float gap = float.PositiveInfinity;
            for (int i = 0; i <= 16; ++i)
            {
                Vector3 point = i == 16 ? tip.position : blade.TransformPoint(0f, i / 15f - .5f, 0f);
                Vector3 delta = point - motion - centre;
                delta.y -= Mathf.Clamp(delta.y, -halfAxis, halfAxis);
                gap = Mathf.Min(gap, delta.magnitude - body.radius);
            }
            return gap;
        }
    }
}
#endif
