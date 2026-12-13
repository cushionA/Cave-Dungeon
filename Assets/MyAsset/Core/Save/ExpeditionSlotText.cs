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
        /// 最終位置の名前は保存地点の ID から <paramref name="locationOf"/> で引く。見つからなければ出さない。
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
                    if (!string.IsNullOrWhiteSpace(location)) { text += "　" + location; }
                    return text;
                case ExpeditionSlotStatus.Empty:
                    return $"{index + 1}　 空きスロット";
                default:
                    return $"{index + 1}　 再開できないセーブ";
            }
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
