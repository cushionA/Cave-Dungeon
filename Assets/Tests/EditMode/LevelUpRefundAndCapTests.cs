using NUnit.Framework;
using UnityEngine;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// Refund API (特殊アイテム消費前提) と各ステータス上限値設定 (動的最大レベル算出) の
    /// テスト群。
    /// </summary>
    public class LevelUpRefundAndCapTests
    {
        [Test]
        public void LevelAndPointLimits_UseActiveConfigAndOnlyAllocatedPoints()
        {
            LevelUpConfig config = ScriptableObject.CreateInstance<LevelUpConfig>();
            try
            {
                config.maxLevel = 2;
                LevelUpLogic logic = new LevelUpLogic(1, config);
                int[] caps = { 2, 0, 0, 1, 0, 0 };
                Assert.AreEqual(100, logic.GetExpForNextLevel());
                Assert.IsFalse(logic.CanAllocatePoint(StatType.Vit, caps));
                Assert.AreEqual(1, logic.AddExp(200));
                Assert.AreEqual(0, logic.GetExpForNextLevel());
                Assert.IsFalse(logic.CanAllocatePoint((StatType)255, caps));
                Assert.IsTrue(logic.CanAllocatePoint(StatType.Vit, caps));
                Assert.IsTrue(logic.AllocatePoint(StatType.Vit, caps));
                Assert.IsFalse(logic.CanAllocatePoint(StatType.Vit, caps));
                Assert.IsFalse(logic.AllocatePoint(StatType.Vit, caps));
                Assert.AreEqual(2, logic.AvailablePoints);
                Assert.IsTrue(logic.CanAllocatePoint(StatType.Str, caps));
                Assert.IsTrue(logic.AllocatePoint(StatType.Str, caps));
                Assert.IsTrue(logic.AllocatePoint(StatType.Str, caps));
                Assert.IsFalse(logic.CanAllocatePoint(StatType.Str));
                Assert.IsTrue(logic.RefundStatus(StatType.Vit, 1));
                Assert.IsTrue(logic.CanAllocatePoint(StatType.Vit, caps));
            }
            finally { Object.DestroyImmediate(config); }
        }

        // ─────────────────────────────────────────────
        //  Refund API テスト
        // ─────────────────────────────────────────────

        [Test]
        public void LevelUpLogic_RefundAllStatusPoints_WhenStrAllocated_ResetsStatsAndRestoresPoints()
        {
            LevelUpLogic logic = new LevelUpLogic(1);
            // Lv1 → Lv6 で 5 * 3 = 15 pts
            for (int i = 0; i < 5; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }
            // 5 pts を Str に振る
            for (int i = 0; i < 5; i++)
            {
                Assert.IsTrue(logic.AllocatePoint(StatType.Str));
            }

            int levelBefore = logic.Level;
            int expectedPointsAfterRefund = levelBefore * LevelUpLogic.k_PointsPerLevel;

            logic.RefundAllStatusPoints();

            Assert.AreEqual(0, logic.AllocatedStats.str, "Str は 0 に戻る");
            Assert.AreEqual(0, logic.AllocatedStats.dex);
            Assert.AreEqual(0, logic.AllocatedStats.intel);
            Assert.AreEqual(0, logic.AllocatedStats.vit);
            Assert.AreEqual(0, logic.AllocatedStats.mnd);
            Assert.AreEqual(0, logic.AllocatedStats.end);
            Assert.AreEqual(expectedPointsAfterRefund, logic.AvailablePoints,
                "振れるポイントは level * k_PointsPerLevel に復元される");
        }

        [Test]
        public void LevelUpLogic_RefundStatus_WhenValidPoints_ReducesStatAndRestoresPoints()
        {
            LevelUpLogic logic = new LevelUpLogic(1);
            // Lv1 → Lv6 で 15 pts
            for (int i = 0; i < 5; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }
            // 5 pts を Str に振る
            for (int i = 0; i < 5; i++)
            {
                logic.AllocatePoint(StatType.Str);
            }

            int availableBefore = logic.AvailablePoints;

            bool success = logic.RefundStatus(StatType.Str, 3);

            Assert.IsTrue(success);
            Assert.AreEqual(2, logic.AllocatedStats.str, "Str が 3 減って 2");
            Assert.AreEqual(availableBefore + 3, logic.AvailablePoints,
                "振れるポイントが 3 増える");
        }

        [Test]
        public void LevelUpLogic_RefundStatus_WhenNegativePoints_ReturnsFalse()
        {
            LevelUpLogic logic = new LevelUpLogic(1);
            for (int i = 0; i < 5; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }
            logic.AllocatePoint(StatType.Str);
            int strBefore = logic.AllocatedStats.str;
            int availableBefore = logic.AvailablePoints;

            bool success = logic.RefundStatus(StatType.Str, -1);

            Assert.IsFalse(success, "負ポイント refund は失敗する");
            Assert.AreEqual(strBefore, logic.AllocatedStats.str, "状態は変更されない");
            Assert.AreEqual(availableBefore, logic.AvailablePoints);
        }

        [Test]
        public void LevelUpLogic_RefundStatus_WhenPointsExceedAllocated_ReturnsFalse()
        {
            LevelUpLogic logic = new LevelUpLogic(1);
            for (int i = 0; i < 5; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }
            logic.AllocatePoint(StatType.Str);
            logic.AllocatePoint(StatType.Str);
            // Str = 2
            int strBefore = logic.AllocatedStats.str;
            int availableBefore = logic.AvailablePoints;

            bool success = logic.RefundStatus(StatType.Str, 3);

            Assert.IsFalse(success, "振り分け済みを超える refund は失敗");
            Assert.AreEqual(strBefore, logic.AllocatedStats.str,
                "失敗時は状態を変更しない");
            Assert.AreEqual(availableBefore, logic.AvailablePoints);
        }

        [Test]
        public void LevelUpLogic_RefundStatus_WhenZeroPoints_ReturnsTrueAndDoesNotChangeState()
        {
            LevelUpLogic logic = new LevelUpLogic(1);
            for (int i = 0; i < 5; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }
            logic.AllocatePoint(StatType.Vit);
            int vitBefore = logic.AllocatedStats.vit;
            int availableBefore = logic.AvailablePoints;

            bool success = logic.RefundStatus(StatType.Vit, 0);

            Assert.IsTrue(success, "0 ポイント refund は no-op で成功");
            Assert.AreEqual(vitBefore, logic.AllocatedStats.vit);
            Assert.AreEqual(availableBefore, logic.AvailablePoints);
        }

        [Test]
        public void LevelUpLogic_RefundAllStatusPoints_AfterNoAllocation_RestoresToZeroBaseline()
        {
            // 1Lv でポイント未取得の状態で呼んでも安全
            LevelUpLogic logic = new LevelUpLogic(1);
            logic.RefundAllStatusPoints();

            Assert.AreEqual(0, logic.AllocatedStats.str);
            Assert.AreEqual(1 * LevelUpLogic.k_PointsPerLevel, logic.AvailablePoints,
                "level=1 なら 1 * k_PointsPerLevel = 3 に復元");
        }

        // ─────────────────────────────────────────────
        //  ステータス上限値 (cap) テスト
        // ─────────────────────────────────────────────

        [Test]
        public void LevelUpLogic_AllocatePoint_WhenCapReached_ReturnsFalse()
        {
            // statCaps.Str = 10 の想定で 10 回まで振れるが 11 回目は失敗する
            int[] caps = new int[] { 10, 99, 99, 99, 99, 99 };

            LevelUpLogic logic = new LevelUpLogic(1);
            // 十分なレベルで振れるポイントを確保 (Lv15 で 14*3 = 42 pts)
            for (int i = 0; i < 14; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }

            for (int i = 0; i < 10; i++)
            {
                bool ok = logic.AllocatePoint(StatType.Str, caps);
                Assert.IsTrue(ok, $"{i + 1} 回目の Str 振り分けは成功するはず");
            }

            bool overflow = logic.AllocatePoint(StatType.Str, caps);
            Assert.IsFalse(overflow, "Str cap (=10) を超える 11 回目は失敗する");
            Assert.AreEqual(10, logic.AllocatedStats.str, "Str は cap の 10 に留まる");
        }

        [Test]
        public void LevelUpLogic_AllocatePoint_WhenCapReached_AvailablePointsPreserved()
        {
            int[] caps = new int[] { 1, 99, 99, 99, 99, 99 };
            LevelUpLogic logic = new LevelUpLogic(1);
            for (int i = 0; i < 2; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }
            // 1 回振って cap 到達
            logic.AllocatePoint(StatType.Str, caps);
            int availableBefore = logic.AvailablePoints;

            bool success = logic.AllocatePoint(StatType.Str, caps);

            Assert.IsFalse(success);
            Assert.AreEqual(availableBefore, logic.AvailablePoints,
                "cap 到達で失敗した場合、振れるポイントは消費されない");
        }

        [Test]
        public void LevelUpLogic_AllocatePoint_WithNullCaps_DoesNotEnforceCap()
        {
            // 後方互換: statCaps = null なら上限チェックしない
            LevelUpLogic logic = new LevelUpLogic(1);
            for (int i = 0; i < 10; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }

            for (int i = 0; i < 20; i++)
            {
                bool ok = logic.AllocatePoint(StatType.Str, null);
                Assert.IsTrue(ok, "null caps なら cap チェックしない");
            }

            Assert.AreEqual(20, logic.AllocatedStats.str);
        }

        [Test]
        public void LevelCap_StatTotalsLimitAwardsAndFullRefund()
        {
            var logic = new LevelUpLogic();
            int[] caps = { 1, 2, 0, 2, 0, 0 };
            logic.SetStatCapsResolver(() => caps);
            Assert.AreEqual(5, logic.MaxLevel);
            Assert.AreEqual(1, logic.AddExp(100));
            Assert.IsTrue(logic.AllocatePoint(StatType.Str));
            Assert.IsFalse(logic.AllocatePoint(StatType.Str));
            Assert.AreEqual(1, logic.AddExp(200));
            Assert.AreEqual(4, logic.AvailablePoints);
            Assert.AreEqual(2, logic.AddExp(int.MaxValue));
            Assert.AreEqual(0, logic.GetExpForNextLevel());
            Assert.AreEqual(4, logic.AvailablePoints);
            logic.RefundAllStatusPoints();
            Assert.AreEqual(5, logic.AvailablePoints);
            Assert.Throws<System.FormatException>(() => ((ISaveableLoadPreflight)logic).ValidateLoad(
                new LevelUpSaveData { level = 5, availablePoints = 6 }));
        }

        [Test]
        public void LevelCap_HandlesEmptyAndOverflowingTotals()
        {
            Assert.AreEqual(1, LevelUpLogic.GetEffectiveMaxLevel(new int[6]));
            Assert.AreEqual(int.MaxValue, LevelUpLogic.GetEffectiveMaxLevel(new[] { int.MaxValue, 1, 2, 3, 4, 5 }));
        }

        [Test]
        public void LevelUpLogic_GetEffectiveMaxLevel_WithNullCaps_ReturnsHardCap()
        {
            int effective = LevelUpLogic.GetEffectiveMaxLevel(null);
            Assert.AreEqual(LevelUpLogic.k_MaxLevel, effective,
                "caps=null は上限未設定扱いでハードキャップを返す");
        }

        [Test]
        public void LevelUpLogic_GetEffectiveMaxLevel_WithShortArray_ReturnsHardCap()
        {
            // 6 要素未満は不正扱い
            int[] caps = new int[] { 10, 10, 10 };

            int effective = LevelUpLogic.GetEffectiveMaxLevel(caps);

            Assert.AreEqual(LevelUpLogic.k_MaxLevel, effective);
        }

        [Test]
        public void LevelUpLogic_GetEffectiveMaxLevel_TreatsNegativeCapsAsZero()
        {
            // 不正値に対する防御: 負値は 0 として扱う
            int[] caps = new int[] { -5, 10, 10, 10, 10, 10 };

            int effective = LevelUpLogic.GetEffectiveMaxLevel(caps);

            Assert.AreEqual(50, effective);
        }

        [TearDown]
        public void ResetLevelUpConfig()
        {
            // 他テストへ影響しないよう SO デフォルトをクリア
            LevelUpLogic.SetDefaultConfig(null);
        }

        [Test]
        public void LevelCap_UsesConfigOnlyWhenStatCapsAreMissing()
        {
            LevelUpConfig config = ScriptableObject.CreateInstance<LevelUpConfig>();
            try
            {
                config.maxLevel = 50;
                LevelUpLogic.SetDefaultConfig(config);
                Assert.AreEqual(50, LevelUpLogic.GetEffectiveMaxLevel(null));
                Assert.AreEqual(594, LevelUpLogic.GetEffectiveMaxLevel(new[] { 99, 99, 99, 99, 99, 99 }));
            }
            finally { Object.DestroyImmediate(config); }
        }

        [Test]
        public void LevelUpLogic_GetEffectiveMaxLevel_FallsBackToDefaultWhenConfigNull()
        {
            LevelUpLogic.SetDefaultConfig(null);

            int effective = LevelUpLogic.GetEffectiveMaxLevel(null);
            Assert.AreEqual(LevelUpLogic.k_MaxLevel, effective,
                "SO 未設定時は k_DefaultMaxLevel (= k_MaxLevel) フォールバック");
        }

        // ─────────────────────────────────────────────
        //  Refund × Cap 交互シナリオ
        // ─────────────────────────────────────────────

        [Test]
        public void LevelUpLogic_AfterRefund_CanReallocateWithinCap()
        {
            int[] caps = new int[] { 3, 99, 99, 99, 99, 99 };
            LevelUpLogic logic = new LevelUpLogic(1);
            for (int i = 0; i < 5; i++)
            {
                logic.AddExp(logic.GetExpForNextLevel());
            }

            // Str cap (=3) まで振る
            for (int i = 0; i < 3; i++)
            {
                logic.AllocatePoint(StatType.Str, caps);
            }
            Assert.IsFalse(logic.AllocatePoint(StatType.Str, caps),
                "cap 到達で失敗");

            // Refund で 0 に戻す
            logic.RefundAllStatusPoints();

            // 再度振れる
            bool ok = logic.AllocatePoint(StatType.Str, caps);
            Assert.IsTrue(ok, "Refund 後は再び Str に振れる");
            Assert.AreEqual(1, logic.AllocatedStats.str);
        }
    }
}
