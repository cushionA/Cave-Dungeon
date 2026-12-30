using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Unity.Scripting.LifecycleManagement;

namespace Game.Core
{
    /// <summary>
    /// 旧版のセーブファイルを現在の版まで1段ずつ変換する。
    /// 今のゲームより新しい版のファイルは変換せず、読み込み失敗として扱う
    /// （古いゲームで開いて上書きすると、新しい版で増えた内容が失われるため）。
    /// SaveDataStore は、本体が新しい版なら古い版の .bak にも切り替えない。
    /// 読み込めないスロットはタイトルで空きにも再開可能にもならないため、タイトルからは上書きされない。
    /// SaveManager で直接そのスロットへ保存する経路は防がない。
    /// 変換結果はメモリ上にだけ反映し、次に保存したときに現在の版で書き戻される。
    /// </summary>
    public sealed class SaveFileMigrator
    {
        /// <summary>版の欄がない（0 以下の）ファイルを読むときの版。版の欄は版 1 から書いている。</summary>
        public const int k_FirstVersion = 1;

        private const string k_VersionField = "version";

        private readonly Dictionary<int, ISaveFileMigration> _steps = new Dictionary<int, ISaveFileMigration>();

        /// <summary>ゲームが現在書き出す版と、そこまでの移行処理。</summary>
        /// <exception cref="ArgumentException">版 1〜(currentVersion-1) の各段が、ちょうど1つずつ揃っていない場合。</exception>
        public SaveFileMigrator(int currentVersion, IReadOnlyList<ISaveFileMigration> migrations)
        {
            if (currentVersion < k_FirstVersion)
            {
                throw new ArgumentOutOfRangeException(nameof(currentVersion), currentVersion, "版は1以上にする");
            }

            CurrentVersion = currentVersion;
            int count = migrations != null ? migrations.Count : 0;
            for (int i = 0; i < count; i++)
            {
                ISaveFileMigration step = migrations[i];
                if (step == null)
                {
                    throw new ArgumentException("移行処理に null が含まれている", nameof(migrations));
                }

                int from = step.FromVersion;
                if (from < k_FirstVersion || from >= currentVersion)
                {
                    throw new ArgumentException($"移行処理の変換元の版 {from} が範囲外（1〜{currentVersion - 1}）", nameof(migrations));
                }

                if (_steps.ContainsKey(from))
                {
                    throw new ArgumentException($"版 {from} からの移行処理が重複している", nameof(migrations));
                }

                _steps.Add(from, step);
            }

            for (int version = k_FirstVersion; version < currentVersion; version++)
            {
                if (!_steps.ContainsKey(version))
                {
                    throw new ArgumentException($"版 {version} からの移行処理がない", nameof(migrations));
                }
            }
        }

        /// <summary>ゲームが書き出す版。</summary>
        public int CurrentVersion { get; }

        /// <summary>ゲーム本体が使う移行処理。版を上げるときは、ここに前の版からの移行処理を足す。</summary>
        [NoAutoStaticsCleanup]
        public static SaveFileMigrator Default { get; } = new SaveFileMigrator(
            SaveDataStore.k_CurrentVersion, Array.Empty<ISaveFileMigration>());

        /// <summary>ファイルに書かれた版を読み込み時の版に正規化する（欄がなければ版 1）。</summary>
        public static int NormalizeVersion(int fileVersion) => fileVersion < k_FirstVersion ? k_FirstVersion : fileVersion;

        /// <summary>
        /// 版 fileVersion で書かれた file を現在の版まで変換する。成功すると file の version は <see cref="CurrentVersion"/> になる。
        /// 新しい版のファイル、または移行処理が例外を投げた場合は false を返し、error に理由を入れる。
        /// </summary>
        public bool TryUpgrade(JObject file, int fileVersion, out string error)
        {
            error = null;
            if (file == null)
            {
                error = "セーブファイルが空です";
                return false;
            }

            int version = NormalizeVersion(fileVersion);
            if (version > CurrentVersion)
            {
                error = $"このゲームより新しい版のセーブです (版 {version}、対応 {CurrentVersion} まで)";
                return false;
            }

            for (; version < CurrentVersion; version++)
            {
                try
                {
                    _steps[version].Migrate(file);
                }
                catch (Exception ex)
                {
                    error = $"版 {version} から {version + 1} への移行に失敗: {ex.Message}";
                    return false;
                }

                file[k_VersionField] = version + 1;
            }

            file[k_VersionField] = CurrentVersion;
            return true;
        }
    }
}
