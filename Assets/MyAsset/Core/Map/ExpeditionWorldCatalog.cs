using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 1区画ぶんのストリーミング・地図・転移・自動保存の正本エントリ。
    /// </summary>
    [Serializable]
    public struct ExpeditionStageEntry
    {
        [Tooltip("正規のプロジェクト相対シーンパス（例: Assets/Scenes/Production/Area01.unity）。")]
        public string scenePath;

        [Tooltip("Addressables の先読み用ステージ ID（stage-<id>）。不要な区画は空欄。")]
        public string stageId;

        [Tooltip("野営地などの永続ハブシーンなら true。転移先の areaScenePath は空文字扱いになる。")]
        public bool isPersistentHub;

        [Tooltip("全体マップ・ミニマップの描画対象に含めるか（訓練場などは false）。")]
        public bool includeInMap;

        public AreaDefinition area;

        [Tooltip("転移地点 ID。転移一覧に含めない区画は空欄。")]
        public string fastTravelPointId;

        [Tooltip("転移一覧の表示名。空欄なら area.displayName を使用。")]
        public string fastTravelDisplayName;

        [Tooltip("区画到達時に自動保存を行うか。")]
        public bool autosaveOnArrive;

        [Tooltip("ミニマップで描画する任意の通路・部屋矩形（ワールド XZ 座標）。空なら区画境界全体を描画。")]
        public Rect[] minimapCorridors;
    }

    /// <summary>
    /// 遠征ワールド全体のステージ・区画・地図・転移先を一元管理するデータ駆動カタログ。
    /// </summary>
    [CreateAssetMenu(fileName = "ExpeditionWorldCatalog", menuName = "Game/World/Expedition World Catalog")]
    public sealed class ExpeditionWorldCatalog : ScriptableObject
    {
        [SerializeField] private ExpeditionStageEntry[] stages = Array.Empty<ExpeditionStageEntry>();
        [SerializeField, Tooltip("タイトル・イベント・ボス専用など区画以外のカタログ登録シーンパス。")]
        private string[] additionalScenePaths = Array.Empty<string>();

        public IReadOnlyList<ExpeditionStageEntry> Stages => stages ?? Array.Empty<ExpeditionStageEntry>();
        public IReadOnlyList<string> AdditionalScenePaths => additionalScenePaths ?? Array.Empty<string>();

        /// <summary>登録されたすべてのシーンパスを重複（大文字小文字無視）を除いて追記する。</summary>
        public void CollectCatalogScenePaths(List<string> output)
        {
            if (output == null) { throw new ArgumentNullException(nameof(output)); }
            if (stages != null)
            {
                for (int i = 0; i < stages.Length; i++)
                {
                    AddUniqueScenePath(output, stages[i].scenePath);
                }
            }
            if (additionalScenePaths != null)
            {
                for (int i = 0; i < additionalScenePaths.Length; i++)
                {
                    AddUniqueScenePath(output, additionalScenePaths[i]);
                }
            }
        }

        public bool TryFindStageByScenePath(string scenePath, out ExpeditionStageEntry entry)
        {
            if (stages != null && !string.IsNullOrWhiteSpace(scenePath))
            {
                string trimmed = scenePath.Trim();
                for (int i = 0; i < stages.Length; i++)
                {
                    string candidate = stages[i].scenePath;
                    if (!string.IsNullOrWhiteSpace(candidate)
                        && string.Equals(candidate.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        entry = stages[i];
                        return true;
                    }
                }
            }
            entry = default;
            return false;
        }

        public bool TryFindStageByAreaId(string areaId, out ExpeditionStageEntry entry)
        {
            if (stages != null && !string.IsNullOrWhiteSpace(areaId))
            {
                string trimmed = areaId.Trim();
                for (int i = 0; i < stages.Length; i++)
                {
                    string candidate = stages[i].area.areaId;
                    if (!string.IsNullOrWhiteSpace(candidate)
                        && string.Equals(candidate.Trim(), trimmed, StringComparison.Ordinal))
                    {
                        entry = stages[i];
                        return true;
                    }
                }
            }
            entry = default;
            return false;
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(ExpeditionStageEntry[] stageEntries, string[] extraPaths = null)
        {
            stages = stageEntries ?? Array.Empty<ExpeditionStageEntry>();
            additionalScenePaths = extraPaths ?? Array.Empty<string>();
        }
#endif

        private static void AddUniqueScenePath(List<string> output, string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) { return; }
            string trimmed = rawPath.Trim();
            for (int i = 0; i < output.Count; i++)
            {
                if (string.Equals(output[i], trimmed, StringComparison.OrdinalIgnoreCase)) { return; }
            }
            output.Add(trimmed);
        }
    }
}
