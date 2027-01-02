using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class Integration_LongExpeditionTests
    {
        private const string k_Hub = "Assets/Scenes/LongExpedition3D.unity";
        private static string PathOf(int index) => $"Assets/Scenes/LongExpedition/Reach{index:00}.unity";

        private static IEnumerable<T> All<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));

        [TestCase("Assets/Scenes/ExpeditionMock3DScene.unity")]
        [TestCase(k_Hub)]
        public void StarterSupplies_BothWorlds_HaveStableReceiptsAndInteractionTargets(string world)
        {
            Scene scene = EditorSceneManager.OpenPreviewScene(world);
            try
            {
                PlayerCharacterInput3D player = All<PlayerCharacterInput3D>(scene).Single();
                Assert.IsTrue(player.enabled && player.gameObject.activeSelf, $"{world} / PlayerCharacterInput3D");
                using SerializedObject input = new SerializedObject(player);
                SerializedProperty targets = input.FindProperty("interactionTargets");
                Assert.IsNotNull(targets, $"{world} / interactionTargets");
                Check("Healing draught supplies", "expedition.starter.healing-draught", 4101, 3);
                Check("Ember flask supplies", "expedition.starter.ember-flask", 4102, 2);

                void Check(string name, string placementId, int id, int count)
                {
                    string context = $"{world} / {name}";
                    Transform[] roots = All<Transform>(scene).Where(t => t.name == name).ToArray();
                    Assert.AreEqual(1, roots.Length, context);
                    Assert.IsTrue(roots[0].gameObject.activeSelf, context);
                    ConsumablePickup3D pickup = roots[0].GetComponent<ConsumablePickup3D>();
                    NpcInteraction3D interaction = roots[0].GetComponent<NpcInteraction3D>();
                    Assert.IsTrue(pickup != null && pickup.enabled, $"{context} / ConsumablePickup3D");
                    Assert.IsTrue(interaction != null && interaction.enabled, $"{context} / NpcInteraction3D");
                    Assert.IsTrue(Enumerable.Range(0, targets.arraySize).Any(index =>
                        targets.GetArrayElementAtIndex(index).objectReferenceValue == interaction),
                        $"{context} / PlayerCharacterInput3D.interactionTargets");
                    using SerializedObject data = new SerializedObject(pickup);
                    SerializedProperty key = data.FindProperty("placementId");
                    Assert.IsNotNull(key, $"{context} / placementId");
                    Assert.AreEqual(placementId, key.stringValue, context);
                    ConsumableDefinition item = data.FindProperty("item").objectReferenceValue as ConsumableDefinition;
                    Assert.IsNotNull(item, $"{context} / item");
                    Assert.AreEqual(id, item.ItemId, context);
                    Assert.AreEqual(count, data.FindProperty("count").intValue, context);

                    using SerializedObject source = new SerializedObject(interaction);
                    SerializedProperty calls = source.FindProperty("onInteracted.m_PersistentCalls.m_Calls");
                    Assert.IsTrue(Enumerable.Range(0, calls.arraySize).Select(calls.GetArrayElementAtIndex).Any(call =>
                        call.FindPropertyRelative("m_Target").objectReferenceValue == pickup
                        && call.FindPropertyRelative("m_MethodName").stringValue == nameof(ConsumablePickup3D.Collect)
                        && call.FindPropertyRelative("m_CallState").intValue != (int)UnityEngine.Events.UnityEventCallState.Off), $"{context} / onInteracted → Collect");
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [TestCase("LongExpeditionRelay", "LEVER")]
        [TestCase("LongExpeditionCache", "CACHE")]
        [TestCase("LongExpeditionStall", "SHOP")]
        public void LongExpedition_WorldSigns_LeaveBindingsToTheHud(string asset, string label)
        {
            string path = $"Assets/MyAsset/Data/LongExpedition/{asset}.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.AreEqual(label, prefab.GetComponentInChildren<TextMesh>(true).text, path);
        }

        [TestCase("Assets/Scenes/ExpeditionMock3DScene.unity")]
        [TestCase(k_Hub)]
        public void LongExpedition_Visor_KeepsOnlyTheConversationAnchor(string world)
        {
            Scene scene = EditorSceneManager.OpenPreviewScene(world);
            try
            {
                Transform knight = All<Transform>(scene).Single(t => t.name == "[PLACEHOLDER] Knight");
                Transform visor = knight.Find("Visor");
                Assert.IsNotNull(visor);
                Assert.AreEqual(new Vector3(0f, 1.33f, .23f), visor.localPosition);
                Assert.AreEqual(Quaternion.identity, visor.localRotation);
                Assert.IsNull(visor.GetComponent<Renderer>());
                Assert.IsNull(visor.GetComponent<MeshFilter>());
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [TestCase(ExpeditionSceneLoading.TitlePath, "Assets/Scenes/ExpeditionMock3DScene.unity", "ExpeditionMock3D")]
        [TestCase(ExpeditionSceneLoading.LongTitlePath, k_Hub, "LongExpedition3D")]
        public void LongExpedition_TitlePresets_OpenTheirOwnWorldAndSaveFolder(string title, string world, string folder)
        {
            Assert.IsTrue(ExpeditionSceneLoading.IsCatalogScene(title));
            Scene scene = EditorSceneManager.OpenPreviewScene(title);
            try
            {
                using SerializedObject settings = new SerializedObject(All<ExpeditionTitle3D>(scene).Single());
                Assert.AreEqual(world, settings.FindProperty("newGameScenePath").stringValue);
                Assert.AreEqual(folder, settings.FindProperty("saveFolder").stringValue);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void LongExpedition_HubOwnsEveryReach_AndUsesIsolatedSave()
        {
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(k_Hub), k_Hub);
            Scene scene = EditorSceneManager.OpenPreviewScene(k_Hub);
            try
            {
                SerializedObject controller = new SerializedObject(All<LevelStreamingController>(scene).Single());
                SerializedProperty stages = controller.FindProperty("stageAssets");
                Assert.AreEqual(73, stages.arraySize);
                SerializedProperty training = stages.GetArrayElementAtIndex(72);
                Assert.AreEqual("training", training.FindPropertyRelative("stageId").stringValue);
                Assert.AreEqual("Assets/Scenes/LongExpeditionTutorial.unity", training.FindPropertyRelative("scenePath").stringValue);
                Assert.AreEqual("LongExpedition3D",
                    new SerializedObject(All<ExpeditionSavePoint3D>(scene).Single()).FindProperty("saveFolder").stringValue);
                for (int i = 1; i <= 72; i++)
                {
                    SerializedProperty stage = stages.GetArrayElementAtIndex(i - 1);
                    Assert.AreEqual(PathOf(i), stage.FindPropertyRelative("scenePath").stringValue);
                    Assert.AreEqual($"reach-{i:00}", stage.FindPropertyRelative("stageId").stringValue);
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void ExpeditionWorld_HeavyModelsShareOneBundleOutsideTitlesAndIndividualStages()
        {
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            AddressableAssetGroup world = settings.FindGroup("Shared_ExpeditionWorld");
            Assert.IsNotNull(world);
            Assert.IsTrue(world.IncludeInBuild);
            Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackTogether,
                world.GetSchema<BundledAssetGroupSchema>().BundleMode);
            const string field = "Assets/MyAsset/Data/FieldRoute/";
            string[] models = { "EngineerHi3D/Model/Engineer.fbx", "EngineerHi3D/Model/EngineerPackFit.fbx",
                "GhostKnightHi3D/Model/GhostKnight.fbx" };
            foreach (string model in models)
            {
                string path = field + model;
                Assert.AreSame(world, settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(path))?.parentGroup, path);
            }
            Assert.AreSame(settings.FindGroup("Shared_Rendering"),
                settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(field + "Galleries.shader"))?.parentGroup);
            Assert.IsFalse(world.entries.Any(entry => entry.IsScene || entry.labels.Count > 0));
        }

        [Test]
        public void LongExpedition_EnemyModelsAreShared_WhileReachesAndFloorsStayIndependent()
        {
            const string kit = "Assets/MyAsset/Data/FieldRoute/Galleries.minekit";
            const string assets = "Assets/MyAsset/Data/LongExpedition/";
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            AddressableAssetGroup shared = settings.FindGroup("Shared_Expedition");
            AddressableAssetGroup stage = settings.FindGroup("Stage_LongExpedition");
            Assert.IsTrue(shared.IncludeInBuild && stage.IncludeInBuild);
            Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackTogether,
                shared.GetSchema<BundledAssetGroupSchema>().BundleMode);
            Assert.AreEqual(BundledAssetGroupSchema.BundlePackingMode.PackSeparately,
                stage.GetSchema<BundledAssetGroupSchema>().BundleMode);

            AddressableAssetGroup Owner(string path)
                => settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(path))?.parentGroup;
            Assert.AreSame(shared, Owner(kit), kit);
            foreach (string role in new[] { "Bolt", "Burst", "Captain", "Sentinel" })
            {
                string prefab = $"{assets}PLACEHOLDER_Long{role}.prefab";
                Assert.AreSame(shared, Owner(prefab), prefab);
            }
            for (int i = 1; i <= 72; i++)
            {
                Assert.AreSame(stage, Owner(PathOf(i)), PathOf(i));
                string floor = $"{assets}Reach{i:00}Floor.mat";
                Assert.AreSame(stage, Owner(floor), floor);
            }
        }

        [Test]
        public void LongExpedition_CampDeploysOnlyToSouthGateAndHasRoomForFullSquad()
        {
            Scene scene = EditorSceneManager.OpenPreviewScene(k_Hub);
            try
            {
                using var deployment = new SerializedObject(All<ExpeditionSummonDeployment3D>(scene).Single());
                DawnPurificationCourt3D court = All<DawnPurificationCourt3D>(scene).Single();
                EncounterCombat3D combat = All<EncounterCombat3D>(scene).Single();
                Assert.AreEqual(court.gameObject, combat.gameObject);
                Assert.IsNotNull(court.GetComponent<TotalWarPurificationEncounter3D>());
                SerializedProperty encounters = deployment.FindProperty("encounters");
                Assert.AreEqual(1, encounters.arraySize);
                Assert.AreEqual(combat, encounters.GetArrayElementAtIndex(0).objectReferenceValue);

                SerializedProperty points = deployment.FindProperty("deploymentPoints");
                Assert.GreaterOrEqual(points.arraySize, 42, "コスト1の工兵40体と予備2地点");
                HashSet<Transform> seen = new HashSet<Transform>();
                for (int i = 0; i < points.arraySize; i++)
                {
                    Transform point = points.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
                    Assert.IsNotNull(point, $"出撃地点 {i}");
                    Assert.AreEqual(scene, point.gameObject.scene);
                    Assert.IsTrue(seen.Add(point), $"出撃地点 {i} が重複");
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void LongExpedition_EachReach_HasPlayableContentAndReciprocalLinks()
        {
            HashSet<string> rewards = new HashSet<string>();
            for (int i = 1; i <= 72; i++)
            {
                string path = PathOf(i);
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), path);
                Scene scene = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    Assert.IsTrue(scene.GetRootGameObjects().Any(root => root.GetComponent<ExpeditionStageFloor3D>() != null), path);
                    Assert.AreEqual(i % 4 == 0 ? 1 : 0, All<BossEncounter3D>(scene).Count(), path);
                    bool fuse = i is 38 or 46 or 58 or 70;
                    Assert.AreEqual(i % 24 == 0 || fuse ? 3 : 2, All<Lever3D>(scene)
                        .Count(item => item.GetComponentInParent<AreaMechanism3D>(true) == null), path);
                    Assert.AreEqual(fuse ? 1 : 0, All<Lever3D>(scene).Count(item => item.name == "Fuse"), path);
                    bool powder = fuse || i is 28 or 37 or 39 or 40 or 56 or 57 or 59 or 60 or 72;
                    Assert.AreEqual(powder ? 2 : 0, All<ExplosiveProp3D>(scene).Count(), path);
                    Assert.AreEqual(i is 34 or 46 or 54 or 66 ? 1 : 0, All<ExpeditionShop3D>(scene).Count(), path);
                    Assert.IsTrue(All<WorldItemPickup3D>(scene).Any(), path);
                    Assert.IsTrue(ExpeditionSceneLoading.IsCatalogScene(path), path);
                    bool extra = i > 24 && i % 2 == 1;
                    ExplorationExperience3D[] discoveries = All<ExplorationExperience3D>(scene).ToArray();
                    Assert.AreEqual(extra ? 2 : 1, discoveries.Length, path);
                    foreach (ExplorationExperience3D discovery in discoveries)
                    {
                        using SerializedObject data = new(discovery);
                        Assert.IsTrue(rewards.Add(data.FindProperty("rewardId").stringValue), path);
                    }
                    Assert.IsTrue(rewards.Contains($"long-expedition.{i:00}.survey"), path);
                    Assert.AreEqual(extra, rewards.Contains($"long-expedition.{i:00}.record"), path);
                    if (i > 24)
                    {
                        Assert.IsTrue(scene.GetRootGameObjects().Any(root => root.name.EndsWith("Vista")
                            && root.GetComponent<BoxCollider>().size == new Vector3(20, 6, 1.3f)), path);
                    }
                    SerializedProperty points = new SerializedObject(All<OrdinaryEnemySpawner3D>(scene).Single()).FindProperty("spawnPoints");
                    Assert.GreaterOrEqual(points.arraySize, 8, path);
                    HashSet<string> ids = new HashSet<string>();
                    for (int j = 0; j < points.arraySize; j++)
                    {
                        SerializedProperty point = points.GetArrayElementAtIndex(j);
                        Assert.IsTrue(ids.Add(point.FindPropertyRelative("id").stringValue), path);
                        Assert.IsNotNull(point.FindPropertyRelative("prefab").objectReferenceValue, path);
                        Assert.IsNotNull(point.FindPropertyRelative("pose").objectReferenceValue, path);
                    }
                    HashSet<string> loads = new HashSet<string>();
                    HashSet<string> unloads = new HashSet<string>();
                    foreach (AreaBoundaryTrigger3D boundary in All<AreaBoundaryTrigger3D>(scene))
                    {
                        SerializedObject data = new SerializedObject(boundary);
                        Assert.IsTrue(boundary.GetComponent<BoxCollider>().isTrigger, path);
                        Assert.IsTrue(boundary.GetComponent<Rigidbody>().isKinematic, path);
                        if (data.FindProperty("passageBarrier").objectReferenceValue != null)
                            loads.Add(data.FindProperty("sceneToLoad").stringValue);
                        unloads.Add(data.FindProperty("sceneToUnload").stringValue);
                    }
                    if (i > 1) { Assert.Contains(PathOf(i - 1), loads.ToArray(), path); Assert.IsTrue(unloads.Contains(PathOf(i - 1)), path); }
                    if (i < 72) { Assert.Contains(PathOf(i + 1), loads.ToArray(), path); Assert.IsTrue(unloads.Contains(PathOf(i + 1)), path); }
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
        }

        [TestCase(4, 1, 0)]
        [TestCase(8, 1, 0)]
        [TestCase(12, 2, 0)]
        [TestCase(16, 2, 0)]
        [TestCase(20, 3, 0)]
        [TestCase(24, 3, 0)]
        [TestCase(28, 2, 0)]
        [TestCase(32, 1, 1)]
        [TestCase(36, 2, 0)]
        [TestCase(40, 3, 0)]
        [TestCase(44, 1, 2)]
        [TestCase(48, 2, 1)]
        [TestCase(52, 2, 0)]
        [TestCase(56, 1, 1)]
        [TestCase(60, 3, 0)]
        [TestCase(64, 1, 2)]
        [TestCase(68, 2, 1)]
        [TestCase(72, 1, 2)]
        public void LongExpedition_BossPhases_ActivateEachRegisteredGuardOnce(int reach, int first, int second)
        {
            Scene scene = EditorSceneManager.OpenPreviewScene(PathOf(reach));
            try
            {
                BossEncounter3D battle = All<BossEncounter3D>(scene).Single();
                using SerializedObject objective = new(battle);
                using SerializedObject combat = new(battle.GetComponent<EncounterCombat3D>());
                using SerializedObject presentation = new(battle.GetComponent<EncounterCues3D>());
                CharacterActor3D boss = (CharacterActor3D)objective.FindProperty("boss").objectReferenceValue;
                Assert.AreSame(battle, combat.FindProperty("objective").objectReferenceValue);
                Assert.AreSame(boss, combat.FindProperty("enemyCommander").objectReferenceValue);
                Assert.IsTrue(boss.gameObject.activeSelf);
                string id = objective.FindProperty("bossId").stringValue;
                Assert.AreEqual($"long-sentinel-{reach / 4:00}", id);

                SerializedProperty team = combat.FindProperty("initialCombatants");
                Assert.AreEqual(1 + first + second, team.arraySize);
                HashSet<GameObject> waiting = new();
                for (int i = 0; i < team.arraySize; i++)
                {
                    EncounterCombatant3D fighter = (EncounterCombatant3D)team.GetArrayElementAtIndex(i).objectReferenceValue;
                    Assert.IsTrue(waiting.Add(fighter.gameObject));
                    Assert.AreEqual(scene, fighter.gameObject.scene);
                }
                Assert.IsTrue(waiting.Remove(boss.gameObject));

                float[] thresholds = second == 0 ? new[] { .5f } : new[] { .7f, .3f };
                SerializedProperty cues = presentation.FindProperty("cues");
                SerializedProperty phases = objective.FindProperty("phases");
                Assert.AreEqual(thresholds.Length, cues.arraySize);
                Assert.AreEqual(thresholds.Length + 1, phases.arraySize);
                Game.Core.BossPhaseData[] definitions = Enumerable.Range(0, phases.arraySize)
                    .Select(i => (Game.Core.BossPhaseData)phases.GetArrayElementAtIndex(i).boxedValue).ToArray();
                SerializedProperty attacks = objective.FindProperty("phaseAttacks");
                var ids = new HashSet<string>();
                for (int i = 0; i < attacks.arraySize; i++)
                {
                    SerializedProperty choice = attacks.GetArrayElementAtIndex(i);
                    var attack = (AttackInfo)choice.FindPropertyRelative("attack").objectReferenceValue;
                    Assert.IsNotNull(attack, id);
                    Assert.Greater(choice.FindPropertyRelative("range").floatValue, 0f);
                    Assert.IsTrue(ids.Add(attack.PersistentId), id);
                }
                foreach (BossPhaseData phase in definitions)
                {
                    Assert.IsNotEmpty(phase.modes, id);
                    foreach (ModeTransitionRule rule in phase.modeTransitionRules ?? System.Array.Empty<ModeTransitionRule>())
                    {
                        Assert.IsTrue(rule.sourceModeIndex >= -1 && rule.sourceModeIndex < phase.modes.Length, id);
                        Assert.That(rule.targetModeIndex, Is.InRange(0, phase.modes.Length - 1), id);
                    }
                    foreach (AIMode mode in phase.modes)
                    {
                        Assert.Greater(mode.judgeInterval.x, 0f, id);
                        Assert.GreaterOrEqual(mode.judgeInterval.y, mode.judgeInterval.x, id);
                        Assert.IsNotEmpty(mode.targetRules, id);
                        Assert.GreaterOrEqual(mode.EffectiveDefaultActionIndex, 0, id);
                        foreach (ActionSlot slot in mode.actions)
                        {
                            Assert.AreEqual(ActionExecType.Attack, slot.execType);
                            Assert.IsTrue(string.IsNullOrEmpty(slot.actionDefinitionId) || ids.Contains(slot.actionDefinitionId), id);
                        }
                    }
                }
                if (reach == 72)
                {
                    Assert.AreEqual(2, definitions[2].modes.Length);
                    Assert.AreEqual(2, definitions[2].modeTransitionRules.Length);
                }
                Assert.IsNotEmpty(definitions[1].modes[0].actions[0].actionDefinitionId, id);
                Game.Core.BossControllerLogic controller = new(definitions, id);
                controller.StartEncounter();
                HashSet<Vector3> positions = new() { boss.transform.position };
                for (int wave = 0; wave < thresholds.Length; wave++)
                {
                    float hp = thresholds[wave];
                    Assert.IsFalse(controller.UpdateEncounter(hp + .001f, .02f, 0).transitioned);
                    Assert.IsTrue(controller.UpdateEncounter(hp, .02f, 0).transitioned);
                    EncounterCues3D.Cue cue = (EncounterCues3D.Cue)cues.GetArrayElementAtIndex(wave).boxedValue;
                    Assert.AreEqual(EncounterCueTrigger.BossPhase, cue.trigger);
                    Assert.AreEqual(controller.CurrentPhase, cue.phase);
                    Assert.AreEqual(wave == 0 ? first : second, cue.actions.Length);
                    foreach (EncounterCues3D.CueAction action in cue.actions)
                    {
                        Assert.AreEqual(EncounterCueActionType.Arrival, action.type);
                        Assert.IsTrue(waiting.Remove(action.arrival));
                        Assert.IsFalse(action.arrival.activeSelf);
                        Assert.IsTrue(positions.Add(action.arrival.transform.position));
                        Vector3 post = action.arrival.transform.position - battle.transform.position;
                        Assert.That(post.x, Is.InRange(-11f, 11f));
                        Assert.That(post.z, Is.InRange(-19f, 19f));
                    }
                }
                Assert.IsEmpty(waiting);
                Assert.IsFalse(controller.UpdateEncounter(0f, .02f, 0).transitioned);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
