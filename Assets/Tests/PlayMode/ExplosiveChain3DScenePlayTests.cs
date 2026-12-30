#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class ExplosiveChain3DScenePlayTests
    {
        private const string k_ScenePath = "Assets/Scenes/ExplosiveChain3DTestScene.unity";
        private Scene _room;

        [UnityTearDown]
        public IEnumerator UnloadRoom()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator AuthoredChain_RangedEnemyShootsTriggerAndOnlyLinkedBlastHurtsKnight()
            => RunAuthoredChain(moveTargetAfterRelease: false);

        [UnityTest]
        public IEnumerator AuthoredChain_AcceptedShotStillDetonatesAfterKnightLeavesBlastRadius()
            => RunAuthoredChain(moveTargetAfterRelease: true);

        [UnityTest]
        public IEnumerator AuthoredCompanionDrill_SisterShootsConfiguredPropAndBlastHitsObservedEnemy()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _room = SceneManager.GetSceneByPath(k_ScenePath);

            GameObject drill = Find("Companion explosive drill");
            Assert.IsFalse(drill.activeSelf);
            Find("Explosive chain drill").SetActive(false);
            Find("[PLACEHOLDER] Enemy caster").SetActive(false);
            CharacterActor3D knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CompanionController3D companion = drill.GetComponentInChildren<CompanionController3D>(true);
            CharacterActor3D sister = companion.GetComponent<CharacterActor3D>();
            CharacterActor3D enemy = drill.transform.Find("[PLACEHOLDER] Explosive drill target").GetComponent<CharacterActor3D>();
            ExplosiveProp3D prop = drill.transform.Find("Companion explosive").GetComponent<ExplosiveProp3D>();
            Assert.IsTrue(companion.HasExplosiveTacticSetup);

            drill.SetActive(true);
            int enemyHp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            int knightHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            int detonations = 0;
            prop.OnDetonated.AddListener(() => detonations++);
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            long acceptedShot = 0;
            void ObserveShot(ActionExecutionEvent signal)
            {
                if (signal.kind == ActionSignalKind.Started && signal.execution.ownerRef == sister.Actor
                    && signal.execution.targetRef == enemy.Actor)
                {
                    acceptedShot = signal.execution.instanceId;
                }
            }

            execution.Changed += ObserveShot;
            try
            {
                for (int step = 0; step < 150 && !prop.HasDetonated; step++)
                {
                    yield return new WaitForFixedUpdate();
                }
            }
            finally { execution.Changed -= ObserveShot; }

            Assert.That(acceptedShot, Is.Positive);
            Assert.That(detonations, Is.EqualTo(1));
            Assert.That(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, Is.LessThan(enemyHp));
            Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, Is.EqualTo(knightHp));
            Assert.IsFalse(Find("Trigger explosive").GetComponent<ExplosiveProp3D>().HasDetonated);
            Assert.IsFalse(Find("Linked explosive").GetComponent<ExplosiveProp3D>().HasDetonated);
        }

        private IEnumerator RunAuthoredChain(bool moveTargetAfterRelease)
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _room = SceneManager.GetSceneByPath(k_ScenePath);
            CharacterActor3D knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            CharacterActor3D caster = Find("[PLACEHOLDER] Enemy caster").GetComponent<CharacterActor3D>();
            ExplosiveProp3D first = Find("Trigger explosive").GetComponent<ExplosiveProp3D>();
            ExplosiveProp3D second = Find("Linked explosive").GetComponent<ExplosiveProp3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            int KnightHp() => GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            int fullHp = KnightHp();
            var order = new List<ExplosiveProp3D>();
            int hpAfterFirst = -1;
            long casterAction = 0;
            bool casterReleased = false;
            ActorRef knightGeneration = knight.Actor;
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            bool targetMoved = false;
            ActionExecutionSystem execution = GameManager.Actions.Execution;

            void ObserveRelease(ActionExecutionEvent notification)
            {
                ActionExecution action = notification.execution;
                if (action.ownerRef != caster.Actor || action.targetRef != knightGeneration) { return; }
                if (notification.kind == ActionSignalKind.Started && casterAction == 0)
                {
                    casterAction = action.instanceId;
                }
                else if (notification.kind == ActionSignalKind.PhaseChanged
                    && action.instanceId == casterAction && action.phase == AnimationPhase.Active)
                {
                    casterReleased = true;
                }
            }

            first.OnDetonated.AddListener(() =>
            {
                order.Add(first);
                hpAfterFirst = KnightHp();
            });
            second.OnDetonated.AddListener(() => order.Add(second));
            execution.Changed += ObserveRelease;
            try
            {
                for (int step = 0; step < 150 && !second.HasDetonated; step++)
                {
                    yield return new WaitForFixedUpdate();
                    if (!moveTargetAfterRelease || targetMoved || !casterReleased || projectiles.ActiveCount == 0)
                    {
                        continue;
                    }

                    Assert.That(projectiles.ActiveCount, Is.EqualTo(1), "Only the authored caster has launched.");
                    Assert.That(first.HasDetonated, Is.False, "The accepted shot is in flight before the move.");
                    CharacterMotor3D motor = knight.Motor;
                    motor.enabled = false;
                    motor.transform.position += Vector3.right * 3.5f;
                    Physics.SyncTransforms();
                    motor.enabled = true;
                    motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                    Assert.That(knight.Actor, Is.EqualTo(knightGeneration));
                    targetMoved = true;
                }
            }
            finally { execution.Changed -= ObserveRelease; }

            Assert.That(casterAction, Is.Positive);
            Assert.IsTrue(casterReleased);
            Assert.That(order, Is.EqualTo(new[] { first, second }));
            Assert.That(hpAfterFirst, Is.EqualTo(fullHp));
            if (moveTargetAfterRelease)
            {
                Assert.IsTrue(targetMoved);
                Assert.That(knight.Actor, Is.EqualTo(knightGeneration));
                Assert.That(knight.IsAlive, Is.True);
                Assert.That(KnightHp(), Is.EqualTo(fullHp));
            }
            else
            {
                Assert.That(KnightHp(), Is.LessThan(fullHp));
            }
        }

        private GameObject Find(string objectName)
            => _room.GetRootGameObjects().Single(item => item.name == objectName);
    }
}
#endif
