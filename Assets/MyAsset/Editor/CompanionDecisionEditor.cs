using System;
using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    [CustomEditor(typeof(CompanionController3D))]
    public sealed class CompanionDecisionEditor : UnityEditor.Editor
    {
        private bool _editLinks;
        private ModeDecisionInput _snapshot;
        private string _result;

        public override void OnInspectorGUI()
        {
            CompanionController3D companion = (CompanionController3D)target;
            CompanionAIConfig config = companion.GetAIConfig();
            DecisionAuthoring options = new DecisionAuthoring(companion.AvailableAttacks);
            EditorGUILayout.LabelField($"戦術　{config.modes?.Length ?? 0} モード　{config.modeTransitionRules?.Length ?? 0} 遷移",
                EditorStyles.boldLabel);

            if (Application.isPlaying) ShowReplay(companion);
            else
            {
                foreach (string warning in options.Validate(config)) EditorGUILayout.HelpBox(warning, MessageType.Warning);
                _editLinks = EditorGUILayout.Foldout(_editLinks, "モードと行動の参照を名前で選ぶ", true);
                if (_editLinks && config.modes is { Length: > 0 })
                {
                    serializedObject.Update();
                    DrawLinks(companion, config, options);
                    serializedObject.ApplyModifiedProperties();
                }
            }
            EditorGUILayout.Space();
            DrawDefaultInspector();
        }

        private void DrawLinks(CompanionController3D companion, CompanionAIConfig config, DecisionAuthoring options)
        {
            SerializedProperty tactics = serializedObject.FindProperty("tactics");
            SerializedProperty modes = tactics.FindPropertyRelative("modes");
            SerializedProperty transitions = tactics.FindPropertyRelative("modeTransitionRules");
            SerializedProperty shortcuts = tactics.FindPropertyRelative("shortcutModeBindings");
            string[] names = config.modes.Select((mode, i) => $"{i + 1}　{mode.modeName}").ToArray();
            string[] sources = new[] { "全モード" }.Concat(names).ToArray();
            string[] bindings = new[] { "未割当" }.Concat(names).ToArray();

            EditorGUILayout.HelpBox("上から先に条件が成立した遷移で判定を終えます。技の選択では定義 ID と番号を一緒に更新します。",
                MessageType.Info);
            for (int i = 0; i < transitions.arraySize; i++)
            {
                SerializedProperty rule = transitions.GetArrayElementAtIndex(i);
                Popup(rule.FindPropertyRelative("sourceModeIndex"), $"遷移 {i + 1}　元", sources, first: -1);
                Popup(rule.FindPropertyRelative("targetModeIndex"), "　　　　　先", names);
            }
            for (int i = 0; i < shortcuts.arraySize; i++)
                Popup(shortcuts.GetArrayElementAtIndex(i), $"ショートカット {i + 1}", bindings, first: -1);

            string[] attacks = (companion.AvailableAttacks ?? Array.Empty<AttackInfo>())
                .Select((attack, i) => $"{i + 1}　{AttackName(attack)}").ToArray();
            for (int i = 0; i < modes.arraySize; i++)
            {
                SerializedProperty mode = modes.GetArrayElementAtIndex(i);
                EditorGUILayout.LabelField(names[i], EditorStyles.boldLabel);
                AITargetSelect[] selects = config.modes[i].targetSelects;
                if (selects is { Length: > 0 })
                {
                    string[] targets = selects.Select((choice, j) =>
                        $"{j + 1}　{choice.sortKey}　{(choice.isDescending ? "降順" : "昇順")}").ToArray();
                    SerializedProperty targetRules = mode.FindPropertyRelative("targetRules");
                    for (int j = 0; j < targetRules.arraySize; j++)
                        Popup(targetRules.GetArrayElementAtIndex(j).FindPropertyRelative("actionIndex"), $"対象ルール {j + 1}", targets);
                }
                ActionSlot[] slots = config.modes[i].actions;
                if (slots == null || slots.Length == 0) continue;
                SerializedProperty actions = mode.FindPropertyRelative("actions");
                string[] labels = new string[slots.Length];
                for (int j = 0; j < slots.Length; j++)
                {
                    ActionSlot slot = slots[j];
                    int index = options.ResolveAttack(slot);
                    string name = index >= 0 ? AttackName(companion.AvailableAttacks[index]) : ActionSlotLabelTable.GetFallbackLabel(slot);
                    labels[j] = $"{j + 1}　{name}";
                    SerializedProperty action = actions.GetArrayElementAtIndex(j);
                    SerializedProperty number = action.FindPropertyRelative("paramId");
                    if (slot.execType is ActionExecType.Instant or ActionExecType.Sustained)
                    {
                        DrawAvailableActions(number, slot.execType, j);
                        continue;
                    }
                    if (slot.execType is not (ActionExecType.Attack or ActionExecType.Cast) || attacks.Length == 0) continue;
                    SerializedProperty id = action.FindPropertyRelative("actionDefinitionId");
                    EditorGUI.BeginChangeCheck();
                    int selected = EditorGUILayout.Popup($"行動 {j + 1} の技", index, attacks);
                    bool changed = EditorGUI.EndChangeCheck();
                    bool outdated = index >= 0 && (number.intValue != index || string.IsNullOrEmpty(id.stringValue));
                    bool align = outdated && GUILayout.Button($"行動 {j + 1} の定義 ID と番号をそろえる");
                    if (!changed && !align) continue;
                    if (!options.TrySelectAttack(ref slot, selected))
                    {
                        EditorUtility.DisplayDialog("技を変更できません", "未設定の技、または定義 ID の欠落・重複を確認してください。", "閉じる");
                        continue;
                    }
                    number.intValue = slot.paramId;
                    id.stringValue = slot.actionDefinitionId;
                }
                Popup(mode.FindPropertyRelative("defaultActionIndex"), "既定行動", labels);
                SerializedProperty rules = mode.FindPropertyRelative("actionRules");
                for (int j = 0; j < rules.arraySize; j++)
                    Popup(rules.GetArrayElementAtIndex(j).FindPropertyRelative("actionIndex"), $"行動ルール {j + 1}", labels);
            }
        }

        private static void DrawAvailableActions(SerializedProperty number, ActionExecType kind, int row)
        {
            Type type = kind == ActionExecType.Sustained ? typeof(SustainedAction) : typeof(InstantAction);
            ActionSlot[] choices = Enum.GetValues(type).Cast<object>()
                .Select(value => new ActionSlot { execType = kind, paramId = Convert.ToInt32(value) })
                .Where(CompanionController3D.SupportsAIAction).ToArray();
            EditorGUI.BeginChangeCheck();
            int selected = EditorGUILayout.IntPopup($"行動 {row + 1}", number.intValue,
                choices.Select(ActionSlotLabelTable.GetFallbackLabel).ToArray(), choices.Select(slot => slot.paramId).ToArray());
            if (EditorGUI.EndChangeCheck()) number.intValue = selected;
        }

        private static string AttackName(AttackInfo attack) => attack == null ? "未設定"
            : string.IsNullOrWhiteSpace(attack.attackName) ? attack.name : attack.attackName;

        private static void Popup(SerializedProperty property, string label, string[] names, int first = 0)
        {
            EditorGUI.BeginChangeCheck();
            int selected = EditorGUILayout.Popup(label, property.intValue - first, names);
            if (EditorGUI.EndChangeCheck()) property.intValue = selected + first;
        }

        private void ShowReplay(CompanionController3D companion)
        {
            EditorGUILayout.LabelField($"現在のモード　{companion.ActiveModeIndex + 1}");
            if (companion.ModeDecisionTimedOut) EditorGUILayout.HelpBox("直前の判定は時間切れです。", MessageType.Warning);
            if (GUILayout.Button("直前のモード判断を記録"))
            {
                _snapshot = companion.SaveLastModeInput();
                _result = _snapshot == null ? "決定表の有効化と観測の更新を確認してください。" : null;
            }
            if (_snapshot != null)
            {
                EditorGUILayout.LabelField($"観測 {_snapshot.ObservationTick}　現在の実行時 ID {_snapshot.CurrentModeId}");
                if (GUILayout.Button("この観測で再判定"))
                {
                    bool proposed = _snapshot.TryReplay(out ModeProposal proposal, out int row);
                    _result = row < 0 ? "一致する遷移はありません。"
                        : proposed ? $"遷移 {row + 1} が一致。実行時 ID {proposal.ModeId} を提案します。"
                        : $"遷移 {row + 1} が一致。現在モードまたは欠番のため提案しません。";
                }
            }
            if (_result != null) EditorGUILayout.HelpBox(_result, MessageType.Info);
        }
    }
}
