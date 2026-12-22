using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    [CustomEditor(typeof(EncounterCombat3D))]
    public sealed class EncounterDecisionEditor : UnityEditor.Editor
    {
        private CommandDecisionInput? _snapshot;
        private string _result;

        public override void OnInspectorGUI()
        {
            if (Application.isPlaying) ShowReplay((EncounterCombat3D)target);
            else
            {
                serializedObject.Update();
                foreach (string warning in DecisionAuthoring.ValidateRally(serializedObject))
                    EditorGUILayout.HelpBox(warning, MessageType.Warning);
            }
            DrawDefaultInspector();
        }

        private void ShowReplay(EncounterCombat3D encounter)
        {
            if (encounter.CommandDecisionTimedOut) EditorGUILayout.HelpBox("直前の判定は時間切れです。", MessageType.Warning);
            if (GUILayout.Button("直前の開幕集合判断を記録"))
            {
                _snapshot = encounter.LastCommandInput;
                _result = _snapshot.HasValue ? null : "決定表の有効化と集団戦の開始を確認してください。";
            }
            if (_snapshot is CommandDecisionInput input)
            {
                string report = input.HasRequiredReport ? "成立" : "未着";
                EditorGUILayout.LabelField($"観測 {input.ObservationTick}　報告 {report}　分隊 {input.MemberCount} 人（最低 {input.MinimumMembers} 人）");
                if (GUILayout.Button("この観測で再判定"))
                    _result = input.TryReplay(out _) ? "敵指揮官が集合を提案します。" : "発令条件を満たしていません。";
            }
            if (_result != null) EditorGUILayout.HelpBox(_result, MessageType.Info);
        }
    }
}
