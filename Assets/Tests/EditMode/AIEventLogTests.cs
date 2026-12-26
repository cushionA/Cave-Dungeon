using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    /// <summary>出来事の記録（#331）: 種類の階層、記録する種類の絞り込み、期間と印での件数、振り分け、判定への接続。</summary>
    public class AIEventLogTests
    {
        private static readonly ActorRef s_Owner = new ActorRef(1, 1);
        private static readonly ActorRef s_Ally = new ActorRef(2, 1);
        private static readonly ActorRef s_Enemy = new ActorRef(3, 1);
        private static readonly ActorRef s_Knight = new ActorRef(4, 1);
        private static readonly ActorRef s_Neutral = new ActorRef(6, 1);

        private struct FakeSubjects : IAIEventSubjects
        {
            public bool perceivesAll;
            public int perceiveCalls;
            public ActorRef ProtectedPlayer => s_Knight;

            public bool TryGetBelong(ActorRef actor, out CharacterBelong belong)
            {
                belong = actor == s_Enemy ? CharacterBelong.Enemy
                    : actor == s_Neutral ? CharacterBelong.Neutral : CharacterBelong.Ally;
                return actor.IsValid;
            }

            public bool TryGetMaxHp(ActorRef actor, out int maxHp)
            {
                maxHp = 100;
                return actor.IsValid;
            }

            public bool Perceives(ActorRef subject)
            {
                perceiveCalls++;
                return perceivesAll;
            }
        }

        private static AIEventLog LogFor(params AIEventKind[] kinds)
        {
            AIEventLog log = new AIEventLog();
            log.Reset(s_Owner);
            uint interest = 0u;
            foreach (AIEventKind kind in kinds) { interest |= AIEventKinds.InterestOf(kind); }
            log.SetInterest(interest);
            return log;
        }

        private static AIEvent Event(AIEventKind kind, float time, AIEventLabels labels = AIEventLabels.None) =>
            new AIEvent { kind = kind, time = time, labels = labels, source = s_Enemy, target = s_Owner };

        private static int Count(AIEventLog log, AIEventKind kind, float now, float window = 5f,
            AIEventLabels labels = AIEventLabels.None) =>
            log.CountMatching(new AIEventQuery { kind = kind, labels = labels, windowSeconds = window }, now);

        [Test]
        public void AIEventKinds_CategoryQuery_MatchesEveryKindInThatCategoryOnly()
        {
            Assert.IsTrue(AIEventKinds.Matches(AIEventKind.Combat, AIEventKind.DamageTaken));
            Assert.IsTrue(AIEventKinds.Matches(AIEventKind.Combat, AIEventKind.EnemyDown));
            Assert.IsFalse(AIEventKinds.Matches(AIEventKind.Combat, AIEventKind.Guarded));
            Assert.IsTrue(AIEventKinds.Matches(AIEventKind.DamageTaken, AIEventKind.DamageTaken));
            Assert.IsFalse(AIEventKinds.Matches(AIEventKind.DamageTaken, AIEventKind.DamageDealt));
            Assert.IsFalse(AIEventKinds.Matches(AIEventKind.DamageTaken, AIEventKind.Combat));
            Assert.IsFalse(AIEventKinds.Matches(AIEventKind.None, AIEventKind.None));
            Assert.AreEqual(0u, AIEventKinds.InterestOf(AIEventKind.None));
            Assert.AreEqual(0u, AIEventKinds.InterestOf((AIEventKind)0x0900), "未知の分類は記録しない");
            Assert.AreEqual(AIEventKinds.InterestOf(AIEventKind.Combat) & AIEventKinds.InterestOf(AIEventKind.Defense), 0u);
        }

        [Test]
        public void AIEventLog_KindsNoRuleReferences_AreNotRecorded()
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken);

            Assert.IsTrue(log.Record(Event(AIEventKind.DamageTaken, 1f)));
            Assert.IsFalse(log.Record(Event(AIEventKind.Guarded, 1f)));
            Assert.IsFalse(new AIEventLog().Record(Event(AIEventKind.DamageTaken, 1f)), "持ち主のいない記録には残さない");

            Assert.AreEqual(1, log.Count);
        }

        [Test]
        public void AIEventLog_CountMatching_CountsOnlyTheWindowAndEventsWithEveryRequiredLabel()
        {
            AIEventLog log = LogFor(AIEventKind.Combat);
            log.Record(Event(AIEventKind.DamageTaken, 1f, AIEventLabels.LargeDamage));
            log.Record(Event(AIEventKind.DamageTaken, 4f, AIEventLabels.LargeDamage | AIEventLabels.Backstab));
            log.Record(Event(AIEventKind.DamageTaken, 5f));
            log.Record(Event(AIEventKind.DamageDealt, 5f));
            log.Record(Event(AIEventKind.DamageTaken, 7f));

            Assert.AreEqual(3, Count(log, AIEventKind.DamageTaken, now: 6f), "期間は now-5 から now まで（未来の出来事は数えない）");
            Assert.AreEqual(4, Count(log, AIEventKind.Combat, now: 6f));
            Assert.AreEqual(2, Count(log, AIEventKind.DamageTaken, now: 6f, labels: AIEventLabels.LargeDamage));
            Assert.AreEqual(1, Count(log, AIEventKind.DamageTaken, now: 6f,
                labels: AIEventLabels.LargeDamage | AIEventLabels.Backstab));
            Assert.AreEqual(2, Count(log, AIEventKind.DamageTaken, now: 6f, window: 2f));
            Assert.AreEqual(4, Count(log, AIEventKind.Combat, now: 7f, window: 0f), "既定の5秒では時刻1秒の被弾は期間外");
            Assert.AreEqual(5, Count(log, AIEventKind.Combat, now: 7f, window: 6f), "期間の始点と現在時刻の出来事も含む");
            Assert.AreEqual(0, Count(log, AIEventKind.None, now: 6f));
        }

        [Test]
        public void AIEventLog_WindowLongerThanTheLimit_IsCappedAtThirtySeconds()
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken);
            log.Record(Event(AIEventKind.DamageTaken, 0f));
            log.Record(Event(AIEventKind.DamageTaken, 20f));

            Assert.AreEqual(1, Count(log, AIEventKind.DamageTaken, now: 40f, window: 1000f));
        }

        [Test]
        public void AIEventLog_WhenFull_OverwritesTheOldestEvents()
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken);
            for (int i = 0; i <= AIEventLog.k_Capacity; i++) { log.Record(Event(AIEventKind.DamageTaken, i * 0.1f)); }

            Assert.AreEqual(AIEventLog.k_Capacity, log.Count);
            Assert.AreEqual(0.1f, log[0].time, 1e-5f, "最も古い1件だけが消える");
            Assert.AreEqual(AIEventLog.k_Capacity * 0.1f, log[AIEventLog.k_Capacity - 1].time, 1e-5f);
        }

        [Test]
        public void AIEventLog_WhenFull_KeepsARareEventAndDropsTheOldestOfTheIncomingKind()
        {
            AIEventLog log = LogFor(AIEventKind.DamageDealt, AIEventKind.Defeated);
            log.Record(Event(AIEventKind.DamageDealt, 0f));
            log.Record(Event(AIEventKind.Defeated, 0.5f));
            for (int i = 1; i <= AIEventLog.k_Capacity * 2; i++) { log.Record(Event(AIEventKind.DamageDealt, 0.5f + i * 0.1f)); }

            Assert.AreEqual(AIEventLog.k_Capacity, log.Count);
            Assert.AreEqual(1, Count(log, AIEventKind.Defeated, 4f), "連続攻撃で撃破の記録が押し出されない");
            Assert.AreEqual(AIEventLog.k_Capacity - 1, Count(log, AIEventKind.DamageDealt, 4f));
            Assert.AreEqual(AIEventKind.Defeated, log[0].kind, "記録は古い順に並ぶ");
            for (int i = 2; i < log.Count; i++) { Assert.Greater(log[i].time, log[i - 1].time); }

            log.Record(Event(AIEventKind.Defeated, 5f));
            Assert.AreEqual(1, Count(log, AIEventKind.Defeated, 5f), "同じ種類の記録があれば、その最も古いものを消す");
            Assert.AreEqual(5f, log[log.Count - 1].time);
            Assert.AreEqual(AIEventLog.k_Capacity - 1, Count(log, AIEventKind.DamageDealt, 5f));
        }

        [Test]
        public void AIEventLog_SetInterest_DropsKindsTheNewTacticNoLongerReferences()
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken, AIEventKind.Guarded);
            log.Record(Event(AIEventKind.DamageTaken, 1f));
            log.Record(Event(AIEventKind.Guarded, 2f));
            log.Record(Event(AIEventKind.DamageTaken, 3f));

            log.SetInterest(AIEventKinds.InterestOf(AIEventKind.DamageTaken));

            Assert.AreEqual(2, log.Count);
            Assert.AreEqual(1f, log[0].time);
            Assert.AreEqual(3f, log[1].time);
            Assert.IsFalse(log.Record(Event(AIEventKind.Guarded, 4f)));
        }

        [Test]
        public void AIEventLog_Reset_StartsAnEmptyRecordForTheNewOwner()
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken);
            log.Record(Event(AIEventKind.DamageTaken, 1f));
            ActorRef reregistered = new ActorRef(s_Owner.Hash, s_Owner.Generation + 1);

            log.Reset(reregistered);

            Assert.AreEqual(0, log.Count);
            Assert.AreEqual(reregistered, log.Owner);
            Assert.IsTrue(log.Record(Event(AIEventKind.DamageTaken, 2f)), "記録する種類は引き継ぐ");
        }

        [Test]
        public void AIEventKinds_InterestOfTactic_CombinesRulesAndModeTransitions()
        {
            AICondition taken = new AICondition
            {
                conditionType = AIConditionType.EventFired,
                eventQuery = new AIEventQuery { kind = AIEventKind.DamageTaken },
            };
            AICondition defense = new AICondition
            {
                conditionType = AIConditionType.EventFired,
                eventQuery = new AIEventQuery { kind = AIEventKind.Defense },
            };
            AICondition notAnEvent = new AICondition { conditionType = AIConditionType.HpRatio, operandA = 0x0101 };
            AIMode[] modes =
            {
                new AIMode { actionRules = new[] { new AIRule { conditions = new[] { taken, notAnEvent } } } },
            };
            ModeTransitionRule[] transitions = { new ModeTransitionRule { conditions = new[] { defense } } };

            uint interest = AIEventKinds.InterestOf(modes, transitions);

            Assert.AreEqual(AIEventKinds.InterestOf(AIEventKind.DamageTaken) | AIEventKinds.InterestOf(AIEventKind.Defense), interest);
            Assert.AreEqual(0u, AIEventKinds.InterestOf(null, null));
        }

        [TestCase(19, 0f, 100, false)]
        [TestCase(0, 50f, 100, false)]
        [TestCase(20, 0f, 100, true)]
        [TestCase(10, 0f, 50, true)]
        [TestCase(20, 0f, 101, false)]
        [TestCase(21, 0f, 101, true)]
        [TestCase(429496729, 0f, int.MaxValue, false)]
        [TestCase(429496730, 0f, int.MaxValue, true)]
        public void AIEventProjection_LargeDamage_UsesTheOriginalHpLossAndLimit(int hpLost, float mpLost, int limit, bool large)
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken);
            FakeSubjects subjects = default;
            AIEventProjection.ProjectHit(log, new DamageResult
            {
                attackerRef = s_Enemy, defenderRef = s_Owner, totalDamage = System.Math.Max(50, hpLost),
                defenderMaxHp = limit, hpLost = hpLost, mpLost = mpLost,
            }, 1f, ref subjects);
            Assert.AreEqual(1, log.Count);
            Assert.AreEqual(large, (log[0].labels & AIEventLabels.LargeDamage) != 0);
        }

        [Test]
        public void AIEventProjection_HitOnTheOwner_RecordsDamageAndGuardFromTheOwnersSide()
        {
            AIEventLog log = LogFor(AIEventKind.Combat, AIEventKind.Defense);
            FakeSubjects subjects = default;

            AIEventProjection.ProjectHit(log, new DamageResult
            {
                attackerRef = s_Enemy, defenderRef = s_Owner, totalDamage = 25,
                situationalBonus = SituationalBonus.Backstab, hitReaction = HitReaction.Flinch,
            }, 1f, ref subjects);
            AIEventProjection.ProjectHit(log, new DamageResult
            {
                attackerRef = s_Enemy, defenderRef = s_Owner, totalDamage = 19, guardResult = GuardResult.JustGuard,
            }, 2f, ref subjects);
            AIEventProjection.ProjectHit(log, new DamageResult
            {
                attackerRef = s_Owner, defenderRef = s_Enemy, totalDamage = 0, guardResult = GuardResult.Guarded,
            }, 3f, ref subjects);

            Assert.AreEqual(4, log.Count);
            Assert.AreEqual(AIEventKind.DamageTaken, log[0].kind);
            Assert.AreEqual(AIEventLabels.LargeDamage | AIEventLabels.Backstab | AIEventLabels.Staggered, log[0].labels,
                "最大HP100に25ダメージは大ダメージ（20%以上）");
            Assert.AreEqual(s_Enemy, log[0].source);
            Assert.AreEqual(25f, log[0].amount);
            Assert.AreEqual(AIEventKind.DamageTaken, log[1].kind);
            Assert.AreEqual(AIEventLabels.JustGuard, log[1].labels, "19ダメージは大ダメージではない");
            Assert.AreEqual(AIEventKind.Guarded, log[2].kind);
            Assert.AreEqual(AIEventKind.AttackGuarded, log[3].kind, "0ダメージの攻撃は与ダメージに数えない");
            Assert.AreEqual(0, subjects.perceiveCalls, "当事者の出来事は知覚を確かめない");
        }

        [Test]
        public void AIEventProjection_AllyHit_IsRecordedOnlyWhenPerceivedAndReferenced()
        {
            DamageResult allyHit = new DamageResult { attackerRef = s_Enemy, defenderRef = s_Ally, totalDamage = 5 };
            AIEventLog notReferenced = LogFor(AIEventKind.DamageTaken);
            FakeSubjects subjects = new FakeSubjects { perceivesAll = true };
            AIEventProjection.ProjectHit(notReferenced, allyHit, 1f, ref subjects);
            Assert.AreEqual(0, notReferenced.Count);
            Assert.AreEqual(0, subjects.perceiveCalls, "参照されない種類では知覚を確かめない");

            AIEventLog log = LogFor(AIEventKind.AllyDamaged);
            FakeSubjects unseen = default;
            AIEventProjection.ProjectHit(log, allyHit, 1f, ref unseen);
            Assert.AreEqual(0, log.Count);

            AIEventProjection.ProjectHit(log, allyHit, 2f, ref subjects);
            AIEventProjection.ProjectHit(log, new DamageResult { attackerRef = s_Ally, defenderRef = s_Enemy, totalDamage = 5 },
                3f, ref subjects);
            Assert.AreEqual(1, log.Count, "敵の被弾は味方の被弾ではない");
            Assert.AreEqual(AIEventKind.AllyDamaged, log[0].kind);
            Assert.AreEqual(s_Ally, log[0].target);
        }

        [Test]
        public void AIEventProjection_Deaths_RecordDefeatsAndPerceivedAlliesAndEnemies()
        {
            AIEventLog log = LogFor(AIEventKind.Combat);
            FakeSubjects unseen = default;
            AIEventProjection.ProjectDeath(log, s_Enemy, s_Owner, 1f, ref unseen);
            AIEventProjection.ProjectDeath(log, s_Ally, s_Enemy, 2f, ref unseen);
            AIEventProjection.ProjectDeath(log, s_Owner, s_Enemy, 2f, ref unseen);

            Assert.AreEqual(2, log.Count, "自分で倒した敵は見えていなくても数える。見えない味方の死亡と自分の死亡は記録しない");
            Assert.AreEqual(AIEventKind.Defeated, log[0].kind);
            Assert.AreEqual(AIEventKind.EnemyDown, log[1].kind);

            FakeSubjects seen = new FakeSubjects { perceivesAll = true };
            AIEventProjection.ProjectDeath(log, s_Knight, s_Enemy, 3f, ref seen);
            Assert.AreEqual(AIEventKind.AllyDown, log[2].kind);
            Assert.AreEqual(AIEventLabels.ProtectedPlayer, log[2].labels);
        }

        [Test]
        public void AIEventProjection_NeutralDeath_IsOnlyTheOwnersDefeat()
        {
            AIEventLog log = LogFor(AIEventKind.Combat);
            FakeSubjects seen = new FakeSubjects { perceivesAll = true };
            AIEventProjection.ProjectDeath(log, s_Neutral, s_Owner, 1f, ref seen);
            AIEventProjection.ProjectDeath(log, s_Neutral, s_Enemy, 2f, ref seen);

            Assert.AreEqual(1, log.Count, "中立の死亡は味方の死亡にも敵の死亡にも数えない");
            Assert.AreEqual(AIEventKind.Defeated, log[0].kind);
        }

        [Test]
        public void AIEventLog_CategoryQuery_CountsAKillByTheOwnerOnce()
        {
            AIEventLog log = LogFor(AIEventKind.Combat);
            FakeSubjects seen = new FakeSubjects { perceivesAll = true };
            AIEventProjection.ProjectDeath(log, s_Enemy, s_Owner, 1f, ref seen);
            AIEventProjection.ProjectDeath(log, s_Enemy, s_Knight, 1.5f, ref seen);

            Assert.AreEqual(1, Count(log, AIEventKind.Defeated, 2f));
            Assert.AreEqual(2, Count(log, AIEventKind.EnemyDown, 2f), "敵が倒れた回数には自分の撃破も含める");
            Assert.AreEqual(2, Count(log, AIEventKind.Combat, 2f), "自分の撃破は分類では1回として数える");
        }

        [Test]
        public void AIEventProjection_StatusEffects_RecordSelfAndPerceivedAllies()
        {
            AIEventLog log = LogFor(AIEventKind.Status);
            FakeSubjects unseen = default;
            AIEventProjection.ProjectStatus(log, s_Owner, 1f, ref unseen);
            AIEventProjection.ProjectStatus(log, s_Ally, 1f, ref unseen);
            FakeSubjects seen = new FakeSubjects { perceivesAll = true };
            AIEventProjection.ProjectStatus(log, s_Ally, 2f, ref seen);
            AIEventProjection.ProjectStatus(log, s_Enemy, 2f, ref seen);

            Assert.AreEqual(2, log.Count);
            Assert.AreEqual(AIEventKind.StatusReceived, log[0].kind);
            Assert.AreEqual(AIEventKind.AllyStatusReceived, log[1].kind);
        }

        [Test]
        public void EventFiredCondition_ReadsTheOwnersLogAtTheSnapshotTime()
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken);
            log.Record(Event(AIEventKind.DamageTaken, 1f, AIEventLabels.LargeDamage));
            log.Record(Event(AIEventKind.DamageTaken, 2f, AIEventLabels.LargeDamage));
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 3f);
            observation.AddActor(Actor(s_Owner, CharacterBelong.Ally));
            observation.AddActor(Actor(s_Enemy, CharacterBelong.Enemy));
            AICondition twoLargeHits = new AICondition
            {
                conditionType = AIConditionType.EventFired, compareOp = CompareOp.GreaterEqual, operandA = 2,
                eventQuery = new AIEventQuery { kind = AIEventKind.DamageTaken, labels = AIEventLabels.LargeDamage, windowSeconds = 5f },
            };

            Assert.IsFalse(ConditionEvaluator.Evaluate(twoLargeHits, s_Owner.Hash, 0, observation), "記録を渡す前は不明として成立しない");
            observation.SetEventLog(log);
            Assert.IsTrue(ConditionEvaluator.Evaluate(twoLargeHits, s_Owner.Hash, s_Enemy.Hash, observation));
            Assert.IsFalse(ConditionEvaluator.Evaluate(twoLargeHits, s_Enemy.Hash, s_Owner.Hash, observation), "他の個体の記録としては読まない");

            observation.BeginSnapshot(2, 6.5f);
            observation.AddActor(Actor(s_Owner, CharacterBelong.Ally));
            observation.SetEventLog(log);
            Assert.IsFalse(ConditionEvaluator.Evaluate(twoLargeHits, s_Owner.Hash, 0, observation), "1秒の出来事は期間外");
            twoLargeHits.operandA = 1;
            Assert.IsTrue(ConditionEvaluator.Evaluate(twoLargeHits, s_Owner.Hash, 0, observation));
        }

        [Test]
        public void EventFiredCondition_LogOfAnotherActor_IsNotAttachedToTheObservation()
        {
            AIEventLog stranger = new AIEventLog();
            stranger.Reset(new ActorRef(9, 1));
            stranger.SetInterest(AIEventKinds.InterestOf(AIEventKind.DamageTaken));
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(s_Owner, CharacterBelong.Ally));

            observation.SetEventLog(stranger);

            AICondition none = new AICondition
            {
                conditionType = AIConditionType.EventFired, compareOp = CompareOp.Equal, operandA = 0,
                eventQuery = new AIEventQuery { kind = AIEventKind.DamageTaken },
            };
            Assert.IsFalse(ConditionEvaluator.Evaluate(none, s_Owner.Hash, 0, observation));
        }

        [Test]
        public void EventFiredCondition_UntrackedKindIsUnknownEvenWhenOtherKindsAreRecorded()
        {
            var log = LogFor(AIEventKind.DamageTaken);
            var observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(s_Owner, CharacterBelong.Ally));
            observation.SetEventLog(log);
            var noStatus = new AICondition
            {
                conditionType = AIConditionType.EventFired, compareOp = CompareOp.Equal, operandA = 0,
                eventQuery = new AIEventQuery { kind = AIEventKind.StatusReceived },
            };
            Assert.IsFalse(ConditionEvaluator.Evaluate(noStatus, s_Owner.Hash, 0, observation));
            var noCombat = noStatus;
            noCombat.eventQuery.kind = AIEventKind.Combat;
            Assert.IsFalse(ConditionEvaluator.Evaluate(noCombat, s_Owner.Hash, 0, observation));
            log.SetInterest(AIEventKinds.InterestOf(AIEventKind.Combat));
            Assert.IsTrue(ConditionEvaluator.Evaluate(noCombat, s_Owner.Hash, 0, observation));
            log.SetInterest(AIEventKinds.InterestOf(AIEventKind.StatusReceived));
            Assert.IsTrue(ConditionEvaluator.Evaluate(noStatus, s_Owner.Hash, 0, observation));
        }

        [Test]
        public void EventFiredCondition_UnsetKind_NeverHoldsWhateverTheComparison()
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken);
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(s_Owner, CharacterBelong.Ally));
            observation.SetEventLog(log);
            AICondition noEvents = new AICondition
            {
                conditionType = AIConditionType.EventFired, compareOp = CompareOp.Less, operandA = 1,
                eventQuery = new AIEventQuery { kind = AIEventKind.DamageTaken },
            };
            Assert.IsTrue(ConditionEvaluator.Evaluate(noEvents, s_Owner.Hash, 0, observation));

            noEvents.eventQuery.kind = AIEventKind.None;
            Assert.IsFalse(ConditionEvaluator.Evaluate(noEvents, s_Owner.Hash, 0, observation));
        }

        [TestCase(1 << 1 | 1 << 2, AIEventKind.DamageTaken, AIEventLabels.LargeDamage)]
        [TestCase(1 << 2 | 1 << 3, AIEventKind.Defeated, AIEventLabels.None)]
        [TestCase(1 << 3 | 1 << 4, AIEventKind.None, AIEventLabels.None)]
        [TestCase(0, AIEventKind.None, AIEventLabels.None)]
        public void AIEventConditionUpgrade_LegacyBits_UseTheLowestBitThatHasAnEvent(
            int bits, AIEventKind expectedKind, AIEventLabels expectedLabels)
        {
            AICondition legacy = new AICondition
            {
                conditionType = AIConditionType.EventFired, compareOp = CompareOp.Less, operandA = bits, operandB = 3,
            };

            AICondition upgraded = AIEventConditionUpgrade.Upgrade(legacy);

            Assert.AreEqual(expectedKind, upgraded.eventQuery.kind);
            Assert.AreEqual(expectedLabels, upgraded.eventQuery.labels);
            Assert.AreEqual(AIEventQuery.k_DefaultWindowSeconds, upgraded.eventQuery.windowSeconds);
            Assert.AreEqual(CompareOp.GreaterEqual, upgraded.compareOp);
            Assert.AreEqual(1, upgraded.operandA);
            Assert.AreEqual(0, upgraded.operandB);
            Assert.IsTrue(upgraded.eventQuery.isAwaitingReview, "旧条件は常に不成立だったので、確かめるまで成立させない");
            Assert.AreEqual(upgraded, AIEventConditionUpgrade.Upgrade(upgraded), "変換済みの条件は変えない");
        }

        [Test]
        public void EventFiredCondition_AwaitingReview_HoldsOnlyAfterItIsReviewed()
        {
            AIEventLog log = LogFor(AIEventKind.DamageTaken);
            log.Record(Event(AIEventKind.DamageTaken, 1f));
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 2f);
            observation.AddActor(Actor(s_Owner, CharacterBelong.Ally));
            observation.SetEventLog(log);
            AICondition converted = new AICondition
            {
                conditionType = AIConditionType.EventFired, compareOp = CompareOp.GreaterEqual, operandA = 1,
                eventQuery = new AIEventQuery { kind = AIEventKind.DamageTaken, isAwaitingReview = true },
            };

            Assert.IsFalse(ConditionEvaluator.Evaluate(converted, s_Owner.Hash, 0, observation));
            converted.eventQuery.isAwaitingReview = false;
            Assert.IsTrue(ConditionEvaluator.Evaluate(converted, s_Owner.Hash, 0, observation));
        }

        private static AIActorObservation Actor(ActorRef actor, CharacterBelong belong) =>
            AIActorObservation.Capture(actor, new CharacterVitals { currentHp = 100, maxHp = 100 }, default,
                CharacterFlags.Pack(belong, 0, ActState.Neutral, AbilityFlag.None), planarPosition: Vector2.zero);
    }
}
