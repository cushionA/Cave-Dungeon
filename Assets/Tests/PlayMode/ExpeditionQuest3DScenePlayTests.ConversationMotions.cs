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
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionQuest3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredForemanConversation_SequenceWaitsUntilBowFinishes()
        {
            yield return OpenQuestRoom();
            var knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            Talk(knight, FindForeman());
            yield return new WaitForSeconds(.3f);
            var view = ReadDialogue(_dialogueManager, "conversationView");
            var sequencer = view.GetType().GetProperty("sequencer").GetValue(view);
            bool Playing() => (bool)sequencer.GetType().GetProperty("isPlaying").GetValue(sequencer);
            Assert.AreEqual(1, ConversationMotions.ActiveCount);
            Assert.IsTrue(Playing(), "会釈の途中で台詞を送らない");
            float limit = Time.time + 3f;
            while (Time.time < limit && ConversationMotions.ActiveCount > 0)
            {
                Assert.IsTrue(Playing());
                yield return null;
            }
            Assert.AreEqual(0, ConversationMotions.ActiveCount);
            yield return null;
            yield return null;
            Assert.IsFalse(Playing());
            yield return CloseConversation();
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_OnlyConversantRoomUnloads_RestoresInput()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            var knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            var input = knight.GetComponent<UnityEngine.InputSystem.PlayerInput>();
            var gameplay = input.currentActionMap;
            var foreman = FindForeman().transform;
            var room = SceneManager.CreateScene("Foreman room");
            foreman.SetParent(null, true);
            SceneManager.MoveGameObjectToScene(foreman.gameObject, room);
            StartForemanConversation(knight, foreman);
            yield return null;
            bool started = IsConversationActive() && ConversationState.IsActive && !gameplay.enabled;
            yield return SceneManager.UnloadSceneAsync(room);
            Assert.IsTrue(started);
            Assert.AreEqual(_scene, SceneManager.GetActiveScene());
            Assert.IsFalse(IsConversationActive());
            Assert.IsFalse(ConversationState.IsActive);
            Assert.AreSame(gameplay, input.currentActionMap);
            Assert.IsTrue(gameplay.enabled);
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_KnightDeathRestoresInput() => InterruptConversation("death");

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_LoadRestoresInput() => InterruptConversation("load");

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_SceneChangeRestoresInput() => InterruptConversation("scene");

        private IEnumerator InterruptConversation(string reason)
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            var knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            var input = knight.GetComponent<UnityEngine.InputSystem.PlayerInput>();
            var gameplay = input.currentActionMap;
            if (reason == "load") { Assert.IsNotNull(GameManager.Saves.Save(0)); }
            Talk(knight, FindForeman());
            yield return null;
            Assert.IsTrue(IsConversationActive() && ConversationState.IsActive);
            Assert.IsFalse(gameplay.enabled);
            if (reason == "death")
            {
                var enemy = _scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<CharacterActor3D>())
                    .First(a => a.IsAlive && GameManager.Data.GetFlags(a.Actor.Hash).Belong == CharacterBelong.Enemy);
                var strike = new AttackMotionData { motionValue = 1000f, attackElement = Element.Slash };
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(enemy.ObjectHash, strike,
                    GameManager.Data, GameManager.Actors, out var attack));
                var hit = CombatDataHelper.BuildDamageData(enemy.ObjectHash, knight.ObjectHash, strike, attack.AttackStats);
                attack.ApplyTo(ref hit, knight.Actor);
                Assert.IsTrue(knight.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, enemy.transform.position).isKill);
            }
            else if (reason == "load") { Assert.IsTrue(GameManager.Saves.Load(0)); }
            else
            {
                var next = SceneManager.CreateScene("Leaving the mine");
                Assert.IsTrue(IsConversationActive(), "隣接区画の読み込みだけでは会話を止めない");
                Assert.IsTrue(SceneManager.SetActiveScene(next));
                yield return null;
                Assert.IsTrue(SceneManager.SetActiveScene(_scene));
                yield return SceneManager.UnloadSceneAsync(next);
            }
            yield return null;
            Assert.IsFalse(IsConversationActive(), reason);
            Assert.IsFalse(ConversationState.IsActive);
            Assert.AreEqual(0, ConversationMotions.ActiveCount);
            Assert.AreSame(gameplay, input.currentActionMap);
            Assert.IsTrue(gameplay.enabled);
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_QuestRoomSharesMotionsAndBlendsBowWithIdle()
        {
            yield return OpenQuestRoom();
            yield return CheckForemanPresentation();
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_ExpeditionSharesMotionsAndBlendsBowWithIdle()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            yield return CheckForemanPresentation();
        }

        private IEnumerator CheckForemanPresentation()
        {
            var knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            var sister = FindInRoom<ExpeditionSummonDeployment3D>().GetComponent<CharacterActor3D>();
            var npc = FindForeman();
            var foreman = npc.GetComponent<CharacterActor3D>();
            Assert.IsTrue(foreman.IsAlive);
            var catalog = foreman.MotionCatalog;
            Assert.IsNotNull(catalog);
            Assert.AreSame(catalog, knight.MotionCatalog);
            Assert.AreSame(catalog, sister.MotionCatalog);
            foreach (string name in new[] { "nod", "bow", "pray", "wave", "point", "shake_head" })
            {
                Assert.IsTrue(catalog.TryResolve(name, out var motion), name);
                Assert.Greater(motion.info.activeClip.length, 0f, name);
            }
            var body = foreman.AnimationController.transform.Find("Body");
            Talk(knight, npc);
            Assert.IsTrue(IsConversationActive());
            yield return new WaitForSeconds(0.35f);
            Component dialogueUI = (Component)ReadDialogue(_dialogueManager, "dialogueUI");
            VisualElement panel = dialogueUI.GetComponentsInChildren<UIDocument>()
                .Select(document => document.rootVisualElement.Q("DialoguePanel")).Single(element => element != null);
            Assert.AreEqual(DisplayStyle.Flex, panel.resolvedStyle.display);
            Assert.AreEqual(DisplayStyle.Flex, panel.Q("NPCSubtitlePanel").resolvedStyle.display);
            Assert.IsNotEmpty(panel.Q<Label>("NPCSubtitleLabel").text);
            Vector3 direction = Vector3.ProjectOnPlane(npc.transform.position - knight.transform.position, Vector3.up).normalized;
            Assert.Greater(Vector3.Dot(knight.transform.forward, direction), 0.95f);
            Assert.Greater(Vector3.Dot(foreman.transform.forward, -direction), 0.95f);
            Assert.IsTrue(foreman.AnimationController.HasActiveGraph);
            Assert.Greater(Quaternion.Angle(Quaternion.identity, body.localRotation), 10f, "工兵長の会釈");
            float height = body.localPosition.y;
            yield return new WaitForSeconds(0.25f);
            Assert.IsTrue(IsConversationActive());
            Assert.Greater(Mathf.Abs(body.localPosition.y - height), 0.0001f, "会釈中の待機動作");
            yield return CloseConversation();
            Assert.AreEqual(DisplayStyle.None, panel.resolvedStyle.display);
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_MotionCommands_PlayStopAndEndWithConversation()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            CharacterActor3D knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            NpcInteraction3D foreman = FindForeman();
            MotionCatalog original = knight.MotionCatalog;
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
                // 台詞の開始から会釈までに間がある。再生前の0件を終了と取り違えない。
                yield return new WaitUntil(() => ConversationMotions.ActiveCount > 0, TimeSpan.FromSeconds(3),
                    () => Assert.Fail("工兵長の会釈が始まらない"));
                Assert.AreEqual(1, ConversationMotions.ActiveCount);
                yield return new WaitUntil(() => ConversationMotions.ActiveCount == 0, TimeSpan.FromSeconds(3),
                    () => Assert.Fail("工兵長の会釈が終わらない"));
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
                knight.SetMotionCatalogForTest(original);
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
                // 通常の調べる操作を経由しない、外部からの直接開始も安全に拒否する。
                StartForemanConversation(knight, foreman.transform);
                Assert.IsFalse(IsConversationActive());
                yield return null;
                Assert.IsTrue(knight.GetComponent<UnityEngine.InputSystem.PlayerInput>().inputIsActive);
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
