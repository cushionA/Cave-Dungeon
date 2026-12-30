#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private const string k_SentinelAid = "cave-sentinel";
        private const string k_SurveyEngineer = "goblin-engineer";

        [UnityTest]
        public IEnumerator AuthoredSentinel_AfterSurvey_RetainsTheEngineerAndUnlocksTheBossSeparately()
            => RecruitSentinel(completeSurveyFirst: true);

        [UnityTest]
        public IEnumerator AuthoredSentinel_WithoutSurvey_StillAcceptsTheQuestInTheSecondCycle()
            => RecruitSentinel(completeSurveyFirst: false);

        [UnityTest]
        public IEnumerator HeavyCrossbow_PreviousReportKeepsTheEngineerButDoesNotUnlockThisCyclesPurchase()
            => RecruitSentinel(completeSurveyFirst: true, checkMerchant: true);

        [UnityTest]
        public IEnumerator HeavyCrossbow_NoPriorReportRequiresTheCurrentReportAndPreventsDuplicatePurchases()
            => RecruitSentinel(completeSurveyFirst: false, checkMerchant: true);

        private IEnumerator RecruitSentinel(bool completeSurveyFirst, bool checkMerchant = false)
        {
            const int slot = 1;
            yield return LoadMock(makeActive: true);
            GameManager.Saves.SetActiveSlot(slot);
            SaveDataStore store = new SaveDataStore(_saveDirectory);
            ExpeditionSquad.Selection guard = new ExpeditionSquad.Selection(k_SentinelAid, 1);
            ExpeditionSquad.Selection engineer = new ExpeditionSquad.Selection(k_SurveyEngineer, 1);

            Assert.AreEqual(1, GameManager.Playthrough.CycleNumber);
            Assert.IsFalse(store.HasSlotFile(slot));
            Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked(k_SentinelAid));
            Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked(k_SurveyEngineer));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            if (completeSurveyFirst)
            {
                yield return CompleteSurveyForEngineer();
                Assert.IsTrue(squad.TryConfirm(new[] { engineer }));
            }
            yield return ReachAndDefeatSentinel();
            Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked(k_SentinelAid));
            Assert.AreEqual(completeSurveyFirst, GameManager.ExpeditionAid.IsUnlocked(k_SurveyEngineer));
            Assert.IsFalse(squad.TryConfirm(new[] { guard }));

            Scene firstCycle = _mock;
            void UseRestartedMock(Scene scene, LoadSceneMode mode)
            {
                if (scene.path != k_Mock || mode != LoadSceneMode.Single) { return; }
                _mock = scene;
                ExpeditionEvent3DScenePlayTests.UseSaveStore(scene, store);
            }

            UIDocument cycleDocument = Find<UIDocument>("Expedition next playthrough");
            VisualElement cycleUi = cycleDocument.rootVisualElement;
            Assert.That(cycleUi.Q<Button>("next-cycle-open").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            SceneManager.sceneLoaded += UseRestartedMock;
            try
            {
                Submit(cycleUi, "next-cycle-open");
                Assert.That(cycleUi.Q<Button>("next-cycle-confirm").style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Submit(cycleUi, "next-cycle-confirm");
                float deadline = Time.realtimeSinceStartup + 10f;
                while (_mock == firstCycle && Time.realtimeSinceStartup < deadline) { yield return null; }
                Assert.AreNotEqual(firstCycle, _mock, "Confirmation must reopen the authored expedition.");
            }
            finally { SceneManager.sceneLoaded -= UseRestartedMock; }

            yield return new WaitForFixedUpdate();
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(_mock));
            Assert.That(GameManager.Playthrough.CycleNumber, Is.EqualTo(2));
            Assert.That(GameManager.Saves.ActiveSlotIndex, Is.EqualTo(slot));
            SaveSlotData saved = store.ReadFromDisk(slot);
            Assert.IsNotNull(saved);
            Assert.AreEqual(2, saved.entries[GameManager.Playthrough.SaveId]);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked(k_SentinelAid));
            Assert.AreEqual(completeSurveyFirst, GameManager.ExpeditionAid.IsUnlocked(k_SurveyEngineer));
            squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            if (completeSurveyFirst) { Assert.AreEqual(k_SurveyEngineer, squad.Confirmed.Single().SpeciesId); }
            else { Assert.IsEmpty(squad.Confirmed); }

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            Vector3 entrance = knight.transform.position;
            yield return ReachAndDefeatSentinel();
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked(k_SentinelAid));
            Assert.AreEqual(completeSurveyFirst, GameManager.ExpeditionAid.IsUnlocked(k_SurveyEngineer));
            ExpeditionAidUnlocks.BossRule[] rules = new[] { new ExpeditionAidUnlocks.BossRule("test-cave-sentinel", k_SentinelAid, 2) };
            Assert.IsFalse(GameManager.ExpeditionAid.TryCompleteBoss("test-cave-sentinel", GameManager.Playthrough, rules));
            if (checkMerchant)
            {
                yield return CheckSecondCycleMerchant(knight);
                yield break;
            }
            if (!completeSurveyFirst) { yield return CompleteSurveyForEngineer(); }
            CollectionAssert.AreEquivalent(new[] { k_SurveyEngineer, k_SentinelAid },
                squad.GetUnlockedSpecies().Select(candidate => candidate.SpeciesId));
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(k_SurveyEngineer, 2) }));
            Assert.IsFalse(squad.TryConfirm(new[] { guard, engineer }));
            Assert.AreEqual(2, squad.Confirmed.Single().Count);
            Assert.IsTrue(squad.TryConfirm(System.Array.Empty<ExpeditionSquad.Selection>()));

            ExpeditionSquadPanel panel = Find<ExpeditionSquadPanel>("Expedition squad panel");
            panel.gameObject.SetActive(true);
            panel.Refresh();
            VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
            List<VisualElement> rows = root.Query<VisualElement>("expedition-species-row").ToList();
            VisualElement sentinelRow = rows.Single(row => row.Q<Label>("expedition-species-name").text == "坑道の番人");
            VisualElement engineerRow = rows.Single(row => row.Q<Label>("expedition-species-name").text == "ゴブリン工兵");
            Submit(sentinelRow, "expedition-increase");
            Assert.IsFalse(engineerRow.Q<Button>("expedition-increase").enabledInHierarchy);
            Submit(root, "expedition-confirm");
            Assert.AreEqual(k_SentinelAid, squad.Confirmed.Single().SpeciesId);
            Assert.AreEqual(1, squad.ConfirmedCount);
            Assert.AreEqual(2, squad.ConfirmedCost);
            panel.gameObject.SetActive(false);
            Assert.IsNotNull(GameManager.Saves.Save(slot));
            Assert.IsTrue(squad.TryConfirm(new[] { engineer }));
            Assert.IsTrue(GameManager.Saves.Load(slot));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.AreEqual(k_SentinelAid, squad.Confirmed.Single().SpeciesId);

            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>("[PLACEHOLDER] Expedition sister");
            Assert.IsTrue(deployment.TryDeployConfirmed());
            List<ExpeditionSummonDeployment3D.DeployedSummon> summons = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(summons);
            ExpeditionSummonDeployment3D.DeployedSummon summon = summons.Single();
            Assert.AreEqual(k_SentinelAid, summon.SpeciesId);
            Assert.IsFalse(summon.IsReinforcement);
            Assert.IsTrue(MultiLockTargeting3D.TryGetActor(summon.Actor, out CharacterActor3D ally));
            Assert.AreEqual(CharacterBelong.Ally, ally.Definition.belong);
            Assert.AreEqual(CharacterFeature.Summon, ally.Definition.feature);
            Transform body = ally.VisualRoot.Find("Body");
            Assert.IsNotNull(body, "火術と被弾クリップは Animator 直下の Body を動かす");
            AssertSentinelBody(body);
            Transform anchor = ally.VisualRoot.Find("ShotAnchor");
            Assert.IsNotNull(anchor, "発射点は VisualRoot 直下に置く");
            Assert.IsTrue(anchor.gameObject.activeInHierarchy);
            AttackInfo burst = ally.GetComponent<EncounterCombatant3D>().Attack;
            Assert.AreEqual(AttackShape3D.GroundArea, burst.attack3D.shape);
            Assert.AreEqual(256, burst.attack3D.targetLayers.value);
            Assert.Greater(GameManager.Data.GetCombatStats(summon.Actor.Hash).attack.fire, 0);

            // 番人戦を離れ、工兵と同じ探索号令の入口から、同じ床にいる相手を狙う。
            CharacterActor3D enemy = Find<CharacterActor3D>("[PLACEHOLDER] Reflection drill caster");
            PlaceKnight(knight, entrance);
            PlaceKnight(ally, enemy.Motor.FeetPosition + Vector3.back * 0.95f + Vector3.up * 0.04f);
            yield return new WaitForFixedUpdate();
            int health = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            bool hit = false;
            using System.IDisposable listener = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                if (change.result.attackerRef != summon.Actor) { return; }
                Assert.AreEqual(enemy.Actor, change.result.defenderRef);
                hit = true;
            });
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.FocusFire, enemy.Actor));
            Quaternion rest = body.localRotation;
            bool woundUp = false;
            for (int frame = 0; frame < 140 && !hit; frame++)
            {
                yield return new WaitForFixedUpdate();
                if (GameManager.Actions.Execution.GetPrimary(summon.Actor.Hash, out ActionExecution action)
                    && action.phase == AnimationPhase.Anticipation && Quaternion.Angle(rest, body.localRotation) > 5f)
                {
                    woundUp = true;
                }
            }
            Assert.IsTrue(woundUp, "味方の番人が火術の予備動作を取る");
            Assert.IsTrue(hit, "味方の番人が集中攻撃の対象へ火術を当てる");
            Assert.Less(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, health);
        }

        private static void AssertSentinelBody(Transform body)
        {
            Renderer[] renderers = body.GetComponentsInChildren<Renderer>(true)
                .Where(r => r is MeshRenderer or SkinnedMeshRenderer).ToArray();
            Assert.IsNotEmpty(renderers, "Body または子孫に表示用のメッシュが必要です。");
            foreach (Renderer renderer in renderers)
            {
                Assert.IsTrue(renderer.enabled && !renderer.forceRenderingOff && renderer.gameObject.activeInHierarchy, renderer.name);
                Mesh mesh;
                if (renderer is SkinnedMeshRenderer skin)
                {
                    mesh = skin.sharedMesh;
                    Assert.IsNotNull(mesh, skin.name);
                    Assert.IsTrue(skin.rootBone != null && skin.rootBone.IsChildOf(body), skin.name);
                    Transform[] bones = skin.bones;
                    Assert.IsNotEmpty(bones, skin.name);
                    Assert.AreEqual(mesh.bindposeCount, bones.Length, skin.name);
                    Assert.IsTrue(bones.All(b => b != null && b.IsChildOf(body)), skin.name);
                }
                else
                {
                    Assert.IsTrue(renderer.TryGetComponent(out MeshFilter filter), renderer.name);
                    mesh = filter.sharedMesh;
                    Assert.IsNotNull(mesh, renderer.name);
                }
                Assert.Greater(mesh.vertexCount, 0, renderer.name);
                Assert.Greater(mesh.subMeshCount, 0, renderer.name);
                Material[] materials = renderer.sharedMaterials;
                Assert.GreaterOrEqual(materials.Length, mesh.subMeshCount, renderer.name);
                Assert.IsTrue(materials.All(m => m != null && m.shader != null), renderer.name);
            }
        }

        private IEnumerator CheckSecondCycleMerchant(CharacterActor3D knight)
        {
            const int heavy = 4203;
            NpcInteraction3D merchant = Find<NpcInteraction3D>("[PLACEHOLDER] Expedition mock merchant");
            GameManager.Currency.Add(70);
            int balance = GameManager.Currency.Balance;
            VisualElement shop = OpenShop();
            Assert.AreEqual(0, GameManager.Inventory.GetCount(heavy, ItemCategory.Weapon));
            Assert.AreEqual(DisplayStyle.None, shop.Q<Button>("shop-buy-1").style.display.value,
                "工兵を引き継いでも、今周の測量が未報告なら重弩を買えない");
            Submit(shop, "shop-buy-1");
            Assert.AreEqual(0, GameManager.Inventory.GetCount(heavy, ItemCategory.Weapon));
            Assert.AreEqual(balance, GameManager.Currency.Balance);
            Submit(shop, "shop-close");

            yield return CompleteSurveyForEngineer();
            shop = OpenShop();
            Assert.AreEqual(DisplayStyle.Flex, shop.Q<Button>("shop-buy-1").style.display.value);
            Submit(shop, "shop-buy-1");
            Assert.AreEqual(1, GameManager.Inventory.GetCount(heavy, ItemCategory.Weapon));
            Assert.AreEqual(balance - 35, GameManager.Currency.Balance);
            Submit(shop, "shop-buy-1");
            Assert.AreEqual(1, GameManager.Inventory.GetCount(heavy, ItemCategory.Weapon));
            Assert.AreEqual(balance - 35, GameManager.Currency.Balance);
            Submit(shop, "shop-close");

            VisualElement OpenShop()
            {
                PlaceKnight(knight, merchant.transform.position + new Vector3(0f, 0.05f, -0.65f));
                Assert.IsTrue(merchant.TryInteract(knight));
                return Find<UIDocument>("Expedition mock shop panel").rootVisualElement.Q("expedition-shop");
            }
        }

        private IEnumerator CompleteSurveyForEngineer()
        {
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            Vector3 origin = knight.transform.position;
            System.Type giver = System.Type.GetType("Game.Runtime.ExpeditionQuestGiver, Assembly-CSharp", throwOnError: true);
            Component quest = _mock.GetRootGameObjects().SelectMany(item => item.GetComponentsInChildren(giver, true)).Single();
            using SerializedObject fields = new SerializedObject(quest);
            BoxCollider objective = (BoxCollider)fields.FindProperty("objective").objectReferenceValue;
            Assert.IsTrue((bool)giver.GetMethod("TryAccept").Invoke(quest, null));
            Vector3 center = objective.transform.TransformPoint(objective.center);
            PlaceKnight(knight, center - knight.Body.transform.TransformVector(knight.Body.center));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, giver.GetProperty("Stage").GetValue(quest));
            Assert.IsTrue((bool)giver.GetMethod("TryReport").Invoke(quest, null));
            yield return null;
            Assert.AreEqual(3, giver.GetProperty("Stage").GetValue(quest));
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked(k_SurveyEngineer));
            PlaceKnight(knight, origin);
            yield return new WaitForFixedUpdate();
        }
    }
}
#endif
