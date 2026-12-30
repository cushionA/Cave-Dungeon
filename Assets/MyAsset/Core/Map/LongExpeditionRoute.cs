using System;
using System.Globalization;
using Unity.Scripting.LifecycleManagement;

namespace Game.Core
{
    /// <summary>暁鐘遠征の生成と地図で共有する、20 m 格子上の曲がり角と枝道。</summary>
    public readonly struct LongExpeditionRoute
    {
        public const int Step = 20;
        public const int Length = 448;
        public readonly string Title;
        public readonly int A, B, C, D, First, Cache, Second;

        private LongExpeditionRoute(string title, int a, int b, int c, int d, int first, int cache, int second)
        {
            Title = title;
            A = a; B = b; C = c; D = d;
            First = first; Cache = cache; Second = second;
        }

        [NoAutoStaticsCleanup]
        private static readonly LongExpeditionRoute[] s_Routes =
        {
            new("燐光の水路・取水堰",     1, -1,  2,  1,  3, -3,  0),
            new("泥の船着場",           -2,  1,  3, -1, -4, -1,  5),
            new("無人の渡し",            2,  4, -1, -3, -1,  2,  2),
            new("大水車の砦",           -3,  0, -2,  2, -5,  3, -4),
            new("灰炉鉱山・風穴",       -1, -4,  1,  3,  2, -2, -2),
            new("鉱車の待避線",          3,  1, -3, -2,  5,  4, -5),
            new("鋳鐘工房",             -2,  2, -1,  3,  1,  5, -4),
            new("鎖吊りの炉心",          4,  2, -2,  1,  1,  4, -5),
            new("水晶庭園・天窓",        0,  3,  1, -2, -3,  5, -2),
            new("塩の苗床",             -4, -1,  2,  4, -1, -4, -1),
            new("屈折回廊",              2, -2,  2, -1,  5, -5,  4),
            new("双音の結晶宮",         -3,  1, -2,  2, -5,  3,  1),
            new("風葬回廊・風読み台",    1, -3, -1,  2,  4, -5,  2),
            new("旗手の広場",            3,  0, -4, -1,  5,  3, -1),
            new("空棺の列柱",           -1,  3, -2, -4, -4,  1,  1),
            new("鳴動する風琴",         -4,  0,  4,  1, -1, -3,  1),
            new("沈黙書庫・目録室",      2,  0, -2,  3,  5,  3, -5),
            new("封蝋庫",               -3, -1,  4,  2,  0, -3,  1),
            new("透かしの書見台",        1,  4,  0, -4, -2,  1,  3),
            new("禁書の大扉",            4, -1, -3,  1,  1,  2, -5),
            new("暁鐘の聖堂・夜明け前", -2,  0,  3, -1, -5, -3,  5),
            new("鐘守の宿舎",            3, -1,  2, -2,  5, -4, -1),
            new("振り子の塔",           -4,  1, -1,  3, -1,  4, -4),
            new("暁鐘の祭壇",            2, -3,  3, -2,  5,  0,  0),
        };

        public static int Count => s_Routes.Length;
        public static LongExpeditionRoute Get(int index) => s_Routes[index - 1];
        public static int Bend(int index) => index % 3 == 0 ? 6 : 5;
        public static string AreaId(int index) => $"reach-{index:00}";

        public static bool TryGetIndex(string areaId, out int index)
        {
            index = 0;
            return areaId != null && areaId.Length == 8 && areaId.StartsWith("reach-", StringComparison.Ordinal)
                && int.TryParse(areaId.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out index)
                && index >= 1 && index <= Count;
        }

        /// <summary>始点・終点の列と行、矢印の種類（本路、仕掛け、宝箱）を渡す。</summary>
        public static void ForEachRoad(int index, Action<int, int, int, int, int> road)
        {
            LongExpeditionRoute r = Get(index);
            int bend = Bend(index);
            int turn = index % 3 == 1 ? 12 : 13;
            road(0, 1, 0, 2, 0);
            road(0, 2, r.A, 2, 0);
            road(r.A, 2, r.A, bend, 0);
            road(r.A, bend, r.B, bend, 0);
            road(r.B, bend, r.B, 9, 0);
            road(r.B, 9, r.C, 9, 0);
            road(r.C, 9, r.C, turn, 0);
            road(r.C, turn, r.D, turn, 0);
            road(r.D, turn, r.D, 16, 0);
            road(r.D, 16, 0, 16, 0);
            road(0, 16, 0, 18, 0);
            road(r.A, 4, r.First, 4, 1);
            road(r.B, 7, r.Cache, 7, 2);
            road(r.C, 11, r.Second, 11, 1);
            // 吹き抜けのある区画では、宝箱の脇からも次の曲がり角へ抜けられる。
            if (r.Cache >= Math.Min(r.B, r.C) && r.Cache <= Math.Max(r.B, r.C))
            {
                road(r.Cache, 7, r.Cache, 9, 0);
            }
        }
    }
}
