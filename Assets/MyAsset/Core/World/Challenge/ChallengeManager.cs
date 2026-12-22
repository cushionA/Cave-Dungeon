using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Game.Core
{
    /// <summary>
    /// チャレンジモードのアンロック状態を管理する純ロジッククラス。
    /// ISaveableを実装し、セーブ/ロードに対応する。
    /// 項目のないスロットを読み込んだときは、前のスロットの解放状態を残さず未解放に戻す。
    /// </summary>
    public class ChallengeManager : ISaveableWithMissingEntry
    {
        // Fields

        private readonly HashSet<string> _unlockedChallengeIds = new HashSet<string>();

        // Properties

        public string SaveId => "ChallengeManager";

        // Public Methods

        /// <summary>
        /// アンロック済みチャレンジIDの配列を返す。
        /// </summary>
        public string[] GetUnlockedChallengeIds()
        {
            string[] result = new string[_unlockedChallengeIds.Count];
            _unlockedChallengeIds.CopyTo(result);
            return result;
        }

        /// <summary>
        /// 指定チャレンジをアンロックする。重複呼び出しは無視される。
        /// </summary>
        public void UnlockChallenge(string challengeId)
        {
            if (string.IsNullOrEmpty(challengeId))
            {
                return;
            }

            _unlockedChallengeIds.Add(challengeId);
        }

        /// <summary>
        /// 指定チャレンジがアンロック済みかを返す。
        /// </summary>
        public bool IsUnlocked(string challengeId)
        {
            if (string.IsNullOrEmpty(challengeId))
            {
                return false;
            }

            return _unlockedChallengeIds.Contains(challengeId);
        }

        /// <summary>
        /// アンロック状態をシリアライズする。
        /// </summary>
        public object Serialize()
        {
            List<string> list = new List<string>(_unlockedChallengeIds);
            return list;
        }

        /// <summary>
        /// シリアライズされたデータからアンロック状態を復元する。
        /// </summary>
        public void Deserialize(object data)
        {
            // 許可リストで型名を解決できない旧保存も、ここで解放 ID の配列として読む。
            if (data is JArray json) { data = json.ToObject<List<string>>(); }
            _unlockedChallengeIds.Clear();

            if (data is List<string> list)
            {
                foreach (string id in list)
                {
                    UnlockChallenge(id);
                }
            }
        }

        void ISaveableWithMissingEntry.RestoreMissingEntry() => _unlockedChallengeIds.Clear();
    }
}
