using System.Collections.Generic;
using System.Linq;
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
                Assert.AreEqual(24, stages.arraySize);
                Assert.AreEqual("LongExpedition3D",
                    new SerializedObject(All<ExpeditionSavePoint3D>(scene).Single()).FindProperty("saveFolder").stringValue);
                for (int i = 1; i <= 24; i++)
                {
                    SerializedProperty stage = stages.GetArrayElementAtIndex(i - 1);
                    Assert.AreEqual(PathOf(i), stage.FindPropertyRelative("scenePath").stringValue);
                    Assert.AreEqual($"reach-{i:00}", stage.FindPropertyRelative("stageId").stringValue);
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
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
            for (int i = 1; i <= 24; i++)
            {
                Assert.AreSame(stage, Owner(PathOf(i)), PathOf(i));
                string floor = $"{assets}Reach{i:00}Floor.mat";
                Assert.AreSame(stage, Owner(floor), floor);
            }
        }

        [Test]
        public void LongExpedition_CampHasValidDeploymentPointsAndNoRemovedEncounters()
        {
            Scene scene = EditorSceneManager.OpenPreviewScene(k_Hub);
            try
            {
                using var deployment = new SerializedObject(All<ExpeditionSummonDeployment3D>(scene).Single());
                Assert.AreEqual(0, deployment.FindProperty("encounters").arraySize);
                SerializedProperty points = deployment.FindProperty("deploymentPoints");
                Assert.GreaterOrEqual(points.arraySize, 2);
                for (int i = 0; i < points.arraySize; i++)
                {
                    Assert.IsNotNull(points.GetArrayElementAtIndex(i).objectReferenceValue, $"出撃地点 {i}");
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        [Test]
        public void LongExpedition_EachReach_HasPlayableContentAndReciprocalLinks()
        {
            HashSet<string> rewards = new HashSet<string>();
            for (int i = 1; i <= 24; i++)
            {
                string path = PathOf(i);
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), path);
                Scene scene = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    Assert.IsTrue(scene.GetRootGameObjects().Any(root => root.GetComponent<ExpeditionStageFloor3D>() != null), path);
                    Assert.AreEqual(i % 4 == 0 ? 1 : 0, All<BossEncounter3D>(scene).Count(), path);
                    Assert.AreEqual(i == 24 ? 3 : 2, All<Lever3D>(scene).Count(), path);
                    Assert.IsTrue(All<WorldItemPickup3D>(scene).Any(), path);
                    ExplorationExperience3D discovery = All<ExplorationExperience3D>(scene).Single();
                    Assert.IsTrue(rewards.Add(new SerializedObject(discovery).FindProperty("rewardId").stringValue), path);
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
                    if (i < 24) { Assert.Contains(PathOf(i + 1), loads.ToArray(), path); Assert.IsTrue(unloads.Contains(PathOf(i + 1)), path); }
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
        }
    }
}
