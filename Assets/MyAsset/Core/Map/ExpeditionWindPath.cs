using UnityEngine;

namespace Game.Core
{
    /// <summary>暁鐘遠征の風の道。始点から進行方向の右へ弧を描く。座標はワールド XZ、単位は m。</summary>
    public readonly struct ExpeditionWindPath
    {
        public const float HalfWidth = 3.5f;
        public const float CoreWidth = 1.15f;
        public const float FadeLength = 4f;
        public readonly Vector2 Start, Direction;
        public readonly float Length, Bend, RadiansPerMetre;

        private ExpeditionWindPath(Vector2 start, Vector2 direction, float length, float bend)
        {
            Start = start;
            Direction = direction;
            Length = length;
            Bend = bend;
            RadiansPerMetre = Mathf.PI * Mathf.Max(1, Mathf.RoundToInt(length / 42f)) / length;
        }

        public float Offset(float distance) => Bend * Mathf.Sin(distance * RadiansPerMetre);

        public float Strength(Vector2 position, Vector2 heading)
        {
            Vector2 delta = position - Start;
            float along = Vector2.Dot(delta, Direction);
            float end = Mathf.Min(along, Length - along);
            if (end <= 0f) { return 0f; }
            float forward = Vector2.Dot(heading, Direction);
            if (forward <= .5f) { return 0f; }

            float across = delta.x * Direction.y - delta.y * Direction.x;
            float distance = Mathf.Abs(across - Offset(along));
            float width = Mathf.InverseLerp(HalfWidth, CoreWidth, distance);
            return width * Mathf.Clamp01(end / FadeLength) * Mathf.InverseLerp(.5f, .85f, forward);
        }

        // 床の描画と移動判定で同じ4本を使う。短い横道では曲がり角の減速を優先し、風を置かない。
        public static ExpeditionWindPath[] ForReach(int index)
        {
            LongExpeditionRoute route = LongExpeditionRoute.Get(index);
            int origin = (index - 1) * LongExpeditionRoute.Length;
            int step = LongExpeditionRoute.Step;
            int first = route.First * step, second = route.Second * step;
            int bank = route.ProvisionBank * step;
            int entrance = route.A * step;
            float bend = 2.5f + .35f * ((index - 1) / LongExpeditionRoute.ChapterLength);

            ExpeditionWindPath North(int x, int from, int to, float curve) =>
                new(new Vector2(x, origin + from), Vector2.up, to - from, curve);

            ExpeditionWindPath Across(int z, int from, int to, float curve)
            {
                int span = Mathf.Abs(to - from);
                if (span < 40) { return default; }
                float sign = Mathf.Sign(to - from);
                return new ExpeditionWindPath(new Vector2(from + 7 * sign, origin + z),
                    Vector2.right * sign, span - 14, curve);
            }

            ExpeditionWindPath home = Mathf.Abs(second) >= 40
                ? Across(300, second, 0, -Mathf.Sign(second) * bend)
                : North(0, 302, 338, bend);
            ExpeditionWindPath approach = Mathf.Abs(entrance) >= 40
                ? Across(40, 0, entrance, bend)
                : Across(80, entrance, first, bend);

            switch (index % 4)
            {
                case 1: // 取水堰。補給路と水門を越えた合流路の双方に置く。
                    ExpeditionWindPath entry = index switch
                    {
                        9 => North(0, 48, 112, bend), // 天窓の直下は入口から北へ一直線。
                        13 => Across(100, entrance, route.B * step, -bend), // 風読み台から西へ。
                        29 or 57 => approach, // 養殖棚と風車の尾根は東の長い張り出しへ。
                        _ => Across(40, 0, bank, bend)
                    };
                    // 外周と第一レバーが同じ列では、柵を越す前に操作のための余白を残す。
                    return new[] { entry, North(bank, 48, bank == first ? 72 : 132, -bend),
                        North(first, 124, 174, bend), home };
                case 2: // 渡り廊下を渡り切ると、遮蔽の反対側を左右に抜けて第二レバーへ。
                    return new[] { approach, Across(140, first, second, -bend),
                        North(second, 148, 212, bend), home };
                case 3: // 中央路。補給や遮蔽に逸れられるよう交差点で切り、堤に重ねない。
                    return new[] {
                        first == 0 ? Across(60, entrance, 0, bend) : North(0, 72, 132, -bend),
                        North(0, 146, 212, bend), Across(220, 0, second, -bend),
                        second == 0 ? home : North(0, 232, 334, -bend) };
                default: // 砦。補給へ続く風を途中で降りれば本路に戻れる。
                    return new[] { approach, Across(140, first, route.Cache * step, bend),
                        Across(220, route.C * step, second, bend), home };
            }
        }
    }
}
