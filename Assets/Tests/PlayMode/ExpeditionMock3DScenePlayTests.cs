#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionMock3DScenePlayTests
    {
        private const string k_Mock = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const string k_PassageA = "Assets/Scenes/StreamingAreaA3DTestScene.unity";
        private const string k_PassageB = "Assets/Scenes/StreamingAreaB3DTestScene.unity";
        private readonly HashSet<GameObject> _existingVendorSaves = new HashSet<GameObject>();
        private Scene _mock;
        private string _saveDirectory;

        [UnityTearDown]
        public IEnumerator UnloadMock()
        {
            foreach (string path in new[] { k_PassageA, k_PassageB })
            {
                Scene passage = SceneManager.GetSceneByPath(path);
                if (passage.isLoaded) { yield return SceneManager.UnloadSceneAsync(passage); }
            }
            if (_mock.isLoaded) { yield return SceneManager.UnloadSceneAsync(_mock); }
            foreach (GameObject root in ExpeditionEvent3DScenePlayTests.VendorSaveRoots())
            {
                if (!_existingVendorSaves.Contains(root)) { Object.Destroy(root); }
            }
            _existingVendorSaves.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
            if (Directory.Exists(_saveDirectory)) { Directory.Delete(_saveDirectory, recursive: true); }
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_SisterWardsKnightAndNativeRouteStreamsBothPassages()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            CompanionController3D companion = sister.GetComponent<CompanionController3D>();
            LevelStreamingController streaming = GameManager.LevelStreaming;
            PlayerCharacterInput3D input = knight.GetComponent<PlayerCharacterInput3D>();
            Assert.IsNotNull(companion);
            Assert.IsNotNull(streaming);
            Assert.IsTrue(knight.IsAlive);
            Assert.IsTrue(sister.IsAlive);
            ActorRef knightRef = knight.Actor;
            ActorRef sisterRef = sister.Actor;
            float sisterStart = sister.transform.position.z;
            input.enabled = false;

            bool warded = false;
            for (int step = 0; step < 100 && !warded; step++)
            {
                knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                warded = companion.TryCooperate(knight);
                if (!warded) { yield return new WaitForFixedUpdate(); }
            }
            Assert.IsTrue(warded);
            Assert.IsTrue(companion.IsCooperating);
            Assert.That(GameManager.Data.GetStatusEffects(knightRef.Hash).DefenseMultiplier, Is.GreaterThan(1f));

            yield return WalkForward(knight, 1f);
            yield return WaitForArea(streaming, k_PassageA);
            yield return WalkForward(knight, 5.8f);
            yield return WaitForArea(streaming, k_PassageB);
            Assert.IsTrue(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
            Assert.That(sister.transform.position.z, Is.GreaterThan(sisterStart + 5f));

            yield return WalkForward(knight, 9.7f);
            float deadline = Time.realtimeSinceStartup + 5f;
            while (streaming.Orchestrator.IsLoaded(k_PassageA) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(SceneManager.GetSceneByPath(k_PassageA).isLoaded);
            Scene passageB = SceneManager.GetSceneByPath(k_PassageB);
            Assert.IsTrue(passageB.isLoaded);
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(passageB));
            Assert.That(knight.Actor, Is.EqualTo(knightRef));
            Assert.That(sister.Actor, Is.EqualTo(sisterRef));
            Assert.That(knight.gameObject.scene, Is.EqualTo(_mock));
            Assert.That(sister.gameObject.scene, Is.EqualTo(_mock));

            BossEncounter3D encounter = Find<BossEncounter3D>("Cave Sentinel encounter");
            CharacterActor3D sentinel = Find<CharacterActor3D>("[PLACEHOLDER] Cave Sentinel");
            UIDocument cycleDocument = Find<UIDocument>("Expedition next playthrough");
            Button nextCycle = cycleDocument.rootVisualElement.Q<Button>("next-cycle-open");
            Assert.IsNotNull(nextCycle);
            Assert.That(nextCycle.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.IsTrue(encounter.IsRunning);

            yield return WalkForward(knight, sentinel.transform.position.z - 1.75f);
            Assert.IsTrue(knight.Motor.IsGrounded);
            Assert.That(knight.Motor.Ground.Surface.gameObject.scene, Is.EqualTo(_mock));

            AttackInfo sword = new SerializedObject(input).FindProperty("attack3D").objectReferenceValue as AttackInfo;
            Assert.IsNotNull(sword);
            Assert.That(sword.attack3D.shape, Is.EqualTo(AttackShape3D.Melee));
            GameActionRuntime actions = GameManager.Actions;
            for (int strike = 0; strike < 16 && sentinel.IsAlive; strike++)
            {
                int healthBefore = GameManager.Data.GetVitals(sentinel.ObjectHash).currentHp;
                Assert.IsTrue(actions.Execute3D(knight, sword, out long instanceId));
                for (int step = 0; step < 60 && actions.Execution.TryGetInstance(instanceId, out _); step++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsFalse(actions.Execution.TryGetInstance(instanceId, out _));
                Assert.That(GameManager.Data.GetVitals(sentinel.ObjectHash).currentHp, Is.LessThan(healthBefore));
            }

            Assert.IsFalse(sentinel.IsAlive);
            Assert.That(encounter.Result.state, Is.EqualTo(ChallengeState.Completed));
            PlayerProgression3D growth = knight.GetComponent<PlayerProgression3D>();
            Assert.AreEqual(2, growth.Level);
            Assert.AreEqual(150, growth.CurrentExp);
            yield return null;
            Assert.IsTrue(GameManager.NextPlaythrough.CanBeginNext);
            Assert.That(nextCycle.style.display.value, Is.EqualTo(DisplayStyle.Flex));
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_RestoresTheSistersConfirmedTacticsInEachSlot()
        {
            yield return LoadMock();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CompanionController3D sister = Find<CompanionController3D>("[PLACEHOLDER] Expedition sister");
            CompanionAIConfig tactic = sister.GetAIConfig();
            Assert.IsNotEmpty(tactic.modes);

            tactic.modes[0].modeName = "先行探索";
            sister.ConfirmAIConfig(tactic);
            GameManager.Saves.Save(0);
            tactic.modes[0].modeName = "護衛";
            sister.ConfirmAIConfig(tactic);
            GameManager.Saves.Save(1);

            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.AreEqual("先行探索", sister.GetAIConfig().modes[0].modeName);
            Assert.IsTrue(GameManager.Saves.Load(1));
            Assert.AreEqual("護衛", sister.GetAIConfig().modes[0].modeName);
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_EquipmentTableAndSurveyLeadToPlayerGrowth()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            PlayerInput input = knight.GetComponent<PlayerInput>();
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            PlayerProgression3D progression = knight.GetComponent<PlayerProgression3D>();
            UIDocument document = Find<UIDocument>("Expedition loadout and growth");
            NpcInteraction3D table = Find<NpcInteraction3D>("Expedition equipment table");
            int hash = knight.Actor.Hash;
            Assert.AreEqual(4201, loadout.CurrentWeaponId);
            Assert.AreEqual(4211, loadout.CurrentCoreId);
            Assert.AreEqual(4221, loadout.GetSpellId(0));
            Assert.AreEqual(4241, loadout.CurrentCooperationId);
            Assert.AreEqual(1, progression.Level);
            int intelligence = GameManager.Data.GetAttributes(hash).intel;

            yield return WalkNear(knight, table.transform.position);
            Assert.IsTrue(table.CanInteract(hash));
            table.Interact(hash);
            Assert.AreEqual("UI", input.currentActionMap.name);
            VisualElement root = document.rootVisualElement;
            Submit(root, "loadout-weapon-4202");
            Assert.AreEqual(4202, loadout.CurrentWeaponId);
            Submit(root, "loadout-tab-cores");
            Submit(root, "loadout-core-4212");
            Assert.AreEqual(4212, loadout.CurrentCoreId);
            Assert.AreEqual(intelligence + 4, GameManager.Data.GetAttributes(hash).intel);
            Submit(root, "loadout-tab-magic");
            Submit(root, "loadout-magic-slot-1");
            Submit(root, "loadout-magic-4222");
            Assert.AreEqual(1, loadout.ActiveSpellSlot);
            Assert.AreEqual(4222, loadout.GetSpellId(1));
            Submit(root, "loadout-tab-cooperation");
            Assert.IsNull(root.Q<Label>("loadout-cooperation-empty"));
            Assert.AreEqual("防御支援", root.Q<Button>("loadout-cooperation-4241")?.text);
            Assert.AreEqual("攻撃支援", root.Q<Button>("loadout-cooperation-4242")?.text);
            Submit(root, "loadout-cooperation-4242");
            Assert.AreEqual(4242, loadout.CurrentCooperationId);
            Assert.AreEqual(1, GameManager.Inventory.Remove(4242, 1));
            Submit(root, "loadout-tab-magic");
            Submit(root, "loadout-tab-cooperation");
            Assert.AreEqual("連携が未装備です", root.Q<Label>("loadout-cooperation-empty")?.text);
            Assert.IsNull(root.Q<Button>("loadout-cooperation-4242"));
            Submit(root, "loadout-cooperation-4241");
            Assert.AreEqual(4241, loadout.CurrentCooperationId);
            Assert.IsNull(root.Q<Label>("loadout-cooperation-empty"));
            Submit(root, "loadout-close");
            Assert.AreEqual("Player", input.currentActionMap.name);

            ExplorationExperience3D survey = Find<ExplorationExperience3D>("Survey point");
            yield return WalkNear(knight, survey.transform.position);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, progression.Level);
            Assert.AreEqual(3, progression.AvailablePoints);
            int strength = GameManager.Data.GetAttributes(hash).str;

            document.GetComponent<ExpeditionLoadoutPanel3D>().Open();
            Submit(root, "loadout-tab-growth");
            Submit(root, "loadout-stat-Str");
            Assert.AreEqual(2, progression.AvailablePoints);
            Assert.AreEqual(strength + 1, GameManager.Data.GetAttributes(hash).str);
            Submit(root, "loadout-close");
            Assert.AreEqual("Player", input.currentActionMap.name);
        }

        [UnityTest]
        public IEnumerator AuthoredExpedition_ReflectionDrillReturnsAHostileBoltToItsCaster()
        {
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            CompanionController3D sister = Find<CompanionController3D>("[PLACEHOLDER] Expedition sister");
            ActorRef sisterRef = sister.GetComponent<CharacterActor3D>().Actor;
            ExpeditionLoadoutPanel3D panel = Find<ExpeditionLoadoutPanel3D>("Expedition loadout and growth");
            panel.Open();
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            Submit(root, "loadout-tab-cooperation");
            Assert.AreEqual("反射盾", root.Q<Button>("loadout-cooperation-4243")?.text);
            Submit(root, "loadout-cooperation-4243");
            Submit(root, "loadout-close");

            int knightHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            bool reflected = false;
            using var observation = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                if (change.result.defenderRef == caster.Actor && change.result.attackerRef == sisterRef
                    && change.result.actionInstanceId == 0 && change.result.totalDamage > 0) { reflected = true; }
            });

            // この位置は試射範囲の外。最後に射手の前まで西へ進む。
            yield return WalkNear(knight, new Vector3(-1.9f, 0f, -1.7f));
            yield return WalkNear(knight, caster.transform.position + Vector3.right * 2.6f);
            Vector3 facing = Vector3.ProjectOnPlane(caster.transform.position - knight.transform.position, Vector3.up);
            knight.transform.rotation = Quaternion.LookRotation(facing);
            Assert.IsTrue(sister.TryCooperate(knight));

            for (int step = 0; step < 200 && !reflected; step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(reflected);
            Assert.AreEqual(knightHp, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp);
        }

        [UnityTest]
        public IEnumerator AuthoredReinforcementDrill_UsesPreparedDeckAndRetiresOnlyTemporarySummons()
        {
            const string species = "goblin-engineer";
            const string questCompletion = "test.mine-survey.report";
            yield return LoadMock(makeActive: true);

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerCharacterInput3D controls = knight.GetComponent<PlayerCharacterInput3D>();
            controls.enabled = false;
            EncounterGoal3D drill = Find<EncounterGoal3D>("Reinforcement drill");
            BossEncounter3D boss = Find<BossEncounter3D>("Cave Sentinel encounter");
            NpcInteraction3D muster = Find<NpcInteraction3D>("Drill muster post");
            NpcInteraction3D retreat = Find<NpcInteraction3D>("Drill retreat post");
            SerializedProperty targets = new SerializedObject(controls).FindProperty("interactionTargets");
            UnityEngine.Object[] authoredTargets = Enumerable.Range(0, targets.arraySize)
                .Select(index => targets.GetArrayElementAtIndex(index).objectReferenceValue).ToArray();
            CollectionAssert.Contains(authoredTargets, muster);
            CollectionAssert.Contains(authoredTargets, retreat);
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");
            ExpeditionSquadPanel panel = Find<ExpeditionSquadPanel>("Expedition squad panel");
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.That(drill.Traits, Is.EqualTo(EncounterTraits.GroupBattle));
            Assert.That(boss.Traits, Is.EqualTo(EncounterTraits.Boss));

            yield return WalkNear(knight, muster.transform.position);
            Assert.IsTrue(muster.CanInteract(knight.Actor.Hash));
            muster.Interact(knight.Actor.Hash);
            Assert.IsFalse(drill.IsRunning);
            Assert.IsFalse(panel.isActiveAndEnabled);

            // The authored quest fixture covers earning this same completion through dialogue.
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(questCompletion,
                new[] { new ExpeditionAidUnlocks.Completion(questCompletion, species) }));
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 2) }));
            muster.Interact(knight.Actor.Hash);
            Assert.IsTrue(drill.IsRunning);
            Assert.IsTrue(panel.isActiveAndEnabled);
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            Submit(root, "expedition-reinforcements");
            Submit(root, "expedition-increase");
            Assert.IsFalse(root.Q<Button>("expedition-increase").enabledInHierarchy);
            Submit(root, "expedition-preset-save");
            Submit(root, "expedition-decrease");
            Submit(root, "expedition-preset-load");
            Assert.That(root.Q<Label>("expedition-count").text, Is.EqualTo("体数 1 / 1"));

            // Deploy the normal group and reinforcement in one tick so both original points are occupied.
            Assert.IsTrue(deployment.TryDeployConfirmed());
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ActorRef[] normal = summons.Select(unit => unit.Actor).ToArray();
            Assert.That(normal, Has.Length.EqualTo(2));
            Submit(root, "expedition-confirm");
            deployment.CopyActiveSummons(summons);
            ActorRef reinforcement = summons.Single(unit => unit.IsReinforcement).Actor;
            Assert.That(summons.Count, Is.EqualTo(3));
            Assert.IsFalse(normal.Contains(reinforcement));
            CharacterActor3D extra = (CharacterActor3D)GameManager.Data.GetManaged(reinforcement.Hash);
            Assert.IsTrue(Find<EncounterCombat3D>("Reinforcement drill").Drives(extra));
            Vector3 reservedPoint = Find<Transform>("Drill reserve deployment").position;
            Assert.That(Vector3.Distance(extra.Motor.FeetPosition, reservedPoint), Is.LessThan(0.1f));
            Assert.IsFalse(root.Q<Button>("expedition-confirm").enabledInHierarchy);
            Submit(root, "expedition-close");

            yield return WalkNear(knight, Find<Transform>("Drill goal").position);
            yield return new WaitForFixedUpdate();
            Assert.That(drill.Result.state, Is.EqualTo(ChallengeState.Completed));
            VerifyNormalGroup();
            Assert.IsFalse(GameManager.Actors.IsCurrent(reinforcement));

            yield return WalkNear(knight, muster.transform.position);
            muster.Interact(knight.Actor.Hash);
            Assert.IsTrue(drill.IsRunning);
            root = panel.GetComponent<UIDocument>().rootVisualElement;
            Submit(root, "expedition-reinforcements");
            Submit(root, "expedition-preset-load");
            Submit(root, "expedition-confirm");
            deployment.CopyActiveSummons(summons);
            ActorRef retry = summons.Single(unit => unit.IsReinforcement).Actor;
            Assert.That(retry, Is.Not.EqualTo(reinforcement));
            Submit(root, "expedition-close");

            yield return WalkNear(knight, retreat.transform.position);
            Assert.IsTrue(retreat.CanInteract(knight.Actor.Hash));
            retreat.Interact(knight.Actor.Hash);
            Assert.That(drill.Result.state, Is.EqualTo(ChallengeState.Failed));
            VerifyNormalGroup();
            Assert.IsFalse(GameManager.Actors.IsCurrent(retry));
            Assert.IsTrue(boss.IsRunning);

            void VerifyNormalGroup()
            {
                deployment.CopyActiveSummons(summons);
                Assert.That(summons.Select(unit => unit.Actor), Is.EquivalentTo(normal));
                Assert.That(squad.ConfirmedCount, Is.EqualTo(2));
            }
        }

        [UnityTest]
        public IEnumerator AuthoredReinforcementDrill_WhenPanelIsDestroyed_TearsDownTheAttemptOnce()
        {
            const string species = "goblin-engineer";
            const string questCompletion = "test.mine-survey.report";
            yield return LoadMock(makeActive: true);

            ExpeditionReinforcementDrill3D drill = Find<ExpeditionReinforcementDrill3D>("Reinforcement drill");
            EncounterGoal3D encounter = drill.GetComponent<EncounterGoal3D>();
            ExpeditionEncounterBudget3D budget = drill.GetComponent<ExpeditionEncounterBudget3D>();
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");
            ExpeditionSquadPanel panel = Find<ExpeditionSquadPanel>("Expedition squad panel");
            GameObject opponent = Find<Transform>("[PLACEHOLDER] Drill opponent").gameObject;
            List<ChallengeState> endings = new();
            encounter.Ended += endings.Add;

            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(questCompletion,
                new[] { new ExpeditionAidUnlocks.Completion(questCompletion, species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());
            drill.Open();
            Assert.IsTrue(panel.isActiveAndEnabled);
            Assert.IsTrue(opponent.activeSelf);
            Assert.IsTrue(budget.TryDeployReinforcements(new[] { new ExpeditionSquad.Selection(species, 1) }));
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ActorRef normal = summons.Single(unit => !unit.IsReinforcement).Actor;
            ActorRef reinforcement = summons.Single(unit => unit.IsReinforcement).Actor;

            UnityEngine.Object.Destroy(panel.gameObject);
            yield return null;
            Assert.IsTrue(panel == null);
            Assert.IsTrue(encounter.IsRunning);
            drill.enabled = false;
            Assert.IsFalse(opponent.activeSelf);
            Assert.IsFalse(budget.IsOpen);
            Assert.IsTrue(GameManager.Actors.IsCurrent(normal));
            Assert.IsFalse(GameManager.Actors.IsCurrent(reinforcement));

            yield return SceneManager.UnloadSceneAsync(_mock);
            CollectionAssert.AreEqual(new[] { ChallengeState.Failed }, endings);
        }

        [UnityTest]
        public IEnumerator AuthoredExplorationFocus_EngineerReportsAndHitsTheSelectedCaster()
            => RunAuthoredExplorationFocus(loseSupport: false);

        [UnityTest]
        public IEnumerator AuthoredExplorationFocus_WhenEngineersSupportIsDisabled_WaitsForGroundAndHitsUnderSameOrder()
            => RunAuthoredExplorationFocus(loseSupport: true);

        private IEnumerator RunAuthoredExplorationFocus(bool loseSupport)
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D caster = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");

            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());
            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ActorRef engineer = summons.Single(unit => !unit.IsReinforcement).Actor;
            ActorRef target = caster.Actor;
            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable receiptListener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            var hits = new List<DamageResult>();
            using System.IDisposable hitListener = GameManager.Events.OnDamageDealt.Subscribe(hit =>
            {
                if (hit.result.attackerRef == engineer && hit.result.defenderRef == target) { hits.Add(hit.result); }
            });
            var freeze = new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f };
            Assert.IsTrue(GameManager.StatusEffects.Apply(engineer.Hash, freeze));
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, target));
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.FocusFire));
            Assert.IsFalse(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, target, aimRange: 0.5f));
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.FocusFire));
            yield return new WaitForFixedUpdate();
            Assert.That(receipts, Has.Count.EqualTo(1));
            Assert.That(receipts[0].Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.That(receipts[0].Recipient, Is.EqualTo(engineer));
            long firstOrder = receipts[0].OrderId;

            if (loseSupport)
            {
                Assert.True(MultiLockTargeting3D.TryGetActor(engineer, out CharacterActor3D shooter));
                EncounterCombatant3D combatant = shooter.GetComponent<EncounterCombatant3D>();
                Vector3 castFeet = caster.Motor.FeetPosition;
                Vector3 towardKnight = knight.Motor.FeetPosition - castFeet;
                towardKnight.y = 0f;
                Vector3 standing = castFeet + towardKnight.normalized * 2f + Vector3.up;
                var supportObject = new GameObject("Engineer test support");
                SceneManager.MoveGameObjectToScene(supportObject, _mock);
                supportObject.layer = LayerMask.NameToLayer("Ground");
                supportObject.transform.position = standing - Vector3.up * 0.1f;
                BoxCollider support = supportObject.AddComponent<BoxCollider>();
                support.size = new Vector3(2f, 0.2f, 2f);
                PlaceOnSupport();

                int starts = 0;
                using System.IDisposable attemptListener = GameManager.Events.OnActionExecution.Subscribe(notice =>
                {
                    if (notice.kind == ActionSignalKind.Started && notice.execution.ownerRef == engineer
                        && notice.execution.targetRef == target) { starts++; }
                });
                support.enabled = false;
                Assert.That(shooter.Motor.IsGrounded, Is.True, "The last movement sample still has support.");
                Assert.IsTrue(GameManager.StatusEffects.Remove(engineer.Hash, StatusEffectId.Freeze));
                yield return new WaitForFixedUpdate();
                Assert.That(starts, Is.Zero, "An invalid support must not authorize a native attack slot.");
                Assert.That(hits, Is.Empty);
                Assert.That(shooter.Motor.IsGrounded, Is.False);
                yield return new WaitForFixedUpdate();
                Assert.That(starts, Is.Zero);
                Assert.That(receipts.Last().OrderId, Is.EqualTo(firstOrder));
                Assert.That(receipts.Last().Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));

                support.enabled = true;
                PlaceOnSupport();

                void PlaceOnSupport()
                {
                    shooter.Motor.enabled = false;
                    shooter.transform.position = standing + Vector3.up * 0.08f;
                    Physics.SyncTransforms();
                    shooter.Motor.enabled = true;
                    for (int step = 0; step < 12; step++) { shooter.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
                    Assert.That(shooter.Motor.Ground.Surface, Is.SameAs(support));
                    Assert.That(Vector3.Distance(shooter.Motor.FeetPosition, caster.Motor.FeetPosition),
                        Is.LessThan(combatant.AttackRange));
                    Assert.True(CompanionTactics3D.CanSee(shooter, caster, combatant.AttackRange, LayerMask.GetMask("Ground")));
                }
            }
            else { Assert.IsTrue(GameManager.StatusEffects.Remove(engineer.Hash, StatusEffectId.Freeze)); }
            int fullHp = GameManager.Data.GetVitals(target.Hash).currentHp;
            for (int step = 0; step < 200 && hits.Count == 0; step++) { yield return new WaitForFixedUpdate(); }
            Assert.That(hits, Is.Not.Empty);
            Assert.That(GameManager.Data.GetVitals(target.Hash).currentHp, Is.LessThan(fullHp));
            Assert.That(receipts.Exists(receipt => receipt.OrderId == firstOrder
                && receipt.Status == FieldOrderReceiptStatus.Accepted), Is.True);
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.FocusFire));
            if (loseSupport) { yield break; }

            caster.gameObject.SetActive(false);
            caster.gameObject.SetActive(true);
            Assert.That(caster.Actor, Is.Not.EqualTo(target));
            yield return new WaitForFixedUpdate();
            Assert.That(deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(receipts.FindAll(receipt => receipt.OrderId == firstOrder
                && receipt.Status == FieldOrderReceiptStatus.Failed), Has.Count.EqualTo(1));
            Assert.IsFalse(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, target));

            Assert.IsTrue(GameManager.StatusEffects.Apply(engineer.Hash, freeze));
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, caster.Actor));
            yield return new WaitForFixedUpdate();
            long nextOrder = receipts.Last().OrderId;
            Assert.That(nextOrder, Is.GreaterThan(firstOrder));
            Assert.That(receipts.Last().Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.That(deployment.ActiveExplorationOrder, Is.Null);
            Assert.That(receipts.Last().OrderId, Is.EqualTo(nextOrder));
            Assert.That(receipts.Last().Status, Is.EqualTo(FieldOrderReceiptStatus.Cancelled));
        }

        [UnityTest]
        public IEnumerator AuthoredModeSync_WaitsForBoundaryAndRestoresTheLatestSisterPreset()
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var companion = sister.GetComponent<CompanionController3D>();
            var deployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());
            CompanionAIConfig config = companion.GetAIConfig();
            const string guardId = "test.expedition.mode-sync-guard";
            const string followId = "test.expedition.mode-sync-follow";
            AIMode follow = config.modes[0];
            follow.modeId = followId;
            AIMode guard = new AIMode
            {
                modeId = guardId,
                modeName = "任務の間だけ防御",
                actionRules = System.Array.Empty<AIRule>(),
                actions = new[] { new ActionSlot { execType = ActionExecType.Sustained,
                    paramId = (int)SustainedAction.Guard, paramValue = 0.2f } },
                defaultActionIndex = 0,
            };
            config.modes = new[] { follow, guard };
            companion.SetAIConfig(config);
            yield return new WaitForFixedUpdate();

            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable receiptListener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                if (receipt.Action == BroadcastAction.ModeSync) { receipts.Add(receipt); }
            });
            Assert.IsFalse(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ModeSync));
            var freeze = new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f };
            Assert.IsTrue(GameManager.StatusEffects.Apply(sister.Actor.Hash, freeze));
            Assert.IsTrue(Issue(guardId));
            for (int i = 0; i < 3; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(companion.ActiveModeIndex, Is.Zero);
            Assert.That(receipts.Single().Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            ActorRef recipient = sister.Actor;
            Assert.That(receipts.Single().Recipient, Is.EqualTo(recipient));
            Assert.That(receipts.Single().Issuer, Is.EqualTo(FieldOrderIssuer.CompanionAI));
            long firstId = receipts.Single().OrderId;
            Assert.IsTrue(GameManager.StatusEffects.Remove(recipient.Hash, StatusEffectId.Freeze));
            for (int i = 0; i < 40 && !GameManager.Data.GetDefenseState(recipient.Hash).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(companion.ActiveModeIndex, Is.EqualTo(1));
            Assert.IsTrue(GameManager.Data.GetDefenseState(recipient.Hash).isGuarding);
            Assert.That(receipts.Count(r => r.OrderId == firstId && r.Status == FieldOrderReceiptStatus.Accepted), Is.EqualTo(1));

            Assert.IsFalse(Issue("test.expedition.unknown-mode"));
            Assert.IsTrue(Issue(guardId));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(recipient.Hash).isGuarding);
            Assert.IsFalse(receipts.Any(r => r.OrderId != firstId && r.Status == FieldOrderReceiptStatus.Accepted));
            for (int i = 0; i < 40 && !receipts.Any(r => r.OrderId != firstId && r.Status == FieldOrderReceiptStatus.Accepted); i++)
            {
                yield return new WaitForFixedUpdate();
            }
            long secondId = receipts.Single(r => r.OrderId != firstId && r.Status == FieldOrderReceiptStatus.Accepted).OrderId;
            FieldOrderReceipt oldEnd = receipts.Single(r => r.OrderId == firstId && r.Status == FieldOrderReceiptStatus.Cancelled);
            GameManager.Events.FireFieldOrderReceipt(oldEnd);
            yield return new WaitForFixedUpdate();
            Assert.That(companion.ActiveModeIndex, Is.EqualTo(1));
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.ModeSync));

            AIMode latestFollow = follow;
            latestFollow.modeId = "test.expedition.mode-sync-latest-follow";
            latestFollow.modeName = "更新した同行";
            config.modes = new[] { latestFollow, follow, guard };
            companion.SetAIConfig(config);
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ReleaseOrder));
            for (int i = 0; i < 40 && companion.ActiveModeIndex != 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(companion.ActiveModeIndex, Is.Zero);
            Assert.IsFalse(GameManager.Data.GetDefenseState(recipient.Hash).isGuarding);
            Assert.That(companion.GetAIConfig().modes[0].modeId, Is.EqualTo(latestFollow.modeId));
            Assert.That(receipts.Count(r => r.OrderId == secondId && r.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));

            bool Issue(string modeId)
            {
                var method = typeof(ExpeditionSummonDeployment3D).GetMethod("TryIssueExplorationModeSync",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(method, "The authored Sister order needs the native ModeSync intake.");
                return (bool)method.Invoke(deployment, new object[] { companion, modeId });
            }
        }

        [UnityTest]
        public IEnumerator AuthoredModeSync_ReleaseLetsTheCurrentSustainedIdleExpire()
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var companion = sister.GetComponent<CompanionController3D>();
            var deployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());

            const float duration = 0.3f;
            const string idleId = "test.expedition.mode-sync-idle";
            CompanionAIConfig config = companion.GetAIConfig();
            config.modes = new[]
            {
                new AIMode { modeId = "test.expedition.mode-sync-base", defaultActionIndex = -1 },
                new AIMode
                {
                    modeId = idleId,
                    modeName = "任務中は待機",
                    actionRules = System.Array.Empty<AIRule>(),
                    actions = new[] { new ActionSlot
                    {
                        execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Idle, paramValue = duration,
                    } },
                    defaultActionIndex = 0,
                    judgeInterval = new Vector2(0.02f, 0.02f),
                },
            };
            config.modeTransitionRules = System.Array.Empty<ModeTransitionRule>();
            companion.SetAIConfig(config);
            yield return new WaitForFixedUpdate();

            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            var issueMode = typeof(ExpeditionSummonDeployment3D).GetMethod("TryIssueExplorationModeSync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(issueMode);
            Assert.IsTrue((bool)issueMode.Invoke(deployment, new object[] { companion, idleId }));
            for (int i = 0; i < 30 && companion.ActiveModeIndex != 1; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(1, companion.ActiveModeIndex);
            FieldOrderReceipt accepted = receipts.Single(receipt => receipt.Recipient == sister.Actor
                && receipt.Action == BroadcastAction.ModeSync && receipt.Status == FieldOrderReceiptStatus.Accepted);

            Vector3 before = sister.Motor.FeetPosition;
            double releasedAt = Time.fixedTimeAsDouble;
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, companion.ActiveModeIndex, "Release must preserve the already accepted Idle at its boundary.");
            Assert.That(Vector3.ProjectOnPlane(sister.Motor.FeetPosition - before, Vector3.up).sqrMagnitude,
                Is.LessThan(0.0001f));
            Assert.That(receipts.Count(receipt => receipt.OrderId == accepted.OrderId
                && receipt.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));

            while (Time.fixedTimeAsDouble < releasedAt + duration * 3f && companion.ActiveModeIndex != 0)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsNull(deployment.ActiveExplorationOrder);
            Assert.AreEqual(0, companion.ActiveModeIndex, "The released Idle must expire without scheduling itself again.");
        }

        [UnityTest]
        public IEnumerator AuthoredDialogueModeSync_RestoresFollowWhenTheProtectedKnightReregisters()
            => VerifyAuthoredDialogueModeSync(loseTarget: true);

        [UnityTest]
        public IEnumerator AuthoredDialogueModeSync_RestoresFollowAfterTheSceneDeadline()
            => VerifyAuthoredDialogueModeSync(loseTarget: false);

        [UnityTest]
        public IEnumerator AuthoredDialogueModeSync_ZeroDurationHoldsAndManualDefendKeepsItsReceipts()
            => VerifyAuthoredDialogueModeSync(loseTarget: false, verifyManualPriority: true);

        private IEnumerator VerifyAuthoredDialogueModeSync(bool loseTarget, bool verifyManualPriority = false)
        {
            yield return LoadMock(makeActive: true);
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var companion = sister.GetComponent<CompanionController3D>();
            var deployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            var npc = sister.GetComponent<NpcInteraction3D>();
            System.Type dialogueActions = ExpeditionQuest3DScenePlayTests.FindIntegrationType("Game.Runtime.ExpeditionDialogueActions");
            Component deploymentAction = sister.GetComponent(dialogueActions);
            Assert.IsFalse((bool)dialogueActions.GetMethod("TryDeployConfirmed").Invoke(deploymentAction, null));
            Assert.IsNull(deployment.ActiveExplorationOrder);
            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            ActorRef sisterRef = sister.Actor;
            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                if (receipt.Action == BroadcastAction.ModeSync || (verifyManualPriority && receipt.Action == BroadcastAction.DefendPoint))
                {
                    receipts.Add(receipt);
                }
            });
            float authoredDuration = new SerializedObject(deployment).FindProperty("dialogueDeploymentModeSeconds").floatValue;
            if (verifyManualPriority)
            {
                Assert.That(authoredDuration, Is.Positive);
                var settings = new SerializedObject(deployment);
                settings.FindProperty("dialogueDeploymentModeSeconds").floatValue = 0f;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }

            yield return WalkNear(knight, npc.transform.position + Vector3.back);
            Assert.IsTrue(npc.CanInteract(knight.Actor.Hash));
            Assert.IsTrue(GameManager.StatusEffects.Apply(sisterRef.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f }));
            System.Type dialogue = ExpeditionQuest3DScenePlayTests.FindIntegrationType("PixelCrushers.DialogueSystem.DialogueManager");
            float timeScale = Time.timeScale;
            double dialogueStartedAt = Time.fixedTimeAsDouble;
            try
            {
                npc.Interact(knight.Actor.Hash);
                yield return ExpeditionQuest3DScenePlayTests.ChooseResponse(dialogue, "ExpeditionTryDeployConfirmed");
                yield return ExpeditionQuest3DScenePlayTests.CloseConversation(dialogue);
            }
            finally
            {
                if (ExpeditionQuest3DScenePlayTests.IsConversationActive(dialogue))
                {
                    dialogue.GetMethod("StopConversation").Invoke(null, null);
                }
                Time.timeScale = timeScale;
            }

            var summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ActorRef scout = summons.Single().Actor;
            Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.ModeSync),
                "The authored dialogue's deployment-success event should send ModeSync.");
            for (int i = 0; i < 10 && receipts.Count == 0; i++) { yield return new WaitForFixedUpdate(); }
            FieldOrderReceipt pending = receipts.Single();
            Assert.That(pending.Status, Is.EqualTo(FieldOrderReceiptStatus.Pending));
            Assert.That(pending.Source, Is.EqualTo(sisterRef));
            Assert.That(pending.Recipient, Is.EqualTo(sisterRef));
            Assert.That(companion.ActiveModeIndex, Is.Zero);
            Assert.IsTrue(GameManager.StatusEffects.Remove(sisterRef.Hash, StatusEffectId.Freeze));

            for (int i = 0; i < 40 && !GameManager.Data.GetDefenseState(sisterRef.Hash).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(companion.ActiveModeIndex, Is.EqualTo(1));
            Assert.IsTrue(GameManager.Data.GetDefenseState(sisterRef.Hash).isGuarding);
            Assert.That(receipts.Count(r => r.OrderId == pending.OrderId && r.Status == FieldOrderReceiptStatus.Accepted), Is.EqualTo(1));

            if (verifyManualPriority)
            {
                while (Time.fixedTimeAsDouble - dialogueStartedAt <= authoredDuration + 0.1d)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.ModeSync));
                Physics.SyncTransforms();
                Assert.IsTrue(knight.gameObject.scene.GetPhysicsScene().Raycast(
                    knight.Motor.FeetPosition + Vector3.up, Vector3.down, out RaycastHit ground, 2f,
                    LayerMask.GetMask("Ground"), QueryTriggerInteraction.Ignore));
                Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.DefendPoint,
                    position: ground.point, surface: ground.collider));
                for (int i = 0; i < 20 && !receipts.Any(r => r.Action == BroadcastAction.DefendPoint); i++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(receipts.Count(r => r.OrderId == pending.OrderId && r.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));
                FieldOrderReceipt defend = receipts.First(r => r.Action == BroadcastAction.DefendPoint);
                Assert.That(defend.Source, Is.EqualTo(knight.Actor));

                // 作者が登録した出撃成功イベントへ、同じ成功を再通知する。
                var binding = dialogueActions.GetField("onDeploymentResult",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(binding);
                var result = (UnityEngine.Events.UnityEvent<bool>)binding.GetValue(deploymentAction);
                Assert.That(result.GetPersistentEventCount(), Is.EqualTo(1));
                result.Invoke(true);
                yield return new WaitForFixedUpdate();
                Assert.That(deployment.ActiveExplorationOrder, Is.EqualTo(BroadcastAction.DefendPoint));
                Assert.IsFalse(receipts.Any(r => r.Action == BroadcastAction.ModeSync && r.OrderId != pending.OrderId));
                Assert.IsFalse(receipts.Any(r => r.OrderId == defend.OrderId && r.Status == FieldOrderReceiptStatus.Cancelled));
                yield break;
            }

            if (loseTarget)
            {
                ActorRef priorKnight = knight.Actor;
                knight.gameObject.SetActive(false);
                knight.gameObject.SetActive(true);
                Assert.That(knight.Actor, Is.Not.EqualTo(priorKnight));
                yield return new WaitForFixedUpdate();
                Assert.That(deployment.ActiveExplorationOrder, Is.Null);
                Assert.That(companion.ActiveModeIndex, Is.EqualTo(1), "The in-progress Guard keeps its native action boundary.");
            }
            else
            {
                for (int i = 0; i < 180 && deployment.ActiveExplorationOrder.HasValue; i++) { yield return new WaitForFixedUpdate(); }
                Assert.That(deployment.ActiveExplorationOrder, Is.Null);
                Assert.That(authoredDuration, Is.Positive);
                Assert.That(Time.fixedTimeAsDouble - dialogueStartedAt, Is.InRange(authoredDuration - 0.05d, authoredDuration + 0.2d));
            }

            for (int i = 0; i < 40 && companion.ActiveModeIndex != 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(companion.ActiveModeIndex, Is.Zero);
            Assert.IsFalse(GameManager.Data.GetDefenseState(sisterRef.Hash).isGuarding);
            FieldOrderReceiptStatus expected = loseTarget ? FieldOrderReceiptStatus.Failed : FieldOrderReceiptStatus.Cancelled;
            Assert.That(receipts.Count(r => r.OrderId == pending.OrderId && r.Status == expected), Is.EqualTo(1));
            Assert.That(sister.Actor, Is.EqualTo(sisterRef));
            deployment.CopyActiveSummons(summons);
            Assert.That(summons.Single().Actor, Is.EqualTo(scout));
        }

        private IEnumerator LoadMock(bool makeActive = false)
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _existingVendorSaves.Clear();
            _existingVendorSaves.UnionWith(ExpeditionEvent3DScenePlayTests.VendorSaveRoots());
            _saveDirectory = Path.Combine(Application.temporaryCachePath, nameof(ExpeditionMock3DScenePlayTests),
                System.Guid.NewGuid().ToString("N"));
            var store = new SaveDataStore(_saveDirectory);
            void Configure(Scene scene, LoadSceneMode _)
            {
                if (scene.path != k_Mock) { return; }
                _mock = scene;
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, store);
                if (makeActive) { Assert.IsTrue(SceneManager.SetActiveScene(scene)); }
            }

            SceneManager.sceneLoaded += Configure;
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_Mock, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitForFixedUpdate();
            }
            finally { SceneManager.sceneLoaded -= Configure; }
        }

        private T Find<T>(string name) where T : Component => _mock.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true))
            .Single(item => item.name == name);

        private static void Submit(VisualElement root, string name)
        {
            Button button = root.Q<Button>(name);
            Assert.IsNotNull(button, name);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        private static IEnumerator WalkNear(CharacterActor3D knight, Vector3 destination)
        {
            for (int step = 0; step < 250; step++)
            {
                Vector3 offset = destination - knight.Motor.FeetPosition;
                offset.y = 0f;
                if (offset.sqrMagnitude < 0.16f) { yield break; }
                knight.Motor.Simulate(offset.normalized, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.Fail($"Could not reach {destination} from {knight.Motor.FeetPosition}.");
        }

        private static IEnumerator WalkForward(CharacterActor3D knight, float targetZ)
        {
            for (int step = 0; step < 350 && knight.transform.position.z < targetZ; step++)
            {
                knight.Motor.Simulate(Vector3.forward, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.That(knight.transform.position.z, Is.GreaterThanOrEqualTo(targetZ));
        }

        private static IEnumerator WaitForArea(LevelStreamingController streaming, string path)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!streaming.Orchestrator.IsLoaded(path) && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsTrue(streaming.Orchestrator.IsLoaded(path));
            Assert.IsTrue(SceneManager.GetSceneByPath(path).isLoaded);
        }
    }
}
#endif
