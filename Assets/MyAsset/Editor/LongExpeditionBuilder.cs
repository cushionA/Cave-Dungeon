using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    // 地形は制作時に焼き込む。プレイ中の負荷には実際のシーンと共有プレハブの読み込みが含まれる。
    internal static partial class LongExpeditionBuilder
    {
        private const string k_Tutorial = "Assets/Scenes/LongExpeditionTutorial.unity";
        private const string k_Hub = "Assets/Scenes/LongExpedition3D.unity";
        private const string k_Title = "Assets/Scenes/LongExpeditionTitle.unity";
        private const string k_Kit = "Assets/MyAsset/Data/LongExpedition/";
        private const string k_Galleries = "Assets/MyAsset/Data/FieldRoute/Galleries.minekit";
        private const string k_Maps = "Assets/Scenes/LongExpedition/";
        private const int k_Length = LongExpeditionRoute.Length;
        private static Material Gold, Teal, Stone, Red, s_Slate, s_Brass;
        private static AddressableAssetGroup s_Group;
        private static string PathOf(int i) => $"{k_Maps}Reach{i:00}.unity";
        private static string Id(int i) => LongExpeditionRoute.AreaId(i);
        private static string Label(int i) => $"{i:00}　{LongExpeditionRoute.Get(i).Title}";

        [MenuItem("Tools/Long Expedition/Rebuild test scenes…")]
        private static void ConfirmRebuild()
            => Confirm("タイトル・訓練場・野営地・全区画", Build);

        [MenuItem("Tools/Long Expedition/Rebuild selected reaches…")]
        private static void RebuildSelection()
        {
            HashSet<string> paths = Selection.assetGUIDs.Select(guid => AssetDatabase.GUIDToAssetPath(guid)).ToHashSet();
            int[] selected = Enumerable.Range(1, LongExpeditionRoute.Count).Where(i => paths.Contains(PathOf(i))).ToArray();
            if (selected.Length == 0)
            {
                EditorUtility.DisplayDialog("長距離遠征", "Project で ReachNN.unity を選択してください。", "閉じる");
                return;
            }
            Confirm($"選択した{selected.Length}区画と野営地の行先一覧", () => BuildScenes(selected, false));
        }

        private static void Confirm(string target, Action bake)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()
                || !EditorUtility.DisplayDialog("長距離遠征", $"{target}を再構築します。再構築する箇所への直接編集は失われます。", "再構築", "キャンセル")) { return; }
            SceneSetup[] previous = EditorSceneManager.GetSceneManagerSetup();
            try { bake(); }
            finally { EditorSceneManager.RestoreSceneManagerSetup(previous); }
        }

        [MenuItem("Tools/Long Expedition/Rebuild training ground…")]
        private static void RebuildTraining() => Confirm("訓練場と野営地の接続", BuildTraining);

        public static void BuildTraining() => BuildScenes(Array.Empty<int>(), false, true);

        public static void Build() => BuildScenes(Enumerable.Range(1, LongExpeditionRoute.Count), true);

        // 後続章の調整では既存の野営地を保持し、接続元と追加分だけを焼き直す。
        public static void BuildExtensions()
        {
            const int first = LongExpeditionRoute.ChapterLength;
            BuildScenes(Enumerable.Range(first, LongExpeditionRoute.Count - first + 1), false);
        }

        private static void BuildScenes(IEnumerable<int> reaches, bool rebuildCamp, bool training = false)
        {
            if (!AssetDatabase.IsValidFolder(k_Kit.TrimEnd('/'))) { AssetDatabase.CreateFolder("Assets/MyAsset/Data", "LongExpedition"); }
            if (!AssetDatabase.IsValidFolder(k_Maps.TrimEnd('/'))) { AssetDatabase.CreateFolder("Assets/Scenes", "LongExpedition"); }
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            const string group = "Stage_LongExpedition";
            s_Group = settings.FindGroup(group);
            if (s_Group == null)
            {
                s_Group = settings.CreateGroup(group, false, false, true, settings.FindGroup("Stage_EchoGrotto").Schemas);
                s_Group.GetSchema<BundledAssetGroupSchema>().BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
            }
            Material[] kit = AssetDatabase.LoadAllAssetsAtPath(k_Galleries).OfType<Material>().ToArray();
            Material Surface(string name) => kit.First(m => m.name == name);
            Gold = Surface("Embers");
            Teal = Surface("Aquamarine");
            Stone = Surface("Ashlar");
            Red = Surface("Foe");
            s_Slate = Surface("Slate");
            s_Brass = Surface("Inlay");

            if (rebuildCamp)
            {
                Scene title = EditorSceneManager.OpenScene("Assets/Scenes/ExpeditionTitle.unity");
                ExpeditionTitle3D menu = Find<ExpeditionTitle3D>(title);
                Set(menu, "newGameScenePath", k_Hub);
                Set(menu, "supportedScenePaths.Array.data[0]", k_Hub);
                Set(menu, "saveFolder", "LongExpedition3D");
                Set(menu, "locationLabels.Array.data[0].label", "暁鐘遠征の野営地");
                Save(title, k_Title);
            }

            Scene mock = EditorSceneManager.OpenScene("Assets/Scenes/ExpeditionMock3DScene.unity");
            Scene grotto = EditorSceneManager.OpenScene("Assets/Scenes/ExpeditionEchoGrotto3D.unity", OpenSceneMode.Additive);
            PrepareCombat(mock, grotto);
            RegisterSharedEnemyAssets(settings);
            PrepareEvents(mock, grotto);
            PrepareTrade(mock);
            PreparePowder();
            EditorSceneManager.CloseScene(grotto, true);
            PrepareArchitecture(Surface("Blue"), Surface("Figure"), Surface("Bridge"));
            Scene hub = rebuildCamp ? mock : EditorSceneManager.OpenScene(k_Hub);
            if (rebuildCamp) { MakeCamp(hub); }
            ConnectReaches(hub);
            Save(hub, k_Hub);
            if (training || rebuildCamp || AssetDatabase.LoadAssetAtPath<SceneAsset>(k_Tutorial) == null) { BuildTutorial(); }
            foreach (int i in reaches)
            {
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                BuildReach(i, LongExpeditionRoute.Get(i));
                Save(scene, PathOf(i));
            }
            AssetDatabase.SaveAssets();
        }

        private static void Save(Scene scene, string path)
        {
            if (!EditorSceneManager.SaveScene(scene, path)) { throw new InvalidOperationException(path); }
            Register(path, path);
        }

        private static void RegisterSharedEnemyAssets(AddressableAssetSettings settings)
        {
            AddressableAssetGroup shared = settings.FindGroup("Shared_Expedition")
                ?? throw new InvalidOperationException("遠征の共有グループが見つかりません。");
            // 増援の Warden はシーンから直接参照するため、プレハブと同じバンドルにメッシュの生成元も含める。
            Share(k_Galleries, "material/field-route/galleries", "material");
            Share(AssetDatabase.GetAssetPath(s_Bolt), "prefab/enemy/long-bolt", "prefab");
            Share(AssetDatabase.GetAssetPath(s_Burst), "prefab/enemy/long-burst", "prefab");
            Share(AssetDatabase.GetAssetPath(s_Captain), "prefab/enemy/long-captain", "prefab");
            Share(AssetDatabase.GetAssetPath(s_Sentinel), "prefab/enemy/long-sentinel", "prefab");

            void Share(string path, string address, string type)
            {
                AddressableAssetEntry entry = Register(path, address, shared);
                entry.SetLabel("on-demand", true, true);
                entry.SetLabel(type, true, true);
            }
        }

        private static AddressableAssetEntry Register(string assetPath, string address, AddressableAssetGroup group = null)
        {
            group ??= s_Group;
            AddressableAssetEntry entry = group.Settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(assetPath), group);
            entry.address = address;
            return entry;
        }

        private static T Find<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).Single();

        private static void Set(Object target, string property, object value)
        {
            using SerializedObject data = new SerializedObject(target);
            SerializedProperty field = data.FindProperty(property) ?? throw new ArgumentException($"{target.name}.{property}");
            switch (value)
            {
                case null: field.objectReferenceValue = null; break;
                case string text: field.stringValue = text; break;
                case int number: field.intValue = number; break;
                case bool flag: field.boolValue = flag; break;
                case float scalar: field.floatValue = scalar; break;
                case Vector2 direction: field.vector2Value = direction; break;
                case Vector3 angles: field.vector3Value = angles; break;
                case Object[] items:
                    field.arraySize = items.Length;
                    for (int i = 0; i < items.Length; i++) { field.GetArrayElementAtIndex(i).objectReferenceValue = items[i]; }
                    break;
                case Rect bounds: field.rectValue = bounds; break;
                case Object obj: field.objectReferenceValue = obj; break;
                default: throw new ArgumentException(property);
            }
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ConfigureCampParty(Scene scene)
        {
            // モック固有の遭遇と訓練場は野営地に持ち込まない。
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>(scene);
            Set(deployment, "encounters.Array.size", 0);
            Set(deployment, "regroupDistance", 36f);
            Set(Find<CompanionController3D>(scene), "obstructionLayers", LayerMask.GetMask("Default", "Ground"));
            RemoveMissingReferences(deployment, "deploymentPoints");
            RemoveMissingReferences(Find<PlayerCharacterInput3D>(scene), "interactionTargets");

            static void RemoveMissingReferences(Object target, string field)
            {
                using SerializedObject data = new SerializedObject(target);
                SerializedProperty array = data.FindProperty(field);
                for (int i = array.arraySize - 1; i >= 0; i--)
                {
                    if (array.GetArrayElementAtIndex(i).objectReferenceValue == null) { array.DeleteArrayElementAtIndex(i); }
                }
                data.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void MakeCamp(Scene scene)
        {
            // 騎士・シスター・会話・装備・商店・演出とセーブはモックの設定を引き継ぐ。
            HashSet<string> remove = new HashSet<string>
            {
                "Expedition passage and arena", "Cave Sentinel encounter", "[PLACEHOLDER] Cave Sentinel",
                "Reinforcement drill", "Geometry", "Sentinel seal", "East bridge", "Northern gate condition",
                "Open northern exit", "Entrance vault", "Bridge galleries", "Mine galleries",
                "[PLACEHOLDER] Reflection drill caster", "Reflection drill sign"
            };
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (remove.Contains(root.name) || root.GetComponent<AreaBoundaryTrigger3D>() != null) { Object.DestroyImmediate(root); }
            }
            ConfigureCampParty(scene);
            LevelStreamingController controller = Find<LevelStreamingController>(scene);
            ExpeditionSavePoint3D save = Find<ExpeditionSavePoint3D>(scene);
            ExpeditionAutosave3D autosave = Find<ExpeditionAutosave3D>(scene);
            ExpeditionNextPlaythroughPanel next = Find<ExpeditionNextPlaythroughPanel>(scene);
            Set(next, "completionAutosave", autosave);
            Set(next, "saveFolder", "LongExpedition3D");
            Set(next, "startScenePath", k_Hub);
            Set(Find<ExpeditionDefeat3D>(scene), "titleScenePath", k_Title);
            Set(save, "saveFolder", "LongExpedition3D");
            Set(controller, "persistentSceneName", "LongExpedition3D");
            ExpeditionHud3D hud = Find<ExpeditionHud3D>(scene);
            Set(hud, "landmarks.Array.size", 1);
            CampEntrance(scene);
            Set(hud, "landmarks.Array.data[0].radius", 14f);
            Block("Camp", new Vector3(0, -.5f, -12), new Vector3(20, 1, 24), Stone);
            Block("Rear", new Vector3(0, 3, -24), new Vector3(20, 6, 1), Stone);
            for (int side = -1; side <= 1; side += 2)
            {
                Block("Camp wall", new Vector3(side * 10, 3, -12), new Vector3(1, 6, 24), Stone);
                Block("Gate flank", new Vector3(side * 8, 3, -.5f), new Vector3(4, 6, 1), Stone);
                Place(s_Walls[0], new Vector3(side * 10, 0, -12), Vector3.left * side);
            }
            Place(s_Arrows[0], new Vector3(0, 0, -5), Vector3.forward);
            Boundary(-4, 8, 1, PathOf(1), "", -.3f);
            Boundary(-10, 4, -1, k_Hub, PathOf(1));
            AddPurificationCourt(scene);
        }

        private static void ConnectReaches(Scene scene)
        {
            LevelStreamingController controller = Find<LevelStreamingController>(scene);
            ExpeditionAutosave3D autosave = Find<ExpeditionAutosave3D>(scene);
            ExpeditionFastTravel3D travel = Find<ExpeditionFastTravel3D>(scene);
            ExpeditionWorldMap3D map = Find<ExpeditionWorldMap3D>(scene);
            int count = LongExpeditionRoute.Count;
            GameObject knight = travel.gameObject;
            if (!knight.TryGetComponent(out ExpeditionTutorial3D training)) { training = knight.AddComponent<ExpeditionTutorial3D>(); }
            Set(training, "autosave", autosave);
            Set(training, "m_Enabled", false);
            Set(controller, "stageAssets.Array.size", count + 1);
            Set(controller, $"stageAssets.Array.data[{count}].scenePath", k_Tutorial);
            Set(controller, $"stageAssets.Array.data[{count}].stageId", "training");
            Set(autosave, "areaPaths.Array.size", count);
            Set(autosave, "encounters.Array.size", 0);
            Set(travel, "unloadDepartureOnTravel", true);
            Set(autosave, "arrivalTravel", travel);
            Set(autosave, "completionFlag", LongExpeditionRoute.CompletionFlag(LongExpeditionRoute.ChapterLength));
            Set(autosave, "milestoneFlags.Array.size", count / LongExpeditionRoute.ChapterLength - 1);
            for (int chapter = 2; chapter <= count / LongExpeditionRoute.ChapterLength; chapter++)
            {
                Set(autosave, $"milestoneFlags.Array.data[{chapter - 2}]",
                    LongExpeditionRoute.CompletionFlag(chapter * LongExpeditionRoute.ChapterLength));
            }
            Set(autosave, "victoryFlag", k_SentinelFlag);
            Set(travel, "destinations.Array.size", count + 1);
            Set(travel, "destinations.Array.data[0].displayName", "野営地");
            Set(map, "areas.Array.size", count + 1);
            Set(map, "areas.Array.data[0].scenePath", k_Hub);
            Set(map, "areas.Array.data[0].shape.displayName", "野営地");
            Set(map, "areas.Array.data[0].shape.bounds", new Rect(-10, -24, 20, 24));
            for (int i = 1; i <= count; i++)
            {
                string stage = $"stageAssets.Array.data[{i - 1}]";
                Set(controller, stage + ".scenePath", PathOf(i));
                Set(controller, stage + ".stageId", Id(i));
                Set(autosave, $"areaPaths.Array.data[{i - 1}]", PathOf(i));
                string destination = $"destinations.Array.data[{i}]";
                Set(travel, destination + ".pointId", Id(i));
                Set(travel, destination + ".displayName", Label(i));
                Set(travel, destination + ".areaScenePath", PathOf(i));
                string area = $"areas.Array.data[{i}]";
                Set(map, area + ".scenePath", PathOf(i));
                Set(map, area + ".shape.areaId", Id(i));
                Set(map, area + ".shape.displayName", Label(i));
                Set(map, area + ".shape.bounds", new Rect(-110, (i - 1) * k_Length, 220, k_Length));
            }
        }
    }
}
