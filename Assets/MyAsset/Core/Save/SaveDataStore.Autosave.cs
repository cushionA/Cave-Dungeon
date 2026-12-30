using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Scripting.LifecycleManagement;

namespace Game.Core
{
    public partial class SaveDataStore
    {
        // Main-thread revision reads never wait for a worker's disk operation.
        // 書き込み中のタスクと同じロックを使い続ける。
        [NoAutoStaticsCleanup]
        private static readonly Dictionary<string, object> s_WriteGates = new(
            Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        private static object GetWriteGate(string path)
        {
            string key = Path.GetFullPath(path);
            lock (s_WriteGates)
            {
                if (!s_WriteGates.TryGetValue(key, out object gate)) { s_WriteGates.Add(key, gate = new object()); }
                return gate;
            }
        }

        private sealed class FrozenEntry
        {
            internal SaveEntryData Wire;
            internal object Restored;
        }

        // A public ISaveable can return a live collection or a property accessor using Unity APIs.
        // Read it only on the owning thread. The worker receives its wire representation.
        internal static object FreezeExtensionEntry(object value)
        {
            if (value == null || value is string || value.GetType().IsPrimitive || value is decimal) { return value; }
            Type type = value.GetType();
            string json = JsonConvert.SerializeObject(value);
            object restored = value is JToken token ? token.DeepClone() : JsonConvert.DeserializeObject(json, type);
            if (restored?.GetType() != type || ReferenceEquals(value, restored))
            {
                throw new JsonSerializationException($"保存値を元の型 '{type.FullName}' の独立したコピーに復元できません。");
            }
            return new FrozenEntry { Wire = new SaveEntryData { typeName = type.FullName, json = json }, Restored = restored };
        }

        internal static void UnwrapExtensionEntries(SaveSlotData candidate)
        {
            List<string> wrapped = null;
            foreach (var entry in candidate.entries)
            {
                if (entry.Value is FrozenEntry) { (wrapped ??= new List<string>()).Add(entry.Key); }
            }
            if (wrapped == null) { return; }
            foreach (string key in wrapped) { candidate.entries[key] = ((FrozenEntry)candidate.entries[key]).Restored; }
        }

        // 実際に読み書きしたファイルを識別する。バックアップ採用時は本体の差し替えも検出する。
        internal sealed class CheckpointSource
        {
            private readonly byte[] _primary;
            private readonly byte[] _backup;
            internal int Slot { get; }
            internal bool FromBackup => _backup != null;

            internal CheckpointSource(int slot, byte[] primary, byte[] backup = null)
            {
                Slot = slot;
                _primary = primary;
                _backup = backup;
            }

            internal bool Matches(CheckpointSource current) => current != null && Slot == current.Slot
                && SameHash(_primary, current._primary) && SameHash(_backup, current._backup);

            internal bool MatchesFiles(byte[] primary, byte[] backup) => SameHash(_primary, primary)
                && (_backup == null || SameHash(_backup, backup));
        }

        private static byte[] ContentHash(byte[] bytes)
        {
            using SHA256 sha = SHA256.Create();
            return sha.ComputeHash(bytes);
        }

        private static CheckpointSource WrittenSource(int slot, string json)
            => new CheckpointSource(slot, ContentHash(Encoding.UTF8.GetBytes(json)));

        internal sealed class StagedAutosave
        {
            internal CheckpointSource Source;
            internal string TempPath;
            internal byte[] PriorMain;
            internal byte[] PriorBackup;
            internal bool RotateBackup;
            internal byte[] Screenshot;
            internal ulong? ScreenshotKey;
        }

        // External imports do not advance the in-process revision. Compare content on the worker
        // so replacements with the old timestamp and length cannot overwrite imported progress.
        private static byte[] ReadFileHash(string path)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sha = SHA256.Create();
                return sha.ComputeHash(stream);
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static bool StillMatches(string path, byte[] prior)
            => SameHash(ReadFileHash(path), prior);

        private static bool SameHash(byte[] current, byte[] prior)
        {
            if (current == null || prior == null) { return current == prior; }
            return current.AsSpan().SequenceEqual(prior);
        }

#if UNITY_EDITOR
        public Action AutosavePreparedForTest { get; set; }
        public Action AutosaveReplacedForTest { get; set; }
#endif

        internal StagedAutosave PrepareAutosave(SaveSlotData candidate, CheckpointSource source)
        {
            Directory.CreateDirectory(_savesDir);
            string path = GetSlotFilePath(candidate.slotIndex);
            var stage = new StagedAutosave
            {
                TempPath = path + "." + Guid.NewGuid().ToString("N") + k_TempExtension,
                PriorMain = ReadFileHash(path),
                PriorBackup = ReadFileHash(GetBackupFilePath(candidate.slotIndex)),
            };
            if (source != null && source.Slot == candidate.slotIndex
                && !source.MatchesFiles(stage.PriorMain, stage.PriorBackup)) { return null; }
            // 読み込み元の指紋が一致すれば本体の再検証は不要。
            stage.RotateBackup = source != null && source.Slot == candidate.slotIndex
                ? !source.FromBackup : ShouldRotateBackup(path, GetBackupFilePath(candidate.slotIndex));
            if (candidate.deferredJson != null)
            {
                foreach (var entry in candidate.deferredJson)
                {
                    candidate.entries[entry.Key] = UnityEngine.JsonUtility.ToJson(entry.Value);
                }
                candidate.deferredJson = null;
            }
            string json = SerializeSlot(candidate);
            stage.Source = WrittenSource(candidate.slotIndex, json);
            stage.ScreenshotKey = ScreenshotKey(json);
            stage.Screenshot = candidate.pendingScreenshot;
            candidate.pendingScreenshot = null;
            try
            {
                File.WriteAllText(stage.TempPath, json);
#if UNITY_EDITOR
                AutosavePreparedForTest?.Invoke();
#endif
            }
            catch { File.Delete(stage.TempPath); throw; }
            return stage;
        }

        internal bool CompleteAutosave(int slot, StagedAutosave stage, ulong expectedRevision, Func<bool> canCommit)
        {
            if (stage == null) { return false; }
            bool replaced = false;
            try
            {
                if (canCommit == null) { return false; }
                string path = GetSlotFilePath(slot);
                lock (GetWriteGate(path))
                {
                    string backup = GetBackupFilePath(slot);
                    if (GetSlotRevision(slot) != expectedRevision || !canCommit()
                        || !StillMatches(path, stage.PriorMain) || !StillMatches(backup, stage.PriorBackup)
                        || !canCommit()) { return false; }
                    ReplacePreparedFile(stage.TempPath, path, stage.RotateBackup ? backup : null);
                    replaced = true;
                    RecordSlotMutation(path);
                    CommitScreenshot(path, stage.RotateBackup, stage.ScreenshotKey, stage.Screenshot);
                }
#if UNITY_EDITOR
                AutosaveReplacedForTest?.Invoke();
#endif
                return true;
            }
            finally { if (!replaced) { File.Delete(stage.TempPath); } }
        }
    }
}
