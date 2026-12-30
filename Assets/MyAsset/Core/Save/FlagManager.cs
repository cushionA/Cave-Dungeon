using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>
    /// FlagManagerのセーブデータ。
    /// </summary>
    [Serializable]
    public class FlagSaveData
    {
        public Dictionary<string, bool> globalFlags { get; set; }
        public Dictionary<string, Dictionary<string, bool>> mapLocalFlags { get; set; }
        public string currentMapId;
    }

    /// <summary>
    /// グローバルフラグ + マップローカルフラグを管理する。
    /// グローバル: ストーリー進行、好感度、実績等。
    /// マップローカル: イベント再生済み、宝箱開封等（mapId単位で切替）。
    /// ISaveable対応で永続化可能。
    /// </summary>
    public class FlagManager : ISaveableWithMissingEntry, ISaveableLoadPreflight
    {
        private readonly Dictionary<string, bool> _globalFlags;
        private readonly Dictionary<string, Dictionary<string, bool>> _mapLocalFlags;
        private string _currentMapId;

        /// <summary>現在のマップID。SwitchMap未呼び出し時はnull。</summary>
        public string CurrentMapId => _currentMapId;

        /// <summary>フラグの真偽が変わったときに通知する。スロットの復元完了はSaveManager.Loadedで通知する。</summary>
        public event Action Changed;
        /// <summary>プレイ中に偽から真になった区画フラグだけを通知する。復元時は通知しない。</summary>
        public event Action<string, string> LocalFlagRaised;

        public FlagManager()
        {
            _globalFlags = new Dictionary<string, bool>();
            _mapLocalFlags = new Dictionary<string, Dictionary<string, bool>>();
            _currentMapId = null;
        }

        // ===== グローバルフラグ =====

        /// <summary>グローバルフラグを設定する。</summary>
        public void SetGlobalFlag(string flagId, bool value)
        {
            bool changed = GetGlobalFlag(flagId) != value;
            _globalFlags[flagId] = value;
            if (changed) { Changed?.Invoke(); }
        }

        /// <summary>受領済みを先に記録し、報酬反映後にだけフラグ変更を公開する。</summary>
        public bool TryClaimGlobalFlag(string flagId, Action award)
        {
            if (award == null || GetGlobalFlag(flagId)) { return false; }
            _globalFlags[flagId] = true;
            award();
            Changed?.Invoke();
            return true;
        }

        /// <summary>グローバルフラグを取得する。未設定の場合はfalse。</summary>
        public bool GetGlobalFlag(string flagId)
        {
            if (_globalFlags.TryGetValue(flagId, out bool value))
            {
                return value;
            }
            return false;
        }

        // ===== マップローカルフラグ =====

        /// <summary>マップを切り替える。ローカルフラグセットが切り替わる。</summary>
        public void SwitchMap(string mapId)
        {
            if (mapId == null)
            {
                return;
            }

            _currentMapId = mapId;

            GetOrCreateLocalFlags(mapId);
        }

        /// <summary>現在マップのローカルフラグを設定する。</summary>
        public void SetLocalFlag(string flagId, bool value)
        {
            if (_currentMapId == null)
            {
                // Issue #78 M4: 初期化前 / SwitchMap 呼び忘れの silent skip を警告化。
                // 「宝箱開封フラグが立たないのに次回起動でも開いている」というデバッグ困難な事象を防ぐ。
                UnityEngine.Debug.LogWarning(
                    $"[FlagManager] SetLocalFlag('{flagId}', {value}) を呼ばれたが _currentMapId が null のため保存されません。SwitchMap を先に呼んでください。");
                return;
            }

            SetLocalFlag(_currentMapId, flagId, value);
        }

        /// <summary>指定マップだけにフラグを設定する。現在のマップ選択は維持する。</summary>
        public void SetLocalFlag(string mapId, string flagId, bool value)
        {
            if (string.IsNullOrWhiteSpace(mapId))
            {
                UnityEngine.Debug.LogWarning($"[FlagManager] 有効なマップIDがないため、ローカルフラグ '{flagId}' は保存されません。");
                return;
            }

            Dictionary<string, bool> localFlags = GetOrCreateLocalFlags(mapId);
            bool changed = (localFlags.TryGetValue(flagId, out bool previous) && previous) != value;
            localFlags[flagId] = value;
            if (!changed) { return; }
            if (value) { LocalFlagRaised?.Invoke(mapId, flagId); }
            Changed?.Invoke();
        }

        /// <summary>現在マップのローカルフラグを取得する。未設定またはマップ未切替時はfalse。</summary>
        public bool GetLocalFlag(string flagId) => GetLocalFlag(_currentMapId, flagId);

        /// <summary>指定マップのローカルフラグを取得する。未設定の場合はfalse。</summary>
        public bool GetLocalFlag(string mapId, string flagId) => mapId != null
            && _mapLocalFlags.TryGetValue(mapId, out Dictionary<string, bool> localFlags)
            && localFlags.TryGetValue(flagId, out bool value) && value;

        private Dictionary<string, bool> GetOrCreateLocalFlags(string mapId)
        {
            if (!_mapLocalFlags.TryGetValue(mapId, out Dictionary<string, bool> localFlags))
            {
                _mapLocalFlags.Add(mapId, localFlags = new Dictionary<string, bool>());
            }
            return localFlags;
        }

        // ===== ISaveable =====

        public string SaveId => "FlagManager";

        void ISaveableWithMissingEntry.RestoreMissingEntry()
        {
            _globalFlags.Clear();
            _mapLocalFlags.Clear();
            _currentMapId = null;
        }

        object ISaveable.Serialize()
        {
            FlagSaveData saveData = new FlagSaveData
            {
                globalFlags = new Dictionary<string, bool>(_globalFlags),
                mapLocalFlags = new Dictionary<string, Dictionary<string, bool>>(),
                currentMapId = _currentMapId
            };

            foreach (KeyValuePair<string, Dictionary<string, bool>> kvp in _mapLocalFlags)
            {
                saveData.mapLocalFlags[kvp.Key] = new Dictionary<string, bool>(kvp.Value);
            }

            return saveData;
        }

        void ISaveableLoadPreflight.ValidateLoad(object data) => ReadSaveData(data);

        void ISaveable.Deserialize(object data)
        {
            FlagSaveData saveData = ReadSaveData(data);
            _globalFlags.Clear();
            if (saveData.globalFlags != null)
            {
                foreach (KeyValuePair<string, bool> kvp in saveData.globalFlags)
                {
                    _globalFlags[kvp.Key] = kvp.Value;
                }
            }

            _mapLocalFlags.Clear();
            if (saveData.mapLocalFlags != null)
            {
                foreach (KeyValuePair<string, Dictionary<string, bool>> kvp in saveData.mapLocalFlags)
                {
                    _mapLocalFlags[kvp.Key] = new Dictionary<string, bool>(kvp.Value);
                }
            }

            _currentMapId = null;
            SwitchMap(saveData.currentMapId);
        }

        private static FlagSaveData ReadSaveData(object data)
        {
            FlagSaveData saveData = data switch
            {
                FlagSaveData direct => direct,
                JObject json => json.ToObject<FlagSaveData>(),
                _ => throw new ArgumentException("フラグの保存データの形式が不正です。", nameof(data)),
            };

            if (saveData == null)
            {
                throw new ArgumentException("フラグの保存データを読み取れません。", nameof(data));
            }
            if (saveData.mapLocalFlags != null)
            {
                foreach (Dictionary<string, bool> flags in saveData.mapLocalFlags.Values)
                {
                    if (flags == null) { throw new ArgumentException("マップのフラグデータの形式が不正です。", nameof(data)); }
                }
            }

            return saveData;
        }
    }
}
