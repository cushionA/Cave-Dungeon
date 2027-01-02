#if UNITY_EDITOR
using System.Collections;
using System.IO;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [System.Serializable]
        private sealed class GuardSample
        {
            public string scenario = "guard", guard, source, unity;
            public bool projectile;
            public float cost, fixedDeltaTime;
        }

        [UnityTest]
        public IEnumerator BridgeGuard_IronShield_ReducesGuardDrainAndKeepsCoreTechniqueInOneHand()
        {
            yield return LoadDefenseDrill();
            DeployFullBridgeGarrison();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            ActorRef actor = knight.Actor;
            int hash = actor.Hash;
            Assert.IsTrue(loadout.TryEquipCore(4212));
            GameManager.Inventory.Add(4232, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(loadout.TryEquipShield(4232));
            Assert.AreEqual("火走り", loadout.ResolveTechnique(actor).attackName);
            Assert.IsTrue(loadout.TrySwitchGrip(actor));
            Assert.AreEqual(0f, GameManager.Data.GetCombatStats(hash).guardStats.guardStrength);
            Assert.AreEqual(0f, GameManager.Data.GetEquipmentStatus(hash).totalWeight);
            Assert.IsTrue(loadout.TrySwitchGrip(actor));
            GuardStats guard = GameManager.Data.GetCombatStats(hash).guardStats;
            Assert.AreEqual(0.4f, guard.guardStrength);
            Assert.AreEqual(0.6f, guard.slashCut);
            Assert.AreEqual(0.3f, guard.fireCut);
            DamageReceiver receiver = knight.GetComponent<DamageReceiver>();
            receiver.SetGuarding(true);
            GameManager.Actions.Execution.Tick(0.25f);
            GameManager.Actions.Tick();
            foreach (string name in new[] { "Enemy vanguard A", "Enemy marksman 1" })
            {
                EncounterCombatant3D source = Find<EncounterCombatant3D>(name);
                int owner = source.Actor.Actor.Hash;
                AttackMotionData motion = CombatDataHelper.BuildMotionData(source.Attack);
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(owner, motion, source.Attack.baseDamage,
                    GameManager.Data, GameManager.Actors, out AttackContext context));
                bool projectile = source.Attack.projectileInfo.hasProjectile;
                DamageData hit = CombatDataHelper.BuildDamageData(owner, hash, motion, context.AttackStats, projectile);
                context.ApplyTo(ref hit, actor);
                Vector3 origin = knight.Body.bounds.center + knight.Motor.Facing;
                CharacterVitals before = GameManager.Data.GetVitals(hash);
                DamageResult result = projectile ? receiver.ReceiveProjectileDamage3D(hit, origin, _mock.GetPhysicsScene())
                    : receiver.ReceiveDamage3D(hit, origin);
                Assert.AreEqual(GuardResult.Guarded, result.guardResult);
                Assert.AreEqual(projectile ? 2.4f : 3.6f, result.guardDamage, 0.00001f);
                Assert.AreEqual(before.currentStamina - result.guardDamage, GameManager.Data.GetVitals(hash).currentStamina);
                string probe = System.Environment.GetEnvironmentVariable("CAVE_PROBE_DIR");
                if (!string.IsNullOrEmpty(probe))
                {
                    GuardSample sample = new()
                    {
                        guard = result.guardResult.ToString(), source = name, projectile = projectile, cost = result.guardDamage,
                        unity = Application.unityVersion, fixedDeltaTime = Time.fixedDeltaTime
                    };
                    File.WriteAllText(Path.Combine(probe, projectile ? "guard-1.json" : "guard-0.json"), JsonUtility.ToJson(sample));
                }
            }
        }

        [UnityTest]
        public IEnumerator BridgeGuard_AuthoredEnemyRoster_PaysFromKnightStaminaOrSisterMpOnly()
        {
            yield return LoadDefenseDrill();
            DeployFullBridgeGarrison();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            EncounterCombatant3D drill = Find<EncounterCombatant3D>("[PLACEHOLDER] Drill opponent");
            // 訓練相手は訓練開始まで非アクティブ。ほかの遭遇を開始せず攻撃元だけ登録する。
            drill.gameObject.SetActive(true);
            Assert.IsTrue(drill.Actor.IsAlive);
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.IsTrue(loadout.TrySwitchGrip(knight.Actor));
            Assert.AreEqual(0f, GameManager.Data.GetCombatStats(knight.Actor.Hash).guardStats.guardStrength);
            Assert.IsTrue(loadout.TrySwitchGrip(knight.Actor));
            Assert.AreEqual(0f, drill.Attack.guardDamage);
            Assert.AreEqual(0f, sister.GetComponent<EncounterCombatant3D>().Attack.guardDamage);
            // 旧セーブ用の追尾弾は初期装備に含まれない。光波剣の魔法も装備を変えずに検査する。
            const int k_LegacyHomingSpell = 4221;
            const int k_LightwaveSword = 4204;
            Assert.AreEqual(0f, loadout.FindSpell(k_LegacyHomingSpell)?.Attack?.guardDamage);
            EquipmentDefinition sword = loadout.FindWeapon(k_LightwaveSword)?.Equipment;
            Assert.IsNotNull(sword);
            WeaponActions actions = sword.ResolveWeaponActions(null);
            Assert.AreEqual(0f, actions.stanceLight?.guardDamage);
            Assert.AreEqual(0f, actions.stanceHeavy?.guardDamage);
            using SerializedObject bridge = new SerializedObject(Find<EncounterCombat3D>("East bridge battle"));
            SerializedProperty roster = bridge.FindProperty("initialCombatants");
            int melee = 0, bolts = 0;
            for (int i = 0; i < roster.arraySize; i++)
            {
                EncounterCombatant3D unit = (EncounterCombatant3D)roster.GetArrayElementAtIndex(i).objectReferenceValue;
                if (GameManager.Data.GetFlags(unit.Actor.Actor.Hash).Belong != CharacterBelong.Enemy) { continue; }
                bool projectile = unit.Attack.projectileInfo.hasProjectile;
                Assert.AreEqual(projectile ? 4f : 6f, unit.Attack.guardDamage, unit.name);
                if (projectile) { bolts++; }
                else { melee++; }
            }
            Assert.AreEqual(20, melee);
            Assert.AreEqual(8, bolts);
            EncounterCombatant3D vanguard = Find<EncounterCombatant3D>("Enemy vanguard A");
            EncounterCombatant3D shooter = Find<EncounterCombatant3D>("Enemy marksman 1");
            foreach (CharacterActor3D defender in new[] { sister, knight })
            {
                if (defender == knight)
                {
                    knight.GetComponent<DamageReceiver>().SetGuarding(true);
                    GameManager.Actions.Execution.Tick(0.25f);
                    GameManager.Actions.Tick();
                }
                CheckGuard(drill, defender, 0f);
                CheckGuard(vanguard, defender, defender == sister ? 4.2f : 6f);
                CheckGuard(shooter, defender, defender == sister ? 2.8f : 4f);
                if (defender == sister)
                {
                    CompanionController3D companion = sister.GetComponent<CompanionController3D>();
                    CompanionMpManager barrier = companion.GetDamageBarrier(sister.Actor);
                    Assert.AreEqual(43f, barrier.CurrentMp, 0.00001f);
                    barrier.Tick(1f);
                    Assert.AreEqual(45f, barrier.CurrentMp, 0.00001f);
                    Assert.AreEqual(173f, barrier.ReserveMp);
                    Assert.IsTrue(companion.TryCooperate(knight));
                    Assert.AreEqual(45f, barrier.CurrentMp, 0.00001f);
                    GameManager.Actions.Execution.Tick(0.5f);
                    Assert.IsTrue(companion.TryCooperate(knight));
                    Assert.AreEqual(33f, barrier.CurrentMp, 0.00001f);
                }
            }

            void CheckGuard(EncounterCombatant3D source, CharacterActor3D defender, float drain)
            {
                int owner = source.Actor.Actor.Hash, target = defender.Actor.Hash;
                Assert.AreEqual(defender == sister ? 0.3f : 0f, GameManager.Data.GetCombatStats(target).guardStats.guardStrength);
                AttackMotionData motion = CombatDataHelper.BuildMotionData(source.Attack);
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(owner, motion, source.Attack.baseDamage,
                    GameManager.Data, GameManager.Actors, out AttackContext context), source.name);
                bool projectile = source.Attack.projectileInfo.hasProjectile;
                DamageData hit = CombatDataHelper.BuildDamageData(owner, target, motion, context.AttackStats, projectile);
                context.ApplyTo(ref hit, defender.Actor);
                DamageReceiver receiver = defender.GetComponent<DamageReceiver>();
                Vector3 origin = defender.Body.bounds.center + (defender == sister ? -defender.Motor.Facing : defender.Motor.Facing);
                CharacterVitals before = GameManager.Data.GetVitals(target);
                DamageResult result = projectile ? receiver.ReceiveProjectileDamage3D(hit, origin, _mock.GetPhysicsScene())
                    : receiver.ReceiveDamage3D(hit, origin);
                Assert.AreEqual(GuardResult.Guarded, result.guardResult, source.name);
                Assert.AreEqual(drain, result.guardDamage);
                CharacterVitals after = GameManager.Data.GetVitals(target);
                Assert.AreEqual(before.currentStamina - (defender == knight ? drain : 0f), after.currentStamina);
                Assert.AreEqual(before.currentMp - (defender == sister ? drain : 0f), after.currentMp);
                if (defender == sister) { Assert.AreEqual(before.currentHp, after.currentHp); }
            }
        }
    }
}
#endif
