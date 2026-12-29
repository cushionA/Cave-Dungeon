#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator VictoryProjectiles_Reach08_WarnsUntilHitAndKeepsRewards() => ObserveVictoryShot(8, 30);

        [UnityTest]
        public IEnumerator VictoryProjectiles_Reach24_FatalHitLeavesRetryAvailable() => ObserveVictoryShot(24, 10);

        private IEnumerator ObserveVictoryShot(int reach, int hp)
        {
            const string flag = "long-expedition.boss.defeated";
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            yield return LoadReach(reach);
            string path = Reach(reach);
            BossEncounter3D encounter = All<BossEncounter3D>(SceneManager.GetSceneByPath(path)).Single();
            ActorRef knight = _knight.Actor;
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            Dictionary<long, ActorRef> starts = new();
            using (GameManager.Events.OnActionExecution.Subscribe(change =>
            {
                if (change.kind == ActionSignalKind.Started)
                {
                    starts[change.execution.instanceId] = change.execution.ownerRef;
                }
            }))
            {
                // 狙撃の射程内に立ち、増援が出る前の最初の一発を切り分ける。
                PlaceAt((reach - 1) * k_Length + 406.5f);
                for (int tick = 0; tick < 200 && projectiles.CountNearbyHostileProjectiles(_knight, 8f) == 0; tick++)
                {
                    _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                    yield return new WaitForFixedUpdate();
                }
            }
            Assert.AreSame(_knight, encounter.ActiveKnight);
            CharacterActor3D boss = encounter.ActiveBoss;
            Assert.IsNotNull(boss);
            ActorRef shooter = boss.Actor;
            AttackInfo attack = boss.GetComponent<EncounterCombatant3D>().Attack;
            Assert.AreEqual(AttackShape3D.Projectile, attack.attack3D.shape);
            Assert.AreEqual(BulletMoveType.Homing, attack.projectileInfo.trajectory);
            Assert.AreEqual(1, projectiles.ActiveCount, "番人の一発だけを観測する");
            Assert.AreEqual(1, projectiles.CountNearbyHostileProjectiles(_knight, 8f), "発射待ちを除いた飛翔中の弾");
            long shot = starts.Single(action => action.Value == shooter && projectiles.HasShotForAction(action.Key)).Key;
            Assert.AreNotEqual(0L, shot);
            List<int> rewards = new();
            using System.IDisposable rewardListener = GameManager.Events.OnExpGained.Subscribe(reward =>
            {
                if (reward.characterHash == knight.Hash) { rewards.Add(reward.amount); }
            });
            List<ChallengeState> endings = new();
            encounter.Ended += endings.Add;
            ActorRef[] guards = encounter.GetComponentsInChildren<CharacterActor3D>(true)
                .Where(actor => actor != boss && actor.isActiveAndEnabled).Select(actor => actor.Actor).ToArray();
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(path, flag));
            GameManager.Data.GetResources(knight.Hash).currentHp = hp;
            float defeatedAt = Time.fixedTime;
            string prefix = $"VictoryProjectiles reach={reach:00}";

            // 撃破で射手が登録解除されても、命中通知には発射時の世代と行動IDが残る。
            int lost = 0;
            string last = "none";
            using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                DamageResult hit = change.result;
                if (hit.defenderRef != knight || hit.hpLost <= 0) { return; }
                lost += hit.hpLost;
                ActorRef source = hit.attackerRef;
                if (source == shooter && hit.actionInstanceId == shot) { last = "boss-projectile"; }
                else if (guards.Contains(source)) { last = "reinforcement"; }
                else if (source == shooter && starts.TryGetValue(hit.actionInstanceId, out ActorRef owner)
                    && owner == shooter) { last = "boss-other-started-before-defeat"; }
                else if (source == shooter) { last = "boss-other"; }
                else { last = "other"; }
                Debug.Log($"{prefix} after={Time.fixedTime - defeatedAt:F3}s source={last} " +
                    $"actor={source.Hash}/{source.Generation} action={hit.actionInstanceId} " +
                    $"lost={hit.hpLost} kill={hit.isKill} flag={GameManager.Flags.GetLocalFlag(path, flag)}");
            });
            // 別の敵の弾と味方の弾を同時に残しても、番人の攻撃だけで警告時間が決まる。
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D other = TestSceneHelper.CreateActor3D(info, _knight.transform.position + Vector3.right * 15f);
            try
            {
                LaunchUnrelated(_knight, 900001);
                LaunchUnrelated(other, 900002);
                Defeat(boss);
                Assert.AreEqual(ChallengeState.Completed, encounter.Result.state);
                Assert.IsTrue(GameManager.Flags.GetLocalFlag(path, flag));
                Assert.IsTrue(projectiles.HasShotForAction(shot));
                VisualElement hud = Root<ExpeditionHud3D>();
                VisualElement panel = hud.Q("hud-boss-panel");
                Label warning = hud.Q<Label>("hud-boss");
                yield return null;
                yield return null;
                Assert.IsTrue(projectiles.HasShotForAction(shot));
                Assert.AreNotEqual(DisplayStyle.None, panel.resolvedStyle.display);
                Assert.That(warning.text, Does.Contain("攻撃に注意").And.Not.Contain("HP"));
                Assert.IsFalse(warning.isElided);

                int window = Mathf.CeilToInt(attack.projectileInfo.lifetime / Time.fixedDeltaTime) + 2;
                for (int tick = 0; tick < window && _knight.IsAlive && projectiles.HasShotForAction(shot); tick++)
                {
                    _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                    yield return new WaitForFixedUpdate();
                }
                yield return null;
                yield return null;
                Assert.IsFalse(projectiles.HasShotForAction(shot));
                Assert.AreEqual("boss-projectile", last);
                Assert.Greater(lost, 0);
                int remaining = GameManager.Data.GetResources(knight.Hash).currentHp;
                Assert.AreEqual(hp - remaining, lost);
                Assert.AreEqual(reach != 24, _knight.IsAlive);
                Assert.AreEqual(DisplayStyle.None, panel.resolvedStyle.display);
                Assert.IsTrue(projectiles.HasShotForAction(900001));
                Assert.IsTrue(projectiles.HasShotForAction(900002));
                Assert.IsTrue(GameManager.Flags.GetLocalFlag(path, flag));
                Assert.IsFalse(GameManager.Flags.GetGlobalFlag("long-expedition.complete"));
                Assert.IsFalse(IsClosed(SceneManager.GetSceneByPath(path), "Warden seal"));
                CollectionAssert.AreEqual(new[] { ChallengeState.Completed }, endings);
                CollectionAssert.AreEqual(new[] { 150 }, rewards);
                Button retry = Root<ExpeditionNextPlaythroughPanel>().Q<Button>("expedition-defeat-retry");
                if (_knight.IsAlive) { Assert.IsNull(retry); }
                else { Assert.IsTrue(retry != null && retry.enabledInHierarchy); }
            }
            finally
            {
                Object.Destroy(other.gameObject);
                Object.Destroy(info);
            }

            void LaunchUnrelated(CharacterActor3D owner, long action)
            {
                AttackContext context = AttackContext.Capture(owner.Actor, default, 1f,
                    GameManager.Data.GetFlags(owner.Actor.Hash).Belong, null, targetRelations: AttackTargetRelation.Hostile);
                MagicDefinition magic = new()
                {
                    magicType = MagicType.Attack,
                    bulletProfile = new BulletProfile { moveType = BulletMoveType.Straight, speed = 1f, lifeTime = 10f },
                };
                Assert.IsTrue(projectiles.Spawn(owner.gameObject.scene, owner.transform.position + Vector3.up * 5f,
                    Vector3.up, new AttackProfile3D { projectileRadius = 0.1f }, magic,
                    new AttackMotionData { actionInstanceId = action }, context, default));
            }
        }
    }
}
#endif
