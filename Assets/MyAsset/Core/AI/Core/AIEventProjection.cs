namespace Game.Core
{
    /// <summary>出来事を個体の記録へ振り分けるときに読む、個体の陣営・最大HP・知覚。</summary>
    public interface IAIEventSubjects
    {
        bool TryGetBelong(ActorRef actor, out CharacterBelong belong);
        bool TryGetMaxHp(ActorRef actor, out int maxHp);
        /// <summary>記録の持ち主が、いま相手を視野・聴覚で捉えているか。</summary>
        bool Perceives(ActorRef subject);
        /// <summary>記録の持ち主が護衛する騎士。いなければ default。</summary>
        ActorRef ProtectedPlayer { get; }
    }

    /// <summary>
    /// ゲーム全体の通知（ダメージ、撃破、状態異常）を、記録の持ち主から見た出来事に変換して記録する。
    /// 持ち主が当事者（発生元か対象）の出来事と、知覚した味方・敵の出来事だけを記録する。
    /// 記録しない種類では知覚を確かめない。
    /// </summary>
    public static class AIEventProjection
    {
        private const int k_LargeDamageDivisor = 5;

        /// <summary>この割合以上の最大HPを一度に削ったダメージを「大ダメージ」とする。</summary>
        public const float k_LargeDamageRatio = 1f / k_LargeDamageDivisor;

        public static void ProjectHit<TSubjects>(AIEventLog log, in DamageResult hit, float time, ref TSubjects subjects)
            where TSubjects : IAIEventSubjects
        {
            ActorRef owner = log.Owner;
            if (!owner.IsValid || log.Interest == 0u) { return; }
            AIEventLabels labels = LabelsOf(hit, ref subjects);
            bool damaged = hit.totalDamage > 0;
            if (hit.defenderRef == owner)
            {
                if (damaged) { Record(log, AIEventKind.DamageTaken, labels, time, hit); }
                if (hit.guardResult == GuardResult.Guarded || hit.guardResult == GuardResult.JustGuard)
                {
                    Record(log, AIEventKind.Guarded, labels, time, hit);
                }
                else if (hit.guardResult == GuardResult.GuardBreak)
                {
                    Record(log, AIEventKind.GuardBroken, labels, time, hit);
                }
                return;
            }
            if (hit.attackerRef == owner)
            {
                if (damaged) { Record(log, AIEventKind.DamageDealt, labels, time, hit); }
                if (hit.guardResult == GuardResult.Guarded || hit.guardResult == GuardResult.JustGuard)
                {
                    Record(log, AIEventKind.AttackGuarded, labels, time, hit);
                }
                return;
            }
            if (damaged && log.IsInterestedIn(AIEventKind.AllyDamaged)
                && IsAlly(owner, hit.defenderRef, ref subjects) && subjects.Perceives(hit.defenderRef))
            {
                Record(log, AIEventKind.AllyDamaged, labels, time, hit);
            }
        }

        public static void ProjectDeath<TSubjects>(AIEventLog log, ActorRef dead, ActorRef killer, float time,
            ref TSubjects subjects) where TSubjects : IAIEventSubjects
        {
            ActorRef owner = log.Owner;
            if (!owner.IsValid || !dead.IsValid || dead == owner || log.Interest == 0u) { return; }
            AIEventLabels labels = IsProtected(dead, killer, ref subjects) ? AIEventLabels.ProtectedPlayer : AIEventLabels.None;
            bool killedByOwner = killer == owner;
            if (killedByOwner) { Record(log, AIEventKind.Defeated, labels, time, killer, dead, 0f); }
            if (log.IsInterestedIn(AIEventKind.AllyDown) && IsAlly(owner, dead, ref subjects) && subjects.Perceives(dead))
            {
                Record(log, AIEventKind.AllyDown, labels, time, killer, dead, 0f);
            }
            else if (log.IsInterestedIn(AIEventKind.EnemyDown) && IsEnemy(owner, dead, ref subjects)
                && (killedByOwner || subjects.Perceives(dead)))
            {
                Record(log, AIEventKind.EnemyDown, labels, time, killer, dead, 0f);
            }
        }

        public static void ProjectStatus<TSubjects>(AIEventLog log, ActorRef target, float time, ref TSubjects subjects)
            where TSubjects : IAIEventSubjects
        {
            ActorRef owner = log.Owner;
            if (!owner.IsValid || !target.IsValid || log.Interest == 0u) { return; }
            AIEventLabels labels = IsProtected(target, default, ref subjects) ? AIEventLabels.ProtectedPlayer : AIEventLabels.None;
            if (target == owner)
            {
                Record(log, AIEventKind.StatusReceived, labels, time, default, target, 0f);
            }
            else if (log.IsInterestedIn(AIEventKind.AllyStatusReceived) && IsAlly(owner, target, ref subjects)
                && subjects.Perceives(target))
            {
                Record(log, AIEventKind.AllyStatusReceived, labels, time, default, target, 0f);
            }
        }

        private static AIEventLabels LabelsOf<TSubjects>(in DamageResult hit, ref TSubjects subjects)
            where TSubjects : IAIEventSubjects
        {
            AIEventLabels labels = AIEventLabels.None;
            // 過剰ダメージと MP バリアの削りは「最大 HP の何割を失ったか」に含めない。
            int maxHp = hit.defenderMaxHp;
            int hpLost = maxHp > 0 ? hit.hpLost : hit.totalDamage;
            if (hpLost > 0 && (maxHp > 0 || subjects.TryGetMaxHp(hit.defenderRef, out maxHp))
                && maxHp > 0 && (long)hpLost * k_LargeDamageDivisor >= maxHp)
            {
                labels |= AIEventLabels.LargeDamage;
            }
            if (hit.isCritical) { labels |= AIEventLabels.Critical; }
            if (hit.situationalBonus == SituationalBonus.Backstab) { labels |= AIEventLabels.Backstab; }
            if (hit.situationalBonus == SituationalBonus.Counter) { labels |= AIEventLabels.Counter; }
            if (hit.hitReaction != HitReaction.None || hit.guardResult == GuardResult.GuardBreak)
            {
                labels |= AIEventLabels.Staggered;
            }
            if (hit.guardResult == GuardResult.JustGuard) { labels |= AIEventLabels.JustGuard; }
            if (IsProtected(hit.attackerRef, hit.defenderRef, ref subjects)) { labels |= AIEventLabels.ProtectedPlayer; }
            return labels;
        }

        private static bool IsProtected<TSubjects>(ActorRef first, ActorRef second, ref TSubjects subjects)
            where TSubjects : IAIEventSubjects
        {
            ActorRef knight = subjects.ProtectedPlayer;
            return knight.IsValid && (first == knight || second == knight);
        }

        private static bool IsAlly<TSubjects>(ActorRef owner, ActorRef other, ref TSubjects subjects)
            where TSubjects : IAIEventSubjects =>
            other.IsValid && other != owner && subjects.TryGetBelong(owner, out CharacterBelong mine)
            && subjects.TryGetBelong(other, out CharacterBelong theirs) && mine == theirs;

        private static bool IsEnemy<TSubjects>(ActorRef owner, ActorRef other, ref TSubjects subjects)
            where TSubjects : IAIEventSubjects =>
            other.IsValid && subjects.TryGetBelong(owner, out CharacterBelong mine)
            && subjects.TryGetBelong(other, out CharacterBelong theirs)
            && mine != theirs && theirs != CharacterBelong.Neutral;

        private static void Record(AIEventLog log, AIEventKind kind, AIEventLabels labels, float time, in DamageResult hit) =>
            Record(log, kind, labels, time, hit.attackerRef, hit.defenderRef, hit.totalDamage);

        private static void Record(AIEventLog log, AIEventKind kind, AIEventLabels labels, float time,
            ActorRef source, ActorRef target, float amount)
        {
            log.Record(new AIEvent
            {
                kind = kind, labels = labels, time = time, source = source, target = target, amount = amount,
            });
        }
    }
}
