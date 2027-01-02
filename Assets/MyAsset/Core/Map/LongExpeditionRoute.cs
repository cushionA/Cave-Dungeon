using System;
using System.Globalization;
using Unity.Scripting.LifecycleManagement;

namespace Game.Core
{
    /// <summary>暁鐘遠征の生成と地図で共有する、20 m 格子上の曲がり角と枝道。</summary>
    public readonly struct LongExpeditionRoute
    {
        public const int ChapterLength = 24;
        public const int Step = 20;
        public const int Length = 448;
        public readonly string Title;
        public readonly int A, B, C, D, First, Cache, Second;

        // 区画固有の環状路を本路に接続する位置。
        [Flags]
        private enum Loop { None = 0, First = 1, Second = 2, Both = First | Second }
        private readonly Loop _loop;

        private LongExpeditionRoute(string title, int a, int b, int c, int d, int first, int cache, int second,
            Loop loop = Loop.None)
        {
            Title = title;
            _loop = loop;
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

            // 潮灯諸島。浜の短い迂回から水没した街の環状路、船腹の行き止まりを経て岬へ。
            new("潮灯諸島・漂着浜",     -1,  2, -2,  1, -3,  4,  0, Loop.First),
            new("干潮の砂州",            3, -2,  1, -3,  5, -5,  4, Loop.Second),
            new("割れた救命艇",         -3,  1,  4, -1,  0, -2,  2, Loop.Both),
            new("満ち潮の水門",          2,  4, -3,  2, -2,  1, -5),

            new("海藻の養殖棚",          4,  1, -3, -1,  2,  4,  0, Loop.Second),
            new("浮き樽の渡り",         -3, -1,  3, -2, -5, -4,  5, Loop.First),
            new("刈り取り小屋",          1, -3,  2,  4,  4, -1, -1, Loop.Second),
            new("網干し砦",             -4,  2, -1,  3, -1,  5, -4, Loop.First),

            new("沈都の屋根道",         -2,  3, -2,  4,  1,  0, -5, Loop.Both),
            new("魚市場の水路",          3, -3,  2, -3,  5,  0,  5, Loop.Both),
            new("半鐘の広場",           -4,  0,  4, -2, -1, -3,  1, Loop.Both),
            new("沈んだ市庁舎",          2, -4,  3, -2,  5, -1,  0, Loop.Second),

            new("帆船の墓場",            1,  3, -2, -4, -2,  0,  1),
            new("竜骨の抜け道",         -3, -1,  4,  1,  0, -4,  2),
            new("船長の海図室",          4,  1, -4,  2,  1,  4, -2, Loop.First),
            new("旗艦の甲板",           -3,  2, -1,  4, -5, -1, -4),

            new("白い塩田",             -4,  2,  4, -1, -2, -1,  1, Loop.Both),
            new("風さらしの畦",          2, -4, -1,  3,  5, -2, -4, Loop.Second),
            new("結晶の倉庫",            3,  0, -3,  4,  5,  3,  0, Loop.First),
            new("塩焼き窯",             -2,  4, -2,  1, -5,  1, -5, Loop.First),

            new("岬の大灯台・麓",        2, -1, -4,  3, -1,  2, -2, Loop.First),
            new("油差しの階",           -4,  0,  3, -2, -2, -3,  5, Loop.Second),
            new("割れた集光鏡",          4, -3,  1, -4,  1,  0,  4, Loop.Both),
            new("潮灯の火室",           -3,  3, -3,  2,  0,  0, -5, Loop.First),

            // 星渡り高原。尾根の長い横断と風下の退避路。峠は往復、天文台で二重の環へ。
            new("星渡り高原・雲の牧場",  1, -2,  3, -1,  4, -4,  1, Loop.Second),
            new("迷い羊の柵",           -4,  1, -3,  2, -2,  4,  0, Loop.First),
            new("風見の丘",              3, -1,  4, -2,  5, -4,  1, Loop.Both),
            new("牧笛の関所",           -2,  4, -2, -4, -5,  1,  1, Loop.Second),

            new("空中水路",             -3,  2,  4, -3,  0, -1,  2, Loop.Both),
            new("雨受けの庭",            4, -2,  1, -4,  1,  0,  4, Loop.First),
            new("逆流の樋",             -4,  1, -3,  4, -2,  4, -5, Loop.Second),
            new("雲上の貯水塔",          3, -3,  4, -1,  5,  0,  1, Loop.Second),

            new("風車の尾根",            4, -3,  2, -2,  1, -5,  5, Loop.First),
            new("帆布の干し場",         -2,  3, -4,  1, -5,  0, -1, Loop.Second),
            new("歯車小屋",              2, -4, -1,  4,  5, -2, -4, Loop.Both),
            new("四つ羽の大風車",       -4,  3, -3,  2, -1,  0, -5, Loop.First),

            new("凍った峠",             -1,  4, -2, -4, -4,  1,  1),
            new("吹雪の避難所",          3, -1, -4,  2,  5,  2, -1),
            new("氷柱の渡り",           -3,  4, -2,  3,  0,  1, -5, Loop.Second),
            new("霜の砦",                4,  1, -4,  2,  2, -2, -1),

            new("天文台の外輪",          4, -4,  3, -2,  1, -1,  5, Loop.Both),
            new("日時計の庭",           -4,  3, -2,  4, -1,  0, -5, Loop.Both),
            new("子午線の回廊",          3, -4,  4, -3,  5,  0,  1, Loop.Both),
            new("天球儀の間",           -3,  4, -4,  2, -5,  1, -1, Loop.Both),

            new("星図の頂・登り口",     -2,  3, -1,  4,  1,  0, -4, Loop.First),
            new("流星の観測台",          4, -1,  3, -4,  1, -4,  5, Loop.Second),
            new("北極星の鏡",           -4,  2, -3,  4, -1,  5,  0, Loop.Both),
            new("星渡りの投影台",        3, -4,  4, -3,  5,  0,  1, Loop.Second),
        };

        public static int Count => s_Routes.Length;
        public static LongExpeditionRoute Get(int index) => s_Routes[index - 1];
        public static int Bend(int index) => index % 3 == 0 ? 6 : 5;
        public static bool EitherRelay(int index) => index % 4 == 1 || (index > ChapterLength && index % 4 == 3);
        public int ProvisionBank => (A > 0 ? -1 : 1) * Math.Max(1, Math.Abs(Cache));
        public static bool CaptainChoice(int index) => index % 4 == 3;

        public static string CompletionFlag(int index) => index switch
        {
            24 => "long-expedition.complete",
            48 => "long-expedition.tide.complete",
            72 => "long-expedition.stars.complete",
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };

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
            bool fork = index % 4 == 1;
            road(0, 1, 0, 2, 0);
            road(0, 2, r.A, 2, fork ? 1 : 0);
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

            // 各レバーのすぐ奥に専用の柵。先から戻っても、迂回できる本路は常に残す。
            road(r.First, 4, r.First, 7, 0);
            road(r.Second, 11, r.Second, 15, 0);
            road(r.Second, 15, 0, 15, 0);
            road(0, 15, 0, 16, 0);
            switch (index % 4)
            {
                case 1: // 補給を先に取る外周と、堰を抜けて後半へ出る内周。
                    int bank = r.ProvisionBank;
                    road(0, 2, bank, 2, 2);
                    road(bank, 2, bank, 7, 2);
                    road(bank, 7, r.Cache, 7, 2);
                    Rejoin(r.First, 7, 9, r.B, r.C);
                    break;
                case 2: // 二つの操作場を正面から結ぶ渡り廊下。
                    road(r.First, 7, r.Second, 7, 1);
                    road(r.Second, 7, r.Second, 11, 1);
                    break;
                case 3: // 最初の哨戒を抜け、隊長へ直行するか、後半の操作場で出口を開く。
                    road(r.A, 3, 0, 3, 0);
                    road(0, 3, 0, 15, 0);
                    road(0, 9, r.C, 9, 0);
                    road(0, 11, r.Second, 11, 1);
                    road(r.First, 7, 0, 7, 0);
                    break;
                default: // 守護者の手前で宝箱へ合流し、補給を回収して二つ目へ。
                    road(r.First, 7, r.Cache, 7, 2);
                    Rejoin(r.Cache, 7, 9, r.B, r.C);
                    break;
            }
            if ((r._loop & Loop.First) != 0) { Rejoin(r.First, 4, bend, r.A, r.B); }
            if ((r._loop & Loop.Second) != 0) { Rejoin(r.Second, 11, turn, r.C, r.D); }
            if (r.Cache >= Math.Min(r.B, r.C) && r.Cache <= Math.Max(r.B, r.C))
            {
                road(r.Cache, 7, r.Cache, 9, 0);
            }

            void Rejoin(int x, int row, int endRow, int from, int to)
            {
                road(x, row, x, endRow, 0);
                // 本路に重なる区間には矢印を二重に置かない。
                int join = Math.Clamp(x, Math.Min(from, to), Math.Max(from, to));
                if (x != join) { road(x, endRow, join, endRow, 0); }
            }
        }
    }
}
