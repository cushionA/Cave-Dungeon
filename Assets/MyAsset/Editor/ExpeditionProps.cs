using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    public static class ExpeditionProps
    {
        private const string k_Menu = "Tools/Long Expedition/";
        private const string k_Kit = "Assets/MyAsset/Data/LongExpedition/LongExpedition";

        private static void RequireScene(Scene scene)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene)
                || PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("通常のシーンの編集時だけ配置できます。");
        }

        private static void AssignNewId(WorldItemPickup3D pickup)
        {
            using var data = new SerializedObject(pickup);
            data.FindProperty("placementId").stringValue = "cache." + Guid.NewGuid().ToString("N");
            data.ApplyModifiedProperties();
        }

        [MenuItem(k_Menu + "Duplicate selected chest with new ID")]
        private static void Copy()
        {
            if (Selection.activeGameObject == null || !Selection.activeGameObject.TryGetComponent(out WorldItemPickup3D pickup))
                throw new InvalidOperationException("複製する宝箱のルートを選択してください。");
            Selection.activeGameObject = Duplicate(pickup).gameObject;
        }

        public static WorldItemPickup3D Duplicate(WorldItemPickup3D source)
        {
            RequireScene(source.gameObject.scene);
            using var data = new SerializedObject(source);
            if (!data.FindProperty("chest").boolValue || source.GetComponentsInChildren<WorldItemPickup3D>(true).Length != 1
                || source.GetComponentInChildren<Lever3D>(true) != null)
                throw new InvalidOperationException("宝箱1個だけを複製できます。");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                var copy = GameObjectUtility.DuplicateGameObject(source.gameObject, true).GetComponent<WorldItemPickup3D>();
                AssignNewId(copy);
                Undo.CollapseUndoOperations(group);
                return copy;
            }
            catch { Undo.RevertAllDownToGroup(group); throw; }
        }

        [MenuItem(k_Menu + "Place chest")]
        private static void Chest() => Selection.activeGameObject = Place(false);

        [MenuItem(k_Menu + "Place persistent relay")]
        private static void Relay() => Selection.activeGameObject = Place(true);

        public static GameObject Place(bool relay)
        {
            Scene scene = SceneManager.GetActiveScene();
            RequireScene(scene);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(k_Kit + (relay ? "Relay" : "Cache") + ".prefab");
            var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                Undo.RegisterCreatedObjectUndo(root, "遠征の仕掛けを配置");
                if (relay)
                {
                    var lever = root.GetComponentInChildren<Lever3D>(true);
                    var state = Undo.AddComponent<ExpeditionFlagState3D>(root);
                    string flag = "relay." + Guid.NewGuid().ToString("N");
                    using var data = new SerializedObject(state);
                    data.FindProperty("conditions").boxedValue = new FlagConditionSet(FlagConditionMode.All,
                        new FlagCondition(FlagConditionScope.Global, flag));
                    SetTarget("activeWhenUnmet", lever.gameObject);
                    SetTarget("activeWhenMet", root.transform.Find("Lit").gameObject);
                    data.ApplyModifiedProperties();
                    Undo.RecordObject(lever, "操作フラグを接続");
                    UnityEventTools.AddStringPersistentListener(lever.OnPulled, state.MarkGlobalFlag, flag);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(lever);

                    void SetTarget(string property, GameObject target)
                    {
                        var entries = data.FindProperty(property);
                        entries.arraySize = 1;
                        entries.GetArrayElementAtIndex(0).objectReferenceValue = target;
                    }
                }
                else AssignNewId(root.GetComponent<WorldItemPickup3D>());
                Undo.CollapseUndoOperations(group);
                return root;
            }
            catch { Undo.RevertAllDownToGroup(group); throw; }
        }

        [MenuItem(k_Menu + "Check loaded chests and relays")]
        private static void Check() => Debug.Log(string.Join("\n", CheckLoaded()));

        internal static List<string> CheckLoaded()
        {
            var scenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Where(s => s.isLoaded);
            return Diagnose(scenes.ToArray());
        }

        public static List<string> Diagnose(params Scene[] scenes)
        {
            List<string> issues = new();
            var ids = new Dictionary<string, string>();
            var flags = new HashSet<string>();
            foreach (var root in scenes.SelectMany(scene => scene.GetRootGameObjects()))
            {
                foreach (var pickup in root.GetComponentsInChildren<WorldItemPickup3D>(true))
                {
                    using var data = new SerializedObject(pickup);
                    string where = pickup.gameObject.scene.name + "/" + pickup.name;
                    string id = data.FindProperty("placementId").stringValue;
                    if (!data.FindProperty("respawnOnAreaReload").boolValue)
                    {
                        if (string.IsNullOrWhiteSpace(id)) issues.Add($"runtime-invalid {where} placementId 空欄");
                        else if (!ids.TryAdd(id, where)) issues.Add($"runtime-invalid {where} placementId 重複 {id} ({ids[id]})");
                    }
                    if (!data.FindProperty("chest").boolValue) continue;
                    if (!pickup.ValidatePlacement(out string error)) issues.Add($"runtime-invalid {where} {error}");
                    var loot = data.FindProperty("availableVisual").objectReferenceValue as GameObject;
                    if (loot == null || loot == pickup.gameObject || !loot.transform.IsChildOf(pickup.transform))
                        issues.Add($"warning {where} availableVisual は子の表示を指定");
                    var animator = data.FindProperty("lidAnimator").objectReferenceValue as Animator;
                    Inspect(where, animator, "IsOpen");
                    if (loot == null || loot.name != "LootAnchor" || animator != null && !loot.transform.IsChildOf(animator.transform))
                        issues.Add($"warning {where} LootAnchor をモデル配下に接続");
                    if (animator != null && (!animator.transform.IsChildOf(pickup.transform)
                        || loot != null && animator.transform.IsChildOf(loot.transform)))
                        issues.Add($"runtime-invalid {where} lidAnimator は取得後も有効な宝箱の子に接続");
                }
                foreach (var lever in root.GetComponentsInChildren<Lever3D>(true))
                {
                    string where = lever.gameObject.scene.name + "/" + lever.name;
                    var action = lever.OnPulled;
                    bool linked = false;
                    for (int i = 0; i < action.GetPersistentEventCount(); ++i)
                    {
                        if (action.GetPersistentTarget(i) == null)
                            issues.Add($"runtime-invalid {where} onPulled[{i}] の参照切れ");
                        if (action.GetPersistentTarget(i) is not ExpeditionFlagState3D state
                            || action.GetPersistentMethodName(i) != nameof(ExpeditionFlagState3D.MarkGlobalFlag)) continue;
                        linked = true;
                        using var data = new SerializedObject(state);
                        using var events = new SerializedObject(lever);
                        var call = events.FindProperty($"onPulled.m_PersistentCalls.m_Calls.Array.data[{i}]");
                        string flag = call.FindPropertyRelative("m_Arguments.m_StringArgument").stringValue;
                        var conditions = data.FindProperty("conditions.requirements");
                        bool matches = false;
                        for (int j = 0; j < conditions.arraySize; j++)
                        {
                            var condition = conditions.GetArrayElementAtIndex(j);
                            matches |= condition.FindPropertyRelative("scope").enumValueIndex == (int)FlagConditionScope.Global
                                && condition.FindPropertyRelative("flagId").stringValue == flag;
                        }
                        if (string.IsNullOrWhiteSpace(flag) || state.gameObject.scene != lever.gameObject.scene)
                            issues.Add($"runtime-invalid {where} 保存先またはフラグが不正 {flag}");
                        else if (!matches) issues.Add($"warning {where} 操作と表示の条件が不一致 {flag}");
                        if (!flags.Add(flag)) issues.Add($"warning {where} フラグを共有 {flag}");
                        Inspect(where, data.FindProperty("signalAnimator").objectReferenceValue as Animator, "IsOn");
                    }
                    if (!linked) issues.Add($"warning {where} 保存フラグ未接続。一時操作なら不要");
                }
            }
            return issues;

            void Inspect(string where, Animator animator, string parameter)
            {
                if (animator == null || ModelComparison.Parameters(animator)?[parameter]?.ToString() != "Bool")
                    issues.Add($"warning {where} {parameter} (Bool) を接続");
                if (animator != null && animator.GetComponentInChildren<Collider>(true) != null)
                    issues.Add($"warning {where} 表示モデルの Collider を確認");
                issues.Add($"manual {where} 支点・可動範囲・周囲との干渉を確認");
            }
        }
    }
}
