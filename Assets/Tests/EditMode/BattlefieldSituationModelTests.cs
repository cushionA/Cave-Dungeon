using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class BattlefieldSituationModelTests
    {
        [Test]
        public void Evaluate_TransitionsAcrossFiveFrontlineStatesWithLossRateBreakthroughAndRecovery()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker(reportCooldownSeconds: 10.0);
            List<SquadUnitSample> units = new List<SquadUnitSample>
            {
                MakeUnit(1, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, new Vector3(-8f, 0f, 4f)),
                MakeUnit(2, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, new Vector3(-7f, 0f, 4f))
            };

            tracker.Evaluate(units, 1.0, inBattle: true, hasSister: true, sisterHpRatio: 1f);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Stable));
            Assert.That(tracker.AudioRequests, Is.Empty);

            // 急激な損耗（4秒以内に20%低下、シスター援護なし）で劣勢へ
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 80, 100, SquadTaskGroup.Defend, new Vector3(-8f, 0f, 4f));
            units[1] = MakeUnit(2, "shield", SummonRole.Vanguard, 80, 100, SquadTaskGroup.Defend, new Vector3(-7f, 0f, 4f));
            tracker.Evaluate(units, 2.0, inBattle: true, hasSister: true, sisterHpRatio: 1f);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Strained));
            Assert.That(ContainsCue(tracker.AudioRequests, BattlefieldAudioCue.FrontlineStrained), Is.True);

            // 敵の突破が発生すると即座に危機へ移行し、副官報告が出る
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 75, 100, SquadTaskGroup.Defend, new Vector3(-8f, 0f, 4f), breakthrough: true);
            tracker.Evaluate(units, 3.0, inBattle: true, hasSister: true, sisterHpRatio: 1f);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Critical));
            Assert.That(tracker.HasActiveReport, Is.True);
            Assert.That(tracker.ActiveReport.Speaker, Is.EqualTo("シスター"));
            Assert.That(tracker.ActiveReport.Priority, Is.EqualTo(AdjutantReportPriority.FrontlineCritical));

            // 損耗窓（4秒）が過ぎてHPが立て直されると回復→安定へ遷移する
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 90, 100, SquadTaskGroup.Defend, new Vector3(-8f, 0f, 4f));
            units[1] = MakeUnit(2, "shield", SummonRole.Vanguard, 90, 100, SquadTaskGroup.Defend, new Vector3(-7f, 0f, 4f));
            tracker.Evaluate(units, 8.5, inBattle: true, hasSister: true, sisterHpRatio: 1f);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Recovered));
            Assert.That(ContainsCue(tracker.AudioRequests, BattlefieldAudioCue.FrontlineRecovered), Is.True);

            tracker.Evaluate(units, 11.0, inBattle: true, hasSister: true, sisterHpRatio: 1f);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Stable));

            // 全滅で崩壊へ
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 0, 100, SquadTaskGroup.Defend, new Vector3(-8f, 0f, 4f), alive: false);
            units[1] = MakeUnit(2, "shield", SummonRole.Vanguard, 0, 100, SquadTaskGroup.Defend, new Vector3(-7f, 0f, 4f), alive: false);
            tracker.Evaluate(units, 12.0, inBattle: true, hasSister: true, sisterHpRatio: 1f);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Collapsed));
            Assert.That(tracker.ActiveReport.Priority, Is.EqualTo(AdjutantReportPriority.FrontlineCollapsed));
            Assert.That(ContainsCue(tracker.AudioRequests, BattlefieldAudioCue.FrontlineCollapsed), Is.True);
        }

        [Test]
        public void Evaluate_SisterSupportRaisesLossThresholdForStrainedState()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker();
            List<SquadUnitSample> units = new List<SquadUnitSample>
            {
                MakeUnit(1, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, Vector3.zero, sisterSupport: true)
            };

            tracker.Evaluate(units, 1.0, inBattle: true);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Stable));

            // シスター援護ありでは20%損耗（HP 80%）は安定のまま維持される
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 80, 100, SquadTaskGroup.Defend, Vector3.zero, sisterSupport: true);
            tracker.Evaluate(units, 2.0, inBattle: true);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Stable));
        }

        [Test]
        public void Evaluate_LocksTotalWarLayoutMidBattleAndPromotesApexUnit()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker();
            List<SquadUnitSample> fourUnits = new List<SquadUnitSample>
            {
                MakeUnit(1, "eng", SummonRole.Exploration, 100, 100, SquadTaskGroup.SupportAndUtility, Vector3.zero),
                MakeUnit(2, "eng", SummonRole.Exploration, 100, 100, SquadTaskGroup.SupportAndUtility, Vector3.zero),
                MakeUnit(3, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, Vector3.zero),
                MakeUnit(4, "sentinel", SummonRole.Apex, 100, 100, SquadTaskGroup.Attack, Vector3.zero)
            };

            tracker.Evaluate(fourUnits, 1.0, inBattle: true);
            Assert.That(tracker.HudMode, Is.EqualTo(BattlefieldHudMode.Individual));
            Assert.That(tracker.IndividualUnits.Count, Is.EqualTo(4));
            Assert.That(tracker.PromotedApexUnits, Is.Empty);

            // 5体目の増援で総力戦モードへ移行し、切り札が個別昇格する
            fourUnits.Add(MakeUnit(5, "archer", SummonRole.Marksman, 100, 100, SquadTaskGroup.Attack, Vector3.zero));
            tracker.Evaluate(fourUnits, 2.0, inBattle: true);
            Assert.That(tracker.HudMode, Is.EqualTo(BattlefieldHudMode.TotalWar));
            Assert.That(tracker.PromotedApexUnits.Count, Is.EqualTo(1));
            Assert.That(tracker.PromotedApexUnits[0].Role, Is.EqualTo(SummonRole.Apex));
            Assert.That(tracker.GroupCards.Count, Is.EqualTo(3));

            // 戦闘中に生存数が2体へ減っても総力戦レイアウトは固定されたまま
            List<SquadUnitSample> survivors = new List<SquadUnitSample> { fourUnits[0], fourUnits[3] };
            tracker.Evaluate(survivors, 3.0, inBattle: true);
            Assert.That(tracker.HudMode, Is.EqualTo(BattlefieldHudMode.TotalWar));

            // 戦闘終了後は生存する通常召喚（2体）が残っていても通常探索レイアウトへ復帰する
            tracker.Evaluate(survivors, 4.0, inBattle: false);
            Assert.That(tracker.HudMode, Is.EqualTo(BattlefieldHudMode.Individual));
            Assert.That(tracker.IndividualUnits.Count, Is.EqualTo(2));
        }

        [Test]
        public void Evaluate_ReassigningUnitsBetweenGroupsDoesNotTriggerFalseCollapseOrDoubleCount()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker();
            List<SquadUnitSample> units = new List<SquadUnitSample>
            {
                MakeUnit(1, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, new Vector3(-4f, 0f, 0f)),
                MakeUnit(2, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, new Vector3(-3f, 0f, 0f)),
                MakeUnit(3, "archer", SummonRole.Marksman, 100, 100, SquadTaskGroup.Attack, new Vector3(4f, 0f, 0f)),
                MakeUnit(4, "archer", SummonRole.Marksman, 100, 100, SquadTaskGroup.Attack, new Vector3(5f, 0f, 0f)),
                MakeUnit(5, "eng", SummonRole.Exploration, 100, 100, SquadTaskGroup.SupportAndUtility, Vector3.zero)
            };

            tracker.Evaluate(units, 1.0, inBattle: true, hasSister: true);
            Assert.That(tracker.TotalTrackedCount, Is.EqualTo(5));

            // 防衛組の2体が生存したまま攻撃組へ再割当されても「崩壊」にならず総数も5のまま
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Attack, new Vector3(2f, 0f, 0f));
            units[1] = MakeUnit(2, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Attack, new Vector3(3f, 0f, 0f));
            tracker.Evaluate(units, 1.5, inBattle: true, hasSister: true);

            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Stable));
            Assert.That(tracker.HasActiveReport, Is.False);
            Assert.That(ContainsCue(tracker.AudioRequests, BattlefieldAudioCue.FrontlineCollapsed), Is.False);
            Assert.That(tracker.TotalAliveCount, Is.EqualTo(5));
            Assert.That(tracker.TotalTrackedCount, Is.EqualTo(5));
            Assert.That(tracker.GroupCards.Count, Is.EqualTo(2));
        }

        [Test]
        public void Evaluate_DetectsRapidBurstDamageWithinHalfSecondBucket()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker();
            List<SquadUnitSample> units = new List<SquadUnitSample>
            {
                MakeUnit(1, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, Vector3.zero)
            };

            tracker.Evaluate(units, 1.0, inBattle: true);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Stable));

            // 0.2秒後（同一0.5秒バケット内）に一気に20%削られても劣勢を検知する
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 80, 100, SquadTaskGroup.Defend, Vector3.zero);
            tracker.Evaluate(units, 1.2, inBattle: true);
            Assert.That(tracker.GetGroupState(SquadTaskGroup.Defend), Is.EqualTo(FrontlineState.Strained));
        }

        [Test]
        public void Evaluate_EmitsSisterRetreatReportEvenAfterLowHpWarning()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker(reportCooldownSeconds: 10.0);
            List<SquadUnitSample> units = new List<SquadUnitSample>();

            tracker.Evaluate(units, 1.0, inBattle: true, hasSister: true, sisterHpRatio: 0.25f, sisterVanished: false);
            Assert.That(tracker.HasActiveReport, Is.True);
            Assert.That(tracker.ActiveReport.Text, Is.EqualTo("シスターの体力が危険です！"));
            Assert.That(tracker.ActiveReport.Speaker, Is.EqualTo("シスター"));

            // 直後に撤退した場合も別クールタイムキーで確実に撤退通知へ切り替わる
            tracker.Evaluate(units, 2.0, inBattle: true, hasSister: true, sisterHpRatio: 0f, sisterVanished: true);
            Assert.That(tracker.HasActiveReport, Is.True);
            Assert.That(tracker.ActiveReport.Text, Is.EqualTo("シスターが撤退しました！"));
            Assert.That(tracker.ActiveReport.Speaker, Is.Empty);
        }

        [Test]
        public void Evaluate_LimitsEdgeCrisisSignalsToTwoInTotalWarAndSuppressesInIndividualMode()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker();

            // 通常探索（2体）では危機でもエッジシグナルは出さない
            List<SquadUnitSample> small = new List<SquadUnitSample>
            {
                MakeUnit(1, "shield", SummonRole.Vanguard, 20, 100, SquadTaskGroup.Defend, new Vector3(-10f, 0f, 0f)),
                MakeUnit(2, "archer", SummonRole.Marksman, 20, 100, SquadTaskGroup.Attack, new Vector3(10f, 0f, 0f))
            };
            tracker.Evaluate(small, 1.0, inBattle: true);
            Assert.That(tracker.HudMode, Is.EqualTo(BattlefieldHudMode.Individual));
            Assert.That(tracker.EdgeSignals, Is.Empty);

            // 総力戦（5体・4グループすべて危機/崩壊）では最大2件に制限され、崩壊フラッシュが最優先される
            List<SquadUnitSample> large = new List<SquadUnitSample>
            {
                MakeUnit(1, "shield", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, new Vector3(-10f, 0f, 0f)),
                MakeUnit(2, "archer", SummonRole.Marksman, 25, 100, SquadTaskGroup.Attack, new Vector3(10f, 0f, 0f)),
                MakeUnit(3, "trick", SummonRole.Trickster, 15, 100, SquadTaskGroup.Follow, new Vector3(0f, 0f, -10f)),
                MakeUnit(4, "eng", SummonRole.Exploration, 28, 100, SquadTaskGroup.SupportAndUtility, new Vector3(0f, 0f, 10f)),
                MakeUnit(5, "shield2", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend, new Vector3(-9f, 0f, 0f))
            };
            tracker.Evaluate(large, 2.0, inBattle: true);
            Assert.That(tracker.HudMode, Is.EqualTo(BattlefieldHudMode.TotalWar));
            Assert.That(tracker.EdgeSignals.Count, Is.EqualTo(2));
            Assert.That(tracker.EdgeSignals[0].Group, Is.EqualTo(SquadTaskGroup.Follow));
            Assert.That(tracker.EdgeSignals[1].Group, Is.EqualTo(SquadTaskGroup.Attack));

            // 防衛組が全滅（崩壊）すると、崩壊フラッシュが先頭へ昇格し合計2件を保つ
            large[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 0, 100, SquadTaskGroup.Defend, new Vector3(-10f, 0f, 0f), alive: false);
            large[4] = MakeUnit(5, "shield2", SummonRole.Vanguard, 0, 100, SquadTaskGroup.Defend, new Vector3(-9f, 0f, 0f), alive: false);
            tracker.Evaluate(large, 2.5, inBattle: true);
            Assert.That(tracker.EdgeSignals.Count, Is.EqualTo(2));
            Assert.That(tracker.EdgeSignals[0].Group, Is.EqualTo(SquadTaskGroup.Defend));
            Assert.That(tracker.EdgeSignals[0].IsCollapseFlash, Is.True);
        }

        [Test]
        public void Reports_RespectPriorityCooldownAndFallbackSpeakerWhenSisterVanished()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker(reportCooldownSeconds: 10.0);
            List<SquadUnitSample> units = new List<SquadUnitSample>
            {
                MakeUnit(1, "shield", SummonRole.Vanguard, 25, 100, SquadTaskGroup.Defend, Vector3.zero)
            };

            // 危機報告が発生
            tracker.Evaluate(units, 1.0, inBattle: true, hasSister: true, sisterHpRatio: 0.8f, sisterVanished: false);
            Assert.That(tracker.HasActiveReport, Is.True);
            Assert.That(tracker.ActiveReport.Priority, Is.EqualTo(AdjutantReportPriority.FrontlineCritical));
            Assert.That(tracker.ActiveReport.Speaker, Is.EqualTo("シスター"));

            // より低優先度の目標進捗報告は上書きできない
            Assert.That(tracker.ReportObjectiveProgress("巻き上げ機が作動しました", 1.5), Is.False);
            Assert.That(tracker.ActiveReport.Priority, Is.EqualTo(AdjutantReportPriority.FrontlineCritical));

            // 最優先のシスター危機は即座に上書きする
            tracker.Evaluate(units, 2.0, inBattle: true, hasSister: true, sisterHpRatio: 0.25f, sisterVanished: false);
            Assert.That(tracker.ActiveReport.Priority, Is.EqualTo(AdjutantReportPriority.SisterCritical));

            // クールタイム内（10秒未満）の同一部隊・同一状態は再報告しない
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 90, 100, SquadTaskGroup.Defend, Vector3.zero);
            tracker.Evaluate(units, 6.5, inBattle: true, hasSister: true, sisterHpRatio: 0.9f, sisterVanished: false);
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 20, 100, SquadTaskGroup.Defend, Vector3.zero);
            tracker.Evaluate(units, 7.0, inBattle: true, hasSister: true, sisterHpRatio: 0.9f, sisterVanished: false);
            Assert.That(tracker.HasActiveReport, Is.False);

            // シスター撤退中は話者名なしのシステム戦況通知へフォールバックする
            units[0] = MakeUnit(1, "shield", SummonRole.Vanguard, 0, 100, SquadTaskGroup.Defend, Vector3.zero, alive: false);
            tracker.Evaluate(units, 12.0, inBattle: true, hasSister: true, sisterHpRatio: 0f, sisterVanished: true);
            Assert.That(tracker.HasActiveReport, Is.True);
            Assert.That(tracker.ActiveReport.Speaker, Is.Empty);
        }

        [Test]
        public void RecordFieldOrderReceipt_AggregatesPlayerOrdersIgnoresEnemyStaleIdsAndPreservesAudioCue()
        {
            BattlefieldSituationTracker tracker = new BattlefieldSituationTracker();
            ActorRef knight = new ActorRef(10, 1);
            ActorRef allyA = new ActorRef(20, 1);
            ActorRef allyB = new ActorRef(21, 1);
            ActorRef enemy = new ActorRef(30, 1);

            // 敵指揮官の号令は無視される
            tracker.RecordFieldOrderReceipt(new FieldOrderReceipt(1, 1, BroadcastAction.Rally,
                FieldOrderIssuer.EnemyCommander, enemy, enemy, FieldOrderReceiptStatus.Accepted), 1.0);
            Assert.That(tracker.HasOrderNotice, Is.False);

            // 騎士発令の防衛受理を2体分集計し、受理SEはEvaluate後にも1回だけ残る
            tracker.RecordFieldOrderReceipt(new FieldOrderReceipt(2, 1, BroadcastAction.DefendPoint,
                FieldOrderIssuer.Player, knight, allyA, FieldOrderReceiptStatus.Accepted), 1.0);
            tracker.RecordFieldOrderReceipt(new FieldOrderReceipt(2, 1, BroadcastAction.DefendPoint,
                FieldOrderIssuer.Player, knight, allyB, FieldOrderReceiptStatus.Accepted), 1.1);
            Assert.That(tracker.HasOrderNotice, Is.True);
            Assert.That(tracker.OrderNotice.Text, Is.EqualTo("ここを守れを受理 2体"));

            // 古い号令IDやCancelled応答は現在の集計を壊さない
            tracker.RecordFieldOrderReceipt(new FieldOrderReceipt(1, 1, BroadcastAction.Rally,
                FieldOrderIssuer.Player, knight, allyA, FieldOrderReceiptStatus.Failed), 1.15);
            tracker.RecordFieldOrderReceipt(new FieldOrderReceipt(2, 1, BroadcastAction.DefendPoint,
                FieldOrderIssuer.Player, knight, allyA, FieldOrderReceiptStatus.Cancelled), 1.16);
            Assert.That(tracker.OrderNotice.Text, Is.EqualTo("ここを守れを受理 2体"));

            tracker.Evaluate(new List<SquadUnitSample>(), 1.2, inBattle: true);
            Assert.That(ContainsCue(tracker.AudioRequests, BattlefieldAudioCue.OrderAccepted), Is.True);

            // 完了・失敗も文言更新される
            tracker.RecordFieldOrderReceipt(new FieldOrderReceipt(2, 2, BroadcastAction.DefendPoint,
                FieldOrderIssuer.Player, knight, allyA, FieldOrderReceiptStatus.Completed), 2.0);
            Assert.That(tracker.OrderNotice.Text, Is.EqualTo("ここを守れを完了"));

            tracker.RecordFieldOrderReceipt(new FieldOrderReceipt(3, 3, BroadcastAction.FocusFire,
                FieldOrderIssuer.Player, knight, allyA, FieldOrderReceiptStatus.Failed), 2.5);
            Assert.That(tracker.OrderNotice.Text, Is.EqualTo("集中攻撃が失敗"));
        }

        private static SquadUnitSample MakeUnit(
            int id,
            string species,
            SummonRole role,
            int hp,
            int maxHp,
            SquadTaskGroup group,
            Vector3 position,
            bool alive = true,
            bool sisterSupport = false,
            bool breakthrough = false)
        {
            return new SquadUnitSample(
                new ActorRef(id, 1),
                species,
                species,
                role,
                false,
                hp,
                maxHp,
                alive,
                group,
                position,
                sisterSupport,
                breakthrough);
        }

        private static bool ContainsCue(IReadOnlyList<BattlefieldAudioRequest> requests, BattlefieldAudioCue cue)
        {
            for (int i = 0; i < requests.Count; i++)
            {
                if (requests[i].Cue == cue) { return true; }
            }
            return false;
        }
    }
}
