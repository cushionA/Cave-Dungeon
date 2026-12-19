#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionQuest3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredForemanConversation_MotionCommands_PlayStopAndEndWithConversation()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            CharacterActor3D knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            NpcInteraction3D foreman = FindForeman();
            MotionDefinition pray = ScriptableObject.CreateInstance<MotionDefinition>();
            MotionCatalog catalog = ScriptableObject.CreateInstance<MotionCatalog>();
            try
            {
                pray.info = new MotionInfo { activeMotionDuration = 0.5f };
                pray.loop = true;
                pray.resources = ActionResources.None;
                catalog.Configure(new[] { new MotionCatalog.Entry { name = "pray", motion = pray } }, null);
                knight.SetMotionCatalogForTest(catalog);

                Talk(knight, foreman);
                Assert.IsTrue(IsConversationActive());
                PlaySequence("Motion(pray, speaker)", knight.transform);
                yield return null;
                Assert.AreEqual(1, ConversationMotions.ActiveCount, "会話のコマンドでループのモーションが始まる");

                PlaySequence("MotionStop(speaker)", knight.transform);
                yield return null;
                Assert.AreEqual(0, ConversationMotions.ActiveCount, "MotionStop で話し手のループが終わる");

                PlaySequence("Motion(no_such_motion, speaker)", knight.transform);
                yield return null;
                Assert.IsTrue(IsConversationActive(), "名前が見つからなくても会話は続く");

                PlaySequence("Motion(pray, speaker)", knight.transform);
                yield return null;
                Assert.AreEqual(1, ConversationMotions.ActiveCount);
                yield return CloseConversation();
                Assert.AreEqual(0, ConversationMotions.ActiveCount, "会話の終了でループのモーションが終わる");
                Assert.IsFalse(ConversationState.IsActive);
            }
            finally
            {
                knight.SetMotionCatalogForTest(null);
                Object.Destroy(catalog);
                Object.Destroy(pray);
            }
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_WhileEncounterRunsInSameRoom_DoesNotStartUntilItEnds()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            CharacterActor3D knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            NpcInteraction3D foreman = FindForeman();
            ChallengeDefinition challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            GameObject encounterObject = new GameObject("Conversation blocking encounter");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(encounterObject, _scene);
            try
            {
                EncounterSession3D session = encounterObject.AddComponent<EncounterSession3D>();
                session.ConfigureForTest(knight, challenge);
                Assert.IsTrue(session.TryStartEncounter());
                Assert.IsTrue(EncounterSession3D.IsRunningIn(_scene));

                Place(knight, foreman.transform.position + Vector3.back - (knight.Motor.FeetPosition - knight.transform.position));
                Assert.IsFalse(foreman.CanInteract(knight.Actor.Hash), "遭遇の進行中は話しかけられない");
                foreman.Interact(knight.Actor.Hash);
                yield return null;
                Assert.IsFalse(IsConversationActive(), "遭遇の進行中は会話を始めない");
                Assert.IsFalse(ConversationState.IsActive);
                Assert.AreEqual("Player", knight.GetComponent<UnityEngine.InputSystem.PlayerInput>().currentActionMap.name);

                session.AbortEncounter();
                Assert.IsFalse(EncounterSession3D.IsRunningIn(_scene));
                Talk(knight, foreman);
                Assert.IsTrue(IsConversationActive(), "遭遇が終われば会話できる");
                yield return CloseConversation();
            }
            finally
            {
                Object.Destroy(encounterObject);
                Object.Destroy(challenge);
            }
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_WhenEncounterStartsInSameRoom_EndsAndRestoresGameplay()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            CharacterActor3D knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            UnityEngine.InputSystem.PlayerInput input = knight.GetComponent<UnityEngine.InputSystem.PlayerInput>();
            NpcInteraction3D foreman = FindForeman();
            ChallengeDefinition challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            GameObject encounterObject = new GameObject("Encounter started during conversation");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(encounterObject, _scene);
            try
            {
                EncounterSession3D session = encounterObject.AddComponent<EncounterSession3D>();
                session.ConfigureForTest(knight, challenge);
                Talk(knight, foreman);
                Assert.IsTrue(IsConversationActive());
                Assert.AreEqual("UI", input.currentActionMap.name);

                Assert.IsTrue(session.TryStartEncounter());
                yield return null;

                Assert.IsFalse(IsConversationActive(), "同じ部屋で戦闘が始まったら会話を終える");
                Assert.IsFalse(ConversationState.IsActive);
                Assert.AreEqual("Player", input.currentActionMap.name, "騎士の操作を戻す");
                session.AbortEncounter();
            }
            finally
            {
                Object.Destroy(encounterObject);
                Object.Destroy(challenge);
            }
        }

        [UnityTest]
        public IEnumerator TimelineSignal_StartsForemanConversationAndResumesAfterItEnds()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            CharacterActor3D knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            GameObject host = new GameObject("Conversation signal");
            TimelineAsset timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            SignalAsset signal = ScriptableObject.CreateInstance<SignalAsset>();
            try
            {
                PlayableDirector director = host.AddComponent<PlayableDirector>();
                director.playOnAwake = false;
                timeline.fixedDuration = 10d;
                timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
                SignalTrack track = timeline.CreateTrack<SignalTrack>();
                track.CreateMarker<SignalEmitter>(0.1d).asset = signal;
                director.playableAsset = timeline;

                Camera camera = host.AddComponent<Camera>();
                camera.enabled = false;
                ExpeditionEventPlayback3D playback = host.AddComponent<ExpeditionEventPlayback3D>();
                playback.ConfigureForTest(director, camera);
                playback.AssignCast(ExpeditionEventPlayback3D.k_KnightRole, knight);
                Component bridge = host.AddComponent(FindIntegrationType("Game.Runtime.ExpeditionEventConversation3D"));
                UnityAction<string> start = (UnityAction<string>)Delegate.CreateDelegate(
                    typeof(UnityAction<string>), bridge, "StartConversation");
                UnityEvent reaction = new UnityEvent();
                reaction.AddListener(() => start("Expedition/Mine Foreman"));
                SignalReceiver receiver = host.AddComponent<SignalReceiver>();
                receiver.AddReaction(signal, reaction);
                director.SetGenericBinding(track, receiver);

                Assert.IsTrue(playback.TryBegin());
                yield return new WaitUntil(IsConversationActive, TimeSpan.FromSeconds(5),
                    () => Assert.Fail("Timelineのシグナルで会話が始まらなかった"));
                Assert.IsTrue(ConversationState.IsActive);
                Assert.AreEqual(1, playback.ConversationHoldCount);
                Assert.AreEqual(PlayState.Paused, director.state);
                double paused = director.time;
                yield return null;
                Assert.AreEqual(paused, director.time, 1e-6);

                yield return CloseConversation();
                Assert.AreEqual(0, playback.ConversationHoldCount);
                yield return new WaitUntil(() => director.time > paused, TimeSpan.FromSeconds(5),
                    () => Assert.Fail("会話後にTimelineが再開しなかった"));
                playback.EndPresentation();
            }
            finally
            {
                Object.Destroy(host);
                Object.Destroy(timeline);
                Object.Destroy(signal);
            }
        }

        private NpcInteraction3D FindForeman() => _scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<NpcInteraction3D>(true))
            .Single(npc => npc.name == "[PLACEHOLDER] Mine foreman");

        private void PlaySequence(string sequence, Transform speaker)
        {
            MethodInfo play = _dialogueManager.GetMethod("PlaySequence", new[] { typeof(string), typeof(Transform), typeof(Transform) });
            Assert.That(play, Is.Not.Null);
            play.Invoke(null, new object[] { sequence, speaker, null });
        }
    }
}
#endif
