using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// SaveSlotDataのディスク永続化を担当する純ロジッククラス。
    /// JSON変換にはNewtonsoft.Jsonを使用。
    /// entries の Dictionary&lt;string, object&gt; を型情報付きで保存・復元する。
    ///
    /// 書き込み (アトミック方式):
    /// 1. 一時ファイル (filePath + ".tmp") へ本体を書き込み。
    /// 2. filePath が既存なら File.Replace(temp, filePath, backup) で置換 + 読める旧ファイルを .bak に退避。
    ///    filePath 不在 (初回 / 復旧後) なら .tmp → filePath を File.Move。.bak は既存があれば手付かずで残す。
    /// これにより電源断や異常終了時でも filePath と backupPath のどちらかは整合した状態で残る。
    /// File.Replace は OS が提供するアトミック置換であり、旧実装の「Step 2 で .bak を delete してから Move」
    /// による .bak 自殺シナリオ (Issue #74) を構造的に排除する。
    ///
    /// 破損対策:
    /// - 旧ファイルが破損している場合は .bak とそのプレビューを更新しない。
    /// - 読み込みでJSONパース失敗 / 必須フィールド欠落を検知した場合は .bak からフォールバック読み込みする。
    /// - .bak も壊れていれば null を返す（呼び出し側が空データとして扱う従来動作）。
    /// </summary>
    public partial class SaveDataStore
    {
        public const int k_CurrentVersion = 1;
        public const string k_BackupExtension = ".bak";
        public const string k_TempExtension = ".tmp";

        // 別スレッドの書き込みと同じパスのリビジョンを共有し続ける。
        [NoAutoStaticsCleanup]
        private static readonly Dictionary<string, ulong> s_SlotRevisions = new Dictionary<string, ulong>(
            Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        private readonly string _basePath;
        private readonly string _savesDir;
        private readonly SaveFileMigrator _migrator;

        /// <summary>
        /// コンストラクタ。basePath配下に saves/ ディレクトリを作成する。
        /// </summary>
        public SaveDataStore(string basePath) : this(basePath, SaveFileMigrator.Default)
        {
        }

        /// <summary>
        /// 版の移行処理を指定するコンストラクタ。書き出す版は migrator.CurrentVersion になる。
        /// </summary>
        public SaveDataStore(string basePath, SaveFileMigrator migrator)
        {
            _basePath = basePath;
            _savesDir = Path.Combine(_basePath, "saves");
            _migrator = migrator ?? throw new ArgumentNullException(nameof(migrator));
        }

        /// <summary>このストアが書き出す版。</summary>
        public int CurrentVersion => _migrator.CurrentVersion;

        /// <summary>SaveSlotDataをJSONファイルとしてディスクに書き出す。
        /// アトミック書き込み: .tmp に本体を書く → File.Replace で filePath を置換 + 読める旧ファイルを .bak に退避。
        /// filePath 不在時 (初回 / 復旧後) は .tmp → filePath を File.Move し、既存 .bak は破壊しない。
        /// 途中で電源断しても filePath または .bak のどちらかは整合した状態で残る。</summary>
        public void WriteToDisk(SaveSlotData slotData) => TryWriteToDisk(slotData);

        /// <summary>セーブファイルのアトミック書き込みが完了した場合に true を返す。</summary>
        public bool TryWriteToDisk(SaveSlotData slotData) => TryWriteToDisk(slotData, null);

        internal bool TryWriteToDisk(SaveSlotData slotData, Func<bool> canReplace)
        {
            if (slotData == null)
            {
                return false;
            }

            string fileJson;
            CheckpointSource source;
            try
            {
                fileJson = SerializeSlot(slotData);
                source = WrittenSource(slotData.slotIndex, fileJson);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveDataStore] セーブデータのシリアライズに失敗しました (slot={slotData.slotIndex}): {ex.Message}");
                return false;
            }

            string filePath = GetSlotFilePath(slotData.slotIndex);
            string backupPath = GetBackupFilePath(slotData.slotIndex);
            string tempPath = GetTempFilePath(slotData.slotIndex);

            lock (GetWriteGate(filePath))
            {
                try
                {
                    Directory.CreateDirectory(_savesDir);
                    File.WriteAllText(tempPath, fileJson);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[SaveDataStore] 一時ファイル書き込みに失敗しました (slot={slotData.slotIndex}, path='{tempPath}'): {ex.Message}");
                    return false;
                }
                bool rotateBackup;
                try
                {
                    rotateBackup = ShouldRotateBackup(filePath, backupPath);
                    // 再挑戦候補のシリアライズ中に保存・取込があれば、元ファイルを上書きしない。
                    if (canReplace != null && !canReplace())
                    {
                        TryDeleteTemp(tempPath);
                        return false;
                    }
                    ReplacePreparedFile(tempPath, filePath, rotateBackup ? backupPath : null);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[SaveDataStore] アトミック置換に失敗しました (slot={slotData.slotIndex}, temp='{tempPath}', dest='{filePath}'): {ex.Message}");
                    TryDeleteTemp(tempPath);
                    return false;
                }
                RecordSlotMutation(filePath);
                slotData.source = source;
                CommitScreenshot(filePath, rotateBackup, ScreenshotKey(fileJson), slotData.pendingScreenshot);
                slotData.pendingScreenshot = null;
                return true;
            }
        }

        // 一覧が破損本体から .bak に退避する場合は、書き込みでも同じ世代（画像を含む）を残す。
        // 移行試験等で明示的に新しい版を置き換える場合は、従来どおりその版を退避する。
        private bool ShouldRotateBackup(string path, string backup)
            => File.Exists(path) && (!File.Exists(backup)
                || TryReadSummaryFile(path, default, out _, out bool newer, out _) || newer);

        private static void ReplacePreparedFile(string tempPath, string filePath, string backupPath)
        {
            if (File.Exists(filePath)) { File.Replace(tempPath, filePath, backupPath); }
            else { File.Move(tempPath, filePath); }
        }

        private string SerializeSlot(SaveSlotData slotData)
        {
            SaveFileData fileData = new SaveFileData
            {
                version = _migrator.CurrentVersion,
                slotIndex = slotData.slotIndex,
                timestamp = slotData.timestamp,
                entries = new Dictionary<string, SaveEntryData>()
            };

            foreach (KeyValuePair<string, object> kvp in slotData.entries)
            {
                fileData.entries[kvp.Key] = kvp.Value is FrozenEntry frozen ? frozen.Wire : new SaveEntryData
                {
                    json = JsonConvert.SerializeObject(kvp.Value),
                    typeName = kvp.Value != null ? kvp.Value.GetType().FullName : "null"
                };
            }

            return AttachExpeditionSummary(slotData, JsonConvert.SerializeObject(fileData, Formatting.Indented));
        }

        /// <summary>書き込み失敗後の .tmp 残骸を best-effort で削除する。</summary>
        private static void TryDeleteTemp(string tempPath)
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveDataStore] 一時ファイルの削除にも失敗しました (path='{tempPath}'): {ex.Message}");
            }
        }

        /// <summary>ディスクからJSONファイルを読み込みSaveSlotDataに復元する。
        /// メインファイルのパース/検証に失敗したら .bak からフォールバック読み込みする。
        /// 両方とも失敗した場合は null を返す。</summary>
        public SaveSlotData ReadFromDisk(int slotIndex) => ReadFromDisk(slotIndex, forLaunch: false, out _);

        internal SaveSlotData ReadForLaunch(int slotIndex, out string sourceText)
            => ReadFromDisk(slotIndex, forLaunch: true, out sourceText);

        private SaveSlotData ReadFromDisk(int slotIndex, bool forLaunch, out string sourceText)
        {
            sourceText = null;
            string filePath = GetSlotFilePath(slotIndex);
            string backupPath = GetBackupFilePath(slotIndex);
            byte[] primary = null;

            // まずメインファイルから読み込みを試みる
            if (File.Exists(filePath))
            {
                SaveSlotData mainData = TryReadSlotFile(filePath, forLaunch, out string mainError,
                    out sourceText, out bool mainIsNewer, out primary);
                if (mainData != null)
                {
                    mainData.source = new CheckpointSource(slotIndex, primary);
                    return mainData;
                }

                if (!forLaunch) { Debug.LogError($"[SaveDataStore] セーブデータの読み込みに失敗しました (slot={slotIndex}, path='{filePath}'): {mainError}"); }

                // 新しい版の本体があるときは、古い版の .bak で再開させない。再開後の保存で新しい版の内容が .bak からも消えるため。
                if (mainIsNewer)
                {
                    return null;
                }
            }
            else if (!File.Exists(backupPath))
            {
                // メインも .bak もなければ「セーブ未存在」なので null (エラーではない)
                return null;
            }

            // メインが壊れている/存在しないので .bak からフォールバック
            if (File.Exists(backupPath))
            {
                SaveSlotData backupData = TryReadSlotFile(backupPath, forLaunch, out string backupError,
                    out sourceText, out _, out byte[] backup);
                if (backupData != null)
                {
                    backupData.source = new CheckpointSource(slotIndex, primary, backup);
                    if (!forLaunch) { Debug.LogError($"[SaveDataStore] .bak からフォールバック復元しました (slot={slotIndex}, path='{backupPath}')"); }
                    return backupData;
                }

                if (!forLaunch) { Debug.LogError($"[SaveDataStore] .bak も読み込みに失敗しました (slot={slotIndex}, path='{backupPath}'): {backupError}"); }
            }

            return null;
        }

        /// <summary>スロットファイルを削除する。.bak も同時に削除する。</summary>
        public void DeleteSlot(int slotIndex)
        {
            string filePath = GetSlotFilePath(slotIndex);
            lock (GetWriteGate(filePath))
            {
                RecordSlotMutation(filePath);
                if (File.Exists(filePath)) { File.Delete(filePath); }
                string backupPath = GetBackupFilePath(slotIndex);
                if (File.Exists(backupPath)) { File.Delete(backupPath); }
                DeleteScreenshot(filePath);
                DeleteScreenshot(backupPath);
            }
        }

        /// <summary>スロットファイルが存在するか。</summary>
        public bool HasSlotFile(int slotIndex)
        {
            return File.Exists(GetSlotFilePath(slotIndex));
        }

        internal bool HasSlotFiles(int slotIndex) => HasSlotFile(slotIndex) || File.Exists(GetBackupFilePath(slotIndex));

        internal ulong GetSlotRevision(int slotIndex)
        {
            string filePath = Path.GetFullPath(GetSlotFilePath(slotIndex));
            lock (s_SlotRevisions)
            {
                return s_SlotRevisions.TryGetValue(filePath, out ulong revision) ? revision : 0;
            }
        }

        private static void RecordSlotMutation(string filePath)
        {
            filePath = Path.GetFullPath(filePath);
            lock (s_SlotRevisions)
            {
                s_SlotRevisions.TryGetValue(filePath, out ulong revision);
                s_SlotRevisions[filePath] = revision + 1;
            }
        }

        /// <summary>
        /// 指定パスのJSONファイルを読み込んで SaveSlotData に復元する。
        /// 成功時は SaveSlotData、失敗時は null を返し errorMessage にエラー内容を格納する。
        /// </summary>
        private SaveSlotData TryReadSlotFile(string filePath, bool forLaunch, out string errorMessage, out string sourceText,
            out bool isNewerVersion, out byte[] hash)
        {
            errorMessage = null;
            sourceText = null;
            isNewerVersion = false;
            hash = null;

            string fileJson;
            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                hash = ContentHash(bytes);
                using StreamReader reader = new StreamReader(new MemoryStream(bytes));
                fileJson = reader.ReadToEnd();
            }
            catch (Exception ex)
            {
                errorMessage = $"ファイル読み込み例外: {ex.Message}";
                return null;
            }

            SaveSlotData slot = DeserializeSlotText(fileJson, out errorMessage, out isNewerVersion);
            if (forLaunch) { RecordFullSummary(filePath, fileJson, slot, isNewerVersion); }
            if (slot != null) { sourceText = fileJson; }
            return slot;
        }

        // 将来版では entries の型が変わり得る。現行の辞書へ変換する前にルートの版を調べる。
        private static int DeclaredVersion(string fileJson)
        {
            using JsonTextReader reader = new JsonTextReader(new StringReader(fileJson));
            while (reader.Read())
            {
                if (reader.Depth != 1 || reader.TokenType != JsonToken.PropertyName) { continue; }
                if (string.Equals(reader.Value as string, "version", StringComparison.OrdinalIgnoreCase))
                {
                    return SaveFileMigrator.NormalizeVersion(reader.ReadAsInt32() ?? 0);
                }
                reader.Skip();
            }
            return SaveFileMigrator.NormalizeVersion(0);
        }

        /// <param name="isNewerVersion">ゲームより新しい版のため読まなかった場合に true。</param>
        private SaveSlotData DeserializeSlotText(string fileJson, out string errorMessage, out bool isNewerVersion)
        {
            errorMessage = null;
            isNewerVersion = false;
            if (string.IsNullOrWhiteSpace(fileJson))
            {
                errorMessage = "ファイルが空です";
                return null;
            }

            SaveFileData fileData;
            try
            {
                int declared = DeclaredVersion(fileJson);
                if (declared > _migrator.CurrentVersion)
                {
                    isNewerVersion = true;
                    errorMessage = $"このゲームより新しい版のセーブです (版 {declared}、対応 {_migrator.CurrentVersion} まで)";
                    return null;
                }
                fileData = JsonConvert.DeserializeObject<SaveFileData>(fileJson);
            }
            catch (Exception ex)
            {
                errorMessage = $"JSONパース例外: {ex.Message}";
                return null;
            }

            if (fileData == null)
            {
                errorMessage = "JSONパース結果がnull";
                return null;
            }

            // 現在の版はそのまま使う。旧版は JSON のまま変換してから使い、新しい版は変換せずに失敗とする。
            int fileVersion = SaveFileMigrator.NormalizeVersion(fileData.version);
            if (fileVersion > _migrator.CurrentVersion)
            {
                isNewerVersion = true;
                errorMessage = $"このゲームより新しい版のセーブです (版 {fileVersion}、対応 {_migrator.CurrentVersion} まで)";
                return null;
            }

            if (fileVersion != _migrator.CurrentVersion)
            {
                fileData = UpgradeFileData(fileJson, fileData.version, out errorMessage);
                if (fileData == null)
                {
                    return null;
                }
            }

            // 必須フィールド検証 (entriesがnullなら壊れていると判断)
            if (fileData.entries == null)
            {
                errorMessage = "必須フィールド 'entries' がnull";
                return null;
            }

            SaveSlotData slotData = new SaveSlotData(fileData.slotIndex);
            slotData.timestamp = fileData.timestamp;

            foreach (KeyValuePair<string, SaveEntryData> kvp in fileData.entries)
            {
                SaveEntryData entryData = kvp.Value;
                if (entryData == null)
                {
                    errorMessage = $"エントリー'{kvp.Key}'自体がnull";
                    return null;
                }

                if (entryData.typeName == "null")
                {
                    slotData.entries[kvp.Key] = null;
                    continue;
                }

                Type type = ResolveType(entryData.typeName);
                if (type != null)
                {
                    try
                    {
                        object value = JsonConvert.DeserializeObject(entryData.json, type);
                        slotData.entries[kvp.Key] = value;
                    }
                    catch (Exception ex)
                    {
                        errorMessage = $"エントリー'{kvp.Key}'のデシリアライズに失敗: {ex.Message}";
                        return null;
                    }
                }
                else
                {
                    // 型が見つからない場合はJToken(JObject/JArray/JValue)のまま保持
                    try
                    {
                        slotData.entries[kvp.Key] = JsonConvert.DeserializeObject(entryData.json);
                    }
                    catch (Exception ex)
                    {
                        errorMessage = $"エントリー'{kvp.Key}'のJToken変換に失敗: {ex.Message}";
                        return null;
                    }
                }
            }

            return slotData;
        }

        private SaveFileData UpgradeFileData(string fileJson, int fileVersion, out string errorMessage)
        {
            JObject file;
            try
            {
                // 日付らしい文字列を DateTime に変えず、書かれたとおりに移行処理へ渡す。
                using (JsonTextReader reader = new JsonTextReader(new StringReader(fileJson)))
                {
                    reader.DateParseHandling = DateParseHandling.None;
                    file = JObject.Load(reader);
                }
            }
            catch (Exception ex)
            {
                errorMessage = $"JSONパース例外: {ex.Message}";
                return null;
            }

            if (!_migrator.TryUpgrade(file, fileVersion, out errorMessage))
            {
                return null;
            }

            SaveFileData upgraded;
            try
            {
                upgraded = file.ToObject<SaveFileData>();
            }
            catch (Exception ex)
            {
                errorMessage = $"移行後のデータを読み取れません: {ex.Message}";
                return null;
            }

            if (upgraded == null || upgraded.entries == null)
            {
                errorMessage = "移行後の必須フィールド 'entries' がnull";
                return null;
            }

            return upgraded;
        }

        /// <summary>
        /// 許可リスト制で typeName を Type に解決する。<see cref="SaveTypeRegistry"/> に委譲する。
        ///
        /// なぜ許可リスト制か:
        /// 旧実装は全アセンブリから任意型を Assembly.GetType で検索していたため、save ファイルを
        /// 偽造されれば任意型のインスタンス化経路ができた (Newtonsoft.Json TypeNameHandling.All 相当)。
        /// SaveTypeRegistry は ISaveable 実装型 + primitive/BCL 型のみ許可することで危険型の
        /// インスタンス化を遮断する。未許可型は null を返し、呼び出し側で JToken フォールバックに乗せる。
        /// </summary>
        private static Type ResolveType(string typeName)
        {
            if (SaveTypeRegistry.TryResolve(typeName, out Type type))
            {
                return type;
            }
            return null;
        }

        private string GetSlotFilePath(int slotIndex)
        {
            return Path.Combine(_savesDir, $"slot_{slotIndex}.json");
        }

        private string GetBackupFilePath(int slotIndex)
        {
            return GetSlotFilePath(slotIndex) + k_BackupExtension;
        }

        private string GetTempFilePath(int slotIndex)
        {
            return GetSlotFilePath(slotIndex) + k_TempExtension;
        }

        // ===== 内部データ構造 =====

        [Serializable]
        private class SaveFileData
        {
            public int version;
            public int slotIndex;
            public string timestamp;
            public Dictionary<string, SaveEntryData> entries { get; set; }
        }

        [Serializable]
        private class SaveEntryData
        {
            public string typeName;
            public string json;
        }
    }
}
