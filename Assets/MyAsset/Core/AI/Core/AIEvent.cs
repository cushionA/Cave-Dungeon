using System;

namespace Game.Core
{
    /// <summary>
    /// 個体から見た出来事の種類。上位バイトが分類、下位バイトが分類の中の種類。
    /// 下位バイトが0の値（分類）を条件に指定すると、その分類のすべての種類に一致する。
    /// 保存データに番号で残るので、既存の値は変えない。
    /// </summary>
    public enum AIEventKind : ushort
    {
        None = 0,

        Combat = 0x0100,
        /// <summary>自分が攻撃を受けてダメージを負った。</summary>
        DamageTaken = 0x0101,
        /// <summary>自分の攻撃が相手にダメージを与えた。</summary>
        DamageDealt = 0x0102,
        /// <summary>知覚している味方がダメージを負った。</summary>
        AllyDamaged = 0x0103,
        /// <summary>自分が相手を倒した。</summary>
        Defeated = 0x0104,
        /// <summary>知覚している味方が倒れた。</summary>
        AllyDown = 0x0105,
        /// <summary>知覚している敵が倒れた（自分が倒した場合を含む）。</summary>
        EnemyDown = 0x0106,

        Defense = 0x0200,
        /// <summary>自分が攻撃をガードした（ジャストガードを含む）。</summary>
        Guarded = 0x0201,
        /// <summary>自分のガードを崩された。</summary>
        GuardBroken = 0x0202,
        /// <summary>自分の攻撃をガードされた。</summary>
        AttackGuarded = 0x0203,

        Status = 0x0300,
        /// <summary>自分に状態異常が付いた。</summary>
        StatusReceived = 0x0301,
        /// <summary>知覚している味方に状態異常が付いた。</summary>
        AllyStatusReceived = 0x0302,
    }

    /// <summary>出来事に付く印。条件に指定した印をすべて持つ出来事だけを数える。</summary>
    [Flags]
    public enum AIEventLabels : byte
    {
        None = 0,
        /// <summary>受けた側の最大HPの一定割合以上のダメージ。</summary>
        LargeDamage = 1 << 0,
        Critical = 1 << 1,
        Backstab = 1 << 2,
        Counter = 1 << 3,
        /// <summary>受けた側が怯んだ、吹き飛んだ、またはガードを崩された。</summary>
        Staggered = 1 << 4,
        JustGuard = 1 << 5,
        /// <summary>騎士（護衛対象）が発生元か対象。</summary>
        ProtectedPlayer = 1 << 6,
    }

    /// <summary>個体ごとの記録に残す1件の出来事。</summary>
    public struct AIEvent
    {
        public AIEventKind kind;
        public AIEventLabels labels;
        /// <summary>発生時刻（固定更新の時刻）。</summary>
        public float time;
        public ActorRef source;
        public ActorRef target;
        /// <summary>ダメージ量など。量のない出来事は0。</summary>
        public float amount;
    }

    /// <summary>
    /// 「イベント」条件が数える出来事。直近 <see cref="windowSeconds"/> 秒の、
    /// <see cref="kind"/> に一致し <see cref="labels"/> をすべて持つ出来事の件数を比較値と比べる。
    /// </summary>
    [Serializable]
    public struct AIEventQuery
    {
        public const float k_DefaultWindowSeconds = 5f;
        public const float k_MaxWindowSeconds = 30f;

        public AIEventKind kind;
        public AIEventLabels labels;
        /// <summary>数える期間（秒）。0以下は既定の5秒、上限は30秒。</summary>
        public float windowSeconds;
        /// <summary>旧条件から変換した条件。編集画面で確かめるまで成立しない。</summary>
        public bool isAwaitingReview;

        public readonly float EffectiveWindowSeconds => float.IsFinite(windowSeconds) && windowSeconds > 0f
            ? Math.Min(windowSeconds, k_MaxWindowSeconds) : k_DefaultWindowSeconds;
    }

    /// <summary>出来事の種類の階層と、記録する種類の集合を扱う。</summary>
    public static class AIEventKinds
    {
        private const int k_CategoryShift = 8;
        private const int k_LeafMask = 0xFF;
        private const int k_MaxCategory = 3;
        private const int k_MaxLeaf = 7;

        /// <summary>条件に指定できる種類。分類の後にその分類の種類を並べる（編集画面の表示順）。</summary>
        public static readonly AIEventKind[] Selectable =
        {
            AIEventKind.Combat, AIEventKind.DamageTaken, AIEventKind.DamageDealt, AIEventKind.AllyDamaged,
            AIEventKind.Defeated, AIEventKind.AllyDown, AIEventKind.EnemyDown,
            AIEventKind.Defense, AIEventKind.Guarded, AIEventKind.GuardBroken, AIEventKind.AttackGuarded,
            AIEventKind.Status, AIEventKind.StatusReceived, AIEventKind.AllyStatusReceived,
        };

        public static bool IsCategory(AIEventKind kind) => kind != AIEventKind.None && ((int)kind & k_LeafMask) == 0;

        public static AIEventKind CategoryOf(AIEventKind kind) => (AIEventKind)((int)kind & ~k_LeafMask);

        /// <summary>条件の種類 <paramref name="query"/> が出来事の種類 <paramref name="actual"/> に一致するか。</summary>
        public static bool Matches(AIEventKind query, AIEventKind actual) =>
            query != AIEventKind.None && actual != AIEventKind.None
            && (query == actual || (IsCategory(query) && CategoryOf(actual) == query));

        /// <summary>種類を記録対象の集合（32ビット）に変換する。分類はその分類のすべての種類になる。未知の値は空。</summary>
        public static uint InterestOf(AIEventKind kind)
        {
            int category = (int)kind >> k_CategoryShift;
            int leaf = (int)kind & k_LeafMask;
            if (category < 1 || category > k_MaxCategory || leaf > k_MaxLeaf) { return 0u; }
            int offset = category * 8;
            return leaf == 0 ? 0xFEu << offset : 1u << (offset + leaf);
        }

        /// <summary>条件の配列から、記録が必要な種類の集合を足し合わせる。</summary>
        public static uint InterestOf(AICondition[] conditions)
        {
            uint interest = 0u;
            if (conditions == null) { return interest; }
            foreach (AICondition condition in conditions)
            {
                if (condition.conditionType == AIConditionType.EventFired)
                {
                    interest |= InterestOf(condition.eventQuery.kind);
                }
            }
            return interest;
        }

        /// <summary>戦術全体（全モードのルールとモード遷移）が参照する種類の集合。</summary>
        public static uint InterestOf(AIMode[] modes, ModeTransitionRule[] transitions)
        {
            uint interest = 0u;
            foreach (AIMode mode in modes ?? Array.Empty<AIMode>())
            {
                foreach (AIRule rule in mode.targetRules ?? Array.Empty<AIRule>()) { interest |= InterestOf(rule.conditions); }
                foreach (AIRule rule in mode.actionRules ?? Array.Empty<AIRule>()) { interest |= InterestOf(rule.conditions); }
            }
            foreach (ModeTransitionRule rule in transitions ?? Array.Empty<ModeTransitionRule>())
            {
                interest |= InterestOf(rule.conditions);
            }
            return interest;
        }
    }
}
