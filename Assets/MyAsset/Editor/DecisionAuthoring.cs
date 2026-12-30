using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    /// <summary>制作時の参照を実行時と同じ優先順で解決する。検査では配置データを修正しない。</summary>
    public sealed class DecisionAuthoring
    {
        private readonly IReadOnlyList<AttackInfo> _attacks;
        private readonly string[] _ids;

        public DecisionAuthoring(IReadOnlyList<AttackInfo> attacks)
        {
            _attacks = attacks ?? Array.Empty<AttackInfo>();
            _ids = _attacks.Select(attack => attack != null ? attack.PersistentId : null).ToArray();
        }

        public int ResolveAttack(ActionSlot slot)
        {
            if (slot.execType is not (ActionExecType.Attack or ActionExecType.Cast)) return -1;
            ActionDispatchStatus status = ActionDefinitionReference.Resolve(slot.actionDefinitionId, slot.paramId, _ids, out int index);
            return status == ActionDispatchStatus.Accepted && _attacks[index] != null ? index : -1;
        }

        public bool TrySelectAttack(ref ActionSlot slot, int index)
        {
            if ((uint)index >= (uint)_ids.Length || string.IsNullOrEmpty(_ids[index])) return false;
            ActionSlot next = slot;
            next.paramId = index;
            next.actionDefinitionId = _ids[index];
            if (ResolveAttack(next) != index) return false;
            slot = next;
            return true;
        }

        public List<string> Validate(CompanionAIConfig config)
        {
            List<string> warnings = new RuleValidator().Validate(config).Select(warning => warning.message).ToList();
            AIMode[] modes = config.modes ?? Array.Empty<AIMode>();
            for (int i = 0; i < modes.Length; i++)
            {
                AIMode mode = modes[i];
                ActionSlot[] actions = mode.actions ?? Array.Empty<ActionSlot>();
                string name = $"モード {i + 1}「{mode.modeName}」";
                for (int j = 0; j < actions.Length; j++)
                {
                    ActionSlot slot = actions[j];
                    if (!CompanionController3D.SupportsAIAction(slot))
                        warnings.Add($"{name}の行動 {j + 1}「{ActionSlotLabelTable.GetFallbackLabel(slot)}」は3Dの個別戦術で未対応です。");
                    else if (slot.execType is ActionExecType.Attack or ActionExecType.Cast && ResolveAttack(slot) < 0)
                        warnings.Add($"{name}の行動 {j + 1} の技を特定できません。Attacks の参照と定義 ID の重複を確認してください。");
                }
                if ((uint)mode.defaultActionIndex < (uint)actions.Length && mode.EffectiveDefaultActionIndex < 0)
                    warnings.Add($"{name}の既定行動は射線や資源などの条件で制限され、条件を無視した実行はできません。");
                foreach (AIRule rule in mode.actionRules ?? Array.Empty<AIRule>())
                    CheckConditions(rule.conditions, name + "の行動条件", warnings);
                foreach (AIRule rule in mode.targetRules ?? Array.Empty<AIRule>())
                {
                    if ((uint)rule.actionIndex >= (uint)(mode.targetSelects?.Length ?? 0))
                        warnings.Add($"{name}の対象選択先が範囲外です。");
                    CheckConditions(rule.conditions, name + "の対象条件", warnings);
                }
            }

            // 先に成立した行の行き先が欠番や現在モードでも、実行時はそこで判定を打ち切る。
            HashSet<int> blocked = new HashSet<int>();
            ModeTransitionRule[] transitions = config.modeTransitionRules ?? Array.Empty<ModeTransitionRule>();
            for (int i = 0; i < transitions.Length; i++)
            {
                ModeTransitionRule rule = transitions[i];
                string label = $"遷移 {i + 1}";
                int source = rule.sourceModeIndex;
                if (source < -1 || source >= modes.Length) warnings.Add($"{label} の遷移元が範囲外です。全モードは -1 です。");
                if ((uint)rule.targetModeIndex >= (uint)modes.Length) warnings.Add($"{label} の遷移先が範囲外です。");
                if (blocked.Contains(-1) || blocked.Contains(source))
                    warnings.Add($"{label} は先行する無条件の行が一致するため評価されません。");
                if (rule.conditions == null || rule.conditions.Length == 0) blocked.Add(source < 0 ? -1 : source);
                CheckConditions(rule.conditions, label, warnings);
            }
            int[] shortcuts = config.shortcutModeBindings ?? Array.Empty<int>();
            for (int i = 0; i < shortcuts.Length; i++)
            {
                if (shortcuts[i] < -1 || shortcuts[i] >= modes.Length) warnings.Add($"ショートカット {i + 1} の参照先が範囲外です。");
            }
            return warnings;
        }

        private static void CheckConditions(AICondition[] conditions, string label, List<string> warnings)
        {
            foreach (AICondition condition in conditions ?? Array.Empty<AICondition>())
            {
                if (ConditionTypeMetadata.IsUnsupportedIn3D(condition.conditionType))
                    warnings.Add($"{label} は3Dで未対応の条件 {condition.conditionType} を含んでいます。");
            }
        }

        public static List<string> ValidateRally(SerializedObject encounter)
        {
            List<string> warnings = new List<string>();
            bool table = encounter.FindProperty("useDecisionTable").boolValue;
            if (!encounter.FindProperty("enemyRallyOnStart").boolValue)
            {
                if (table) warnings.Add("開幕集合が無効なため、敵指揮官の決定表は使われません。");
                return warnings;
            }
            EncounterSession3D objective = encounter.FindProperty("objective").objectReferenceValue as EncounterSession3D;
            if (objective == null || !objective.IsGroupBattle) warnings.Add("開幕集合には集団戦の目標が必要です。");
            if (encounter.FindProperty("enemyCommander").objectReferenceValue == null) warnings.Add("開幕集合の敵指揮官が未指定です。");
            if (!table && encounter.FindProperty("minimumRallyMembers").intValue > 0)
                warnings.Add("最少分隊人数は決定表が有効なときだけ使われます。");
            return warnings;
        }

        [MenuItem("Game/検証/3Dの仲間戦術と開幕集合", priority = 201)]
        public static void ValidateProject()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("配置した戦術を調べるには再生を停止してください。");
                return;
            }

            int warnings = 0;
            int count = CheckProject((path, owner, message) =>
            {
                warnings++;
                Debug.LogWarning($"{path}　{owner}　{message}", AssetDatabase.LoadMainAssetAtPath(path));
            });
            Debug.Log($"3Dの仲間戦術と開幕集合を {count} 件検査しました。警告 {warnings} 件。");
        }

        public static int CheckProject(Action<string, string, string> report)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("配置した戦術を調べるには再生を停止してください。");
            int count = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Scenes" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Scene scene = SceneManager.GetSceneByPath(path);
                bool preview = !scene.isLoaded;
                if (preview) scene = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    foreach (GameObject root in scene.GetRootGameObjects()) Check(root, path);
                }
                finally { if (preview) EditorSceneManager.ClosePreviewScene(scene); }
            }
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/MyAsset" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root != null) Check(root, path);
            }
            return count;

            void Check(GameObject root, string path)
            {
                foreach (CompanionController3D companion in root.GetComponentsInChildren<CompanionController3D>(true))
                    Report(companion, path, new DecisionAuthoring(companion.AvailableAttacks).Validate(companion.GetAIConfig()));
                foreach (EncounterCombat3D encounter in root.GetComponentsInChildren<EncounterCombat3D>(true))
                {
                    using SerializedObject serialized = new SerializedObject(encounter);
                    Report(encounter, path, ValidateRally(serialized));
                }
            }

            void Report(Component owner, string path, List<string> messages)
            {
                count++;
                foreach (string message in messages) report(path, owner.name, message);
            }
        }
    }
}
