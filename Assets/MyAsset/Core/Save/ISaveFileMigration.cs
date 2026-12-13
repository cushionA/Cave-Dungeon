using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>
    /// セーブファイルを版 <see cref="FromVersion"/> から次の版へ変換する1段分の移行処理。
    /// 型に変換する前の JSON（ファイル全体）を書き換える。版番号の更新は <see cref="SaveFileMigrator"/> が行う。
    /// 変換できないデータでは例外を投げる。読み込みは失敗扱いになり、.bak が試される。
    /// </summary>
    public interface ISaveFileMigration
    {
        /// <summary>変換元の版。変換後は FromVersion + 1 になる。</summary>
        int FromVersion { get; }

        /// <summary>ファイル全体（version・slotIndex・timestamp・entries を持つオブジェクト）を書き換える。</summary>
        void Migrate(JObject file);
    }
}
