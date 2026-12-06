using System;
using System.Diagnostics;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class EncounterCommandSummary3DTests
    {
        private static readonly ActorRef s_AlliedCommander = new(1, 1);
        private static readonly ActorRef s_SecondAlliedCommander = new(2, 1);
        private static readonly ActorRef s_EnemyCommander = new(3, 1);
        private static readonly ActorRef s_SecondEnemyCommander = new(4, 1);

        [Test]
        public void Capture_TwoFactions_KeepsSquadCountsPositionsAndHealthSeparate()
        {
            EncounterCommandSummary3D summary = new();
            Assert.IsTrue(summary.TryBeginCapture(10d));
            summary.AddParticipant(CharacterBelong.Ally, s_AlliedCommander, new Vector3(100_000f, 1f, 10f), 0.5f, true);
            summary.AddParticipant(CharacterBelong.Ally, s_AlliedCommander, new Vector3(100_004f, 3f, 10f), 1f, false);
            summary.AddParticipant(CharacterBelong.Enemy, s_EnemyCommander, new Vector3(5f, 1f, -3f), 0.25f, true);
            summary.CompleteCapture();

            SquadSummary ally = summary.SquadFor(CharacterBelong.Ally, s_AlliedCommander);
            Assert.AreEqual(new Vector3(100_002f, 2f, 10f), ally.Center);
            Assert.AreEqual(2f, ally.Spread);
            Assert.AreEqual(2, ally.Count);
            Assert.AreEqual(1, ally.EngagedCount);
            Assert.AreEqual(0.75f, ally.AverageHp);
            SquadSummary enemy = summary.SquadFor(CharacterBelong.Enemy, s_EnemyCommander);
            Assert.AreEqual(new Vector3(5f, 1f, -3f), enemy.Center);
            Assert.AreEqual(0f, enemy.Spread);
            Assert.AreEqual(1, enemy.Count);
            Assert.AreEqual(1, enemy.EngagedCount);
            Assert.AreEqual(0.25f, enemy.AverageHp);
        }

        [Test]
        public void Capture_MultipleCommanders_SplitsSquadsButCombinesFactionPresence()
        {
            ActorRef replacement = new(s_AlliedCommander.Hash, s_AlliedCommander.Generation + 1);
            ActorRef invalidCommander = new(s_AlliedCommander.Hash, 0);
            Vector3 position = new(0.5f, 0f, 0.5f);
            EncounterCommandSummary3D summary = new();
            Assert.IsTrue(summary.TryBeginCapture(0d));
            summary.AddParticipant(CharacterBelong.Ally, s_AlliedCommander, position, 0.5f, true);
            summary.AddParticipant(CharacterBelong.Ally, s_SecondAlliedCommander, position, 0.25f, false);
            summary.AddParticipant(CharacterBelong.Ally, s_SecondAlliedCommander, position, 0.75f, false);
            summary.AddParticipant(CharacterBelong.Ally, replacement, position, 1f, false);
            summary.AddParticipant(CharacterBelong.Ally, default, position, 1f, false);
            summary.AddParticipant(CharacterBelong.Ally, invalidCommander, position, 1f, false);
            summary.CompleteCapture();

            SquadSummary first = summary.SquadFor(CharacterBelong.Ally, s_AlliedCommander);
            Assert.AreEqual(1, first.Count);
            Assert.AreEqual(1, first.EngagedCount);
            Assert.AreEqual(0.5f, first.AverageHp);
            SquadSummary second = summary.SquadFor(CharacterBelong.Ally, s_SecondAlliedCommander);
            Assert.AreEqual(2, second.Count);
            Assert.AreEqual(0, second.EngagedCount);
            Assert.AreEqual(0.5f, second.AverageHp);
            Assert.AreEqual(1f, summary.SquadFor(CharacterBelong.Ally, replacement).AverageHp);
            Assert.AreEqual(2, summary.SquadFor(CharacterBelong.Ally, default).Count);
            Assert.AreEqual(2, summary.SquadFor(CharacterBelong.Ally, invalidCommander).Count);
            Assert.AreEqual(0, summary.SquadFor(CharacterBelong.Enemy, s_AlliedCommander).Count);
            Assert.IsTrue(summary.InfluenceFor(CharacterBelong.Ally).TryGetCell(position, out FactionInfluenceCell cell));
            Assert.AreEqual(6, cell.Presence);

            Assert.IsTrue(summary.TryBeginCapture(0.25d));
            summary.AddParticipant(CharacterBelong.Ally, replacement, position, 0.8f, true);
            summary.CompleteCapture();

            Assert.AreEqual(0, summary.SquadFor(CharacterBelong.Ally, s_AlliedCommander).Count);
            Assert.AreEqual(1, summary.SquadFor(CharacterBelong.Ally, replacement).Count);
            Assert.AreEqual(0, summary.SquadFor(CharacterBelong.Ally, default).Count);
        }

        [Test]
        public void Capture_ThreatUsesTheReportingFactionAndReportedCell()
        {
            Vector3 reported = new(-0.1f, 0f, -0.1f);
            Vector3 sameCell = new(-1.99f, 10f, -1.99f);
            Vector3 actualEnemy = new(0.1f, 0f, 0.1f);
            EncounterCommandSummary3D summary = new();
            Assert.IsTrue(summary.TryBeginCapture(0d));
            summary.AddParticipant(CharacterBelong.Ally, s_AlliedCommander, sameCell, 1f, false);
            summary.AddParticipant(CharacterBelong.Enemy, s_EnemyCommander, actualEnemy, 1f, false);
            summary.AddThreat(CharacterBelong.Ally, reported);
            summary.AddThreat(CharacterBelong.Ally, sameCell);
            summary.CompleteCapture();

            FactionInfluenceView ally = summary.InfluenceFor(CharacterBelong.Ally);
            FactionInfluenceView enemy = summary.InfluenceFor(CharacterBelong.Enemy);
            Assert.IsTrue(ally.TryGetCell(reported, out FactionInfluenceCell allyCell));
            Assert.AreEqual(1, allyCell.Presence);
            Assert.AreEqual(2, allyCell.Threat);
            Assert.IsFalse(ally.TryGetCell(actualEnemy, out _));
            Assert.IsFalse(enemy.TryGetCell(reported, out _));
            Assert.IsTrue(enemy.TryGetCell(actualEnemy, out FactionInfluenceCell ownCell));
            Assert.AreEqual(1, ownCell.Presence);
            Assert.AreEqual(0, ownCell.Threat);
        }

        [Test]
        public void Capture_ThrottlesAndClearsRowsWhenAnEncounterResets()
        {
            EncounterCommandSummary3D summary = new();
            Assert.IsTrue(summary.TryBeginCapture(1d));
            summary.AddParticipant(CharacterBelong.Ally, s_AlliedCommander, Vector3.zero, 1f, false);
            summary.AddThreat(CharacterBelong.Enemy, Vector3.zero);
            summary.CompleteCapture();

            Assert.IsFalse(summary.TryBeginCapture(1.24d));
            Assert.AreEqual(1, summary.SquadFor(CharacterBelong.Ally, s_AlliedCommander).Count);
            Assert.IsTrue(summary.InfluenceFor(CharacterBelong.Enemy).TryGetCell(Vector3.zero, out _));
            Assert.IsTrue(summary.TryBeginCapture(1.25d));
            summary.CompleteCapture();
            Assert.AreEqual(0, summary.SquadFor(CharacterBelong.Ally, s_AlliedCommander).Count);
            Assert.IsFalse(summary.InfluenceFor(CharacterBelong.Enemy).TryGetCell(Vector3.zero, out _));

            summary.Clear();
            Assert.IsTrue(summary.TryBeginCapture(1.25d));
            summary.AddParticipant(CharacterBelong.Ally, s_AlliedCommander, Vector3.zero, 1f, false);
            summary.CompleteCapture();
            summary.Clear();
            Assert.AreEqual(0, summary.SquadFor(CharacterBelong.Ally, s_AlliedCommander).Count);
            Assert.IsFalse(summary.InfluenceFor(CharacterBelong.Ally).TryGetCell(Vector3.zero, out _));
        }

        [Test]
        [Explicit("16対32の集計をセル幅と更新間隔別に比較する計測")]
        public void Capture_16Vs32_MeasuresCellCountsTimeAndWarmAllocations()
        {
            foreach (float cellSize in new[] { 1f, 2f, 4f })
            {
                MeasureCapture(cellSize, 0.25d);
                MeasureCapture(cellSize, 0.5d);
            }
        }

        private static void MeasureCapture(float cellSize, double captureInterval)
        {
            const int samples = 8192;
            const int warmup = 512;
            const double fixedDeltaTime = 0.02d;
            EncounterCommandSummary3D summary = new(cellSize, captureInterval);
            for (int i = 0; i < warmup; i++)
            {
                CaptureBattle(summary, i * fixedDeltaTime);
            }

            int captures = 0;
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = warmup; i < warmup + samples; i++)
            {
                if (CaptureBattle(summary, i * fixedDeltaTime))
                {
                    captures++;
                }
            }
            long elapsed = Stopwatch.GetTimestamp() - start;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            int alliedCells = summary.InfluenceFor(CharacterBelong.Ally).OccupiedCellCount;
            int enemyCells = summary.InfluenceFor(CharacterBelong.Enemy).OccupiedCellCount;
            double microseconds = elapsed * 1_000_000d / Stopwatch.Frequency;
            double frequency = captures / (samples * fixedDeltaTime);

            TestContext.WriteLine($"16対32 / セル {cellSize:F0}m / {frequency:F2} Hz / 1集計 {microseconds / captures:F2} µs / 1固定更新 {microseconds / samples:F2} µs / 味方 {alliedCells}セル / 敵 {enemyCells}セル / 暖機後GC {allocated} B");
            Assert.AreEqual(8, summary.SquadFor(CharacterBelong.Ally, s_AlliedCommander).Count);
            Assert.AreEqual(8, summary.SquadFor(CharacterBelong.Ally, s_SecondAlliedCommander).Count);
            Assert.AreEqual(16, summary.SquadFor(CharacterBelong.Enemy, s_EnemyCommander).Count);
            Assert.AreEqual(16, summary.SquadFor(CharacterBelong.Enemy, s_SecondEnemyCommander).Count);
            Assert.AreEqual(0L, allocated);
        }

        private static bool CaptureBattle(EncounterCommandSummary3D summary, double time)
        {
            if (!summary.TryBeginCapture(time))
            {
                return false;
            }

            for (int i = 0; i < 16; i++)
            {
                Vector3 position = new(i % 4 * 1.5f, 0f, i / 4 * 1.5f);
                ActorRef commander = i < 8 ? s_AlliedCommander : s_SecondAlliedCommander;
                summary.AddParticipant(CharacterBelong.Ally, commander, position, 1f, true);
                summary.AddThreat(CharacterBelong.Enemy, position);
            }
            for (int i = 0; i < 32; i++)
            {
                Vector3 position = new(i % 8 * 1.5f + 12f, 0f, i / 8 * 1.5f);
                ActorRef commander = i < 16 ? s_EnemyCommander : s_SecondEnemyCommander;
                summary.AddParticipant(CharacterBelong.Enemy, commander, position, 1f, true);
                summary.AddThreat(CharacterBelong.Ally, position);
            }
            summary.CompleteCapture();
            return true;
        }
    }
}
