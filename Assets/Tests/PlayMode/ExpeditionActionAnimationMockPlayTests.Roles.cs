#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [System.Serializable]
        private sealed class RolePlan
        {
            public string planId;
            public float fixedDeltaTime;
            public RoleSource[] profiles;
            public RoleSource enemy;
            public RoleTrial[] trials;
        }

        [System.Serializable]
        private sealed class RoleSource
        {
            public string id, actor, path, guid, motionGuid;
            public bool prototype, superArmor;
            public float front, step, evadeSeconds, multiplier, pre, active, recovery;
        }

        [System.Serializable]
        private sealed class RoleTrial
        {
            public string id, profile, policy, kind;
            public float distance, angle, stop;
            public int planned, ticks, threatEvery;
        }

        [System.Serializable]
        private sealed class RoleResult
        {
            public string planId, id, guid, actor, unity;
            public float fixedDeltaTime, stamina, mana, advance, startDistance;
            public int attacks, rejected, opportunities, firstTick = -1, firstHit = -1;
            public int hits, damage, approaches, elapsed, threats, incoming, taken, firstThreat = -1;
            public bool invulnerable, returnedHit;
        }

        private static AttackInfo RoleAttack(RoleSource profile, List<Object> copies)
        {
            AttackInfo asset = AssetDatabase.LoadAssetAtPath<AttackInfo>(profile.path);
            Assert.IsNotNull(asset, profile.path);
            Assert.AreEqual(profile.guid, AssetDatabase.AssetPathToGUID(profile.path));
            Assert.AreEqual(profile.motionGuid, AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset.motion)));
            if (!profile.prototype && !profile.superArmor) { return asset; }

            // 仮技の受付・移動・無敵は実際の行動系に処理させる。モーションの共有先は変更しない。
            AttackInfo variant = Object.Instantiate(asset);
            copies.Add(variant);
            if (profile.superArmor)
            {
                // 先手で止められない相手への対照。測定中の敵の一技に限定する。
                variant.actionEffects = asset.actionEffects.Append(new ActionEffect
                {
                    type = ActionEffectType.SuperArmor, startTime = 0f,
                    duration = profile.pre + profile.active + profile.recovery
                }).ToArray();
                return variant;
            }
            variant.motion = Object.Instantiate(asset.motion);
            copies.Add(variant.motion);
            variant.motion.info.preMotionDuration = profile.pre;
            variant.motion.info.activeMotionDuration = profile.active;
            variant.motion.info.recoveryDuration = profile.recovery;
            variant.attack3D.localCenter.z = variant.attack3D.halfExtents.z = profile.front * .5f;
            variant.movement.speed = profile.step == 0f ? 0f : profile.step / asset.movement.duration;
            variant.forwardLightExtraTime = variant.sprintLightExtraTime = 0;
            variant.damageMultiplier = profile.multiplier;
            var effects = asset.actionEffects.Where(effect => effect.type != ActionEffectType.Invincible);
            if (profile.evadeSeconds > 0f)
            {
                effects = effects.Append(new ActionEffect
                {
                    type = ActionEffectType.Invincible, startTime = 0f, duration = profile.evadeSeconds
                });
            }
            variant.actionEffects = effects.ToArray();
            return variant;
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator CombatRoles_CompareRangeAndExposure()
        {
            string directory = System.Environment.GetEnvironmentVariable("CAVE_ROLE_DIR");
            if (string.IsNullOrEmpty(directory))
            {
                // 通常の回帰では最小条件で、短い攻撃が勝手に前進しないことと無敵の有無を確認。
                yield return RoleSmoke();
                yield break;
            }
            RolePlan plan = JsonUtility.FromJson<RolePlan>(File.ReadAllText(Path.Combine(directory, "plan.json")));
            using StreamWriter writer = new(Path.Combine(directory, "observations.jsonl"), false);
            writer.AutoFlush = true;
            yield return RunRoles(plan, result => writer.WriteLine(JsonUtility.ToJson(result)));
        }

        private IEnumerator RunRoles(RolePlan plan, System.Action<RoleResult> record)
        {
            Assert.That(plan.fixedDeltaTime, Is.EqualTo(Time.fixedDeltaTime).Within(.000001f));
            _knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D sister = _mock.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<CharacterActor3D>(true))
                .Single(actor => actor.name == "[PLACEHOLDER] Expedition sister");
            sister.GetComponent<CompanionController3D>().enabled = false;
            // 模擬戦の他の個体、段差や壁が射程に影響しない専用の平面。
            Vector3 start = new(0, 60f, 0);
            GameObject floor = new("Combat roles test floor");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(floor, _mock);
            floor.layer = LayerMask.NameToLayer("Ground");
            floor.transform.position = start - Vector3.up * .5f;
            floor.AddComponent<BoxCollider>().size = new Vector3(60f, 1, 60f);
            CharacterActor3D target = CreateTarget(start + Vector3.forward * 3f, 10000);
            List<Object> copies = new();
            Dictionary<string, AttackInfo> attacks = new();
            Dictionary<string, RoleSource> sources = new();
            CharacterResources knightInitial = GameManager.Data.GetResources(_knight.Actor.Hash);
            CharacterResources sisterInitial = GameManager.Data.GetResources(sister.Actor.Hash);
            CharacterResources targetInitial = GameManager.Data.GetResources(target.Actor.Hash);
            float originalDelta = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = Time.fixedDeltaTime;
                AttackInfo reply = RoleAttack(plan.enemy, copies);
                foreach (RoleSource source in plan.profiles)
                {
                    CharacterActor3D user = source.actor == "knight" ? _knight : sister;
                    Assert.AreNotEqual(0, reply.attack3D.targetLayers.value & (1 << user.gameObject.layer), source.id);
                    if (source.actor == "sister") { Assert.IsTrue(sister.IsAlive); }
                    attacks.Add(source.id, RoleAttack(source, copies));
                    sources.Add(source.id, source);
                }
                foreach (RoleTrial trial in plan.trials)
                {
                    RoleSource source = sources[trial.profile];
                    bool knight = source.actor == "knight";
                    CharacterActor3D actor = knight ? _knight : sister;
                    ExpeditionSavePoint3D.PlaceKnight(knight ? sister : _knight, start + Vector3.left * 24, Quaternion.identity);
                    GameManager.Data.GetResources(actor.Actor.Hash) = knight ? knightInitial : sisterInitial;
                    GameManager.Data.GetResources(target.Actor.Hash) = targetInitial;
                    Vector3 offset = Quaternion.Euler(0, trial.angle, 0) * Vector3.forward * trial.distance;
                    ExpeditionSavePoint3D.PlaceKnight(target, start + offset, Quaternion.LookRotation(-offset));
                    ExpeditionSavePoint3D.PlaceKnight(actor, start, Quaternion.identity);
                    for (int i = 0; i < 15 && (!actor.Motor.IsGrounded || !target.Motor.IsGrounded); ++i)
                    {
                        if (!actor.Motor.IsGrounded) { actor.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
                        if (!target.Motor.IsGrounded) { target.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
                    }
                    Assert.IsTrue(actor.Motor.IsGrounded && target.Motor.IsGrounded,
                        $"{source.id}/{trial.id} {actor.transform.position} {target.transform.position}");
                    Physics.SyncTransforms();
                    GameManager.SampleCharacterSpatial(actor);
                    GameManager.SampleCharacterSpatial(target);
                    RoleResult row = new()
                    {
                        planId = plan.planId, id = trial.id, guid = source.guid, actor = source.actor,
                        fixedDeltaTime = Time.fixedDeltaTime, unity = Application.unityVersion
                    };
                    yield return RunRoleTrial(trial, actor, attacks[trial.profile], target, reply, row);
                    record(row);
                    GameManager.Projectiles3D.ClearAll();
                    if (_execution.GetPrimary(actor.Actor.Hash, out ActionExecution current)) { _execution.Cancel(current.instanceId, true); }
                    if (_execution.GetPrimary(target.Actor.Hash, out current)) { _execution.Cancel(current.instanceId, true); }
                    yield return new WaitForFixedUpdate();
                }
            }
            finally
            {
                Time.captureDeltaTime = originalDelta;
                foreach (Object copy in copies) { Object.Destroy(copy); }
            }
        }

        private IEnumerator RunRoleTrial(RoleTrial trial, CharacterActor3D actor, AttackInfo attack,
            CharacterActor3D target, AttackInfo reply, RoleResult result)
        {
            bool single = trial.kind == "single";
            bool repeated = trial.kind == "exchange" || trial.policy == "rush";
            int owner = actor.Actor.Hash, foe = target.Actor.Hash;
            float dt = Time.fixedDeltaTime;
            Vector3 origin = actor.transform.position;
            result.startDistance = Vector3.ProjectOnPlane(origin - target.transform.position, Vector3.up).magnitude;
            long response = 0;
            int tick = 0;
            void Damage(DamageResult hit, int from, int to)
            {
                if (from == owner && to == foe)
                {
                    if (result.firstHit < 0) { result.firstHit = tick; }
                    ++result.hits;
                    result.damage += hit.hpLost;
                    if (result.firstThreat >= 0 && hit.hpLost > 0) { result.returnedHit = true; }
                }
                if (from == foe && to == owner)
                {
                    ++result.incoming;
                    result.taken += hit.hpLost;
                }
            }
            GameManager.Events.OnDamageDealtEvent += Damage;
            try
            {
                for (tick = 0; tick < trial.ticks; ++tick)
                {
                    result.elapsed = tick + 1;
                    if (!actor.IsAlive || !target.IsAlive) { break; }
                    if (!single && tick % trial.threatEvery == 0
                        && GameManager.Actions.Execute3D(target, reply, actor.Actor, out response))
                    {
                        ++result.threats;
                    }
                    bool free = !_execution.GetPrimary(owner, out _);
                    Vector3 towards = target.transform.position - actor.transform.position;
                    towards.y = 0f;
                    if (free && trial.policy == "approach" && towards.magnitude > trial.stop)
                    {
                        actor.Motor.Simulate(towards.normalized, false, dt);
                        GameManager.SampleCharacterSpatial(actor);
                        ++result.approaches;
                    }
                    else if (trial.policy != "wait" && (repeated ? free : tick == trial.planned))
                    {
                        // 初手は同じ角度で出す。以降は位置を知っている上限対照だけが毎回向き直る。
                        if (trial.policy == "turn" && result.attacks > 0 && towards.sqrMagnitude > .0001f)
                        {
                            actor.Motor.FaceDirection(towards.normalized);
                            GameManager.SampleCharacterSpatial(actor);
                        }
                        ++result.opportunities;
                        CharacterResources before = GameManager.Data.GetResources(owner);
                        if (GameManager.Actions.Execute3D(actor, attack, target.Actor, out _))
                        {
                            if (result.firstTick < 0) { result.firstTick = tick; }
                            ++result.attacks;
                            CharacterResources after = GameManager.Data.GetResources(owner);
                            result.stamina += before.currentStamina - after.currentStamina;
                            result.mana += before.currentMp - after.currentMp;
                        }
                        else { ++result.rejected; }
                    }
                    if (GameManager.Actions.TryGetForwardAttackMotion3D(actor.Actor, dt, out Vector3 speed))
                    {
                        actor.Motor.SimulateVelocityStep(speed, dt, keepFacing: true);
                        GameManager.SampleCharacterSpatial(actor);
                        yield return new WaitForFixedUpdate();
                    }
                    _execution.Tick(dt);
                    GameManager.Actions.Tick();
                    GameManager.Projectiles3D.SimulationTick(dt);
                    if (response != 0 && result.firstThreat < 0 && _execution.TryGetInstance(response, out ActionExecution enemy)
                        && enemy.phase == AnimationPhase.Active)
                    {
                        result.firstThreat = tick;
                        result.invulnerable = _execution.EvaluateEffects(owner).isInvincible;
                    }
                    if (single && !_execution.GetPrimary(owner, out _) && GameManager.Projectiles3D.ActiveCount == 0) { break; }
                }
            }
            finally { GameManager.Events.OnDamageDealtEvent -= Damage; }
            result.advance = actor.transform.position.z - origin.z;
        }

        private IEnumerator RoleSmoke()
        {
            RoleSource Source(string asset, string id)
            {
                string path = $"Assets/MyAsset/Data/PLACEHOLDER_{asset}.asset";
                AttackInfo info = AssetDatabase.LoadAssetAtPath<AttackInfo>(path);
                return new RoleSource
                {
                    id = id, actor = "knight", path = path, guid = AssetDatabase.AssetPathToGUID(path),
                    motionGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(info.motion))
                };
            }
            RoleSource Short(string name, float duration)
            {
                RoleSource profile = Source("ExpeditionSwordLight1", name);
                profile.prototype = true;
                profile.front = .95f;
                profile.step = 0;
                profile.pre = .12f;
                profile.active = .1f;
                profile.recovery = .23f;
                profile.multiplier = 1;
                profile.evadeSeconds = duration;
                return profile;
            }
            RoleTrial Probe(string id, float distance, string profile, bool counter)
                => new() { id = id, profile = profile, distance = distance, angle = 0, kind = counter ? "counter" : "single",
                           ticks = 90, planned = counter ? 39 : 0, threatEvery = 100, policy = "stand", stop = 1 };
            RolePlan plan = new()
            {
                planId = "smoke", fixedDeltaTime = Time.fixedDeltaTime, enemy = Source("GroupBattleEnemyMelee3D", "enemy"),
                profiles = new[] { Short("evade", .24f), Short("control", 0) },
                trials = new[] { Probe("near", 1, "evade", false), Probe("far", 2, "evade", false),
                    Probe("counter", 1, "evade", true), Probe("control", 1, "control", true) }
            };
            Dictionary<string, RoleResult> data = new();
            yield return RunRoles(plan, row => data.Add(row.id, row));
            Assert.Positive(data["near"].damage);
            Assert.Zero(data["far"].hits);
            Assert.That(data["far"].advance, Is.EqualTo(0).Within(.01));
            Assert.Positive(data["control"].incoming);
            Assert.IsTrue(data["counter"].invulnerable);
            Assert.Zero(data["counter"].incoming);
            Assert.IsTrue(data["counter"].returnedHit);
        }
    }
}
#endif
