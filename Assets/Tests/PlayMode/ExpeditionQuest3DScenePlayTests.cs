#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using Unity.PerformanceTesting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class CountingQuestJournalSource : MonoBehaviour, IExpeditionQuestJournalSource
    {
        public int Reads { get; private set; }
        public bool CanReadQuestJournal => isActiveAndEnabled;
        public bool HasCompletedQuest(string questId) => false;
        private void OnEnable() => ExpeditionQuestJournalSources.Register(this);
        private void OnDisable() => ExpeditionQuestJournalSources.Unregister(this);

        public bool TryReadQuestJournal(List<(string title, bool completed)> quests)
        {
            Reads++;
            quests.Add(("試験依頼", false));
            return true;
        }
    }

    public sealed partial class ExpeditionQuest3DScenePlayTests
    {
        private const string k_ScenePath = "Assets/Scenes/ExpeditionQuest3DTestScene.unity";
        private const string k_SpeciesId = "goblin-engineer";
        private Scene _scene;
        private Type _dialogueManager;
        private Type _lua;
        private float _previousTimeScale;
        private ScriptableObject _secondQuest;
        private Gamepad _padBeforeLoad;

        [UnityTest]
        public IEnumerator AuthoredNPCQuest_ReportsOnlyAfterReachingThe3DObjective_DeploysAidThatFollowsKnight()
            => RunAuthoredQuest(refillCasualty: false);

        [UnityTest]
        public IEnumerator AuthoredNPCQuest_SisterRefillsOnlyTheCasualtyWithoutResettingTheSurvivor()
        {
            // 会話の応答待ちでも追従は続く。描画負荷によって一度に何歩も進まないようにする。
            float previous = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                yield return RunAuthoredQuest(refillCasualty: true);
            }
            finally { Time.captureDeltaTime = previous; }
        }

        [UnityTest, Performance, Category("ExpeditionSummonProfile")]
        public IEnumerator SummonLifecycleProfile_MeasuresCasualtyRefillWithOneSurvivor()
        {
            yield return OpenQuestRoom();
            ExpeditionSummonLifecycleProfile.PrepareTwoEngineers();
            ExpeditionSummonDeployment3D deployment = FindInRoom<ExpeditionSummonDeployment3D>();
            Assert.IsTrue(deployment.TryDeployConfirmed());
            // Isolate the lifecycle from autonomous movement. Unscaled frames still retire destroyed objects.
            Time.timeScale = 0f;
            var units = new List<ExpeditionSummonDeployment3D.DeployedSummon>(2);
            deployment.CopyActiveSummons(units);
            Assert.AreEqual(2, units.Count);
            ActorRef survivor = units[0].Actor;
            GameManager.Data.GetResources(survivor.Hash).currentHp = 1;
            var profile = new ExpeditionSummonLifecycleProfile("Expedition.CasualtyRefill");
            profile.ObserveModel((CharacterActor3D)GameManager.Data.GetManaged(units[1].Actor.Hash), false);

            for (int i = -ExpeditionSummonLifecycleProfile.Warmup; i < ExpeditionSummonLifecycleProfile.Samples; i++)
            {
                bool measured = i >= 0;
                ActorRef retired = units[1].Actor;
                GameManager.Data.GetResources(retired.Hash).currentHp = 0;
                GameManager.Events.FireCharacterDeath(retired, default);
                profile.Begin();
                bool refilled = deployment.TryDeployConfirmed();
                profile.End(measured);
                Assert.IsTrue(refilled);
                deployment.CopyActiveSummons(units);
                Assert.AreEqual(2, units.Count);
                Assert.AreEqual(survivor, units[0].Actor);
                Assert.AreEqual(1, GameManager.Data.GetVitals(survivor.Hash).currentHp);
                Assert.IsFalse(GameManager.Actors.IsCurrent(retired));
                ActorRef replacement = units[1].Actor;
                Assert.IsTrue(GameManager.Actors.IsCurrent(replacement));
                Assert.AreEqual(GameManager.Data.GetVitals(replacement.Hash).maxHp,
                    GameManager.Data.GetVitals(replacement.Hash).currentHp);
                profile.ObserveModel((CharacterActor3D)GameManager.Data.GetManaged(replacement.Hash), measured);
                yield return null;
                profile.ObserveEditorFrame(measured);
            }
        }

        private IEnumerator RunAuthoredQuest(bool refillCasualty)
        {
            yield return OpenQuestRoom();
            Type questGiverType = FindIntegrationType("Game.Runtime.ExpeditionQuestGiver");
            Component giver = _scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren(questGiverType, true)).Single();
            CharacterActor3D knight = (CharacterActor3D)ReadField(giver, "knight", BindingFlags.NonPublic);
            BoxCollider objective = (BoxCollider)ReadField(giver, "objective", BindingFlags.NonPublic);
            ExpeditionSummonDeployment3D deployment = FindInRoom<ExpeditionSummonDeployment3D>();
            NpcInteraction3D sister = deployment.GetComponent<NpcInteraction3D>();
            Assert.IsNotNull(sister);
            NpcInteraction3D questNpc = FindQuestNpc(sister);
            Assert.IsTrue(knight.Actor.IsValid);
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            ExpeditionSquadPanel panel = FindInRoom<ExpeditionSquadPanel>();
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>()?.Squad;
            Assert.IsNotNull(squad);

            Assert.That(ReadGiverStage(giver), Is.EqualTo(0),
                "The authored scene's journal must open with the quest available.");
            Assert.IsEmpty(squad.GetUnlockedSpecies());

            Talk(knight, questNpc);
            Assert.AreEqual(0, ReadStage());
            Assert.IsFalse((bool)RunLua("return ExpeditionReportQuest()", "asBool"));
            yield return ChooseResponse(_dialogueManager, "ExpeditionAcceptQuest");
            Assert.AreEqual(1, ReadStage());
            Assert.IsFalse((bool)RunLua("return ExpeditionAcceptQuest()", "asBool"));
            yield return CloseConversation(_dialogueManager);

            Vector3 center = objective.transform.TransformPoint(objective.center);
            Vector3 bodyOffset = knight.Body.transform.TransformVector(knight.Body.center);
            Place(knight, center - bodyOffset + Vector3.up * (objective.bounds.size.y + knight.Body.height));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, ReadGiverStage(giver), "An identical XZ position above the goal must not progress the quest.");
            Assert.IsEmpty(squad.GetUnlockedSpecies());

            Place(knight, center - bodyOffset);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, ReadGiverStage(giver));
            Assert.IsEmpty(squad.GetUnlockedSpecies());

            Talk(knight, questNpc);
            yield return ChooseResponse(_dialogueManager, "ExpeditionReportQuest");
            Assert.AreEqual(3, ReadStage());
            Assert.IsFalse((bool)RunLua("return ExpeditionReportQuest()", "asBool"));
            Assert.AreEqual(k_SpeciesId, squad.GetUnlockedSpecies().Single().SpeciesId);
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked(k_SpeciesId));
            yield return CloseConversation(_dialogueManager);

            Assert.IsFalse(panel.gameObject.activeInHierarchy);
            Talk(knight, sister);
            yield return ChooseResponse(_dialogueManager, "ExpeditionOpenSquadPanel");
            yield return CloseConversation(_dialogueManager);
            Assert.IsTrue(panel.isActiveAndEnabled);
            VisualElement squadRoot = panel.GetComponent<UIDocument>().rootVisualElement;
            VisualElement speciesRow = squadRoot.Q("expedition-species-row");
            Assert.AreEqual(k_SpeciesId, speciesRow.Q<Label>("expedition-species-name").text);
            Submit(squadRoot.Q<Button>("expedition-increase"));
            Button loadPreset = squadRoot.Q<Button>("expedition-preset-load");
            Assert.IsFalse(loadPreset.enabledInHierarchy);
            Submit(squadRoot.Q<Button>("expedition-preset-save"));
            Assert.AreEqual("枠 1", squadRoot.Q<DropdownField>("expedition-preset-slot").value);
            Submit(squadRoot.Q<Button>("expedition-decrease"));
            Assert.AreEqual("0", speciesRow.Q<Label>("expedition-quantity").text);
            Submit(loadPreset);
            Assert.AreEqual("1", squadRoot.Q<Label>("expedition-quantity").text);
            Assert.IsEmpty(squad.Confirmed);
            if (refillCasualty) { Submit(squadRoot.Q<Button>("expedition-increase")); }
            Submit(squadRoot.Q<Button>("expedition-confirm"));
            Assert.AreEqual(k_SpeciesId, squad.Confirmed.Single().SpeciesId);
            Assert.AreEqual(refillCasualty ? 2 : 1, squad.ConfirmedCount);
            Submit(squadRoot.Q<Button>("expedition-close"));
            Assert.IsFalse(panel.isActiveAndEnabled);

            Talk(knight, sister);
            yield return ChooseResponse(_dialogueManager, "ExpeditionTryDeployConfirmed");
            yield return CloseConversation(_dialogueManager);
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            Assert.That(summons.Count, Is.EqualTo(refillCasualty ? 2 : 1));
            Assert.AreEqual(k_SpeciesId, summons[0].SpeciesId);
            ActorRef deployedActor = summons[0].Actor;
            Assert.IsTrue(GameManager.Actors.IsCurrent(deployedActor));
            CharacterActor3D summon = GameManager.Data.GetManaged(deployedActor.Hash) as CharacterActor3D;
            Assert.IsNotNull(summon);

            if (refillCasualty)
            {
                yield return VerifyCasualtyRefill(knight, sister, deployment, squad, summons, summon);
                yield break;
            }

            yield return VerifySummonFollowsKnight(knight, summon);

            deployment.CopyActiveSummons(summons);
            Assert.That(summons.Single().Actor, Is.EqualTo(deployedActor));
            Assert.IsTrue(GameManager.Actors.IsCurrent(deployedActor));
            Assert.That(summon.gameObject.scene, Is.EqualTo(_scene));
        }

        private IEnumerator VerifyCasualtyRefill(CharacterActor3D knight, NpcInteraction3D sister,
            ExpeditionSummonDeployment3D deployment, ExpeditionSquad squad,
            List<ExpeditionSummonDeployment3D.DeployedSummon> summons, CharacterActor3D survivor)
        {
            ActorRef survivorRef = survivor.Actor;
            ActorRef lostRef = summons[1].Actor;
            GameManager.Data.GetResources(lostRef.Hash).currentHp = 0;
            GameManager.Events.FireCharacterDeath(lostRef, default);
            yield return null;
            Assert.IsFalse(GameManager.Actors.IsCurrent(lostRef));
            Assert.AreEqual(1, deployment.ActiveCount);

            const int woundedHp = 1;
            GameManager.Data.GetResources(survivorRef.Hash).currentHp = woundedHp;
            SaveManager saves = GameManager.Saves;
            int slot = saves.ActiveSlotIndex;
            saves.SetActiveSlot((slot + 1) % 3);
            Assert.IsFalse(deployment.TryDeployConfirmed());
            Assert.That(deployment.ActiveCount, Is.EqualTo(1));
            saves.SetActiveSlot(slot);

            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(k_SpeciesId, 1) }));
            Assert.IsFalse(deployment.TryDeployConfirmed());
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(k_SpeciesId, 2) }));

            ChallengeDefinition challenge = AssetDatabase.LoadAssetAtPath<ChallengeDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_CaveSentinelEncounter3D.asset");
            Assert.IsNotNull(challenge);
            GameObject testEncounter = new GameObject("Running encounter for refill guard");
            SceneManager.MoveGameObjectToScene(testEncounter, _scene);
            EncounterSession3D session = testEncounter.AddComponent<EncounterSession3D>();
            session.ConfigureForTest(knight, challenge, EncounterTraits.GroupBattle);
            Assert.IsTrue(session.TryStartEncounter());
            Assert.IsFalse(deployment.TryDeployConfirmed());
            Assert.IsTrue(session.IsRunning);
            session.AbortEncounter();
            UnityEngine.Object.Destroy(testEncounter);

            Talk(knight, sister);
            Vector3 survivorPosition = survivor.transform.position;
            yield return ChooseResponse("ExpeditionTryDeployConfirmed");
            deployment.CopyActiveSummons(summons);
            Assert.That(summons.Count, Is.EqualTo(2), "The authored summon response should refill the casualty.");
            Assert.That(summons[0].Actor, Is.EqualTo(survivorRef));
            // 会話中も時間は進み、生存者は追従を続ける。補充で配置し直されていないことだけを見る。
            const float followDriftTolerance = 0.3f;
            Assert.That(Vector3.Distance(survivor.transform.position, survivorPosition), Is.LessThan(followDriftTolerance));
            Assert.That(GameManager.Data.GetVitals(survivorRef.Hash).currentHp, Is.EqualTo(woundedHp));
            Assert.That(summons[1].Actor, Is.Not.EqualTo(lostRef));
            Assert.IsTrue(GameManager.Actors.IsCurrent(summons[1].Actor));
            Assert.IsFalse(summons[1].IsReinforcement);
            Assert.That(saves.ActiveSlotIndex, Is.EqualTo(slot));
            Assert.That(squad.ConfirmedCount, Is.EqualTo(2));
            yield return CloseConversation();

            ActorRef replacement = summons[1].Actor;
            Talk(knight, sister);
            yield return ChooseResponse("ExpeditionTryDeployConfirmed");
            yield return CloseConversation();
            deployment.CopyActiveSummons(summons);
            CollectionAssert.AreEqual(new[] { survivorRef, replacement }, summons.Select(unit => unit.Actor));

            Assert.IsTrue(deployment.TryDismiss(replacement));
            Talk(knight, sister);
            yield return ChooseResponse("ExpeditionTryDeployConfirmed");
            yield return CloseConversation();
            deployment.CopyActiveSummons(summons);
            Assert.That(summons.Single().Actor, Is.EqualTo(survivorRef));
        }

        [UnityTest]
        public IEnumerator PreparationJournal_TracksDuplicateDisabledAndRecreatedSourcesWithoutReadingHiddenRows()
        {
            yield return LoadExpeditionForJournal();
            var panel = FindInRoom<ExpeditionLoadoutPanel3D>();
            var root = panel.GetComponent<UIDocument>().rootVisualElement;
            var journalType = FindIntegrationType("PixelCrushers.QuestMachine.QuestJournal");
            var journal = (Behaviour)_scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren(journalType)).Single();
            var replacement = new GameObject("Replacement journal").AddComponent<CountingQuestJournalSource>();
            panel.Open();
            var tab = root.Q<Button>("loadout-tab-journal");
            Assert.That(tab.style.display.value, Is.EqualTo(DisplayStyle.None));
            journal.enabled = false;
            yield return null;
            Assert.That(tab.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            panel.Close();
            panel.Open();
            Assert.That(replacement.Reads, Is.Zero);
            tab = root.Q<Button>("loadout-tab-journal");
            Submit(tab);
            Assert.That(replacement.Reads, Is.EqualTo(1));
            Assert.That(root.Q<Label>("loadout-journal-quest").text, Does.Contain("試験依頼"));
            UnityEngine.Object.Destroy(replacement.gameObject);
            yield return null;
            yield return null;
            Assert.That(tab.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(root.Q("loadout-journal-quest"), Is.Null);
            journal.enabled = true;
            yield return null;
            Assert.That(tab.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        private IEnumerator LoadExpeditionForJournal()
        {
            const string mock = "Assets/Scenes/ExpeditionMock3DScene.unity";
            _previousTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(mock, new LoadSceneParameters(LoadSceneMode.Additive));
            _scene = SceneManager.GetSceneByPath(mock);
            Assert.IsTrue(SceneManager.SetActiveScene(_scene));
            yield return null;
            ExpeditionLoadoutPanel3D preparation = FindInRoom<ExpeditionLoadoutPanel3D>();
            yield return new WaitUntil(() => preparation.HasPreparationTemplates, TimeSpan.FromSeconds(8),
                () => Assert.Fail("The authored expedition's menu templates did not load."));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
        }

        [UnityTest, Performance]
        public IEnumerator ProfilePreparationJournalLookup_InTheAuthoredExpedition()
        {
            yield return LoadExpeditionForJournal();
            var panel = FindInRoom<ExpeditionLoadoutPanel3D>();
            var resolve = (Func<IExpeditionQuestJournalSource>)Delegate.CreateDelegate(typeof(Func<IExpeditionQuestJournalSource>),
                panel, typeof(ExpeditionLoadoutPanel3D).GetMethod("FindQuestJournal", BindingFlags.Instance | BindingFlags.NonPublic));
            Assert.That(resolve(), Is.Not.Null);
            Measure.Method(() => resolve()).SampleGroup("Preparation.JournalResolver").WarmupCount(3)
                .MeasurementCount(15).IterationsPerMeasurement(32).GC().Run();
            panel.Open();
            Assert.That(panel.GetComponent<UIDocument>().rootVisualElement.Q("expedition-loadout"), Is.Not.Null);
            panel.Close();
            Measure.Method(() => { panel.Open(); panel.Close(); }).SampleGroup("Preparation.OpenClose")
                .WarmupCount(3).MeasurementCount(15).IterationsPerMeasurement(1).GC().Run();
        }

        [UnityTest]
        public IEnumerator AuthoredJournal_ListsAcceptedAndCompletedQuestsFromTheCurrentSlot()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            Type giverType = FindIntegrationType("Game.Runtime.ExpeditionQuestGiver");
            Component giver = _scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren(giverType, true)).Single();
            CharacterActor3D knight = (CharacterActor3D)ReadField(giver, "knight", BindingFlags.NonPublic);
            BoxCollider goal = (BoxCollider)ReadField(giver, "objective", BindingFlags.NonPublic);
            NpcInteraction3D foreman = _scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<NpcInteraction3D>(true))
                .Single(npc => npc.name == "[PLACEHOLDER] Mine foreman");
            ExpeditionLoadoutPanel3D loadout = FindInRoom<ExpeditionLoadoutPanel3D>();
            VisualElement panel = loadout.GetComponent<UIDocument>().rootVisualElement;
            PlayerInput input = knight.GetComponent<PlayerInput>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            SaveManager saves = GameManager.Saves;
            Assert.That(saves.Save(0), Is.Not.Null);

            void ReadJournal(string expected)
            {
                loadout.Open();
                Assert.That(input.currentActionMap.name, Is.EqualTo("UI"));
                Submit(panel.Q<Button>("loadout-tab-journal"));
                Label row = panel.Q<Label>("loadout-journal-quest");
                Assert.That(row?.text, Is.EqualTo(expected));
                if (expected == null) { Assert.That(panel.Q<Label>("loadout-journal-empty"), Is.Not.Null); }
                using NavigationCancelEvent cancel = NavigationCancelEvent.GetPooled();
                Button tab = panel.Q<Button>("loadout-tab-journal");
                cancel.target = tab;
                tab.SendEvent(cancel);
                Assert.That(input.currentActionMap.name, Is.EqualTo("Player"));
                Assert.That(panel.Q("expedition-loadout"), Is.Null);
            }

            ReadJournal(null);
            Talk(knight, foreman);
            Assert.IsTrue(IsConversationActive());
            loadout.Open();
            Assert.That(panel.Q("expedition-loadout"), Is.Null);
            yield return ChooseResponse("ExpeditionAcceptQuest");
            yield return CloseConversation();
            ReadJournal("坑道の測量　進行中");
            Assert.That(saves.Save(1), Is.Not.Null);

            Vector3 center = goal.transform.TransformPoint(goal.center);
            Place(knight, center - knight.Body.transform.TransformVector(knight.Body.center));
            yield return new WaitForFixedUpdate();
            Talk(knight, foreman);
            yield return ChooseResponse("ExpeditionReportQuest");
            yield return CloseConversation();
            ReadJournal("坑道の測量　完了");
            Assert.That(saves.Save(2), Is.Not.Null);

            Assert.IsTrue(saves.Load(0));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            ReadJournal(null);
            Assert.IsTrue(saves.Load(1));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            ReadJournal("坑道の測量　進行中");
            Assert.IsTrue(saves.Load(2));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            ReadJournal("坑道の測量　完了");
        }

        [UnityTest]
        public IEnumerator QuestLua_UsesTheConversationPartnerAndRejectsUnrelatedConversations()
        {
            yield return OpenQuestRoom();
            Type giverType = FindIntegrationType("Game.Runtime.ExpeditionQuestGiver");
            Type linkType = FindIntegrationType("Game.Runtime.ExpeditionQuestDialogueLink");
            Component first = _scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren(giverType, true)).Single();
            CharacterActor3D knight = (CharacterActor3D)ReadField(first, "knight", BindingFlags.NonPublic);
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            NpcInteraction3D sister = FindInRoom<ExpeditionSummonDeployment3D>().GetComponent<NpcInteraction3D>();
            NpcInteraction3D firstNpc = FindQuestNpc(sister);

            Talk(knight, sister);
            Assert.IsTrue(IsConversationActive());
            Assert.AreEqual(-1, ReadStage());
            Assert.IsFalse((bool)RunLua("return ExpeditionAcceptQuest()", "asBool"));
            Assert.AreEqual(0, ReadGiverStage(first));
            yield return CloseConversation();

            GameObject secondNpc = new GameObject("Second quest NPC");
            secondNpc.SetActive(false);
            Component second = secondNpc.AddComponent(giverType);
            Component secondLink = secondNpc.AddComponent(linkType);
            foreach (string field in new[] { "journal", "knight", "objective" })
            {
                FieldInfo source = giverType.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
                source.SetValue(second, source.GetValue(first));
            }
            FieldInfo questField = giverType.GetField("quest", BindingFlags.Instance | BindingFlags.NonPublic);
            object authoredQuest = questField.GetValue(first);
            _secondQuest = (ScriptableObject)authoredQuest.GetType().GetMethod("Clone").Invoke(authoredQuest, null);
            _secondQuest.GetType().GetProperty("isAsset").SetValue(_secondQuest, true);
            PropertyInfo questId = _secondQuest.GetType().GetProperty("id");
            questId.SetValue(_secondQuest, Activator.CreateInstance(questId.PropertyType, "expedition-second-quest"));
            questField.SetValue(second, _secondQuest);
            linkType.GetField("questGiver", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(secondLink, second);
            secondNpc.SetActive(true);

            StartForemanConversation(knight, secondNpc.transform);
            yield return ChooseResponse("ExpeditionAcceptQuest");
            Assert.AreEqual(0, ReadGiverStage(first));
            Assert.AreEqual(1, ReadGiverStage(second));
            yield return CloseConversation();

            // Re-register the first giver after the second and confirm the returned stage follows the participant.
            var firstLink = (Behaviour)first.GetComponent(linkType);
            firstLink.enabled = false;
            firstLink.enabled = true;
            Talk(knight, firstNpc);
            Assert.AreEqual(0, ReadStage());
            FieldInfo conversant = linkType.GetField("questConversant", BindingFlags.Instance | BindingFlags.NonPublic);
            conversant.SetValue(secondLink, firstNpc.transform);
            Assert.AreEqual(-1, ReadStage());
            Assert.IsFalse((bool)RunLua("return ExpeditionAcceptQuest()", "asBool"));
            conversant.SetValue(secondLink, null);
            yield return ChooseResponse("ExpeditionAcceptQuest");
            yield return CloseConversation();

            var objective = (BoxCollider)ReadField(first, "objective", BindingFlags.NonPublic);
            Vector3 center = objective.transform.TransformPoint(objective.center);
            Place(knight, center - knight.Body.transform.TransformVector(knight.Body.center));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, ReadGiverStage(first));
            Assert.AreEqual(2, ReadGiverStage(second));
            Assert.AreEqual(-1, ReadStage());
            Assert.IsFalse((bool)RunLua("return ExpeditionReportQuest()", "asBool"));

            Talk(knight, firstNpc);
            yield return ChooseResponse("ExpeditionReportQuest");
            Assert.AreEqual(3, ReadGiverStage(first));
            Assert.AreEqual(2, ReadGiverStage(second));
            yield return CloseConversation();
            StartForemanConversation(knight, secondNpc.transform);
            yield return ChooseResponse("ExpeditionReportQuest");
            Assert.AreEqual(3, ReadGiverStage(second));
        }

        private static readonly bool[] s_UseGamepad = { false, true };

        [UnityTest]
        public IEnumerator DefaultInteraction_TapToSpeakToForemanAndAcceptQuest(
            [ValueSource(nameof(s_UseGamepad))] bool useGamepad)
        {
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new();
            Gamepad pad = _padBeforeLoad = InputSystem.AddDevice<Gamepad>();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return OpenQuestRoom();
                NpcInteraction3D foreman = FindQuestNpc(FindInRoom<ExpeditionSummonDeployment3D>().GetComponent<NpcInteraction3D>());
                PlayerCharacterInput3D controls = FindInRoom<PlayerCharacterInput3D>();
                CharacterActor3D knight = controls.GetComponent<CharacterActor3D>();
                PlayerInput input = knight.GetComponent<PlayerInput>();
                input.neverAutoSwitchControlSchemes = true;
                if (useGamepad) { input.SwitchCurrentControlScheme("Gamepad", pad); }
                else { input.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse); }
                Place(knight, foreman.transform.position + Vector3.back - (knight.Motor.FeetPosition - knight.transform.position));
                yield return new WaitForFixedUpdate();
                Assert.That(controls.GetInteractionPrompt(out _), Does.StartWith(useGamepad ? "B" : "E").And.Contain("工兵長"));
                if (useGamepad) { InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.East)); }
                else { InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E)); }
                InputSystem.Update();
                if (useGamepad) { InputSystem.QueueStateEvent(pad, new GamepadState()); }
                else { InputSystem.QueueStateEvent(keyboard, new KeyboardState()); }
                InputSystem.Update();
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.IsTrue(IsConversationActive());
                yield return ChooseResponse("ExpeditionAcceptQuest");
                Assert.AreEqual(1, ReadStage());
                yield return CloseConversation();
            }
            finally
            {
                if (keyboard.added) { InputSystem.RemoveDevice(keyboard); }
                if (mouse.added) { InputSystem.RemoveDevice(mouse); }
            }
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_ConsumesMenuAndAttackUntilGameplayResumes()
        {
            // バッチ実行ではEditorが入力デバイスを持たない。読み込み前に加え、PlayerInputが有効化時にユーザーを作れるようにする。
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new();
            Gamepad pad = _padBeforeLoad = InputSystem.AddDevice<Gamepad>();
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            var knight = FindInRoom<PlayerCharacterInput3D>().GetComponent<CharacterActor3D>();
            NpcInteraction3D foreman = _scene.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<NpcInteraction3D>(true)).Single(npc => npc.name == "[PLACEHOLDER] Mine foreman");
            PlayerInput input = knight.GetComponent<PlayerInput>();
            bool previous = input.neverAutoSwitchControlSchemes;
            InputAction attack = input.actions.FindAction("Player/Attack", throwIfNotFound: true);
            int presses = 0;
            int starts = 0;
            void Observe(InputAction.CallbackContext context)
            {
                if (context.control == pad.rightShoulder) { presses++; }
            }
            using IDisposable listener = GameManager.Events.OnActionExecution.Subscribe(signal =>
            {
                if (signal.kind == ActionSignalKind.Started && signal.execution.ownerRef == knight.Actor) { starts++; }
            });
            attack.performed += Observe;
            try
            {
                input.neverAutoSwitchControlSchemes = true;
                input.SwitchCurrentControlScheme("Gamepad", pad);
                Talk(knight, foreman);
                Assert.IsTrue(IsConversationActive());
                Assert.IsTrue(ConversationState.IsActive);
                Assert.That(Time.timeScale, Is.GreaterThan(0f), "会話中も時間は止めない");
                Assert.AreEqual("UI", input.currentActionMap.name);
                foreach (GamepadButton button in new[] { GamepadButton.Start, GamepadButton.RightShoulder })
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(button));
                    InputSystem.Update();
                    Assert.IsTrue(pad[button].isPressed);
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    InputSystem.Update();
                    Assert.IsFalse(pad[button].isPressed);
                    yield return null;
                }
                Assert.IsTrue(IsConversationActive());
                Assert.AreEqual(DisplayStyle.None, FindInRoom<ConsumableBeltPanel3D>().GetComponent<UIDocument>()
                    .rootVisualElement.Q("consumable-belt-editor").resolvedStyle.display);
                yield return ChooseResponse("ExpeditionAcceptQuest");
                yield return CloseConversation();
                yield return new WaitForFixedUpdate();
                Assert.AreEqual("Player", input.currentActionMap.name);
                Assert.IsFalse(GameManager.Actions.IsPrimaryExecuting(knight.Actor.Hash));
                Assert.Zero(presses, "会話中の入力を復帰後に持ち越さない。");
                Assert.Zero(starts);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightShoulder));
                InputSystem.Update();
                Assert.AreEqual(1, presses, "復帰後の攻撃ボタンをゲーム側で1度だけ受け取る。");
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(1, starts);
                Assert.IsTrue(GameManager.Actions.IsPrimaryExecuting(knight.Actor.Hash));
            }
            finally
            {
                attack.performed -= Observe;
                input.neverAutoSwitchControlSchemes = previous;
                InputSystem.RemoveDevice(pad);
            }
        }

        [UnityTest]
        public IEnumerator AuthoredForemanConversation_DisablingTheBridgeRestoresGameplayAndKeepsTimeBeforeDialogueEnds()
        {
            yield return LoadExpeditionForJournal();
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            var controller = (Component)ReadDialogue(_dialogueManager, "instance");
            var bridge = (Behaviour)controller.GetComponent(FindIntegrationType("Game.Runtime.DialogueSystemBridge"));
            Assert.IsTrue(bridge.isActiveAndEnabled);
            var input = FindInRoom<PlayerCharacterInput3D>().GetComponent<PlayerInput>();
            InputActionMap gameplay = input.currentActionMap;
            Assert.AreEqual("Player", gameplay.name);
            NpcInteraction3D foreman = _scene.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<NpcInteraction3D>(true)).Single(npc => npc.name == "[PLACEHOLDER] Mine foreman");

            Time.timeScale = .5f;
            Talk(input.GetComponent<CharacterActor3D>(), foreman);
            Assert.IsTrue(IsConversationActive());
            Assert.AreEqual(.5f, Time.timeScale, "会話の開始で時間を変えない");
            Assert.IsTrue(ConversationState.IsActive);
            Assert.AreEqual("UI", input.currentActionMap.name);
            Assert.IsFalse(gameplay.enabled);

            bridge.enabled = false;
            Assert.IsTrue(IsConversationActive());
            Assert.IsFalse(ConversationState.IsActive);
            Assert.AreEqual(.5f, Time.timeScale);
            Assert.AreSame(gameplay, input.currentActionMap);
            Assert.IsTrue(gameplay.enabled);
            yield return CloseConversation();
        }

        private IEnumerator OpenQuestRoom()
        {
            _previousTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            SceneManager.SetActiveScene(_scene);
            yield return null;
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();

            // Pixel Crushers and its adapters are in predefined assemblies that the test asmdef cannot reference.
            _dialogueManager = FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            _lua = FindIntegrationType("PixelCrushers.DialogueSystem.Lua");
        }

        [UnityTearDown]
        public IEnumerator UnloadRoom()
        {
            if (IsConversationActive(_dialogueManager)) { _dialogueManager.GetMethod("StopConversation").Invoke(null, null); }
            if (_scene.isLoaded) { yield return SceneManager.UnloadSceneAsync(_scene); }
            if (_secondQuest != null)
            {
                _secondQuest.GetType().GetProperty("isAsset").SetValue(_secondQuest, false);
                UnityEngine.Object.Destroy(_secondQuest);
            }
            Time.timeScale = _previousTimeScale;
            if (_padBeforeLoad != null && _padBeforeLoad.added) { InputSystem.RemoveDevice(_padBeforeLoad); }
            _padBeforeLoad = null;
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private static void Talk(CharacterActor3D knight, NpcInteraction3D npc)
        {
            Vector3 targetFeet = npc.transform.position + Vector3.back;
            Place(knight, targetFeet - (knight.Motor.FeetPosition - knight.transform.position));
            Assert.IsTrue(npc.CanInteract(knight.Actor.Hash));
            npc.Interact(knight.Actor.Hash);
        }

        private static void Place(CharacterActor3D knight, Vector3 position)
        {
            knight.Body.enabled = false;
            knight.transform.position = position;
            knight.Body.enabled = true;
            Physics.SyncTransforms();
        }

        private static IEnumerator VerifySummonFollowsKnight(CharacterActor3D knight, CharacterActor3D summon)
        {
            const float arrivalTolerance = 0.15f;
            const float followDistanceTolerance = 2.5f;
            Vector3 summonStart = summon.Motor.FeetPosition;
            // The southwest side of the mine is open floor behind the Sister interaction point.
            Vector3 destination = new Vector3(1.4f, 0f, -6.4f);
            for (int step = 0; step < 120; step++)
            {
                Vector3 offset = destination - knight.Motor.FeetPosition;
                offset.y = 0f;
                if (offset.sqrMagnitude <= arrivalTolerance * arrivalTolerance) { break; }
                knight.Motor.Simulate(offset.normalized, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(Vector3.Distance(knight.Motor.FeetPosition, destination), Is.LessThan(0.25f));

            for (int step = 0; step < 90 && Vector3.Distance(knight.Motor.FeetPosition, summon.Motor.FeetPosition) > followDistanceTolerance; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(Vector3.Distance(summon.Motor.FeetPosition, summonStart), Is.GreaterThan(2f));
            Assert.That(Vector3.Distance(knight.Motor.FeetPosition, summon.Motor.FeetPosition), Is.LessThanOrEqualTo(followDistanceTolerance));
        }

        private IEnumerator ChooseResponse(string script) => ChooseResponse(_dialogueManager, script);

        private IEnumerator CloseConversation() => CloseConversation(_dialogueManager);

        private bool IsConversationActive() => IsConversationActive(_dialogueManager);

        internal static IEnumerator ChooseResponse(Type dialogueManager, string script)
        {
            Type argsType = FindIntegrationType("PixelCrushers.DialogueSystem.SelectedResponseEventArgs");
            for (int frame = 0; frame < 60; frame++)
            {
                object state = ReadDialogue(dialogueManager, "currentConversationState");
                object view = ReadDialogue(dialogueManager, "conversationView");
                if (state != null && view != null)
                {
                    Array responses = (Array)ReadField(state, "pcResponses");
                    foreach (object response in responses)
                    {
                        object entry = ReadField(response, "destinationEntry");
                        string userScript = (string)ReadField(entry, "userScript");
                        if ((bool)ReadField(response, "enabled") && userScript != null && userScript.Contains(script))
                        {
                            Assert.IsTrue(ConversationState.IsActive);
                            object selection = Activator.CreateInstance(argsType, response);
                            view.GetType().GetMethod("SelectResponse").Invoke(view, new[] { selection });
                            yield return null;
                            yield break;
                        }
                    }

                    view.GetType().GetMethod("OnConversationContinueAll").Invoke(view, null);
                }

                yield return null;
            }

            Assert.Fail($"The authored conversation did not provide a response for {script}.");
        }

        internal static IEnumerator CloseConversation(Type dialogueManager)
        {
            if (IsConversationActive(dialogueManager)) { dialogueManager.GetMethod("StopConversation").Invoke(null, null); }
            yield return null;
            Assert.IsFalse(IsConversationActive(dialogueManager));
            Assert.That(Time.timeScale, Is.GreaterThan(0f));
        }

        internal static bool IsConversationActive(Type dialogueManager) => dialogueManager != null
            && (bool)ReadDialogue(dialogueManager, "isConversationActive");

        private static void Submit(Button button)
        {
            Assert.IsNotNull(button);
            Assert.IsTrue(button.enabledInHierarchy);
            Assert.IsNotNull(button.panel);
            using (NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled())
            {
                submit.target = button;
                button.SendEvent(submit);
            }
        }

        private static object ReadDialogue(Type dialogueManager, string property) => dialogueManager.GetProperty(property).GetValue(null);

        private void StartForemanConversation(CharacterActor3D knight, Transform npc)
        {
            Type[] signature = { typeof(string), typeof(Transform), typeof(Transform) };
            _dialogueManager.GetMethod("StartConversation", signature)
                .Invoke(null, new object[] { "Expedition/Mine Foreman", knight.transform, npc });
        }

        private static int ReadGiverStage(Component giver) => (int)giver.GetType().GetProperty("Stage").GetValue(giver);

        private int ReadStage() => (int)RunLua("return ExpeditionQuestStage()", "asInt");

        private object RunLua(string script, string result)
        {
            MethodInfo run = _lua.GetMethod("Run", new[] { typeof(string), typeof(bool), typeof(bool) });
            object value = run.Invoke(null, new object[] { script, false, true });
            return value.GetType().GetProperty(result).GetValue(value);
        }

        private T FindInRoom<T>() where T : Component => _scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).Single();

        private NpcInteraction3D FindQuestNpc(NpcInteraction3D sister) => _scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<NpcInteraction3D>(true)).Single(npc => npc != sister);

        private static object ReadField(object instance, string name, BindingFlags visibility = BindingFlags.Public)
            => instance.GetType().GetField(name, BindingFlags.Instance | visibility).GetValue(instance);

        internal static Type FindIntegrationType(string name) => Type.GetType($"{name}, Assembly-CSharp")
            ?? Type.GetType($"{name}, Assembly-CSharp-firstpass", throwOnError: true);
    }
}
#endif
