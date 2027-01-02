using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Game.Core
{
    /// <summary>通常の遠征セーブに、再開地点と騎士の資源を記録する。</summary>
    public static partial class ExpeditionCheckpoint
    {
        public const string k_SaveId = "ExpeditionCheckpoint";

        /// <summary>後続の保存・削除・スロット変更によって失効するオートセーブ予約。</summary>
        public readonly partial struct AutosaveTicket
        {
            private readonly SaveManager _saves;
            private readonly SaveDataStore _store;
            private readonly int _slot;
            private readonly ulong _loadRevision;
            private readonly ulong _selectionRevision;
            private readonly ulong _slotRevision;
            private readonly ulong _diskRevision;

            public AutosaveTicket(SaveManager saves, SaveDataStore store)
            {
                _saves = saves;
                _store = store;
                _slot = saves.ActiveSlotIndex;
                _loadRevision = saves.LoadRevision;
                _selectionRevision = saves.ActiveSlotRevision;
                _slotRevision = saves.GetSlotRevision(_slot);
                _diskRevision = store.GetSlotRevision(_slot);
            }

            public bool IsCurrent(SaveManager saves, SaveDataStore store) =>
                MatchesSelection(saves, store) && _store.GetSlotRevision(_slot) == _diskRevision;

            private bool MatchesSelection(SaveManager saves, SaveDataStore store) => _saves != null && _saves == saves
                && _store == store && !_saves.IsApplyingLoad && _saves.ActiveSlotIndex == _slot
                && _saves.LoadRevision == _loadRevision && _saves.ActiveSlotRevision == _selectionRevision
                && _saves.GetSlotRevision(_slot) == _slotRevision
                && _saves.CanWriteCheckpoint(_slot);
        }

        public readonly struct Resources
        {
            public int Hp { get; }
            public float Mp { get; }
            public float Stamina { get; }
            public float Armor { get; }

            public string FieldScene { get; }
            public Pose FieldPose { get; }

            internal Resources(int hp, float mp, float stamina, float armor, string fieldScene, Pose fieldPose)
            {
                Hp = hp;
                Mp = mp;
                Stamina = stamina;
                Armor = armor;
                FieldScene = fieldScene;
                FieldPose = fieldPose;
            }

            public void ApplyRecovery(ref CharacterVitals vitals)
            {
                CharacterResources resources = vitals.Resources;
                ApplyRecovery(ref resources, vitals.Limits);
                vitals.CopyResourcesFrom(resources);
            }

            public void Restore(ref CharacterVitals vitals)
            {
                CharacterResources resources = vitals.Resources;
                Restore(ref resources, vitals.Limits);
                vitals.CopyResourcesFrom(resources);
            }

            public void ApplyRecovery(ref CharacterResources resources, in CharacterVitalLimits limits)
            {
                resources.currentHp = Math.Min(Hp, Math.Max(1, limits.maxHp));
                resources.currentMp = Math.Min(Mp, Math.Max(0, limits.maxMp));
                resources.currentStamina = Math.Min(Stamina, Math.Max(0f, limits.maxStamina));
            }

            public void Restore(ref CharacterResources resources, in CharacterVitalLimits limits)
            {
                ApplyRecovery(ref resources, limits);
                resources.currentArmor = Math.Min(Armor, Math.Max(0f, limits.maxArmor));
            }
        }

        // Unity の Pose を直接 JSON に含めず、床のシーンとワールド姿勢だけを残す。
        [Serializable]
        private sealed class FieldLocation
        {
            [JsonProperty(Required = Required.Always)] public string scene;
            [JsonProperty(Required = Required.Always)] public float x, y, z;
            [JsonProperty(Required = Required.Always)] public float qx, qy, qz, qw;

            internal Pose Pose => new(new Vector3(x, y, z), new Quaternion(qx, qy, qz, qw));
            internal bool IsValid => !string.IsNullOrWhiteSpace(scene) && float.IsFinite(x * x + y * y + z * z)
                && Math.Abs(qx * qx + qy * qy + qz * qz + qw * qw - 1f) < 0.001f;
        }

        [Serializable]
        private sealed class Snapshot
        {
            [JsonProperty(Required = Required.Always)] public string scenePath;
            [JsonProperty(Required = Required.Always)] public string savePointId;
            [JsonProperty(Required = Required.Always)] public int hp;
            [JsonProperty(Required = Required.Always)] public float mp;
            [JsonProperty(Required = Required.Always)] public float stamina;
            [JsonProperty(Required = Required.Always)] public float armor;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FieldLocation field;
        }

        internal static void ResetFieldLocationForRetry(SaveSlotData candidate)
        {
            // 再挑戦の保存に失敗した場合、選択済みの元データからは再開地点を消さない。
            Snapshot source = ReadCheckpoint(candidate);
            if (source?.field == null) { return; }
            candidate.entries[k_SaveId] = new Snapshot
            {
                scenePath = source.scenePath, savePointId = source.savePointId,
                hp = source.hp, mp = source.mp, stamina = source.stamina, armor = source.armor,
            };
        }

        public static bool TrySaveCurrentSlot(SaveManager saves, SaveDataStore store, string scenePath, string savePointId,
            in CharacterVitals vitals, out Resources recovered)
            => TrySaveCurrentSlot(saves, store, scenePath, savePointId, vitals, out recovered, null, null);

        /// <summary>遠征のチェックポイントと転移地点の訪問記録を同じ保存に含める。</summary>
        public static bool TrySaveCurrentSlot(SaveManager saves, SaveDataStore store, string scenePath, string savePointId,
            in CharacterVitals vitals, out Resources recovered, FlagManager visitFlags, string visitKey, byte[] screenshot = null)
            => TrySaveCurrentSlot(saves, store, scenePath, savePointId, vitals.Resources, vitals.Limits,
                out recovered, visitFlags, visitKey, screenshot);

        public static bool TrySaveCurrentSlot(SaveManager saves, SaveDataStore store, string scenePath, string savePointId,
            in CharacterResources current, in CharacterVitalLimits limits, out Resources recovered,
            FlagManager visitFlags, string visitKey, byte[] screenshot = null)
        {
            recovered = default;
            if (!CanUse(saves, store, scenePath, savePointId) || current.currentHp <= 0 || limits.maxHp <= 0
                || limits.maxMp < 0 || !ValidResource(limits.maxStamina) || !ValidResource(current.currentArmor))
            {
                return false;
            }

            var snapshot = new Snapshot
            {
                scenePath = scenePath,
                savePointId = savePointId,
                hp = limits.maxHp,
                mp = limits.maxMp,
                stamina = limits.maxStamina,
                armor = current.currentArmor,
            };
            if (!TryWriteCheckpoint(saves, store, snapshot, visitFlags: visitFlags, visitKey: visitKey, screenshot: screenshot)) { return false; }
            recovered = ToResources(snapshot);
            return true;
        }

        public static bool TryAutosaveCurrentSlot(SaveManager saves, SaveDataStore store, string scenePath,
            string savePointId, CharacterResources resources, byte[] screenshot = null)
            => TrySaveWithoutRecovery(saves, store, scenePath, savePointId, resources, null, screenshot);

        public static bool TrySaveAtCurrentPosition(SaveManager saves, SaveDataStore store, string scenePath,
            string savePointId, CharacterResources resources, string fieldScene, in Pose pose, byte[] screenshot = null)
        {
            FieldLocation location = new()
            {
                scene = fieldScene, x = pose.position.x, y = pose.position.y, z = pose.position.z,
                qx = pose.rotation.x, qy = pose.rotation.y, qz = pose.rotation.z, qw = pose.rotation.w,
            };
            return location.IsValid && TrySaveWithoutRecovery(saves, store, scenePath, savePointId, resources, location, screenshot);
        }

        private static bool TrySaveWithoutRecovery(SaveManager saves, SaveDataStore store, string scenePath,
            string savePointId, CharacterResources resources, FieldLocation field, byte[] screenshot)
        {
            if (!CanUse(saves, store, scenePath, savePointId) || resources.currentHp <= 0
                || !ValidResource(resources.currentMp) || !ValidResource(resources.currentStamina) || !ValidResource(resources.currentArmor))
            {
                return false;
            }

            var snapshot = new Snapshot
            {
                scenePath = scenePath,
                savePointId = savePointId,
                field = field,
                hp = resources.currentHp,
                mp = resources.currentMp,
                stamina = resources.currentStamina,
                armor = resources.currentArmor,
            };
            return TryWriteCheckpoint(saves, store, snapshot, screenshot: screenshot);
        }

        private static bool TryWriteCheckpoint(SaveManager saves, SaveDataStore store, Snapshot snapshot,
            FlagManager visitFlags = null, string visitKey = null, byte[] screenshot = null)
        {
            int slot = saves.ActiveSlotIndex;
            ulong revision = saves.LoadRevision;
            if (!saves.CanWriteCheckpoint(slot)) { return false; }
            SaveSlotData candidate;
            using CurrencyManager.Checkpoint funds = new();
            try { candidate = saves.CaptureSlot(slot, funds: funds); }
            catch (Exception exception)
            {
                Debug.LogError($"[ExpeditionCheckpoint] セーブポイントの保存データを準備できませんでした: {exception.Message}");
                return false;
            }
            if (candidate == null || !IsCurrent(saves, slot, revision)) { return false; }

            if (visitKey != null)
            {
                // チェックポイントと訪問記録を同じディスク書き込みで確定する。
                if (visitFlags == null || !candidate.entries.TryGetValue(visitFlags.SaveId, out object entry)
                    || entry is not FlagSaveData flags) { return false; }
                flags.globalFlags[visitKey] = true;
            }
            candidate.entries[k_SaveId] = snapshot;
            candidate.pendingScreenshot = screenshot;
            if (!saves.TryWriteSlot(slot, candidate, store)) { return false; }
            funds.Commit(candidate.source);
            return true;
        }

        public static bool TryRestoreCurrentSlot(SaveManager saves, SaveDataStore store, string scenePath, string savePointId,
            out Resources restored, Func<Resources, bool> placeKnight = null)
        {
            restored = default;
            if (!CanUse(saves, store, scenePath, savePointId)) { return false; }

            int slot = saves.ActiveSlotIndex;
            ulong revision = saves.LoadRevision;
            SaveSlotData saved = store.ReadFromDisk(slot);
            if (!IsCurrent(saves, slot, revision)) { return false; }
            if (TryRestoreSlot(saves, slot, saved, scenePath, savePointId, out restored, placeKnight)) { return true; }
            ProtectUnrestoredSlot(saves, store, slot);
            return false;
        }

        /// <summary>復元を始められない間も、本体かバックアップが残る起動枠を初回保存で置き換えない。</summary>
        public static bool ProtectUnrestoredSlot(SaveManager saves, SaveDataStore store, int slot)
        {
            if (saves == null || store == null || (uint)slot >= SaveManager.k_MaxSlots) { return false; }
            if (saves.HasSaveData(slot) || !store.HasSlotFiles(slot)) { return false; }
            saves.ProtectUnrestoredSlot(slot, store);
            return true;
        }

        internal static bool TryRestoreSlot(SaveManager saves, int slot, SaveSlotData saved, string scenePath, string savePointId,
            out Resources restored, Func<Resources, bool> placeKnight, Func<bool> commit = null)
        {
            restored = default;
            Snapshot snapshot = ReadCheckpoint(saved);
            if (saves == null || saved?.slotIndex != slot || snapshot == null
                || !string.Equals(snapshot.scenePath, scenePath, StringComparison.Ordinal)
                || !string.Equals(snapshot.savePointId, savePointId, StringComparison.Ordinal)) { return false; }

            Resources resources = ToResources(snapshot);
            if (!saves.TryLoadSlot(slot, saved, placeKnight == null && commit == null ? null
                : () => placeKnight?.Invoke(resources) != false && commit?.Invoke() != false)) { return false; }
            restored = resources;
            return true;
        }

        internal static bool TryReadDestination(SaveSlotData saved, out string scenePath, out string savePointId,
            out string fieldScene)
        {
            Snapshot snapshot = ReadCheckpoint(saved);
            scenePath = snapshot?.scenePath;
            savePointId = snapshot?.savePointId;
            fieldScene = snapshot?.field?.scene;
            return snapshot != null;
        }

        private static bool CanUse(SaveManager saves, SaveDataStore store, string scenePath, string savePointId) =>
            saves != null && store != null && !string.IsNullOrWhiteSpace(scenePath) && !string.IsNullOrWhiteSpace(savePointId);

        private static bool IsCurrent(SaveManager saves, int slot, ulong revision) =>
            saves.ActiveSlotIndex == slot && saves.LoadRevision == revision;

        private static bool ValidResource(float value) => float.IsFinite(value) && value >= 0f;

        private static Resources ToResources(Snapshot snapshot) => new(snapshot.hp, snapshot.mp, snapshot.stamina,
            snapshot.armor, snapshot.field?.scene, snapshot.field?.Pose ?? default);

        private static Snapshot ReadCheckpoint(SaveSlotData saved)
        {
            if (saved?.entries == null || !saved.entries.TryGetValue(k_SaveId, out object entry)) { return null; }
            Snapshot snapshot = ReadSnapshot(entry);
            return snapshot != null && !string.IsNullOrWhiteSpace(snapshot.scenePath) && !string.IsNullOrWhiteSpace(snapshot.savePointId)
                && (snapshot.field == null || snapshot.field.IsValid)
                && snapshot.hp > 0 && ValidResource(snapshot.mp) && ValidResource(snapshot.stamina) && ValidResource(snapshot.armor)
                ? snapshot : null;
        }

        private static Snapshot ReadSnapshot(object entry)
        {
            if (entry is Snapshot direct) { return direct; }
            if (entry is not JObject json) { return null; }
            try { return json.ToObject<Snapshot>(); }
            catch (JsonException) { return null; }
        }
    }
}
