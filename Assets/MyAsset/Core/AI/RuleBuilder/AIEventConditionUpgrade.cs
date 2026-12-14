using System;

namespace Game.Core
{
    /// <summary>
    /// 保存形式1の「イベントフラグ」条件（operandA が旧 BrainEventFlagType のビット）を、
    /// 出来事の件数の条件に置き換える。旧条件は3Dでは常に不成立だった。
    /// 対応する出来事がある旧ビットは「直近5秒に1回以上」に変え、ない旧ビット（回復・支援・攻撃対象指示）は種類を未設定にする。
    /// 変換した条件はどれも確認待ちにし、利用者が編集画面で確かめるまで成立させない（旧条件は常に不成立だったため）。
    /// 複数のビットを持つ条件は、対応する最も小さいビットだけを使う。
    /// 渡した配列の条件をその場で書き換える。読み込んだばかりの保存データにだけ使う。
    /// </summary>
    public static class AIEventConditionUpgrade
    {
        private const int k_DealtLargeDamage = 1 << 0;
        private const int k_TookLargeDamage = 1 << 1;
        private const int k_Defeated = 1 << 2;

        public static void Upgrade(AIMode[] modes)
        {
            foreach (AIMode mode in modes ?? Array.Empty<AIMode>())
            {
                foreach (AIRule rule in mode.targetRules ?? Array.Empty<AIRule>()) { Upgrade(rule.conditions); }
                foreach (AIRule rule in mode.actionRules ?? Array.Empty<AIRule>()) { Upgrade(rule.conditions); }
            }
        }

        public static void Upgrade(CompanionAIConfig[] configs)
        {
            foreach (CompanionAIConfig config in configs ?? Array.Empty<CompanionAIConfig>()) { Upgrade(config); }
        }

        public static void Upgrade(in CompanionAIConfig config)
        {
            Upgrade(config.modes);
            foreach (ModeTransitionRule rule in config.modeTransitionRules ?? Array.Empty<ModeTransitionRule>())
            {
                Upgrade(rule.conditions);
            }
        }

        public static void Upgrade(AICondition[] conditions)
        {
            if (conditions == null) { return; }
            for (int i = 0; i < conditions.Length; i++)
            {
                if (conditions[i].conditionType == AIConditionType.EventFired) { conditions[i] = Upgrade(conditions[i]); }
            }
        }

        public static AICondition Upgrade(AICondition legacy)
        {
            // 変換済みの条件には再び適用しない。
            if (legacy.eventQuery.kind != AIEventKind.None || legacy.eventQuery.isAwaitingReview) { return legacy; }
            int bits = legacy.operandA;
            AIEventQuery query = default;
            if ((bits & k_DealtLargeDamage) != 0)
            {
                query = new AIEventQuery { kind = AIEventKind.DamageDealt, labels = AIEventLabels.LargeDamage };
            }
            else if ((bits & k_TookLargeDamage) != 0)
            {
                query = new AIEventQuery { kind = AIEventKind.DamageTaken, labels = AIEventLabels.LargeDamage };
            }
            else if ((bits & k_Defeated) != 0)
            {
                query = new AIEventQuery { kind = AIEventKind.Defeated };
            }
            query.windowSeconds = AIEventQuery.k_DefaultWindowSeconds;
            query.isAwaitingReview = true;
            legacy.eventQuery = query;
            legacy.compareOp = CompareOp.GreaterEqual;
            legacy.operandA = 1;
            legacy.operandB = 0;
            return legacy;
        }
    }
}
