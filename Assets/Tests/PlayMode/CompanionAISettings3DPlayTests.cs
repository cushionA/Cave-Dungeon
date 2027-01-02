#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using CharacterInfo = Game.Core.CharacterInfo;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed class CompanionAISettings3DPlayTests
    {
        private readonly List<CharacterInfo> _characters = new List<CharacterInfo>();
        private Scene _room;
        private UIDocument _document;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            _room = SceneManager.CreateScene(nameof(CompanionAISettings3DPlayTests),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (CharacterInfo definition in _characters) { Object.Destroy(definition); }
            _characters.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator CurrentTactic_SaveButtonAppliesToTheOpened3DCompanion()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionController3D scout = CreateCompanion("Scout", Vector3.right * 4f);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Sister wait"));
            scout.SetAIConfig(NewTactic("Scout patrol"));
            panel.OpenFor(sister);
            yield return null;

            Assert.AreEqual("1　Sister wait", Root.Q("mode-slots-container").Q<Button>().text);
            Assert.AreEqual("保存して反映", Root.Q<Button>("save-button").text);
            Assert.AreEqual(DisplayStyle.None, Root.Q("apply-preset-button").resolvedStyle.display);
            AIMode edited = panel.Logic.EditingBuffer.modes[0];
            edited.modeName = "Cover the knight";
            Assert.IsTrue(panel.Logic.UpdateModeInBuffer(0, edited));
            panel.Logic.SetTransitionRulesInBuffer(new[] { new ModeTransitionRule { sourceModeIndex = 0, targetModeIndex = 1 } });
            Assert.IsTrue(panel.Logic.SetShortcutBinding(0, 1));
            Assert.AreEqual("Sister wait", sister.GetAIConfig().modes[0].modeName);

            Submit(Root.Q<Button>("save-button"));

            CompanionAIConfig applied = sister.GetAIConfig();
            Assert.AreEqual("Cover the knight", applied.modes[0].modeName);
            Assert.AreEqual(1, applied.modeTransitionRules.Single().targetModeIndex);
            Assert.AreEqual(1, applied.shortcutModeBindings[0]);
            Assert.AreEqual("Scout patrol", scout.GetAIConfig().modes[0].modeName);
            Assert.IsFalse(panel.Logic.IsDirty);
        }

        [UnityTest]
        public IEnumerator ModeChoices_DuplicateNamesKeepTransitionAndShortcutAfterReopen()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig tactic = NewTactic("新規モード");
            tactic.modes[1].modeName = tactic.modes[0].modeName;
            tactic.shortcutModeBindings[0] = 0;
            sister.SetAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;

            Submit(Root.Q<Button>(className: "transition-row--add"));
            List<DropdownField> fields = Root.Q("dialog-layer").Query<DropdownField>().ToList();
            DropdownField source = fields.Single(field => field.label == "切り替え前");
            DropdownField target = fields.Single(field => field.label == "切り替え先");
            source.index = 1;
            target.index = 1;
            Submit(DialogButton("保存"));
            Submit(Root.Q<Button>("shortcut-tab-button"));
            Root.Q<DropdownField>("shortcut-dropdown-0").index = 2;
            Submit(Root.Q<Button>("save-button"));
            panel.OpenFor(sister);
            yield return null;

            ModeTransitionRule rule = panel.Logic.EditingBuffer.modeTransitionRules.Single();
            Assert.AreEqual(0, rule.sourceModeIndex);
            Assert.AreEqual(1, rule.targetModeIndex);
            Assert.AreEqual(1, panel.Logic.EditingBuffer.shortcutModeBindings[0]);
            Assert.AreNotEqual(source.choices[1], source.choices[2]);
            Assert.AreEqual(Root.Q<Button>("mode-edit-1").text, target.choices[1]);
            Assert.AreEqual(target.choices[1], Root.Q<DropdownField>("shortcut-dropdown-0").value);
        }

        [UnityTest]
        public IEnumerator ModeCard_RepeatedSubmitOpensOneEditorAndFocusesItsFirstAction()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Support"));
            panel.OpenFor(sister);
            yield return null;

            Button card = Root.Q<Button>("mode-edit-0");
            card.Focus();
            Submit(card);
            Submit(card);
            yield return null;
            Assert.AreEqual(1, Root.Q("dialog-layer").childCount);
            Assert.AreSame(DialogButton("＋ 行動を追加"), Root.focusController.focusedElement);
            Submit(DialogButton("保存"));
            Assert.AreEqual(0, Root.Q("dialog-layer").childCount);
            Assert.AreSame(Root.Q<Button>("mode-edit-0"), Root.focusController.focusedElement);
        }

        [UnityTest]
        public IEnumerator Tooltip_ActionPickerHoverAndFocusExplainNewChoicesAndClearAfterRedraw()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Support"));
            panel.OpenFor(sister);
            yield return null;

            Submit(Root.Q("mode-slots-container").Q<Button>());
            Submit(DialogButton("＋ 行動を追加"));
            Submit(DialogButton("継続行動"));
            VisualElement popup = Root.Q("tooltip-panel");
            Label help = popup.Q<Label>("tooltip-text");
            Button choice = Root.Q("dialog-layer").Query<Button>(className: "action-picker-item")
                .ToList().First(item => item.enabledInHierarchy);
            Assert.IsNotEmpty(choice.tooltip);
            Assert.AreNotEqual(choice.text, choice.tooltip);

            using (PointerOverEvent hover = PointerOverEvent.GetPooled())
            {
                hover.target = choice;
                choice.SendEvent(hover);
            }
            Assert.IsTrue(popup.ClassListContains("tooltip-panel--visible"));
            Assert.AreEqual(choice.tooltip, help.text);
            choice.Focus();
            using (PointerOutEvent leave = PointerOutEvent.GetPooled())
            {
                leave.target = choice;
                choice.SendEvent(leave);
            }
            Assert.AreEqual(choice.tooltip, help.text, "フォーカスが残れば説明も残る");
            Submit(DialogButton("即時行動"));
            Assert.IsFalse(popup.ClassListContains("tooltip-panel--visible"));
            Assert.IsEmpty(help.text);
            VisualElement next = Root.Q("dialog-layer").Q(className: "action-picker-unavailable");
            Assert.IsNotNull(next);
            Assert.IsFalse(next.Q<Button>().enabledInHierarchy);
            Assert.IsNotEmpty(next.tooltip);
            next.Focus();
            Assert.AreEqual(next.tooltip, help.text);
            Submit(Root.Q("dialog-layer")[Root.Q("dialog-layer").childCount - 1]
                .Query<Button>().ToList().Single(button => button.text == "キャンセル"));
            Assert.IsFalse(popup.ClassListContains("tooltip-panel--visible"));
            Assert.IsEmpty(help.text);
        }

        [UnityTest]
        public IEnumerator SisterBlessing_ExpeditionPickerOmitsGimmicksAndStandaloneWarps()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero, "expedition.sister");
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Support"));
            panel.OpenFor(sister);
            yield return null;
            Submit(Root.Q("mode-slots-container").Q<Button>());
            Submit(DialogButton("＋ 行動を追加"));
            Submit(DialogButton("即時行動"));
            Assert.IsTrue(DialogButton("回避").enabledInHierarchy);
            var buttons = Root.Q("dialog-layer").Query<Button>().ToList();
            foreach (string name in new[] { "体当たり", "爆発物を撃つ", "レバーを引く", "ターゲットへワープ", "背後へワープ" })
            {
                Assert.IsFalse(buttons.Any(b => b.text?.StartsWith(name, StringComparison.Ordinal) == true), name);
            }
        }

        [UnityTest]
        public IEnumerator ActionPicker_ShootExplosive_SavesTheExplosiveActionSlot()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            GameObject barrel = NewObject("Barrel", Vector3.forward * 4f);
            BoxCollider collider = barrel.AddComponent<BoxCollider>();
            ExplosiveProp3D prop = barrel.AddComponent<ExplosiveProp3D>();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ExplosiveProp3D).GetField("hitCollider", fields).SetValue(prop, collider);
            barrel.SetActive(true);
            AttackInfo shot = AssetDatabase.LoadAssetAtPath<AttackInfo>("Assets/MyAsset/Data/PLACEHOLDER_ReflectionDrillBolt3D.asset");
            Assert.IsNotNull(shot);
            typeof(CompanionController3D).GetField("explosiveShot", fields).SetValue(sister, shot);
            typeof(CompanionController3D).GetField("explosiveProps", fields).SetValue(sister, new[] { prop });
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Support"));
            panel.OpenFor(sister);
            yield return null;

            Submit(Root.Q("mode-slots-container").Q<Button>());
            Submit(DialogButton("＋ 行動を追加"));
            Submit(DialogButton("即時行動"));
            Button explosive = DialogButton("爆発物を撃つ");
            Assert.That(explosive.tooltip, Does.Contain("味方").And.Contain("次のルール"));
            Submit(explosive);

            VisualElement editor = Root.Q(className: "unified-action-editor-dialog");
            Submit(editor.Query<Button>().ToList().Single(button => button.text == "保存"));
            Submit(DialogButton("保存"));
            Submit(Root.Q<Button>("save-button"));

            AIMode saved = sister.GetAIConfig().modes[0];
            ActionSlot action = saved.actions[saved.actionRules.Single().actionIndex];
            Assert.AreEqual(ActionExecType.Instant, action.execType);
            Assert.AreEqual((int)InstantAction.ShootExplosive, action.paramId);
            Assert.AreEqual("爆発物を撃つ", action.displayName);
        }

        private static readonly string[] s_Intervals =
            { "slow-target", "slow-action", "fast-target", "fast-action", "negative-target", "negative-action" };

        [UnityTest]
        public IEnumerator TacticIntervals_DisplaySaveAndReopenIndependentValues(
            [ValueSource(nameof(s_Intervals))] string scenario)
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Support"));
            panel.OpenFor(sister);
            yield return null;
            Submit(Root.Q("mode-slots-container").Q<Button>());
            List<FloatField> fields = Root.Q("dialog-layer").Query<FloatField>().ToList();
            int first = scenario.EndsWith("target") ? 0 : 1;
            Vector2 input = scenario.StartsWith("slow") ? new Vector2(1.2f, .5f) : new Vector2(.5f, 1.2f);
            Vector2 expected = input;
            if (scenario.StartsWith("negative"))
            {
                input[1 - first] = -1f;
                expected[1 - first] = 0f;
            }
            fields[first].value = input[first];
            fields[1 - first].value = input[1 - first];
            Assert.AreEqual(expected, new Vector2(fields[0].value, fields[1].value));
            Submit(DialogButton("保存"));
            Submit(Root.Q<Button>("save-button"));
            Assert.AreEqual(expected, sister.GetAIConfig().modes[0].judgeInterval);
            panel.OpenFor(sister);
            yield return null;
            Submit(Root.Q("mode-slots-container").Q<Button>());
            fields = Root.Q("dialog-layer").Query<FloatField>().ToList();
            Assert.AreEqual(expected, new Vector2(fields[0].value, fields[1].value));
            Assert.That(fields[0].label, Does.Contain("標的"));
            Assert.That(fields[1].label, Does.Contain("行動"));
            Assert.That(fields[0].tooltip, Does.Contain("標的を選び直す"));
            Assert.That(fields[1].tooltip, Does.Contain("行動を判定する"));
        }

        private static readonly bool[] s_PrayerStages = { false, true };

        [UnityTest]
        public IEnumerator SisterRecovery_PickerSavesFocusAndRetiresItemUse([ValueSource(nameof(s_PrayerStages))] bool unlocked)
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig original = NewTactic("Support");
            original.modes[0].actionRules = Array.Empty<AIRule>();
            original.modes[0].actions = new[] { new ActionSlot
            {
                execType = ActionExecType.Sustained, paramId = (int)SustainedAction.MpRecover, displayName = "MP回復専念",
            } };
            original.modes[0].defaultActionIndex = 0;
            original.modes[1] = CompanionAISettingsLogic.CreateDefaultMode("待機");
            sister.SetAIConfig(original);
            if (unlocked)
            {
                GameManager.SisterProgression.RecordDefeat("captain");
                GameManager.SisterProgression.AdvanceAtAltar();
            }
            panel.OpenFor(sister);
            yield return null;

            string label = unlocked ? "祈る" : "何もしない";
            StringAssert.Contains("基本行動　" + label, Root.Q<Label>("mode-summary-0").text);
            StringAssert.Contains("基本行動　" + label, Root.Q<Label>("mode-summary-1").text);
            Submit(Root.Q("mode-slots-container").Q<Button>());
            Submit(DialogButton("＋ 行動を追加"));
            Submit(DialogButton("即時行動"));
            Assert.IsFalse(Root.Q("dialog-layer").Query<Button>().ToList().Any(b => b.text.StartsWith("アイテム使用")));
            Submit(DialogButton("継続行動"));
            Button focus = Root.Q("dialog-layer").Query<Button>(className: "action-picker-item").ToList()
                .Single(item => item.text is "祈る" or "何もしない" or "MP回復専念");
            Assert.AreEqual(label, focus.text);
            Assert.IsTrue(focus.enabledInHierarchy);
            if (unlocked) { StringAssert.Contains("予備MP", focus.tooltip); }
            else { StringAssert.DoesNotContain("予備MP", focus.tooltip); }
            Submit(focus);
            // 親のモード編集にも判定間隔の数値欄が残っているため、専念の継続時間を指定する。
            Root.Q("dialog-layer").Query<FloatField>().ToList()
                .Single(field => field.label == "最大継続時間(秒)").value = 2.5f;
            Submit(DialogButton("決定"));
            VisualElement editor = Root.Q(className: "unified-action-editor-dialog");
            Submit(editor.Query<Button>().ToList().Single(button => button.text == "保存"));
            Submit(DialogButton("保存"));
            Submit(Root.Q<Button>("save-button"));
            AIMode saved = sister.GetAIConfig().modes[0];
            ActionSlot action = saved.actions[saved.actionRules.Single().actionIndex];
            Assert.AreEqual(ActionExecType.Sustained, action.execType);
            Assert.AreEqual((int)SustainedAction.Idle, action.paramId);
            Assert.AreEqual(2.5f, action.paramValue);
            Assert.AreEqual(original.modes[0].judgeInterval, saved.judgeInterval);
        }

        [UnityTest]
        public IEnumerator ActionPicker_PullLever_IsNotListedForSisterWithoutLevers()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Support"));
            panel.OpenFor(sister);
            yield return null;

            Submit(Root.Q("mode-slots-container").Q<Button>());
            Submit(DialogButton("＋ 行動を追加"));
            Submit(DialogButton("即時行動"));
            Assert.IsFalse(Root.Q("dialog-layer").Query<Button>().ToList().Any(button => button.text == "レバーを引く"),
                "レバーがつながっていないシスターには出さない");
            Button explosive = DialogButton("爆発物を撃つ");
            Assert.IsFalse(explosive.enabledInHierarchy);
            Assert.IsTrue(explosive.parent.focusable);
            Assert.That(explosive.parent.tooltip, Does.Contain("射撃と爆発物"));
        }

        [UnityTest]
        public IEnumerator ActionPicker_PullLever_SavesTheLeverActionSlotForSisterWithLevers()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            GameObject lever = NewObject("Lever", Vector3.right * 2f);
            Lever3D component = lever.AddComponent<Lever3D>();
            lever.SetActive(true);
            typeof(CompanionController3D).GetField("levers", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(sister, new[] { component });
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Support"));
            panel.OpenFor(sister);
            yield return null;

            Submit(Root.Q("mode-slots-container").Q<Button>());
            Submit(DialogButton("＋ 行動を追加"));
            Submit(DialogButton("即時行動"));
            Button pull = DialogButton("レバーを引く");
            Assert.That(pull.tooltip, Does.Contain("味方").And.Contain("次のルール"));
            Submit(pull);

            VisualElement editor = Root.Q(className: "unified-action-editor-dialog");
            Submit(editor.Query<Button>().ToList().Single(button => button.text == "保存"));
            Submit(DialogButton("保存"));
            Submit(Root.Q<Button>("save-button"));

            AIMode saved = sister.GetAIConfig().modes[0];
            ActionSlot action = saved.actions[saved.actionRules.Single().actionIndex];
            Assert.AreEqual(ActionExecType.Instant, action.execType);
            Assert.AreEqual((int)InstantAction.PullLever, action.paramId);
        }

        [UnityTest]
        public IEnumerator Tooltip_RuleAndTacticExplainKeyboardFocusAndForgetClosedScreen()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig tactic = NewTactic("Support");
            tactic.modes[0].actions = new[] { new ActionSlot { execType = ActionExecType.Instant, paramId = (int)InstantAction.Dodge } };
            tactic.modes[0].actionRules = new[] { new AIRule { actionIndex = 0, probability = 75 } };
            sister.SetAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;

            Label help = Root.Q<Label>("tooltip-text");
            Button current = Root.Q("current-tactic-container").Q<Button>();
            current.Focus();
            Assert.IsNotEmpty(help.text);
            Assert.AreEqual(current.tooltip, help.text);

            Submit(Root.Q("mode-slots-container").Q<Button>());
            VisualElement rule = Root.Q(className: "unified-action-row");
            Assert.IsTrue(rule.canGrabFocus);
            rule.Focus();
            Assert.AreEqual(rule.tooltip, help.text);
            Assert.IsNotEmpty(help.text);
            Submit((Button)rule);
            Submit(DialogButton("＋ 条件を追加"));
            DropdownField comparison = Root.Q(className: "condition-editor-dialog").Query<DropdownField>()
                .ToList().Single(field => field.label == "比較");
            comparison.Focus();
            Assert.IsNotEmpty(comparison.tooltip);
            Assert.AreEqual(comparison.tooltip, help.text);
            DropdownField kind = Root.Q<DropdownField>(className: "condition-row__type");
            kind.Focus();
            kind.value = ConditionTypeMetadata.GetLabel(AIConditionType.MpAmount);
            Assert.AreEqual(ConditionTypeMetadata.GetDescription(AIConditionType.MpAmount), help.text);
            panel.enabled = false;
            Assert.IsFalse(Root.Q("tooltip-panel").ClassListContains("tooltip-panel--visible"));
            Assert.IsEmpty(help.text);
            panel.enabled = true;
            Assert.IsEmpty(Root.Q<Label>("tooltip-text").text);
        }

        [UnityTest]
        public IEnumerator CountAndNearbyFactionChips_ShowPlayerLockAsTheirOnlyFilter()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig tactic = NewTactic("Support");
            TargetFilter playerLock = new TargetFilter { lockedByPlayer = true };
            tactic.modes[0].actions = new[] { new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard } };
            tactic.modes[0].actionRules = new[]
            {
                new AIRule
                {
                    actionIndex = 0, probability = 100,
                    conditions = new[]
                    {
                        new AICondition { conditionType = AIConditionType.Count, filter = playerLock },
                        new AICondition { conditionType = AIConditionType.NearbyFaction, filter = playerLock },
                        new AICondition { conditionType = AIConditionType.Count },
                    },
                },
            };
            sister.SetAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;
            Submit(Root.Q("mode-slots-container").Q<Button>());
            Submit(Root.Q<Button>(className: "unified-action-row"));

            List<Button> chips = Root.Q(className: "unified-action-editor-dialog").Query<Button>(className: "condition-chip__body").ToList();
            Assert.AreEqual(3, chips.Count);
            const string lockSummary = "[騎士がロックオン中の敵]";
            Assert.That(chips[0].text, Does.StartWith(ConditionTypeMetadata.GetLabel(AIConditionType.Count)).And.EndWith(lockSummary));
            Assert.That(chips[1].text, Does.StartWith(ConditionTypeMetadata.GetLabel(AIConditionType.NearbyFaction)).And.EndWith(lockSummary));
            Assert.That(chips[2].text, Does.Not.Contain(lockSummary));
        }

        [UnityTest]
        public IEnumerator ExistingActionRules_NavigationEditsOnlyTheSecondRuleAndSkipsTheReadOnlyDefault()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig tactic = NewTactic("Support");
            tactic.modes[0].actions = new[]
            {
                new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Follow },
                new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard },
            };
            tactic.modes[0].actionRules = new[]
            {
                new AIRule { actionIndex = 0, probability = 80 },
                new AIRule { actionIndex = 1, probability = 60 },
            };
            sister.SetAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;
            Submit(Root.Q("mode-slots-container").Q<Button>());
            yield return null;

            VisualElement rules = Root.Q(className: "unified-action-list");
            List<Button> rows = rules.Query<Button>(className: "unified-action-row").ToList();
            Assert.AreEqual(2, rows.Count);
            foreach (NavigationMoveEvent.Direction direction in new[]
                     { NavigationMoveEvent.Direction.Next, NavigationMoveEvent.Direction.Down })
            {
                rows[0].Focus();
                using NavigationMoveEvent move = NavigationMoveEvent.GetPooled(direction);
                move.target = rows[0];
                rows[0].SendEvent(move);
                Assert.AreSame(rows[1], rules.focusController.focusedElement, direction.ToString());
            }
            using (NavigationMoveEvent up = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Up))
            {
                up.target = rows[1];
                rows[1].SendEvent(up);
                Assert.AreSame(rows[0], rules.focusController.focusedElement);
            }

            VisualElement fallback = rules.Q(className: "unified-action-row--default");
            Assert.IsFalse(fallback.canGrabFocus);
            using (NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled())
            {
                submit.target = fallback;
                fallback.SendEvent(submit);
            }
            Assert.IsNull(Root.Q(className: "unified-action-editor-dialog"));

            Submit(rows[1]);
            VisualElement editor = Root.Q(className: "unified-action-editor-dialog");
            Slider probability = editor.Q<Slider>();
            Assert.AreEqual(60f, probability.value);
            probability.value = 35f;
            Submit(editor.Query<Button>().ToList().Single(button => button.text == "保存"));
            Submit(DialogButton("保存"));
            Submit(Root.Q<Button>("save-button"));

            AIRule[] saved = sister.GetAIConfig().modes[0].actionRules;
            Assert.AreEqual(2, saved.Length);
            Assert.AreEqual(0, saved[0].actionIndex);
            Assert.AreEqual(80, saved[0].probability);
            Assert.AreEqual(1, saved[1].actionIndex);
            Assert.AreEqual(35, saved[1].probability);
        }

        [UnityTest]
        public IEnumerator ModeDetails_SavesRulePriorityAndDisplaysTheActualFallback()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig tactic = NewTactic("Support");
            tactic.modes[0].actions = new[]
            {
                new ActionSlot { displayName = "騎士を追従", execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Follow },
                new ActionSlot { displayName = "ガード", execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard },
            };
            tactic.modes[0].defaultActionIndex = 1;
            tactic.modes[0].actionRules = new[]
            {
                new AIRule { actionIndex = 0, probability = 85 },
                new AIRule { actionIndex = 1, probability = 100, conditions = new[] { new AICondition { conditionType = AIConditionType.HpRatio, compareOp = CompareOp.LessEqual, operandA = 100, filter = new TargetFilter { includeSelf = true } } } },
            };
            sister.SetAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;
            ActorRef owner = sister.GetComponent<CharacterActor3D>().Actor;
            var observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(AIActorObservation.Capture(owner, GameManager.Data.GetVitals(owner.Hash),
                GameManager.Data.GetCombatStats(owner.Hash), GameManager.Data.GetFlags(owner.Hash)));
            // 同じ2通りの初回抽選を並べ替えの前後で比較する。個体の登録順には依存させない。
            const uint k_FollowHitSeed = 1;
            const uint k_FollowMissSeed = 10;
            SustainedAction Choose(AIMode mode, uint seed)
            {
                Assert.IsTrue(new AIObservedActionPolicy(mode).TryChoose(observation, owner, out ActionSlot action,
                    new AIRuleChance(seed)));
                return (SustainedAction)action.paramId;
            }
            Assert.AreEqual(SustainedAction.Follow, Choose(tactic.modes[0], k_FollowHitSeed));
            Assert.AreEqual(SustainedAction.Guard, Choose(tactic.modes[0], k_FollowMissSeed));
            Assert.That(Root.Q<Label>("mode-summary-0").text, Does.Contain("ガード").And.Contain("2"));
            void OpenDetails()
            {
                Submit(Root.Q("mode-slots-container").Q<Button>());
            }
            OpenDetails();
            VisualElement fallback = Root.Q(className: "unified-action-row--default");
            Assert.AreEqual("ガード", fallback.Q<Label>(className: "unified-action-row__action").text);
            Assert.That(fallback.tooltip, Does.Contain("ガード"));

            Submit(Root.Query<Button>(className: "unified-action-row").ToList()[1]);
            VisualElement editor = Root.Q(className: "unified-action-editor-dialog");
            DropdownField order = editor.Q<DropdownField>("action-rule-priority");
            Assert.IsNotNull(order);
            Assert.AreEqual(1, order.index);
            order.index = 0;
            Submit(editor.Query<Button>().ToList().Single(button => button.text == "保存"));
            Submit(DialogButton("保存"));
            Submit(Root.Q<Button>("save-button"));
            AIMode saved = sister.GetAIConfig().modes[0];
            Assert.AreEqual((int)SustainedAction.Guard, saved.actions[saved.actionRules[0].actionIndex].paramId);
            Assert.AreEqual(100, saved.actionRules[0].conditions.Single().operandA);
            Assert.AreEqual(100, saved.actionRules[0].probability);
            Assert.AreEqual((int)SustainedAction.Follow, saved.actions[saved.actionRules[1].actionIndex].paramId);
            Assert.AreEqual(85, saved.actionRules[1].probability);
            Assert.AreEqual(SustainedAction.Guard, Choose(saved, k_FollowHitSeed));
            Assert.AreEqual(SustainedAction.Guard, Choose(saved, k_FollowMissSeed));

            panel.OpenFor(sister);
            yield return null;
            OpenDetails();
            CollectionAssert.AreEqual(new[] { "ガード", "騎士を追従" },
                Root.Query<Button>(className: "unified-action-row").ToList()
                    .Select(row => row.Q<Label>(className: "unified-action-row__action").text));
            Assert.AreEqual("ガード", Root.Q(className: "unified-action-row--default")
                .Q<Label>(className: "unified-action-row__action").text);
        }

        [UnityTest]
        public IEnumerator ProjectileConditionPicker_ShowsLegacyDistanceOnlyForExistingRules()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Inspect projectile conditions"));
            panel.OpenFor(sister);
            yield return null;

            const string legacyJson = "{\"conditionType\":8,\"compareOp\":1,\"operandA\":5}";
            AICondition legacy = JsonUtility.FromJson<AICondition>(legacyJson);
            string legacyLabel = ConditionTypeMetadata.GetLabel(AIConditionType.ProjectileNear);
            string countLabel = ConditionTypeMetadata.GetLabel(AIConditionType.NearbyHostileProjectileCount);
            MethodInfo buildRow = typeof(CompanionAISettingsController).GetMethod("BuildConditionRow", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(buildRow);
            int changes = 0;
            AICondition changed = default;
            Action<AICondition> update = condition => { changes++; changed = condition; };
            VisualElement existingRow = (VisualElement)buildRow.Invoke(panel, new object[] { legacy, update });
            VisualElement newRow = (VisualElement)buildRow.Invoke(panel, new object[] { default(AICondition), null });
            Root.Add(existingRow);
            Root.Add(newRow);

            DropdownField existingPicker = existingRow.Q<DropdownField>(className: "condition-row__type");
            DropdownField newPicker = newRow.Q<DropdownField>(className: "condition-row__type");
            Assert.That(newPicker.choices, Does.Contain(countLabel));
            Assert.That(newPicker.choices, Does.Not.Contain(legacyLabel));
            Assert.AreEqual(legacyLabel, existingPicker.value);
            Assert.AreEqual("旧距離設定 5m", existingRow.Q<Label>(className: "condition-row__none").text);
            Assert.That(changes, Is.Zero);

            existingPicker.index = existingPicker.choices.IndexOf(countLabel);
            Assert.AreEqual(1, changes);
            Assert.AreEqual(AIConditionType.NearbyHostileProjectileCount, changed.conditionType);
            Assert.AreEqual(CompareOp.GreaterEqual, changed.compareOp);
            Assert.AreEqual(1, changed.operandA);
            Assert.That(existingPicker.choices, Does.Not.Contain(legacyLabel));
        }

        [UnityTest]
        public IEnumerator ResourceConditionPicker_AppliesDecimalAmountsTo3DCompanion()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Needs resources"));
            panel.OpenFor(sister);
            yield return null;

            MethodInfo buildRow = typeof(CompanionAISettingsController).GetMethod("BuildConditionRow",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(buildRow);

            AICondition EditAmount(string typeLabel, float amount)
            {
                AICondition condition = default;
                Action<AICondition> update = changed => condition = changed;
                VisualElement row = (VisualElement)buildRow.Invoke(panel, new object[] { condition, update });
                Root.Add(row);
                DropdownField picker = row.Q<DropdownField>(className: "condition-row__type");
                Assert.That(picker.choices, Does.Contain(typeLabel));
                picker.index = picker.choices.IndexOf(typeLabel);
                FloatField field = row.Q<FloatField>();
                Assert.IsNotNull(field);
                field.value = amount;
                return condition;
            }

            AICondition mp = EditAmount("現在MP", 20f);
            AICondition stamina = EditAmount("現在スタミナ", 20.5f);
            panel.Logic.SetTransitionRulesInBuffer(new[] { new ModeTransitionRule
            {
                sourceModeIndex = 0,
                targetModeIndex = 1,
                conditions = new[] { mp, stamina },
            } });
            Submit(Root.Q<Button>("save-button"));

            CompanionAIConfig saved = JsonUtility.FromJson<CompanionAIConfig>(JsonUtility.ToJson(sister.GetAIConfig()));
            AICondition restored = saved.modeTransitionRules.Single().conditions[1];
            Assert.AreEqual(AIConditionType.StaminaAmount, restored.conditionType);
            Assert.AreEqual(20.5f, restored.amountOperandA);
            Assert.IsTrue(restored.filter.includeSelf);

            CharacterActor3D actor = sister.GetComponent<CharacterActor3D>();
            for (int i = 0; i < 20; i++)
            {
                SetResources(actor, 15f, 50, 30f, 50f);
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(0, sister.ActiveModeIndex);
            for (int i = 0; i < 30 && sister.ActiveModeIndex == 0; i++)
            {
                SetResources(actor, 30f, 200, 20.5f, 200f);
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(1, sister.ActiveModeIndex);
        }

        [UnityTest]
        public IEnumerator EventConditionPicker_LargeHitsOnTheSister_SwitchTheModeOnlyAfterALargeHit()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Reacts to hits"));
            panel.OpenFor(sister);
            yield return null;

            MethodInfo buildRow = typeof(CompanionAISettingsController).GetMethod("BuildConditionRow",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(buildRow);
            AICondition condition = default;
            Action<AICondition> update = changed => condition = changed;
            VisualElement row = (VisualElement)buildRow.Invoke(panel, new object[] { condition, update });
            Root.Add(row);
            DropdownField picker = row.Q<DropdownField>(className: "condition-row__type");
            string label = ConditionTypeMetadata.GetLabel(AIConditionType.EventFired);
            Assert.That(picker.choices, Does.Contain(label));
            picker.index = picker.choices.IndexOf(label);
            Assert.AreEqual(AIEventKind.DamageTaken, condition.eventQuery.kind);
            Assert.AreEqual(CompareOp.GreaterEqual, condition.compareOp);
            Assert.AreEqual(1, condition.operandA);
            Toggle large = row.Query<Toggle>().ToList()
                .Single(toggle => toggle.label == ConditionTypeMetadata.GetEventLabelName(AIEventLabels.LargeDamage));
            large.value = true;
            Assert.AreEqual(AIEventLabels.LargeDamage, condition.eventQuery.labels);
            IntegerField count = row.Query<IntegerField>().ToList().Single(field => field.label == "回数");
            count.value = AIEventLog.k_Capacity + 5;
            Assert.AreEqual(AIEventLog.k_Capacity, condition.operandA, "記録に残る件数より多い回数は選べない");
            count.value = 1;
            Assert.AreEqual(1, condition.operandA);

            AICondition converted = condition;
            converted.eventQuery.isAwaitingReview = true;
            AICondition reviewed = converted;
            VisualElement convertedRow = (VisualElement)buildRow.Invoke(panel,
                new object[] { converted, (Action<AICondition>)(changed => reviewed = changed) });
            Root.Add(convertedRow);
            Button accept = convertedRow.Q<Button>("event-review-accept");
            Assert.IsNotNull(accept, "旧形式から変換した条件には確認のボタンを出す");
            Submit(accept);
            Assert.IsFalse(reviewed.eventQuery.isAwaitingReview, "確かめた条件は成立するようになる");
            Assert.AreEqual(DisplayStyle.None, accept.parent.style.display.value);
            convertedRow.RemoveFromHierarchy();

            panel.Logic.SetTransitionRulesInBuffer(new[] { new ModeTransitionRule
            {
                sourceModeIndex = 0,
                targetModeIndex = 1,
                conditions = new[] { condition },
            } });
            Submit(Root.Q<Button>("save-button"));

            CharacterActor3D actor = sister.GetComponent<CharacterActor3D>();
            int maxHp = GameManager.Data.GetVitalLimits(actor.Actor.Hash).maxHp;
            Assert.Greater(maxHp, 0);
            GameManager.Events.FireDamageDealt(new DamageResult { defenderRef = actor.Actor, totalDamage = 1 }, 0, actor.Actor.Hash);
            for (int i = 0; i < 20; i++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(0, sister.ActiveModeIndex, "大ダメージでない被弾では切り替えない");

            GameManager.Events.FireDamageDealt(new DamageResult { defenderRef = actor.Actor, totalDamage = maxHp }, 0, actor.Actor.Hash);
            for (int i = 0; i < 30 && sister.ActiveModeIndex == 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(1, sister.ActiveModeIndex);
        }

        [UnityTest]
        public IEnumerator ResourceConditionPicker_RangeStartsAtLowerBoundAndPreservesAnEditedUpperBound()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Resource range"));
            panel.OpenFor(sister);
            yield return null;

            MethodInfo buildRow = typeof(CompanionAISettingsController).GetMethod("BuildConditionRow",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(buildRow);
            AICondition current = new AICondition
            {
                conditionType = AIConditionType.MpAmount, compareOp = CompareOp.GreaterEqual, amountOperandA = 20.5f,
                filter = new TargetFilter { includeSelf = true },
            };
            Action<AICondition> update = value => current = value;
            VisualElement row = (VisualElement)buildRow.Invoke(panel, new object[] { current, update });
            Root.Add(row);

            row.Q<DropdownField>(className: "condition-row__op").index = (int)CompareOp.InRange;
            Assert.That(current.amountOperandB, Is.EqualTo(20.5f));
            FloatField upper = row.Query<FloatField>().ToList().Single(field => field.label == "上限");
            Assert.That(upper.value, Is.EqualTo(20.5f));
            upper.value = 22.75f;

            row.Q<DropdownField>(className: "condition-row__op").index = (int)CompareOp.GreaterEqual;
            row.Q<DropdownField>(className: "condition-row__op").index = (int)CompareOp.InRange;
            Assert.That(current.amountOperandB, Is.EqualTo(22.75f));
            Assert.That(row.Query<FloatField>().ToList().Single(field => field.label == "上限").value, Is.EqualTo(22.75f));
        }

        [UnityTest]
        public IEnumerator SavedTactics_ReenablePreservesRuntimeConfigUntilAnotherSlotIsLoaded()
        {
            const string persistentId = "test.sister";
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero, persistentId);
            yield return null;

            SaveManager saves = GameManager.Saves;
            GameManager.CompanionAISettings.SetConfirmed(persistentId, NewTactic("Saved sister"));
            saves.Save(0);
            saves.SetSlotData(1, new SaveSlotData(1));

            sister.SetAIConfig(NewTactic("Runtime sister"));
            sister.enabled = false;
            sister.enabled = true;
            Assert.AreEqual("Runtime sister", sister.GetAIConfig().modes[0].modeName);

            sister.enabled = false;
            Assert.IsTrue(saves.Load(1));
            Assert.AreEqual("Runtime sister", sister.GetAIConfig().modes[0].modeName);
            sister.enabled = true;
            Assert.AreEqual("Authored Sister", sister.GetAIConfig().modes[0].modeName);

            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual("Saved sister", sister.GetAIConfig().modes[0].modeName);
        }

        [UnityTest]
        public IEnumerator ConfirmedTacticsAndLibrary_RoundTripThroughTheSlotWithoutSavingDrafts()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero, "test.sister");
            CompanionController3D scout = CreateCompanion("Scout", Vector3.right * 4f, "test.scout");
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            panel.OpenFor(sister);
            yield return null;

            AIMode linked = NewTactic("Mode library").modes[0];
            string modeId = panel.Logic.ModeRegistry.Save(linked);
            linked.modeId = modeId;
            CompanionAIConfig preset = NewTactic("Preset mode");
            preset.modes[0] = linked;
            string tacticId = panel.Logic.TacticalRegistry.Save("Guard preset", preset);
            AIMode edited = panel.Logic.EditingBuffer.modes[0];
            edited.modeName = "Saved sister";
            edited.actions = new[] { new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = "test.sword" } };
            Assert.IsTrue(panel.Logic.UpdateModeInBuffer(0, edited));
            Assert.IsTrue(panel.Logic.SetShortcutBinding(0, 1));
            Submit(Root.Q<Button>("save-button"));
            edited.modeName = "Draft";
            Assert.IsTrue(panel.Logic.UpdateModeInBuffer(0, edited));

            SaveManager saves = GameManager.Saves;
            SaveSlotData stored = saves.Save(0);
            string directory = Path.Combine(Path.GetTempPath(), nameof(CompanionAISettings3DPlayTests), Guid.NewGuid().ToString("N"));
            try
            {
                SaveDataStore files = new SaveDataStore(directory);
                Assert.IsTrue(files.TryWriteToDisk(stored));
                saves.SetSlotData(0, files.ReadFromDisk(0));
            }
            finally { if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }

            CompanionAIConfig runtimeOnly = sister.GetAIConfig();
            runtimeOnly.modeTransitionRules = new[] { new ModeTransitionRule { sourceModeIndex = 0, targetModeIndex = 1 } };
            sister.SetAIConfig(runtimeOnly);
            for (int i = 0; i < 30 && sister.ActiveModeIndex == 0; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(1, sister.ActiveModeIndex);

            saves.SetSlotData(1, new SaveSlotData(1));
            Assert.IsTrue(saves.Load(1));
            Assert.AreEqual("Authored Sister", sister.GetAIConfig().modes[0].modeName);
            Assert.AreEqual(0, sister.ActiveModeIndex);
            Assert.IsFalse(panel.Logic.IsDirty);
            Assert.That(panel.Logic.ModeRegistry.Count, Is.Zero);
            Assert.That(panel.Logic.TacticalRegistry.Count, Is.Zero);

            Assert.IsTrue(saves.Load(0));
            Assert.AreEqual("Saved sister", sister.GetAIConfig().modes[0].modeName);
            Assert.AreEqual("test.sword", sister.GetAIConfig().modes[0].actions.Single().actionDefinitionId);
            Assert.AreEqual(1, sister.GetAIConfig().shortcutModeBindings[0]);
            Assert.AreEqual("Authored Scout", scout.GetAIConfig().modes[0].modeName);
            Assert.AreEqual("Saved sister", panel.Logic.EditingBuffer.modes[0].modeName);
            Assert.IsFalse(panel.Logic.IsDirty);
            Assert.AreEqual(modeId, panel.Logic.TacticalRegistry.GetById(tacticId).Value.modes[0].modeId);
            linked.modeName = "Updated linked mode";
            Assert.IsTrue(panel.Logic.ModeRegistry.UpdateById(modeId, linked));
            Assert.AreEqual("Updated linked mode", panel.Logic.TacticalRegistry.GetById(tacticId).Value.modes[0].modeName);

            Object.Destroy(sister.gameObject);
            yield return null;
            CompanionController3D next = CreateCompanion("Recreated sister", Vector3.zero, "test.sister");
            yield return null;
            Assert.AreEqual("Saved sister", next.GetAIConfig().modes[0].modeName);
        }

        [UnityTest]
        public IEnumerator Preset_SavingDoesNotApplyUntilThePlayerConfirms()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("Sister wait"));
            panel.OpenFor(sister);
            yield return null;
            Assert.IsNotNull(panel.Logic.TacticalRegistry.Save("Prepared", NewTactic("Retreat")));
            Assert.IsNotNull(panel.Logic.TacticalRegistry.Save("Other", NewTactic("Regroup")));
            panel.OpenFor(sister);

            Submit(Preset("Prepared"));
            Submit(DialogButton("編集する"));
            Assert.AreEqual("プリセットを保存", Root.Q<Button>("save-button").text);
            AIMode edited = panel.Logic.EditingBuffer.modes[0];
            edited.modeName = "Hold the door";
            Assert.IsTrue(panel.Logic.UpdateModeInBuffer(0, edited));
            Submit(Root.Q<Button>("save-button"));
            Assert.AreEqual("Sister wait", sister.GetAIConfig().modes[0].modeName);

            yield return null;
            Assert.AreEqual(DisplayStyle.Flex, Root.Q("apply-preset-button").resolvedStyle.display);
            Submit(Root.Q<Button>("apply-preset-button"));

            Assert.AreEqual("Hold the door", sister.GetAIConfig().modes[0].modeName);
            Assert.IsNull(panel.Logic.EditingConfigId);

            Submit(Preset("Other"));
            Submit(DialogButton("現在の戦術に適用"));
            Assert.AreEqual("Regroup", sister.GetAIConfig().modes[0].modeName);
        }

        [UnityTest]
        public IEnumerator CurrentTactic_WhenTheCompanionIsRecycled_LeavesTheNewGenerationUntouched()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("First generation"));
            panel.OpenFor(sister);
            yield return null;

            AIMode draft = panel.Logic.EditingBuffer.modes[0];
            draft.modeName = "Unconfirmed tactic";
            Assert.IsTrue(panel.Logic.UpdateModeInBuffer(0, draft));
            CharacterActor3D actor = sister.GetComponent<CharacterActor3D>();
            ActorRef firstGeneration = actor.Actor;
            sister.gameObject.SetActive(false);
            sister.gameObject.SetActive(true);
            sister.SetAIConfig(NewTactic("New generation"));
            Assert.IsTrue(actor.Actor.IsValid);
            Assert.AreNotEqual(firstGeneration, actor.Actor);

            Submit(Root.Q<Button>("save-button"));

            Assert.AreEqual("New generation", sister.GetAIConfig().modes[0].modeName);
            Assert.IsTrue(panel.Logic.IsDirty);
        }

        [UnityTest]
        public IEnumerator RuleProbability_SetOnTheTacticsTable_DrivesTheSisterDecisionsInThe3DLoop(
            [Values(0, 50, 100)] int probability)
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig tactic = NewTactic("Roll the dice");
            tactic.modes[0].judgeInterval = Vector2.zero;
            tactic.modes[0].actions = new[]
            {
                new ActionSlot { displayName = "待機", execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Idle },
                new ActionSlot { displayName = "騎士を追従", execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Follow },
            };
            tactic.modes[0].actionRules = new[]
            {
                new AIRule { actionIndex = 0, probability = 100 },
                new AIRule { actionIndex = 1, probability = 100 },
            };
            sister.SetAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;
            Submit(Root.Q("mode-slots-container").Q<Button>());
            yield return null;
            Submit(Root.Query<Button>(className: "unified-action-row").ToList()[0]);
            VisualElement editor = Root.Q(className: "unified-action-editor-dialog");
            editor.Q<Slider>().value = probability;
            Submit(editor.Query<Button>().ToList().Single(button => button.text == "保存"));
            Submit(DialogButton("保存"));
            Submit(Root.Q<Button>("save-button"));
            Assert.AreEqual(probability, sister.GetAIConfig().modes[0].actionRules[0].probability);

            CompanionTactics3D tactics = (CompanionTactics3D)typeof(CompanionController3D)
                .GetField("_tactics", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(sister);
            Assert.IsNotNull(tactics);
            const int k_Decisions = 200;
            const int k_MaxSteps = 1200;
            int idle = 0;
            int follow = 0;
            long accepted = tactics.AcceptedCommandCount;
            float timeScale = Time.timeScale;
            Time.timeScale = 8f;
            try
            {
                for (int step = 0; step < k_MaxSteps && idle + follow < k_Decisions; step++)
                {
                    yield return new WaitForFixedUpdate();
                    if (tactics.AcceptedCommandCount == accepted) { continue; }
                    accepted = tactics.AcceptedCommandCount;
                    if (tactics.CurrentMotion == ActionCommandKind.Idle) { idle++; }
                    else if (tactics.CurrentMotion == ActionCommandKind.Follow) { follow++; }
                }
            }
            finally
            {
                Time.timeScale = timeScale;
            }

            TestContext.WriteLine($"probability={probability} idle={idle} follow={follow}");
            Assert.AreEqual(k_Decisions, idle + follow, "シスターの判断が規定回数に達していない");
            switch (probability)
            {
                case 0: Assert.AreEqual(0, idle); break;
                case 100: Assert.AreEqual(0, follow); break;
                default: Assert.That(idle, Is.InRange(70, 130), "50%のルールが半々から大きく外れた"); break;
            }
        }

        private void Choose(string text) => Submit(Root.Q("dialog-layer").Children().Last()
            .Query<Button>().ToList().Single(button => button.text == text));

        private void RenameMode(int index, string name)
        {
            Submit(Root.Q<Button>($"mode-edit-{index}"));
            Root.Q("dialog-layer").Q<TextField>().value = name;
            Choose("保存");
        }

        [UnityTest]
        public IEnumerator UnsavedTactic_CreateAndApply_CancelKeepsDraftAndConfirmExecutesOnce()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            sister.SetAIConfig(NewTactic("A"));
            panel.OpenFor(sister);
            TacticalPresetRegistry presets = panel.Logic.TacticalRegistry;
            presets.Save("B", NewTactic("B"));
            panel.OpenFor(sister);
            yield return null;

            void ApplyB()
            {
                Submit(Preset("B"));
                Choose("現在の戦術に適用");
            }
            RenameMode(0, "下書き");
            foreach (Action operation in new Action[] { ApplyB, () => Submit(Root.Q<Button>("add-preset-button")) })
            {
                operation();
                Choose("キャンセル");
                Assert.AreEqual("A", sister.GetAIConfig().modes[0].modeName);
                Assert.AreEqual("下書き", panel.Logic.EditingBuffer.modes[0].modeName);
                Assert.IsTrue(Root.Q("dirty-indicator").ClassListContains("dirty-indicator--visible"));
                Assert.IsTrue(panel.Logic.IsDirty);
                Assert.AreEqual(1, presets.GetAll().Length);
            }

            ApplyB();
            Choose("破棄する");
            Assert.AreEqual("B", sister.GetAIConfig().modes[0].modeName);
            Assert.IsFalse(panel.Logic.IsDirty);
            RenameMode(0, "再編集");
            Submit(Root.Q<Button>("add-preset-button"));
            Choose("破棄する");
            Assert.AreEqual(2, presets.GetAll().Length);
            Assert.IsEmpty(panel.Logic.EditingBuffer.modes);
            Assert.AreEqual("B", sister.GetAIConfig().modes[0].modeName);
            Assert.IsFalse(panel.Logic.IsDirty);
            Assert.AreEqual(0, Root.Q("dialog-layer").childCount);
        }

        [UnityTest]
        public IEnumerator CurrentTacticAndSaveAs_KeepSeparateRulesAndDraftAfterReload()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero, "test.sister");
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig Tactic(string name, byte chance)
            {
                CompanionAIConfig tactic = NewTactic(name);
                tactic.modes[0] = CompanionAISettingsLogic.AddActionRuleWithNewSlot(tactic.modes[0],
                    null, CompanionAISettingsLogic.CreateDefaultIdleSlot(), chance);
                return tactic;
            }
            sister.ConfirmAIConfig(Tactic("護衛", 70));
            panel.OpenFor(sister);
            string other = panel.Logic.TacticalRegistry.Save("B", Tactic("待機", 25));
            panel.OpenFor(sister);
            yield return null;
            Submit(Preset("B"));
            Choose("編集する");
            RenameMode(0, "待機の下書き");

            void SaveAs(string name)
            {
                Root.Q("dialog-layer").Q<TextField>().value = name;
                Choose("保存");
            }
            Submit(Root.Q("current-tactic-container").Q<Button>());
            Choose("プリセットとして保存");
            SaveAs("使用中の複製");
            Assert.AreEqual(other, panel.Logic.EditingConfigId);
            Assert.AreEqual("待機の下書き", panel.Logic.EditingBuffer.modes[0].modeName);
            Assert.IsTrue(panel.Logic.IsDirty);
            Submit(Root.Q<Button>("save-as-preset-button"));
            SaveAs("編集の複製");
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(GameManager.Saves.Load(0));
            panel.OpenFor(sister);
            CompanionAIConfig[] presets = panel.Logic.TacticalRegistry.GetAll();
            AIMode Mode(string name) => presets.Single(item => item.configName == name).modes[0];
            Assert.AreEqual("護衛", Mode("使用中の複製").modeName);
            Assert.AreEqual(70, Mode("使用中の複製").actionRules.Single().probability);
            Assert.AreEqual("待機の下書き", Mode("編集の複製").modeName);
            Assert.AreEqual(25, Mode("編集の複製").actionRules.Single().probability);
            Assert.AreEqual("待機", Mode("B").modeName);
        }

        [UnityTest]
        public IEnumerator ModeSync_OnlyResolvesAnUnchangedUniqueModeAcrossReload()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero, "test.sister");
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            const string id = "deployment.guard";
            CompanionAIConfig tactic = NewTactic("護衛");
            tactic.modes[0].modeId = id;
            tactic.modes[0].actions = new[]
            {
                new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard },
            };
            sister.ConfirmAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;
            Submit(Root.Q<Button>("mode-edit-0"));
            Choose("保存");
            Assert.IsFalse(panel.Logic.IsDirty);
            Submit(Root.Q<Button>("mode-edit-0"));
            Choose("＋ 行動を追加");
            Choose("即時行動");
            Choose("回避");
            Choose("保存");
            Submit(Root.Q<Button>(className: "unified-action-row"));
            Choose("削除");
            Choose("保存");
            Assert.IsFalse(panel.Logic.IsDirty, "追加後に削除した技の未使用枠は、護衛モードの変更に数えない");
            Submit(Root.Q<Button>("save-button"));
            Assert.IsTrue(sister.TryResolveExplorationMode(id, out int index));
            Assert.AreEqual(0, index);
            Assert.IsNotNull(GameManager.Saves.Save(0));
            RenameMode(0, "独立コピー");
            Submit(Root.Q<Button>("save-button"));
            Assert.IsFalse(sister.TryResolveExplorationMode(id, out _));

            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.IsTrue(sister.TryResolveExplorationMode(id, out _));
            panel.OpenFor(sister);
            Assert.IsTrue(panel.Logic.AddModeToBuffer(panel.Logic.EditingBuffer.modes[0]));
            Submit(Root.Q<Button>("save-button"));
            Assert.IsFalse(sister.TryResolveExplorationMode(id, out _));
            Assert.IsTrue(panel.Logic.RemoveModeFromBuffer(2));
            Assert.IsTrue(panel.Logic.RemoveModeFromBuffer(0));
            Submit(Root.Q<Button>("save-button"));
            Assert.IsFalse(sister.TryResolveExplorationMode(id, out _));
        }

        [UnityTest]
        public IEnumerator RemoveMode_PreviewsAffectedRulesAndRefreshesShortcutSlotsBeforeSaving()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig tactic = NewTactic("A");
            tactic.modes = new[] { tactic.modes[0], new AIMode { modeName = "B" }, new AIMode { modeName = "C" } };
            tactic.shortcutModeBindings = new[] { 1, 2, -1, -1 };
            tactic.modeTransitionRules = new[]
            {
                new ModeTransitionRule { sourceModeIndex = 0, targetModeIndex = 1 },
                new ModeTransitionRule { sourceModeIndex = 1, targetModeIndex = 2 },
            };
            sister.SetAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;

            void DeleteB()
            {
                Submit(Root.Query<Button>(className: "mode-manage").ToList()[1]);
                Choose("このスロットから削除");
            }
            DeleteB();
            string preview = string.Join("\n", Root.Q("dialog-layer").Query<Label>().ToList().Select(label => label.text));
            Assert.That(preview, Does.Contain("1　A　→　2　B").And.Contain("2　B　→　3　C"));
            Choose("キャンセル");
            Assert.IsFalse(panel.Logic.IsDirty);
            DeleteB();
            Choose("削除");
            Assert.IsEmpty(panel.Logic.EditingBuffer.modeTransitionRules);
            Submit(Root.Q<Button>("shortcut-tab-button"));
            DropdownField shortcut = Root.Q<DropdownField>("shortcut-dropdown-0");
            CollectionAssert.AreEqual(new[] { "(未割当)", "1　A", "2　C" }, shortcut.choices);
            Assert.AreEqual("2　C", shortcut.value);
            Assert.AreEqual("(未割当)", Root.Q<DropdownField>("shortcut-dropdown-1").value);
            Submit(Root.Q<Button>("tactic-tab-button"));
            RenameMode(1, "防御");
            Assert.AreEqual("2　防御", shortcut.value);
            Submit(Root.Q<Button>(className: "mode-slot--add"));
            Submit(Root.Q<Button>("shortcut-tab-button"));
            Assert.AreEqual("3　新規モード", shortcut.choices[3]);
            shortcut.index = 3;
            Submit(Root.Q<Button>("save-button"));
            CompanionAIConfig saved = sister.GetAIConfig();
            Assert.AreEqual("新規モード", saved.modes[saved.shortcutModeBindings[0]].modeName);
            Submit(Root.Q<Button>("tactic-tab-button"));
            panel.Logic.ModeRegistry.Save(new AIMode { modeName = "入れ替え先" });
            Submit(Root.Query<Button>(className: "mode-manage").ToList()[2]);
            Choose("プリセットから選択");
            Choose("入れ替え先");
            Assert.AreEqual("3　入れ替え先", shortcut.value);

        }

        [UnityTest]
        public IEnumerator RuleDraft_CancelledConditionsAndActionStayOutOfSavedRules()
        {
            CompanionController3D sister = CreateCompanion("Sister", Vector3.zero);
            CompanionAISettingsController panel = CreatePanel();
            yield return null;
            CompanionAIConfig tactic = NewTactic("護衛");
            tactic.modes[0].actions = new[] { CompanionAISettingsLogic.CreateDefaultIdleSlot() };
            tactic.modes[0].actionRules = new[]
            {
                new AIRule { actionIndex = 0, probability = 100 },
                new AIRule { actionIndex = 0, probability = 25 },
            };
            tactic.modeTransitionRules = new[] { new ModeTransitionRule
            {
                sourceModeIndex = 0, targetModeIndex = 1,
                conditions = new[] { new AICondition { conditionType = AIConditionType.HpRatio, operandA = 44 } },
            } };
            sister.SetAIConfig(tactic);
            panel.OpenFor(sister);
            yield return null;
            Submit(Root.Q<Button>(className: "transition-row--clickable"));
            Choose("＋ 条件を追加");
            Choose("キャンセル");
            Choose("保存");
            Submit(Root.Q<Button>("mode-edit-0"));
            Choose("＋ 行動を追加");
            Choose("即時行動");
            Choose("回避");
            Choose("キャンセル");
            Assert.AreEqual(2, Root.Query<Button>(className: "unified-action-row").ToList().Count);
            Submit(Root.Q<Button>(className: "unified-action-row"));
            Choose("＋ 条件を追加");
            Choose("キャンセル");
            Choose("保存");
            void ReplaceAction(string result)
            {
                Submit(Root.Q<Button>(className: "unified-action-row"));
                Submit(Root.Q<Button>(className: "action-chip"));
                Choose("即時行動");
                Choose("回避");
                Choose(result);
                Choose("保存");
                Submit(Root.Q<Button>("save-button"));
                panel.OpenFor(sister);
            }
            ReplaceAction("キャンセル");
            CompanionAIConfig saved = panel.Logic.EditingBuffer;
            Assert.AreEqual(44, saved.modeTransitionRules.Single().conditions.Single().operandA);
            AIMode mode = saved.modes[0];
            Assert.AreEqual(0, mode.actionRules[0].conditions?.Length ?? 0);
            Assert.AreEqual(mode.actionRules[0].actionIndex, mode.actionRules[1].actionIndex);
            Submit(Root.Q<Button>("mode-edit-0"));
            ReplaceAction("保存");
            mode = panel.Logic.EditingBuffer.modes[0];
            Assert.AreEqual((int)InstantAction.Dodge, mode.actions[mode.actionRules[0].actionIndex].paramId);
            Assert.AreEqual(mode.defaultActionIndex, mode.actionRules[1].actionIndex);
            Assert.AreNotEqual(mode.actionRules[0].actionIndex, mode.actionRules[1].actionIndex);
        }

        private VisualElement Root => _document.rootVisualElement;

        private Button Preset(string title) => Root.Q<ScrollView>("preset-scroll").Query<Button>().ToList()
            .Single(button => button.text == title);

        private Button DialogButton(string title) => Root.Q("dialog-layer").Query<Button>().ToList()
            .Single(button => button.text == title);

        private CompanionAISettingsController CreatePanel()
        {
            GameObject panel = NewObject("Companion AI settings", Vector3.zero);
            _document = panel.AddComponent<UIDocument>();
            _document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/MyAsset/UI/GamePanelSettings.asset");
            _document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                "Assets/MyAsset/UI/CompanionAISettings/CompanionAISettings.uxml");
            Assert.IsNotNull(_document.panelSettings);
            Assert.IsNotNull(_document.visualTreeAsset);
            return panel.AddComponent<CompanionAISettingsController>();
        }

        private CompanionController3D CreateCompanion(string name, Vector3 position, string persistentId = null)
        {
            GameObject body = NewObject(name, position);
            CharacterInfo character = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, CharacterFeature.Companion);
            _characters.Add(character);
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(character);
            CompanionController3D controller = body.AddComponent<CompanionController3D>();
            if (persistentId != null)
            {
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(CompanionController3D).GetField("persistentAiId", fields)?.SetValue(controller, persistentId);
                typeof(CompanionController3D).GetField("tactics", fields).SetValue(controller, NewTactic("Authored " + name));
            }
            body.SetActive(true);
            return controller;
        }

        private GameObject NewObject(string name, Vector3 position)
        {
            GameObject instance = new GameObject(name);
            instance.SetActive(false);
            SceneManager.MoveGameObjectToScene(instance, _room);
            instance.transform.position = position;
            return instance;
        }

        private static CompanionAIConfig NewTactic(string firstMode) => new CompanionAIConfig
        {
            modes = new[]
            {
                new AIMode { modeName = firstMode, judgeInterval = new Vector2(0.4f, 0.6f) },
                new AIMode { modeName = "Fallback", judgeInterval = new Vector2(0.4f, 0.6f) },
            },
            shortcutModeBindings = CompanionAISettingsLogic.CreateDefaultShortcutBindings(),
        };

        private static void SetResources(CharacterActor3D actor, float mp, int maxMp, float stamina, float maxStamina)
        {
            ref CharacterResources vitals = ref GameManager.Data.GetResources(actor.Actor.Hash);
            ref CharacterVitalLimits limits = ref GameManager.Data.GetVitalLimits(actor.Actor.Hash);
            vitals.currentMp = mp;
            limits.maxMp = maxMp;
            vitals.currentStamina = stamina;
            limits.maxStamina = maxStamina;
        }

        private static void Submit(Button button)
        {
            Assert.IsNotNull(button);
            Assert.IsTrue(button.enabledInHierarchy);
            Assert.IsNotNull(button.panel);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }
    }
}
#endif
