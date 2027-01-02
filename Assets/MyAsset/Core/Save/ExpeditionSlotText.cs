using System;
using System.Globalization;

namespace Game.Core
{
    /// <summary>タイトルのスロット一覧に出す1行の文字列を組み立てる。</summary>
    public static class ExpeditionSlotText
    {
        private const long k_SecondsPerMinute = 60;
        private const long k_SecondsPerHour = 3600;

        /// <summary>
        /// 保存済みのスロットは番号・周回・保存日時に、プレイ時間と最終位置の名前を分かる範囲で添える。
        /// 現在地保存の区画名を優先し、拠点の名前は保存地点の ID から <paramref name="locationOf"/> で引く。
        /// </summary>
        public static string Format(int index, in ExpeditionSlotSummary saved, Func<string, string> locationOf)
        {
            switch (saved.Status)
            {
                case ExpeditionSlotStatus.Ready:
                    string text = $"{index + 1}　 第{saved.CycleNumber}周　{saved.Timestamp}";
                    string playTime = FormatPlayTime(saved.PlayTimeSeconds);
                    if (playTime != null) { text += "　" + playTime; }
                    string location = string.IsNullOrEmpty(saved.SavePointId) || locationOf == null
                        ? null : locationOf(saved.SavePointId);
                    if (saved.FieldScene != null) { location = FieldLocation(saved.FieldScene, location); }
                    if (!string.IsNullOrWhiteSpace(location)) { text += "　" + location; }
                    return text;
                case ExpeditionSlotStatus.Empty:
                    return $"{index + 1}　 空きスロット";
                default:
                    return $"{index + 1}　 再開できないセーブ";
            }
        }

        private static string FieldLocation(string scene, string camp)
        {
            const string prefix = "Assets/Scenes/LongExpedition/Reach";
            const string suffix = ".unity";
            if (scene.Length == prefix.Length + 2 + suffix.Length && scene.StartsWith(prefix, StringComparison.Ordinal)
                && scene.EndsWith(suffix, StringComparison.Ordinal)
                && LongExpeditionRoute.TryGetIndex("reach-" + scene.Substring(prefix.Length, 2), out int reach))
            {
                return $"第{reach}区画　{LongExpeditionRoute.Get(reach).Title}";
            }

            const string entrance = "の入口";
            if (camp?.EndsWith(entrance, StringComparison.Ordinal) == true)
            {
                camp = camp.Substring(0, camp.Length - entrance.Length);
            }
            return string.IsNullOrWhiteSpace(camp) ? "探索中" : $"{camp}（探索中）";
        }

        /// <summary>プレイ時間を「時間:分」で表す。記録のないセーブ（負の値）は null。</summary>
        public static string FormatPlayTime(long seconds)
        {
            if (seconds < 0) { return null; }
            long hours = seconds / k_SecondsPerHour;
            long minutes = seconds % k_SecondsPerHour / k_SecondsPerMinute;
            return hours.ToString(CultureInfo.InvariantCulture) + ":" + minutes.ToString("00", CultureInfo.InvariantCulture);
        }
    }
}
