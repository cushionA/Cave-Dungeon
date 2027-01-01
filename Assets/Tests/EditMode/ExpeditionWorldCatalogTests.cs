using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Tests.EditMode
{
    public class ExpeditionWorldCatalogTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            ExpeditionSceneLoading.ClearRegisteredCatalogsForTest();
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }
            _created.Clear();
        }

        private ExpeditionWorldCatalog CreateSampleCatalog()
        {
            ExpeditionWorldCatalog catalog = ScriptableObject.CreateInstance<ExpeditionWorldCatalog>();
            _created.Add(catalog);
            catalog.ConfigureForTest(
                new[]
                {
                    new ExpeditionStageEntry
                    {
                        scenePath = "Assets/Scenes/Production/CampHub.unity",
                        stageId = string.Empty,
                        isPersistentHub = true,
                        includeInMap = true,
                        area = new AreaDefinition
                        {
                            areaId = "prod-hub",
                            displayName = "前線野営",
                            bounds = new Rect(-20f, -20f, 40f, 40f),
                        },
                        fastTravelPointId = "prod.hub",
                        fastTravelDisplayName = string.Empty,
                        autosaveOnArrive = false,
                    },
                    new ExpeditionStageEntry
                    {
                        scenePath = "Assets/Scenes/Production/Crypt01.unity",
                        stageId = "crypt-01",
                        isPersistentHub = false,
                        includeInMap = true,
                        area = new AreaDefinition
                        {
                            areaId = "crypt-01",
                            displayName = "地下納骨堂",
                            bounds = new Rect(-15f, 20f, 30f, 60f),
                        },
                        fastTravelPointId = "prod.crypt01",
                        fastTravelDisplayName = "納骨堂入口",
                        autosaveOnArrive = true,
                        minimapCorridors = new[]
                        {
                            new Rect(-5f, 20f, 10f, 40f),
                            new Rect(-15f, 50f, 30f, 15f),
                        },
                    },
                    new ExpeditionStageEntry
                    {
                        scenePath = "Assets/Scenes/Production/TrainingRoom.unity",
                        stageId = "prod-training",
                        isPersistentHub = false,
                        includeInMap = false,
                        area = new AreaDefinition { areaId = "prod-training", displayName = "稽古場" },
                        fastTravelPointId = string.Empty,
                        autosaveOnArrive = false,
                    },
                },
                new[]
                {
                    "Assets/Scenes/Production/ProductionTitle.unity",
                    "Assets/Scenes/Production/Crypt01.unity",
                });
            return catalog;
        }

        [Test]
        public void Title_AcceptsOwnStagesWithoutDuplicatingPathsButRejectsUnrelatedScenes()
        {
            ExpeditionWorldCatalog catalog = CreateSampleCatalog();
            ExpeditionSceneLoading.RegisterCatalog(catalog);
            GameObject host = new GameObject("CatalogTitle");
            _created.Add(host);
            host.SetActive(false);
            ExpeditionTitle3D title = host.AddComponent<ExpeditionTitle3D>();
            const string hub = "Assets/Scenes/Production/CampHub.unity";
            Assert.IsFalse(title.SupportsScene(hub));

            using (var settings = new UnityEditor.SerializedObject(title))
            {
                settings.FindProperty("worldCatalog").objectReferenceValue = catalog;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }

            Assert.IsTrue(title.SupportsScene(hub));
            Assert.IsFalse(title.SupportsScene("Assets/Scenes/Production/Crypt01.unity"));
            Assert.IsFalse(title.SupportsScene("Assets/Scenes/Production/ProductionTitle.unity"));
            Assert.IsFalse(title.SupportsScene("Assets/Scenes/ExpeditionMock3DScene.unity"));
            Assert.IsFalse(title.SupportsScene(null));
        }

        [Test]
        public void CollectCatalogScenePaths_DeduplicatesCaseInsensitively()
        {
            ExpeditionWorldCatalog catalog = CreateSampleCatalog();
            List<string> paths = new List<string>();
            catalog.CollectCatalogScenePaths(paths);

            Assert.AreEqual(4, paths.Count);
            Assert.Contains("Assets/Scenes/Production/CampHub.unity", paths);
            Assert.Contains("Assets/Scenes/Production/Crypt01.unity", paths);
            Assert.Contains("Assets/Scenes/Production/TrainingRoom.unity", paths);
            Assert.Contains("Assets/Scenes/Production/ProductionTitle.unity", paths);
        }

        [Test]
        public void ExpeditionSceneLoading_ReferenceCountsRegisteredCatalogAcrossMultipleOwners()
        {
            const string customScene = "Assets/Scenes/Production/Crypt01.unity";
            Assert.IsFalse(ExpeditionSceneLoading.IsCatalogScene(customScene));

            ExpeditionWorldCatalog catalog = CreateSampleCatalog();
            ExpeditionSceneLoading.RegisterCatalog(catalog);
            ExpeditionSceneLoading.RegisterCatalog(catalog);

            Assert.IsTrue(ExpeditionSceneLoading.IsCatalogScene(customScene));
            Assert.AreEqual(customScene, ExpeditionSceneLoading.CanonicalPath(customScene.ToLowerInvariant()));
            Assert.IsTrue(ExpeditionSceneLoading.IsCatalogScene("Assets/Scenes/Production/ProductionTitle.unity"));

            // 1つ目の所有者（例: タイトル）が破棄されても2つ目（例: ハブ）が生きていれば登録を維持する。
            ExpeditionSceneLoading.UnregisterCatalog(catalog);
            Assert.IsTrue(ExpeditionSceneLoading.IsCatalogScene(customScene));

            ExpeditionSceneLoading.UnregisterCatalog(catalog);
            Assert.IsFalse(ExpeditionSceneLoading.IsCatalogScene(customScene));
        }

        [Test]
        public void RuntimeComponents_ExpandStageAutosaveFastTravelAndMapFromCatalog()
        {
            ExpeditionWorldCatalog catalog = CreateSampleCatalog();

            GameObject streamingHost = new GameObject("StreamingHost");
            _created.Add(streamingHost);
            LevelStreamingController streaming = streamingHost.AddComponent<LevelStreamingController>();
            streaming.SetWorldCatalogForTest(catalog);
            streaming.ResolveStageAssetsFromCatalog();
            Assert.AreEqual(2, streaming.StageAssetCountForTest);
            Assert.IsTrue(ExpeditionSceneLoading.IsCatalogScene("Assets/Scenes/Production/Crypt01.unity"));

            GameObject autosaveHost = new GameObject("AutosaveHost");
            _created.Add(autosaveHost);
            ExpeditionAutosave3D autosave = autosaveHost.AddComponent<ExpeditionAutosave3D>();
            autosave.SetWorldCatalogForTest(catalog);
            Assert.AreEqual(1, autosave.AreaPathCountForTest);

            GameObject travelHost = new GameObject("TravelHost");
            _created.Add(travelHost);
            ExpeditionFastTravel3D travel = travelHost.AddComponent<ExpeditionFastTravel3D>();
            travel.SetWorldCatalogForTest(catalog);
            Assert.AreEqual(2, travel.DestinationCountForTest);
            (string hubId, string hubName, string hubPath) = travel.GetDestinationForTest(0);
            Assert.AreEqual("prod.hub", hubId);
            Assert.AreEqual("前線野営", hubName);
            Assert.AreEqual(string.Empty, hubPath);
            (string cryptId, string cryptName, string cryptPath) = travel.GetDestinationForTest(1);
            Assert.AreEqual("prod.crypt01", cryptId);
            Assert.AreEqual("納骨堂入口", cryptName);
            Assert.AreEqual("Assets/Scenes/Production/Crypt01.unity", cryptPath);

            GameObject mapHost = new GameObject("MapHost", typeof(UIDocument));
            _created.Add(mapHost);
            ExpeditionWorldMap3D map = mapHost.AddComponent<ExpeditionWorldMap3D>();
            map.SetWorldCatalogForTest(catalog);
            Assert.AreEqual(2, map.AreaCountForTest);
            Assert.AreEqual(0, map.AreaCorridorCountForTest(0));
            Assert.AreEqual(2, map.AreaCorridorCountForTest(1));
        }
    }
}
