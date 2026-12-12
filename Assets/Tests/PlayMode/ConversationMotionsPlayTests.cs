using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class ConversationMotionsPlayTests
    {
        private const int k_InitialHp = 100;

        private readonly List<Object> _assets = new List<Object>();
        private Scene _room;
        private MotionDefinition _bow;
        private MotionDefinition _pray;
        private MotionCatalog _catalog;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            ConversationMotions.StopAll();
            GameObject gameManager = new GameObject("Conversation motion game manager");
            gameManager.SetActive(false);
            gameManager.AddComponent<GameManager>();
            gameManager.SetActive(true);
            GameManager.Instance.enabled = false;
            _room = SceneManager.CreateScene("ConversationMotions", new CreateSceneParameters(LocalPhysicsMode.Physics3D));

            _bow = CreateMotion(loop: false);
            _pray = CreateMotion(loop: true);
            MotionCatalog shared = CreateCatalog(null, Entry("pray", _pray));
            _catalog = CreateCatalog(shared, Entry("bow", _bow));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            ConversationMotions.StopAll();
            if (_room.isLoaded)
            {
                yield return SceneManager.UnloadSceneAsync(_room);
            }
            foreach (Object asset in _assets)
            {
                Object.Destroy(asset);
            }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator ConversationMotions_WhenNameIsInSharedCatalog_StartsMotionOnSharedActionExecution()
        {
            CharacterActor3D foreman = CreateActor("Foreman", _catalog);
            yield return null;

            ConversationMotions.PlayResult result =
                ConversationMotions.Play(foreman.transform, "pray", out long instanceId, out bool isLoop);

            Assert.AreEqual(ConversationMotions.PlayResult.Started, result);
            Assert.IsTrue(isLoop);
            Assert.IsTrue(GameManager.Actions.Execution.TryGetInstance(instanceId, out ActionExecution execution));
            Assert.AreEqual(foreman.Actor, execution.ownerRef);
            Assert.IsTrue(execution.definition.motionOnly);
            Assert.AreEqual(ActionEndMode.Held, execution.definition.endMode);
            Assert.AreEqual(1, ConversationMotions.ActiveCount);
        }

        [UnityTest]
        public IEnumerator ConversationMotions_WhenNameOrActorIsMissing_ReportsWithoutStarting()
        {
            CharacterActor3D foreman = CreateActor("Foreman", _catalog);
            CharacterActor3D unlisted = CreateActor("Unlisted", null);
            GameObject prop = new GameObject("Prop");
            SceneManager.MoveGameObjectToScene(prop, _room);
            yield return null;
            int definitions = GameManager.Actions.Execution.DefinitionCount;

            Assert.AreEqual(ConversationMotions.PlayResult.MissingMotion,
                ConversationMotions.Play(foreman.transform, "wave", out long missingName, out _));
            Assert.AreEqual(ConversationMotions.PlayResult.MissingMotion,
                ConversationMotions.Play(unlisted.transform, "bow", out _, out _));
            Assert.AreEqual(ConversationMotions.PlayResult.MissingActor,
                ConversationMotions.Play(prop.transform, "bow", out _, out _));
            Assert.AreEqual(ConversationMotions.PlayResult.MissingActor,
                ConversationMotions.Play(null, "bow", out _, out _));

            Assert.AreEqual(0, missingName);
            Assert.AreEqual(0, ConversationMotions.ActiveCount);
            Assert.AreEqual(definitions, GameManager.Actions.Execution.DefinitionCount);
        }

        [UnityTest]
        public IEnumerator ConversationMotions_StopAll_EndsOnlyLoopsStartedByConversation()
        {
            CharacterActor3D foreman = CreateActor("Foreman", _catalog);
            CharacterActor3D sister = CreateActor("Sister", _catalog);
            yield return null;
            Assert.IsTrue(GameManager.Actions.PlayMotion(sister.Actor.Hash, _pray, out long unrelated));
            ConversationMotions.Play(foreman.transform, "pray", out long praying, out _);

            Assert.AreEqual(1, ConversationMotions.StopAll());

            Assert.IsFalse(ConversationMotions.IsPlaying(praying), "会話で始めたループは後隙へ進んで終わる");
            Assert.IsTrue(ConversationMotions.IsPlaying(unrelated), "会話の外で始めたループは止めない");
            Assert.AreEqual(0, ConversationMotions.ActiveCount);
            Assert.AreEqual(0, ConversationMotions.StopAll(), "2回目は何も止めない");
        }

        [UnityTest]
        public IEnumerator ConversationMotions_StopForSubject_KeepsOtherSpeakerAndTimedMotion()
        {
            CharacterActor3D foreman = CreateActor("Foreman", _catalog);
            CharacterActor3D sister = CreateActor("Sister", _catalog);
            yield return null;
            ConversationMotions.Play(foreman.transform, "pray", out long foremanPray, out _);
            ConversationMotions.Play(sister.transform, "pray", out long sisterPray, out _);
            ConversationMotions.Play(sister.transform, "bow", out long sisterBow, out bool bowLoops);

            Assert.IsFalse(bowLoops);
            Assert.AreEqual(1, ConversationMotions.Stop(foreman.transform));
            Assert.IsFalse(ConversationMotions.IsPlaying(foremanPray));
            Assert.IsTrue(ConversationMotions.IsPlaying(sisterPray));

            Assert.AreEqual(1, ConversationMotions.Stop(sister.transform), "時間で終わるお辞儀は数えない");
            Assert.IsFalse(ConversationMotions.IsPlaying(sisterPray));
            Assert.IsFalse(GameManager.Actions.StopMotion(foreman.Actor.Hash, sisterBow), "他人のモーションは止めない");
        }

        private CharacterActor3D CreateActor(string name, MotionCatalog catalog)
        {
            GameObject actor = new GameObject(name);
            actor.SetActive(false);
            SceneManager.MoveGameObjectToScene(actor, _room);
            CharacterController body = actor.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.center = Vector3.up * (body.height * 0.5f);
            body.radius = 0.3f;
            actor.AddComponent<CharacterMotor3D>();
            actor.AddComponent<DamageReceiver>();
            CharacterActor3D managed = actor.AddComponent<CharacterActor3D>();
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(
                CharacterBelong.Ally, CharacterFeature.Minion, k_InitialHp);
            _assets.Add(info);
            managed.SetCharacterInfoForTest(info);
            managed.SetMotionCatalogForTest(catalog);
            actor.SetActive(true);
            return managed;
        }

        private MotionDefinition CreateMotion(bool loop)
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { activeMotionDuration = 0.5f };
            motion.loop = loop;
            motion.resources = ActionResources.None;
            _assets.Add(motion);
            return motion;
        }

        private MotionCatalog CreateCatalog(MotionCatalog shared, params MotionCatalog.Entry[] entries)
        {
            MotionCatalog catalog = ScriptableObject.CreateInstance<MotionCatalog>();
            catalog.Configure(entries, shared);
            _assets.Add(catalog);
            return catalog;
        }

        private static MotionCatalog.Entry Entry(string name, MotionDefinition motion)
        {
            return new MotionCatalog.Entry { name = name, motion = motion };
        }
    }
}
