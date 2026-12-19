using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class FixedTickBoundary3DPlayTests
    {
        [UnityTest]
        public IEnumerator FixedTickBoundary_AtDifferentFrameRates_PublishesOneCoherentSamplePerPhysicsStep()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            float capture = Time.captureDeltaTime;
            float step = Time.fixedDeltaTime;
            TestSceneHelper.CreateGameManager();
            Game.Core.CharacterInfo player = TestSceneHelper.CreateTestCharacterInfo();
            Game.Core.CharacterInfo enemy = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Enemy, CharacterFeature.Minion);
            Rigidbody probe = new GameObject("Physics step probe").AddComponent<Rigidbody>();
            probe.useGravity = false;
            probe.linearDamping = 0f;
            probe.linearVelocity = Vector3.right;
            try
            {
                Time.fixedDeltaTime = 0.02f;
                foreach (int fps in new[] { 30, 60, 144 })
                {
                    Time.captureDeltaTime = 1f / fps;
                    yield return null;
                    yield return Run(false, fps);
                    yield return Run(true, fps);
                }
            }
            finally
            {
                Time.captureDeltaTime = capture;
                Time.fixedDeltaTime = step;
                Object.Destroy(probe.gameObject);
                Object.Destroy(player);
                Object.Destroy(enemy);
                TestSceneHelper.Cleanup();
            }
            yield return null;

            IEnumerator Run(bool reversed, int fps)
            {
                CharacterActor3D first = TestSceneHelper.CreateActor3D(reversed ? enemy : player, Vector3.zero);
                CharacterActor3D second = TestSceneHelper.CreateActor3D(reversed ? player : enemy, Vector3.forward * 2f);
                try
                {
                    CharacterActor3D owner = reversed ? second : first;
                    CharacterActor3D target = reversed ? first : second;
                    yield return new WaitForFixedUpdate();
                    int hash = owner.Actor.Hash;
                    var picker = new MultiLockTargeting3D();
                    var shape = new AttackProfile3D { shape = AttackShape3D.Melee, targetLayers = 1 << target.gameObject.layer };
                    Assert.IsTrue(GameManager.StatusEffects.Apply(hash, new StatusEffectInfo
                        { effect = StatusEffectId.AttackUp, duration = 2f, modifier = 0.2f }, hash));
                    Assert.IsTrue(GameManager.Actions.TrySetGuarding(hash, true, out long guard));
                    long version = GameManager.Spatial.Version;
                    float start = probe.position.x;
                    int frame = -1, repeated = 0;
                    for (int i = 1; i <= 16; i++)
                    {
                        // 次の物理ステップで両行を更新し、照会では同じ版の近距離と遠距離を交互に読む。
                        Vector3 origin = Vector3.right * (i * 0.25f);
                        Vector3 goal = origin + Vector3.forward * (i % 2 == 0 ? 2f : 8f);
                        first.transform.position = reversed ? goal : origin;
                        second.transform.position = reversed ? origin : goal;
                        yield return new WaitForFixedUpdate();
                        if (frame == Time.frameCount) { repeated++; }
                        frame = Time.frameCount;
                        float elapsed = i * Time.fixedDeltaTime;
                        Assert.AreEqual(version + i, GameManager.Spatial.Version);
                        Assert.AreEqual(start + elapsed, probe.position.x, 0.001f);
                        Assert.IsTrue(GameManager.Spatial.TryGetSampled(owner.Actor, out ActorPose3D pose, out _, out _));
                        Assert.AreEqual(origin.x, pose.feet.x, 0.001f);
                        Assert.AreEqual(i % 2 == 0, picker.TryGetCandidate(owner, target.Actor, shape,
                            AttackTargetRelation.Hostile, 4f, requireSight: false, out _));
                        Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(guard, out ActionExecution action));
                        Assert.AreEqual(elapsed, action.elapsed, 0.0001f);
                        Assert.AreEqual(2f - elapsed, GameManager.StatusEffects.Store.GetRemainingTime(hash, StatusEffectId.AttackUp), 0.0001f);
                    }
                    TestContext.WriteLine($"capture fps={fps}, reverse={reversed}, steps=16, same-frame steps={repeated}");
                    if (fps == 30) { Assert.Greater(repeated, 0); }
                }
                finally
                {
                    Object.Destroy(first.gameObject);
                    Object.Destroy(second.gameObject);
                }
                yield return null;
            }
        }
    }
}
