using Game.Core;
using NUnit.Framework;

namespace Game.Tests.EditMode
{
    /// <summary>探索・戦闘中に保存済みの戦術プリセットを前後へ切り替える選択（#345）。</summary>
    public class TacticalPresetCycleTests
    {
        private static CompanionAIConfig[] Presets(params string[] ids)
        {
            CompanionAIConfig[] presets = new CompanionAIConfig[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                presets[i] = new CompanionAIConfig { configId = ids[i], configName = "戦術" + ids[i] };
            }
            return presets;
        }

        [TestCase("a", 1, "b")]
        [TestCase("b", 1, "c")]
        [TestCase("c", 1, "a")]
        [TestCase("a", -1, "c")]
        [TestCase("c", -1, "b")]
        [TestCase("b", 3, "c")]
        [TestCase("b", -5, "a")]
        public void TacticalPresetCycle_FromSavedPreset_SelectsNeighborAndWraps(string current, int step, string expected)
        {
            Assert.IsTrue(TacticalPresetCycle.TryStep(Presets("a", "b", "c"), current, step, out CompanionAIConfig selected));
            Assert.AreEqual(expected, selected.configId);
            Assert.AreEqual("戦術" + expected, selected.configName);
        }

        [TestCase(null, 1, "a")]
        [TestCase("", 1, "a")]
        [TestCase("deleted", 1, "a")]
        [TestCase(null, -1, "c")]
        [TestCase("deleted", -1, "c")]
        public void TacticalPresetCycle_WhenCurrentIsNotAPreset_StartsFromEnd(string current, int step, string expected)
        {
            Assert.IsTrue(TacticalPresetCycle.TryStep(Presets("a", "b", "c"), current, step, out CompanionAIConfig selected));
            Assert.AreEqual(expected, selected.configId);
        }

        [Test]
        public void TacticalPresetCycle_WithNothingToSwitch_ReturnsFalse()
        {
            Assert.IsFalse(TacticalPresetCycle.TryStep(null, "a", 1, out _));
            Assert.IsFalse(TacticalPresetCycle.TryStep(Presets(), null, 1, out _));
            Assert.IsFalse(TacticalPresetCycle.TryStep(Presets("a", "b"), "a", 0, out _));
            Assert.IsFalse(TacticalPresetCycle.TryStep(Presets("a"), "a", 1, out _));
            Assert.IsTrue(TacticalPresetCycle.TryStep(Presets("a"), null, -1, out CompanionAIConfig only));
            Assert.AreEqual("a", only.configId);
        }

        [Test]
        public void TacticalPresetCycle_SelectedPreset_IsACopy()
        {
            CompanionAIConfig[] presets = Presets("a", "b");
            presets[1].modes = new[] { new AIMode { modeName = "攻め" } };
            Assert.IsTrue(TacticalPresetCycle.TryStep(presets, "a", 1, out CompanionAIConfig selected));
            selected.modes[0].modeName = "変更";
            Assert.AreEqual("攻め", presets[1].modes[0].modeName);
        }

        [Test]
        public void Integration_TacticalPresetCycle_ConfirmedPresetContinuesAfterSaveAndLoad()
        {
            SaveManager saves = new SaveManager();
            using ExpeditionCompanionAISettings settings = new ExpeditionCompanionAISettings();
            saves.Register(settings);
            string first = settings.Tactics.Save("近接", new CompanionAIConfig { modes = new[] { new AIMode { modeName = "近接" } } });
            string second = settings.Tactics.Save("回復", new CompanionAIConfig { modes = new[] { new AIMode { modeName = "回復" } } });
            settings.SetConfirmed("sister", new CompanionAIConfig { configName = "現在の戦術" });

            // 確定戦術がプリセットと結びつかないので、次は先頭から選ぶ。選んだだけでは確定戦術を変えない。
            Assert.IsTrue(settings.TrySelectAdjacentPreset("sister", 1, out CompanionAIConfig selected));
            Assert.AreEqual(first, selected.configId);
            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig unchanged));
            Assert.AreEqual("現在の戦術", unchanged.configName);

            settings.SetConfirmed("sister", selected);
            Assert.IsNotNull(saves.Save(0));
            settings.SetConfirmed("sister", new CompanionAIConfig());
            Assert.IsTrue(saves.Load(0));

            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig restored));
            Assert.AreEqual(first, restored.configId);
            Assert.AreEqual("近接", restored.modes[0].modeName);
            Assert.IsTrue(settings.TrySelectAdjacentPreset("sister", 1, out CompanionAIConfig next));
            Assert.AreEqual(second, next.configId);
            Assert.AreEqual("回復", next.configName);
            Assert.IsTrue(settings.TrySelectAdjacentPreset("sister", -1, out CompanionAIConfig previous));
            Assert.AreEqual(second, previous.configId);
        }

        [Test]
        public void Integration_TacticalPresetCycle_DeletedCurrentPreset_StartsFromEnds()
        {
            using ExpeditionCompanionAISettings settings = new ExpeditionCompanionAISettings();
            string first = settings.Tactics.Save("近接", new CompanionAIConfig());
            string second = settings.Tactics.Save("回復", new CompanionAIConfig());
            Assert.IsTrue(settings.TrySelectAdjacentPreset("sister", 1, out CompanionAIConfig selected));
            settings.SetConfirmed("sister", selected);
            Assert.IsTrue(settings.Tactics.Delete(first));

            Assert.IsTrue(settings.TrySelectAdjacentPreset("sister", -1, out CompanionAIConfig last));
            Assert.AreEqual(second, last.configId);
            settings.SetConfirmed("sister", last);
            Assert.IsFalse(settings.TrySelectAdjacentPreset("sister", 1, out _));
        }
    }
}
