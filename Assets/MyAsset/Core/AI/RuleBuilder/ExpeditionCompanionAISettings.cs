using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>遠征スロットごとに確定戦術と編集用のプリセットを保管する。</summary>
    public sealed class ExpeditionCompanionAISettings : ISaveableWithMissingEntry, ISaveableLoadPreflight, IDisposable
    {
        // 2: イベント条件を出来事の件数で表す（#331）。1は読み込み時に変換する。
        private const int k_FormatVersion = 2;
        private const int k_EventFlagFormatVersion = 1;
        private readonly Dictionary<string, CompanionAIConfig> _confirmed = new(StringComparer.Ordinal);

        [Serializable]
        private struct ConfirmedTactic
        {
            public string companionId;
            public CompanionAIConfig config;
        }

        [Serializable]
        private sealed class Snapshot
        {
            public int version;
            public AIMode[] modes;
            public CompanionAIConfig[] tactics;
            public ConfirmedTactic[] confirmed;
        }

        public ExpeditionCompanionAISettings() => Tactics = new TacticalPresetRegistry(Modes);

        public string SaveId => "ExpeditionCompanionAISettings";
        public ModePresetRegistry Modes { get; } = new ModePresetRegistry();
        public TacticalPresetRegistry Tactics { get; }

        public bool TryGetConfirmed(string companionId, out CompanionAIConfig config)
        {
            config = default;
            if (string.IsNullOrWhiteSpace(companionId) || !_confirmed.TryGetValue(companionId, out CompanionAIConfig saved)) { return false; }
            config = AIConfigurationCopy.Clone(saved);
            return true;
        }

        public void SetConfirmed(string companionId, in CompanionAIConfig config)
        {
            if (string.IsNullOrWhiteSpace(companionId)) { return; }
            _confirmed[companionId] = AIConfigurationCopy.Clone(config);
        }

        /// <summary>
        /// 仲間の確定戦術から見て、前後の保存済みプリセットを選ぶ。確定戦術は変えない（反映は呼び出し側で行う）。
        /// </summary>
        public bool TrySelectAdjacentPreset(string companionId, int step, out CompanionAIConfig selected)
        {
            string currentId = TryGetConfirmed(companionId, out CompanionAIConfig confirmed) ? confirmed.configId : null;
            return TacticalPresetCycle.TryStep(Tactics.GetAll(), currentId, step, out selected);
        }

        object ISaveable.Serialize()
        {
            ConfirmedTactic[] confirmed = new ConfirmedTactic[_confirmed.Count];
            int index = 0;
            foreach (KeyValuePair<string, CompanionAIConfig> entry in _confirmed)
            {
                confirmed[index++] = new ConfirmedTactic { companionId = entry.Key, config = entry.Value };
            }
            // 設定はUnityの値型を含む。既存のUnityシリアライズと同じフィールドを保存する。
            return JsonUtility.ToJson(new Snapshot
            {
                version = k_FormatVersion, modes = Modes.GetAll(), tactics = Tactics.GetAll(), confirmed = confirmed,
            });
        }

        void ISaveable.Deserialize(object data)
        {
            Snapshot snapshot = Read(data);
            Modes.ReplacePresets(snapshot.modes);
            Tactics.ReplacePresets(snapshot.tactics);
            _confirmed.Clear();
            foreach (ConfirmedTactic entry in snapshot.confirmed) { SetConfirmed(entry.companionId, entry.config); }
        }

        void ISaveableLoadPreflight.ValidateLoad(object data) => Read(data);

        void ISaveableWithMissingEntry.RestoreMissingEntry()
        {
            Modes.ReplacePresets(Array.Empty<AIMode>());
            Tactics.ReplacePresets(Array.Empty<CompanionAIConfig>());
            _confirmed.Clear();
        }

        private static Snapshot Read(object data)
        {
            Snapshot snapshot = data is string json ? JsonUtility.FromJson<Snapshot>(json) : null;
            if (snapshot == null || (snapshot.version != k_FormatVersion && snapshot.version != k_EventFlagFormatVersion)
                || !HasUniqueIds(snapshot.modes, mode => mode.modeId, ModePresetRegistry.k_MaxPresets)
                || !HasUniqueIds(snapshot.tactics, tactic => tactic.configId, TacticalPresetRegistry.k_MaxPresets)
                || !HasUniqueIds(snapshot.confirmed, tactic => tactic.companionId, int.MaxValue))
            {
                throw new FormatException("仲間AI設定の保存形式が不正です。");
            }
            if (snapshot.version == k_EventFlagFormatVersion)
            {
                AIEventConditionUpgrade.Upgrade(snapshot.modes);
                AIEventConditionUpgrade.Upgrade(snapshot.tactics);
                foreach (ConfirmedTactic entry in snapshot.confirmed) { AIEventConditionUpgrade.Upgrade(entry.config); }
                snapshot.version = k_FormatVersion;
            }
            return snapshot;
        }

        private static bool HasUniqueIds<T>(T[] values, Func<T, string> getId, int limit)
        {
            if (values == null || values.Length > limit) { return false; }
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (T value in values)
            {
                string id = getId(value);
                if (string.IsNullOrWhiteSpace(id) || !ids.Add(id)) { return false; }
            }
            return true;
        }

        public void Dispose() => Tactics.Dispose();
    }
}
