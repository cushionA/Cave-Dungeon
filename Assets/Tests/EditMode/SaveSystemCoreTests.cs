using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Game.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.EditMode
{
    public class SaveSystemCoreTests
    {
        private class MockSaveable : ISaveable
        {
            public string SaveId { get; set; }
            public int Value { get; set; }
            public int? RejectedValue { get; set; }
            public MockSaveable Dependency { get; set; }
            public int DeserializationCount { get; private set; }
            public object Serialize() => Value;
            public void Deserialize(object data)
            {
                DeserializationCount++;
                if (Dependency != null && Dependency.Value != (int)data)
                {
                    throw new InvalidOperationException("Dependency must be restored first");
                }
                Value = (int)data;
                if (Value == RejectedValue) { throw new InvalidOperationException("Rejected saved value"); }
            }
        }

        private sealed class ValidatingSaveable : MockSaveable, ISaveableLoadPreflight
        {
            public void ValidateLoad(object data)
            {
                if ((int)data == RejectedValue) { throw new InvalidOperationException("Rejected before restore"); }
            }
        }

        private SaveManager _saveManager;

        [SetUp]
        public void SetUp()
        {
            _saveManager = new SaveManager();
        }

        [Test]
        public void SaveManager_Save_StoresData()
        {
            MockSaveable saveable = new MockSaveable { SaveId = "test", Value = 10 };
            _saveManager.Register(saveable);

            _saveManager.Save(0);

            Assert.IsTrue(_saveManager.HasSaveData(0));
        }

        [Test]
        public void SaveManager_Load_RestoresData()
        {
            MockSaveable saveable = new MockSaveable { SaveId = "test", Value = 42 };
            _saveManager.Register(saveable);
            _saveManager.Save(0);

            saveable.Value = 0;
            bool result = _saveManager.Load(0);

            Assert.IsTrue(result);
            Assert.AreEqual(42, saveable.Value);
        }

        [Test]
        public void SaveManager_HasSaveData_ReturnsFalseForEmptySlot()
        {
            Assert.IsFalse(_saveManager.HasSaveData(0));
            Assert.IsFalse(_saveManager.HasSaveData(1));
            Assert.IsFalse(_saveManager.HasSaveData(2));
        }

        [Test]
        public void SaveManager_Save_OverwritesExistingSlot()
        {
            MockSaveable saveable = new MockSaveable { SaveId = "test", Value = 10 };
            _saveManager.Register(saveable);
            _saveManager.Save(0);

            saveable.Value = 99;
            _saveManager.Save(0);

            saveable.Value = 0;
            _saveManager.Load(0);

            Assert.AreEqual(99, saveable.Value);
        }

        [Test]
        public void SaveManager_Load_InvalidSlot_ReturnsFalse()
        {
            Assert.IsFalse(_saveManager.Load(-1));
            Assert.IsFalse(_saveManager.Load(SaveManager.k_MaxSlots));
            Assert.IsFalse(_saveManager.Load(100));
        }

        [Test]
        public void SaveManager_Load_WhenSaveableThrowsAfterMutating_RollsBackAllChanges()
        {
            var first = new MockSaveable { SaveId = "first", Value = 10 };
            var dependent = new MockSaveable { SaveId = "dependent", Value = 10, Dependency = first };
            var last = new MockSaveable { SaveId = "last", Value = 20, RejectedValue = 99 };
            _saveManager.Register(first);
            _saveManager.Register(dependent);
            _saveManager.Register(last);
            SaveSlotData prior = _saveManager.Save(0);
            Assert.IsTrue(_saveManager.Load(0));
            ulong revision = _saveManager.LoadRevision;

            first.Value = 50;
            dependent.Value = 50;
            last.Value = 99;
            SaveSlotData rejected = _saveManager.Save(1);
            first.Value = 11;
            dependent.Value = 11;
            last.Value = 21;
            int notifications = 0;
            _saveManager.Loaded += _ => notifications++;

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveManager\].*スロットの復元に失敗しました"));
            Assert.IsFalse(_saveManager.Load(1));

            Assert.AreEqual(11, first.Value);
            Assert.AreEqual(11, dependent.Value);
            Assert.AreEqual(21, last.Value);
            Assert.AreEqual(0, _saveManager.ActiveSlotIndex);
            Assert.AreSame(prior, _saveManager.LastLoadedSlot);
            Assert.AreEqual(revision, _saveManager.LoadRevision);
            Assert.AreEqual(0, notifications);
            Assert.AreSame(rejected, _saveManager.GetSlotData(1));
        }

        [Test]
        public void SaveManager_RejectsForeignSlotNumbersBeforeReplacingOrApplyingTheCurrentSlot()
        {
            MockSaveable participant = new MockSaveable { SaveId = "first", Value = 10 };
            _saveManager.Register(participant);
            SaveSlotData original = _saveManager.Save(0);
            SaveSlotData other = new SaveSlotData(1);
            other.entries[participant.SaveId] = 20;
            _saveManager.SetSlotData(0, other);
            Assert.AreSame(original, _saveManager.GetSlotData(0));
            Assert.IsFalse(_saveManager.TryLoadSlot(0, other));
            Assert.AreEqual(0, participant.DeserializationCount);
            Assert.AreEqual(0UL, _saveManager.LoadRevision);
        }

        [Test]
        public void PlayerLevel_InvalidPresentEntryFailsBeforeAnyParticipantOrSlotIsChanged()
        {
            MockSaveable first = new MockSaveable { SaveId = "first", Value = 10 };
            LevelUpLogic growth = new LevelUpLogic();
            growth.SetStatCapsResolver(() => new[] { 99, 99, 99, 1, 99, 99 });
            _saveManager.Register(first);
            _saveManager.Register(growth);
            growth.AddExp(120);
            Assert.IsTrue(growth.AllocatePoint(StatType.Vit));
            SaveSlotData original = _saveManager.Save(0);
            Assert.IsTrue(_saveManager.Load(0));
            int calls = first.DeserializationCount;
            int loaded = 0;
            _saveManager.Loaded += _ => loaded++;
            foreach (object invalid in new object[]
            {
                null, "invalid", new JObject { ["level"] = "2" },
                new LevelUpSaveData { level = 0 }, new LevelUpSaveData { level = growth.MaxLevel + 1 },
                new LevelUpSaveData { level = 1, currentExp = -1 },
                new LevelUpSaveData { level = 2, currentExp = 200 },
                new LevelUpSaveData { level = growth.MaxLevel, currentExp = 1 },
                new LevelUpSaveData { level = 1, availablePoints = -1 },
                new LevelUpSaveData { level = 1, allocatedStats = new StatModifier { end = -1 } },
                new LevelUpSaveData { level = 1, allocatedStats = new StatModifier { vit = 100 } },
                new LevelUpSaveData { level = 2, allocatedStats = new StatModifier { vit = 2 } },
                new LevelUpSaveData { level = 2, availablePoints = 5, allocatedStats = new StatModifier { str = 2 } },
                new LevelUpSaveData { level = 2, availablePoints = int.MaxValue, allocatedStats = new StatModifier { dex = 2 } },
            })
            {
                SaveSlotData candidate = new SaveSlotData(1);
                candidate.entries[first.SaveId] = 12;
                candidate.entries[growth.SaveId] = invalid;
                LogAssert.Expect(LogType.Error, new Regex(@"\[SaveManager\].*スロットの事前検証に失敗しました"));
                Assert.IsFalse(_saveManager.TryLoadSlot(1, candidate));
                Assert.AreEqual(calls, first.DeserializationCount);
                Assert.AreEqual(2, growth.Level);
                Assert.AreEqual(1, growth.AllocatedStats.vit);
                Assert.AreEqual(2, growth.AvailablePoints);
                Assert.AreEqual(20, growth.CurrentExp);
                Assert.AreSame(original, _saveManager.LastLoadedSlot);
                Assert.AreEqual(0, _saveManager.ActiveSlotIndex);
                Assert.AreEqual(1UL, _saveManager.LoadRevision);
                Assert.AreEqual(0, loaded);
            }
        }

        [Test]
        public void PlayerLevel_AcceptsLegacyMissingAndRefundedPointBudgets()
        {
            LevelUpLogic growth = new LevelUpLogic();
            _saveManager.Register(growth);
            SaveSlotData legacy = new SaveSlotData(1);
            legacy.entries[growth.SaveId] = new JObject { ["level"] = 2, ["availablePoints"] = 2 };
            Assert.IsTrue(_saveManager.TryLoadSlot(1, legacy));
            Assert.AreEqual(2, growth.AvailablePoints);
            growth.RefundAllStatusPoints();
            Assert.IsTrue(growth.AllocatePoint(StatType.Mnd));
            _saveManager.Save(2);
            Assert.IsTrue(_saveManager.TryLoadSlot(0, new SaveSlotData(0)));
            Assert.AreEqual(1, growth.Level);
            Assert.AreEqual(0, growth.AvailablePoints);
            Assert.IsTrue(_saveManager.Load(2));
            Assert.AreEqual(5, growth.AvailablePoints);
            Assert.AreEqual(1, growth.AllocatedStats.mnd);
        }

        [Test]
        public void SaveManager_Load_WhenPreflightRejectsAnEntry_DoesNotRestoreAnyParticipant()
        {
            var first = new MockSaveable { SaveId = "first", Value = 10 };
            var rejected = new ValidatingSaveable { SaveId = "rejected", Value = 99, RejectedValue = 99 };
            _saveManager.Register(first);
            _saveManager.Register(rejected);
            _saveManager.Save(1);
            first.Value = 11;

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveManager\].*Rejected before restore"));
            Assert.IsFalse(_saveManager.Load(1));

            Assert.AreEqual(11, first.Value);
            Assert.AreEqual(0, first.DeserializationCount);
            Assert.AreEqual(0, rejected.DeserializationCount);
            Assert.AreEqual(0, _saveManager.ActiveSlotIndex);
            Assert.AreEqual(0UL, _saveManager.LoadRevision);
        }

        [TestCase(3, 0, false, TestName = "ExpeditionTactics_UnknownVersion_DoesNotApplySlot")]
        [TestCase(1, 2, true, TestName = "ExpeditionTactics_DuplicateModeIds_DoNotApplySlot")]
        [TestCase(1, 41, false, TestName = "ExpeditionTactics_TooManyModes_DoNotApplySlot")]
        public void ExpeditionTactics_InvalidSnapshot_DoesNotApplySlot(int version, int modeCount, bool duplicateIds)
        {
            MockSaveable other = new MockSaveable { SaveId = "other", Value = 11 };
            using ExpeditionCompanionAISettings settings = new();
            _saveManager.Register(other);
            _saveManager.Register(settings);
            string savedModeId = settings.Modes.Save(new AIMode { modeName = "Live mode" });
            CompanionAIConfig live = new CompanionAIConfig { modes = new[] { settings.Modes.GetById(savedModeId).Value } };
            Assert.IsNotNull(settings.Tactics.Save("Live tactic", live));
            settings.SetConfirmed("sister", live);

            SaveSlotData prior = _saveManager.Save(0);
            Assert.IsTrue(_saveManager.Load(0));
            ulong revision = _saveManager.LoadRevision;
            object liveSnapshot = ((ISaveable)settings).Serialize();
            int notifications = 0;
            _saveManager.Loaded += _ => notifications++;
            string[] modes = new string[modeCount];
            for (int i = 0; i < modes.Length; i++)
            {
                modes[i] = "{\"modeId\":\"mode-" + (duplicateIds ? 0 : i) + "\"}";
            }
            SaveSlotData rejected = new(1);
            rejected.entries[other.SaveId] = 22;
            rejected.entries[settings.SaveId] = $"{{\"version\":{version},\"modes\":[{string.Join(",", modes)}],\"tactics\":[],\"confirmed\":[]}}";
            _saveManager.SetSlotData(1, rejected);

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveManager\].*スロットの事前検証に失敗しました"));
            Assert.IsFalse(_saveManager.Load(1));

            Assert.AreEqual(11, other.Value);
            Assert.AreEqual(1, other.DeserializationCount);
            Assert.AreEqual(liveSnapshot, ((ISaveable)settings).Serialize());
            Assert.AreEqual(0, _saveManager.ActiveSlotIndex);
            Assert.AreSame(prior, _saveManager.LastLoadedSlot);
            Assert.AreEqual(revision, _saveManager.LoadRevision);
            Assert.AreEqual(0, notifications);
        }

        [Test]
        public void ExpeditionTactics_LegacyTargetFilterAndConfirmedPlayerLockRoundTrip()
        {
            using var settings = new ExpeditionCompanionAISettings();
            _saveManager.Register(settings);
            var oldSlot = new SaveSlotData(0);
            oldSlot.entries[settings.SaveId] = "{\"version\":1,\"modes\":[],\"tactics\":[],\"confirmed\":["
                + "{\"companionId\":\"sister\",\"config\":{\"modes\":[{\"targetSelects\":["
                + "{\"filter\":{\"belong\":2},\"continueIfEmpty\":true}]}]}}]}";
            _saveManager.SetSlotData(0, oldSlot);
            Assert.IsTrue(_saveManager.Load(0));
            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig tactic));
            AITargetSelect selection = tactic.modes[0].targetSelects[0];
            Assert.IsFalse(selection.EffectiveFilter.lockedByPlayer);
            Assert.AreEqual(CharacterBelong.Enemy, selection.EffectiveFilter.belong);
            Assert.IsTrue(selection.continueIfEmpty);

            selection.filter.lockedByPlayer = true;
            tactic.modes[0].targetSelects[0] = selection;
            settings.SetConfirmed("sister", tactic);
            Assert.IsNotNull(_saveManager.Save(1));
            Assert.IsTrue(_saveManager.Load(0));
            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig old));
            Assert.IsFalse(old.modes[0].targetSelects[0].EffectiveFilter.lockedByPlayer);
            Assert.IsTrue(_saveManager.Load(1));
            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig restored));
            AITargetSelect saved = restored.modes[0].targetSelects[0];
            Assert.IsTrue(saved.EffectiveFilter.lockedByPlayer);
            Assert.AreEqual(CharacterBelong.Enemy, saved.EffectiveFilter.belong);
            Assert.IsTrue(saved.continueIfEmpty);
        }

        [Test]
        public void ExpeditionTactics_LegacyDecisionModes_AssignIdsAndPreserveThemOnNextLoad()
        {
            using ExpeditionCompanionAISettings settings = new();
            _saveManager.Register(settings);
            SaveSlotData oldSlot = new SaveSlotData(0);
            oldSlot.entries[settings.SaveId] = "{\"version\":1,\"modes\":[],\"tactics\":[],\"confirmed\":["
                + "{\"companionId\":\"sister\",\"config\":{\"modes\":[{\"modeName\":\"Custom\"},"
                + "{\"modeName\":\"Linked\",\"modeId\":\"preset\"}],\"shortcutModeBindings\":[1,-1,-1,-1],"
                + "\"modeTransitionRules\":[{\"sourceModeIndex\":0,\"targetModeIndex\":1}]}}]}";
            _saveManager.SetSlotData(0, oldSlot);
            Assert.IsTrue(_saveManager.Load(0));
            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig legacy));
            Assert.That(legacy.modes[0].decisionModeId, Is.Not.Null.And.Not.Empty);
            Assert.That(legacy.modes[1].decisionModeId, Is.Not.Null.And.Not.Empty);
            Assert.That(legacy.modes[0].decisionModeId, Is.Not.EqualTo(legacy.modes[1].decisionModeId));
            Assert.That(legacy.modes[1].modeId, Is.EqualTo("preset"));

            Assert.IsNotNull(_saveManager.Save(1));
            Assert.IsTrue(_saveManager.Load(1));
            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig restored));
            Assert.That(restored.modes[0].decisionModeId, Is.EqualTo(legacy.modes[0].decisionModeId));
            Assert.That(restored.modes[1].decisionModeId, Is.EqualTo(legacy.modes[1].decisionModeId));
            Assert.That(restored.modeTransitionRules[0].sourceModeIndex, Is.EqualTo(0));
            Assert.That(restored.modeTransitionRules[0].targetModeIndex, Is.EqualTo(1));
            Assert.That(restored.shortcutModeBindings[0], Is.EqualTo(1));
        }

        [Test]
        public void ExpeditionTactics_Version1EventFlagConditions_BecomeEventCountsAndStayConvertedAfterResave()
        {
            using ExpeditionCompanionAISettings settings = new();
            _saveManager.Register(settings);
            SaveSlotData oldSlot = new SaveSlotData(0);
            // 旧「イベントフラグ」(11): bit1=大ダメージを受けた / bit3=回復を使用（対応する出来事なし）。
            oldSlot.entries[settings.SaveId] = "{\"version\":1,\"modes\":[],\"tactics\":[],\"confirmed\":["
                + "{\"companionId\":\"sister\",\"config\":{\"modes\":[{\"actionRules\":[{\"conditions\":["
                + "{\"conditionType\":11,\"compareOp\":8,\"operandA\":2},{\"conditionType\":11,\"compareOp\":8,\"operandA\":8}]}]}],"
                + "\"modeTransitionRules\":[{\"conditions\":[{\"conditionType\":11,\"compareOp\":8,\"operandA\":4}],"
                + "\"sourceModeIndex\":-1,\"targetModeIndex\":0}]}}]}";
            _saveManager.SetSlotData(0, oldSlot);
            Assert.IsTrue(_saveManager.Load(0));
            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig upgraded));
            AICondition tookLarge = upgraded.modes[0].actionRules[0].conditions[0];
            Assert.AreEqual(AIEventKind.DamageTaken, tookLarge.eventQuery.kind);
            Assert.AreEqual(AIEventLabels.LargeDamage, tookLarge.eventQuery.labels);
            Assert.AreEqual(AIEventQuery.k_DefaultWindowSeconds, tookLarge.eventQuery.windowSeconds);
            Assert.AreEqual(CompareOp.GreaterEqual, tookLarge.compareOp);
            Assert.AreEqual(1, tookLarge.operandA);
            Assert.IsTrue(tookLarge.eventQuery.isAwaitingReview, "変換した条件は利用者が確かめるまで成立しない");
            AICondition healed = upgraded.modes[0].actionRules[0].conditions[1];
            Assert.AreEqual(AIEventKind.None, healed.eventQuery.kind, "対応する出来事のない旧ビットは成立しないまま");
            Assert.AreEqual(1, healed.operandA);
            Assert.AreEqual(AIEventKind.Defeated, upgraded.modeTransitionRules[0].conditions[0].eventQuery.kind);

            Assert.IsNotNull(_saveManager.Save(1));
            Assert.IsTrue(_saveManager.Load(1));
            Assert.IsTrue(settings.TryGetConfirmed("sister", out CompanionAIConfig restored));
            Assert.AreEqual(AIEventKind.DamageTaken, restored.modes[0].actionRules[0].conditions[0].eventQuery.kind);
            Assert.IsTrue(restored.modes[0].actionRules[0].conditions[0].eventQuery.isAwaitingReview, "確認待ちは保存しても残る");
            Assert.AreEqual(AIEventKind.None, restored.modes[0].actionRules[0].conditions[1].eventQuery.kind,
                "形式2では回数1の条件を旧ビットとして読み直さない");
            Assert.AreEqual(1, restored.modes[0].actionRules[0].conditions[1].operandA);
        }

        [Test]
        public void ExpeditionTactics_UnlinkedModes_RoundTripAsEmbeddedCopies()
        {
            using ExpeditionCompanionAISettings settings = new();
            _saveManager.Register(settings);
            string removedModeId = settings.Modes.Save(new AIMode { modeName = "Former preset" });
            string tacticId = settings.Tactics.Save("Tactic", new CompanionAIConfig
            {
                modes = new[]
                {
                    settings.Modes.GetById(removedModeId).Value,
                    new AIMode { modeId = "", modeName = "Independent copy" },
                },
            });
            Assert.IsTrue(settings.Modes.Delete(removedModeId));
            Assert.IsNotNull(_saveManager.Save(0));
            _saveManager.SetSlotData(1, new SaveSlotData(1));
            Assert.IsTrue(_saveManager.Load(1));
            Assert.That(settings.Tactics.Count, Is.Zero);

            Assert.IsTrue(_saveManager.Load(0));

            Assert.That(settings.Modes.Count, Is.Zero);
            AIMode[] restored = settings.Tactics.GetById(tacticId).Value.modes;
            Assert.AreEqual(removedModeId, restored[0].modeId);
            Assert.AreEqual("Former preset", restored[0].modeName);
            Assert.That(restored[1].modeId, Is.Empty);
            Assert.AreEqual("Independent copy", restored[1].modeName);
        }

        [Test]
        public void SaveManager_Load_WhenAListenerThrows_PublishesSuccessfullyAndNotifiesLaterListeners()
        {
            var saveable = new MockSaveable { SaveId = "test", Value = 42 };
            _saveManager.Register(saveable);
            SaveSlotData saved = _saveManager.Save(1);
            saveable.Value = 0;
            ulong revision = _saveManager.LoadRevision;
            (int slot, int activeSlot, SaveSlotData data, ulong revision, int value) observed = default;
            _saveManager.Loaded += _ => throw new InvalidOperationException("Load subscriber failure");
            _saveManager.Loaded += slot => observed = (slot, _saveManager.ActiveSlotIndex,
                _saveManager.LastLoadedSlot, _saveManager.LoadRevision, saveable.Value);

            LogAssert.Expect(LogType.Error, new Regex(@"\[SaveManager\].*ロード完了通知に失敗しました"));
            Assert.IsTrue(_saveManager.Load(1));

            Assert.AreEqual(1, observed.slot);
            Assert.AreEqual(1, observed.activeSlot);
            Assert.AreSame(saved, observed.data);
            Assert.AreEqual(revision + 1, observed.revision);
            Assert.AreEqual(42, observed.value);
        }

        [Test]
        public void SaveManager_Load_WhenListenerReenters_RejectsSlotMutationsUntilNotificationEnds()
        {
            var saveable = new MockSaveable { SaveId = "test", Value = 10 };
            _saveManager.Register(saveable);
            SaveSlotData other = _saveManager.Save(0);
            saveable.Value = 42;
            SaveSlotData current = _saveManager.Save(1);
            saveable.Value = 0;
            ulong revision = _saveManager.LoadRevision;

            (SaveSlotData save, bool load, bool delete) nested = default;
            (int slot, int activeSlot, SaveSlotData loaded, ulong revision, int value) observed = default;
            _saveManager.Loaded += slot =>
            {
                if (slot != 1) { return; }

                nested.save = _saveManager.Save(0);
                nested.load = _saveManager.Load(0);
                _saveManager.SetActiveSlot(0);
                _saveManager.SetSlotData(0, new SaveSlotData(0));
                nested.delete = _saveManager.DeleteSaveData(0);
            };
            _saveManager.Loaded += slot => observed = (slot, _saveManager.ActiveSlotIndex,
                _saveManager.LastLoadedSlot, _saveManager.LoadRevision, saveable.Value);

            Assert.IsTrue(_saveManager.Load(1));

            Assert.IsNull(nested.save);
            Assert.IsFalse(nested.load);
            Assert.IsFalse(nested.delete);
            Assert.AreEqual(1, observed.slot);
            Assert.AreEqual(1, observed.activeSlot);
            Assert.AreSame(current, observed.loaded);
            Assert.AreEqual(revision + 1, observed.revision);
            Assert.AreEqual(42, observed.value);
            Assert.AreSame(other, _saveManager.GetSlotData(0));
            Assert.AreSame(current, _saveManager.GetSlotData(1));
            Assert.IsNotNull(_saveManager.Save(0));
        }

        // ===== Step 1: Unregister, 重複防止, IGameSubManager =====

        [Test]
        public void SaveManager_Unregister_ExcludesFromSave()
        {
            MockSaveable saveable = new MockSaveable { SaveId = "test", Value = 42 };
            _saveManager.Register(saveable);
            _saveManager.Unregister(saveable);

            SaveSlotData slotData = _saveManager.Save(0);

            Assert.IsFalse(slotData.entries.ContainsKey("test"));
        }

        [Test]
        public void SaveManager_Unregister_ExcludesFromLoad()
        {
            MockSaveable saveable = new MockSaveable { SaveId = "test", Value = 42 };
            _saveManager.Register(saveable);
            _saveManager.Save(0);
            _saveManager.Unregister(saveable);

            saveable.Value = 0;
            _saveManager.Load(0);

            // Unregister後はLoad対象外なので値は0のまま
            Assert.AreEqual(0, saveable.Value);
        }

        [Test]
        public void SaveManager_Register_DuplicateSaveId_ThrowsException()
        {
            MockSaveable saveable1 = new MockSaveable { SaveId = "duplicate" };
            MockSaveable saveable2 = new MockSaveable { SaveId = "duplicate" };

            _saveManager.Register(saveable1);

            Assert.Throws<InvalidOperationException>(() => _saveManager.Register(saveable2));
        }

        [Test]
        public void SaveManager_Register_SameInstanceTwice_IgnoresSecond()
        {
            MockSaveable saveable = new MockSaveable { SaveId = "test", Value = 10 };
            _saveManager.Register(saveable);
            _saveManager.Register(saveable); // 同一インスタンスの再登録は無視

            saveable.Value = 42;
            SaveSlotData slotData = _saveManager.Save(0);

            // エントリは1つだけ
            Assert.AreEqual(1, slotData.entries.Count);
            Assert.AreEqual(42, slotData.entries["test"]);
        }

        [Test]
        public void SaveManager_ImplementsIGameSubManager()
        {
            Assert.IsInstanceOf<IGameSubManager>(_saveManager);
        }

        [Test]
        public void SaveManager_InitOrder_Returns900()
        {
            IGameSubManager subManager = _saveManager as IGameSubManager;
            Assert.AreEqual(900, subManager.InitOrder);
        }

        [Test]
        public void SaveManager_Unregister_Null_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => _saveManager.Unregister(null));
        }

        [Test]
        public void SaveManager_Unregister_NotRegistered_DoesNotThrow()
        {
            MockSaveable saveable = new MockSaveable { SaveId = "notRegistered" };
            Assert.DoesNotThrow(() => _saveManager.Unregister(saveable));
        }
    }
}
