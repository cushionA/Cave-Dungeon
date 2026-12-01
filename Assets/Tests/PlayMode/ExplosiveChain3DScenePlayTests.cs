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
            bool casterReleased = false;
            ActionExecutionSystem execution = GameManager.Actions.Execution;

            void ObserveRelease(ActionExecutionEvent notification)
            {
                if (notification.execution.ownerRef == caster.Actor
                    && notification.kind == ActionSignalKind.PhaseChanged
                    && notification.execution.phase == AnimationPhase.Active)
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
                }
            }
            finally { execution.Changed -= ObserveRelease; }

            Assert.IsTrue(casterReleased);
            Assert.That(order, Is.EqualTo(new[] { first, second }));
            Assert.That(hpAfterFirst, Is.EqualTo(fullHp));
            Assert.That(KnightHp(), Is.LessThan(fullHp));
        }

        private GameObject Find(string objectName)
            => _room.GetRootGameObjects().Single(item => item.name == objectName);
    }
}
