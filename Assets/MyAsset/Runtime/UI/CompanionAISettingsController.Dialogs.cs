// モード詳細/モード遷移/統合行動ルール編集ダイアログ (コアダイアログ群) を担当する partial。
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using Game.Core;

namespace Game.Runtime
{
    /// <summary>
    /// CompanionAISettingsController の partial。
    /// モード詳細ダイアログ / モード遷移ダイアログ / 統合行動ルール編集ダイアログ と、
    /// その内部で共通利用される小さいヘルパ (BuildDetailSection / CloneMode 系) を持つ。
    /// TargetFilter / Conditions / ActionPicker は同名の別 partial ファイルに分割している。
    /// Dialog 本体は UXML に事前定義せず、すべてコード側で構築する（既存ダイアログと同じパターン）。
    /// </summary>
    public partial class CompanionAISettingsController
    {
        // =========================================================================
        // Mode Detail Dialog
        // =========================================================================

        /// <summary>
        /// モード詳細編集ダイアログを表示する。
        /// 編集用のローカルバッファを保持し、保存時に CompanionAISettingsLogic.UpdateModeInBuffer へ書き戻す。
        /// </summary>
        private void ShowModeDetailDialog(int slotIndex)
        {
            if (_dialogLayer.childCount > 0) { return; }
            AIMode[] modes = _logic.EditingBuffer.modes;
            if (modes == null || slotIndex < 0 || slotIndex >= modes.Length)
            {
                return;
            }

            // 編集用ローカルバッファ（保存するまで実バッファには反映しない）
            AIMode working = CloneMode(modes[slotIndex]);

            VisualElement dialog = BuildModalDialog("行動を編集　" + ModeTitle(working, slotIndex),
                "「保存」で編集画面に戻り、最後に「保存して反映」でシスターに指示します。");
            dialog.AddToClassList("mode-detail-dialog");

            // スクロール可能なコンテナ
            ScrollView scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("mode-detail-scroll");
            dialog.Add(scroll);

            // === 基本設定 ===
            VisualElement basicSection = BuildDetailSection("基本設定");

            TextField nameField = new TextField("モード名");
            nameField.tooltip = "戦術のモード一覧や切り替え条件に表示する名前です。";
            nameField.value = working.modeName ?? "";
            nameField.AddToClassList("mode-detail-field");
            nameField.RegisterValueChangedCallback(evt => working.modeName = evt.newValue);
            basicSection.Add(nameField);

            // 判定間隔 min/max
            VisualElement intervalRow = new VisualElement();
            intervalRow.AddToClassList("mode-detail-inline-row");

            FloatField intervalMin = new FloatField("判定間隔 最小(秒)");
            intervalMin.value = working.judgeInterval.x;
            intervalMin.tooltip = "次に行動や条件を見直すまでの最短時間です。短くすると変化に早く反応します。";
            intervalMin.RegisterValueChangedCallback(evt =>
            {
                Vector2 v = working.judgeInterval;
                v.x = Mathf.Max(0f, evt.newValue);
                working.judgeInterval = v;
            });
            intervalRow.Add(intervalMin);

            FloatField intervalMax = new FloatField("判定間隔 最大(秒)");
            intervalMax.value = working.judgeInterval.y;
            intervalMax.tooltip = "次の判定まで待つ時間は、最小と最大の間から選ばれます。";
            intervalMax.RegisterValueChangedCallback(evt =>
            {
                Vector2 v = working.judgeInterval;
                v.y = Mathf.Max(v.x, evt.newValue);
                working.judgeInterval = v;
            });
            intervalRow.Add(intervalMax);
            basicSection.Add(intervalRow);

            // defaultActionIndex は「行動」セクションのデフォルト行（DEFAULT バッジ付き）から
            // 直接編集する。ここでは IntegerField を出さないことでユーザーが index を意識しなくて
            // 済むようにする（Phase 5 UX 刷新）。

            // === ターゲット選定 (targetSelects) — JudgmentLoop 第1層 ===
            VisualElement targetSelectsSection = BuildDetailSection("狙う相手の選び方");

            VisualElement targetSelectsList = new VisualElement();
            targetSelectsList.AddToClassList("mode-detail-list");
            targetSelectsSection.Add(targetSelectsList);

            Action rebuildTargetSelects = null;
            Action rebuildTargetRules = null;
            rebuildTargetSelects = () =>
            {
                RebuildTargetSelectList(targetSelectsList, () => working.targetSelects,
                    arr => working.targetSelects = arr, rebuildTargetSelects,
                    () => working.targetRules, arr => working.targetRules = arr);
                rebuildTargetRules();
            };

            Button addTargetSelectButton = new Button(() =>
            {
                AITargetSelect newTs = NearestEnemy();
                int newCount = (working.targetSelects != null ? working.targetSelects.Length : 0) + 1;
                AITargetSelect[] newArr = new AITargetSelect[newCount];
                if (working.targetSelects != null)
                {
                    for (int i = 0; i < working.targetSelects.Length; i++)
                    {
                        newArr[i] = working.targetSelects[i];
                    }
                }
                newArr[newCount - 1] = newTs;
                working.targetSelects = newArr;
                rebuildTargetSelects();
            });
            addTargetSelectButton.text = "＋ ターゲット選定を追加";
            addTargetSelectButton.tooltip = "新しいターゲット選定パターンを追加";
            addTargetSelectButton.AddToClassList("mode-detail-add-button");
            targetSelectsSection.Add(addTargetSelectButton);

            // === ターゲット切替ルール (targetRules) — JudgmentLoop 第1層ルール ===
            VisualElement targetRulesSection = BuildDetailSection("狙う相手を変える条件（上から優先）");

            VisualElement targetRulesList = new VisualElement();
            targetRulesList.AddToClassList("mode-detail-list");
            targetRulesSection.Add(targetRulesList);

            var targetHint = new VisualElement();
            void RefreshTargetHint()
            {
                targetHint.Clear();
                if (working.targetRules.Length != 0 || !RequiresTarget(working)) { return; }
                var warning = new Label("狙う相手が未設定です。敵を指定する行動を使うには標的を設定してください。");
                warning.AddToClassList("modal-dialog__body");
                targetHint.Add(warning);
                var suggest = new Button(() =>
                {
                    int index = working.targetSelects.Length;
                    Array.Resize(ref working.targetSelects, index + 1);
                    working.targetSelects[index] = NearestEnemy();
                    working.targetRules = new[] { AlwaysTarget(index) };
                    rebuildTargetSelects();
                }) { name = "suggest-nearest-enemy", text = "近い敵を狙う" };
                suggest.AddToClassList("secondary-button");
                targetHint.Add(suggest);
            }
            rebuildTargetRules = () =>
            {
                RebuildTargetRuleList(targetRulesList, () => working.targetRules,
                    arr => working.targetRules = arr, () => working, rebuildTargetRules);
                RefreshTargetHint();
            };
            rebuildTargetSelects();

            Button addTargetRuleButton = new Button(() =>
            {
                AIRule newRule = AlwaysTarget(0);
                int newCount = (working.targetRules != null ? working.targetRules.Length : 0) + 1;
                AIRule[] newArr = new AIRule[newCount];
                if (working.targetRules != null)
                {
                    for (int i = 0; i < working.targetRules.Length; i++)
                    {
                        newArr[i] = working.targetRules[i];
                    }
                }
                newArr[newCount - 1] = newRule;
                working.targetRules = newArr;
                rebuildTargetRules();
            });
            addTargetRuleButton.text = "＋ ターゲット切替ルールを追加";
            addTargetRuleButton.tooltip = "新しいターゲット切替ルールを追加";
            addTargetRuleButton.AddToClassList("mode-detail-add-button");
            targetRulesSection.Add(addTargetRuleButton);

            // === 行動ルール（上から優先） — Phase 5 統合UI ===
            // 「1ルール = 条件 + 行動」として 1行で見せる。上から順に評価され、最初に成立した
            // ルールの行動が実行される。デフォルト行動はリスト末尾に DEFAULT バッジ付きで表示。
            // 行クリックで [編集 / 別条件で複製 / 削除] メニューを開く。
            VisualElement actionSection = BuildDetailSection("行動ルール（上から優先）");
            scroll.Add(actionSection);
            scroll.Add(basicSection);
            scroll.Add(targetSelectsSection);
            scroll.Add(targetRulesSection);

            Label actionHint = new Label("最初に条件が合った行動を取ります。どれも合わない時は基本行動に戻ります。");
            actionHint.AddToClassList("section-hint");
            actionSection.Add(actionHint);
            actionSection.Add(targetHint);

            VisualElement unifiedList = new VisualElement();
            unifiedList.AddToClassList("mode-detail-list");
            unifiedList.AddToClassList("unified-action-list");
            unifiedList.RegisterCallback<NavigationMoveEvent>(OnUnifiedActionListMove, TrickleDown.TrickleDown);
            actionSection.Add(unifiedList);

            // struct working を reassign する必要があるので getter/setter closure で書き戻す
            Action rebuildUnified = null;
            rebuildUnified = () =>
            {
                RebuildUnifiedActionList(unifiedList, () => working, m => working = m, rebuildUnified);
                RefreshTargetHint();
            };
            rebuildUnified();

            Button addActionRuleButton = new Button(() =>
            {
                ShowActionPickerDialog(PickerTabId.Attack, picked =>
                {
                    AIMode draft = CompanionAISettingsLogic.AddActionRuleWithNewSlot(
                        working, Array.Empty<AICondition>(), picked, 100);
                    OpenActionRuleEditorForIndex(draft.actionRules.Length - 1, isNewlyAdded: true,
                        () => draft, m => working = m, rebuildUnified);
                });
            });
            addActionRuleButton.text = "＋ 行動を追加";
            addActionRuleButton.tooltip = "新しい行動ルールを追加（行動を選択→条件を設定）";
            addActionRuleButton.AddToClassList("mode-detail-add-button");
            actionSection.Add(addActionRuleButton);

            // === ボタン列 ===
            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("保存", "primary-button", () =>
            {
                // 未変更なら出撃時の号令やプリセットの参照先を保ち、編集済みにしない。
                bool changed = !SameModeSettings(modes[slotIndex], working);
                if (changed)
                {
                    // 追加後に削除した行動は、未参照の技枠だけが残る。
                    working = CompanionAISettingsLogic.GcOrphanActionSlots(working);
                    changed = !SameModeSettings(modes[slotIndex], working);
                }
                if (changed)
                {
                    working.modeId = "";
                    _logic.UpdateModeInBuffer(slotIndex, working);
                    RefreshEditor();
                    RefreshDirtyIndicator();
                }
                _modeSlotsContainer.Q<Button>($"mode-edit-{slotIndex}").Focus();
            }));
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));
            dialog.Add(buttons);

            ShowDialog(dialog);
            (unifiedList.Q<Button>() ?? addActionRuleButton).Focus();
        }

        // =====================================================================
        // Phase 5: 統合「行動」リスト
        //
        // 1行=1ルール(条件+行動) として表示する。
        // - 通常ルール行: [#N] 行動名 / 条件サマリ  → クリックで行動詳細ダイアログへ直行
        // - デフォルト行: DEFAULTバッジ + 実際の既定行動 / (編集不可)  → クリック不可
        //
        // 中間メニュー（編集/複製/削除の選択）は廃止し、詳細ダイアログのフッターに
        // 「別条件で複製」「削除」を配置する（モックアップ仕様）。
        // =====================================================================

        private static void OnUnifiedActionListMove(NavigationMoveEvent evt)
        {
            if (evt.direction is not (NavigationMoveEvent.Direction.Up or NavigationMoveEvent.Direction.Down)
                || evt.currentTarget is not VisualElement list || evt.target is not Button row || row.parent != list)
            {
                return;
            }

            // 標準の方向探索から外れるスクロール範囲外の行にも順に移動できるようにする。
            int index = list.IndexOf(row) + (evt.direction == NavigationMoveEvent.Direction.Down ? 1 : -1);
            if (index < 0 || index >= list.childCount || list[index] is not Button next) { return; }
            row.focusController.IgnoreEvent(evt);
            evt.StopPropagation();
            next.Focus();
            list.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(next);
        }

        /// <summary>
        /// 「行動」統合リストを描画する。AIMode(struct) の丸ごと再構築が必要なので
        /// getter/setter の closure を受ける。
        /// internal にしてあるのは EditMode 結合テスト用途（InternalsVisibleTo で公開）。
        /// </summary>
        internal void RebuildUnifiedActionList(
            VisualElement container,
            Func<AIMode> getMode,
            Action<AIMode> setMode,
            Action rebuild)
        {
            container.Clear();

            AIMode mode = getMode();
            AIRule[] rules = mode.actionRules ?? new AIRule[0];

            if (rules.Length == 0 && (mode.actions == null || mode.actions.Length == 0))
            {
                Label empty = new Label("(まだ行動がありません。下の『＋ 行動を追加』から登録してください)");
                empty.AddToClassList("mode-detail-empty");
                container.Add(empty);
                // actions が空ならデフォルト行も情報を持たないので出さない
                return;
            }

            // 通常ルール行（クリックで詳細ダイアログを開く）
            for (int i = 0; i < rules.Length; i++)
            {
                int idx = i;
                AIRule rule = rules[idx];
                Button row = new Button(() =>
                    OpenActionRuleEditorForIndex(idx, isNewlyAdded: false, getMode, setMode, rebuild));
                PopulateUnifiedActionRow(row, rule, mode, idx, isDefault: false);
                container.Add(row);
            }

            // デフォルト行動（DEFAULTバッジ付き、ルール不一致時の既定行動）
            // 実際のフォールバックを表示する読み取り専用行。
            VisualElement defaultRow = new VisualElement();
            PopulateUnifiedActionRow(defaultRow, default, mode, -1, isDefault: true);
            container.Add(defaultRow);

        }

        /// <summary>
        /// 指定 ruleIdx のルールに対して統合編集ダイアログを開き、各コールバックを配線する。
        /// 行クリック・「＋ 行動を追加」両方から呼ばれる共通エントリ。
        /// </summary>
        private void OpenActionRuleEditorForIndex(
            int idx,
            bool isNewlyAdded,
            Func<AIMode> getMode,
            Action<AIMode> setMode,
            Action rebuild)
        {
            AIMode modeNow = getMode();
            if (modeNow.actionRules == null || idx < 0 || idx >= modeNow.actionRules.Length)
            {
                return;
            }

            AIRule ruleNow = modeNow.actionRules[idx];
            ShowUnifiedActionRuleEditorDialog(
                ruleNow,
                modeNow,
                idx,
                isNewlyAdded,
                onConfirmMeta: editedMeta =>
                {
                    AIMode m = getMode();
                    if (m.actionRules != null && idx < m.actionRules.Length)
                    {
                        if (editedMeta.replacement.HasValue)
                        {
                            m = CompanionAISettingsLogic.ReplaceActionRuleSlot(m, idx, editedMeta.replacement.Value);
                        }
                        AIRule r = m.actionRules[idx];
                        r.conditions = editedMeta.conditions;
                        r.probability = editedMeta.probability;
                        var rules = new List<AIRule>(m.actionRules);
                        rules.RemoveAt(idx);
                        rules.Insert(editedMeta.priority, r);
                        m.actionRules = rules.ToArray();
                        setMode(m);
                    }
                    rebuild();
                },
                onDuplicate: () =>
                {
                    AIMode m = getMode();
                    m = CompanionAISettingsLogic.DuplicateActionRule(m, idx);
                    setMode(m);
                    rebuild();
                },
                onDelete: () =>
                {
                    AIMode m = getMode();
                    m = CompanionAISettingsLogic.RemoveActionRule(m, idx);
                    setMode(m);
                    rebuild();
                });
        }

        /// <summary>
        /// 統合行動リストの1行ビルダー。
        /// 通常行: [優先度] 行動名 ─ 条件サマリ
        /// デフォルト行は、ルール不一致時の実際の既定行動を表示する（編集不可）。
        /// </summary>
        private void PopulateUnifiedActionRow(VisualElement row, AIRule rule, AIMode mode, int priorityIdx, bool isDefault)
        {
            row.AddToClassList("unified-action-row");
            if (isDefault)
            {
                row.AddToClassList("unified-action-row--default");
            }

            // 左端: 優先度番号 or DEFAULTバッジ
            if (isDefault)
            {
                Label badge = new Label("基本");
                badge.AddToClassList("unified-action-row__default-badge");
                row.Add(badge);
            }
            else
            {
                Label priority = new Label("#" + (priorityIdx + 1));
                priority.AddToClassList("unified-action-row__priority");
                row.Add(priority);
            }

            int actionIndex = isDefault ? mode.EffectiveDefaultActionIndex : rule.actionIndex;
            string actionText = mode.actions != null && actionIndex >= 0 && actionIndex < mode.actions.Length
                ? ResolveActionSlotLabel(mode.actions[actionIndex]) : (isDefault ? "何もしない" : "(未設定)");
            Label actionName = new Label(actionText);
            actionName.AddToClassList("unified-action-row__action");
            row.Add(actionName);

            // Sustained なら継続時間を小さく表示（通常行のみ）
            if (!isDefault
                && mode.actions != null
                && rule.actionIndex >= 0
                && rule.actionIndex < mode.actions.Length
                && mode.actions[rule.actionIndex].execType == ActionExecType.Sustained)
            {
                ActionSlot slot = mode.actions[rule.actionIndex];
                Label duration = new Label(SustainedActionMetadata.GetDurationLabel(slot.paramValue));
                duration.tooltip = SustainedActionMetadata.GetNaturalEndCondition((SustainedAction)slot.paramId);
                duration.AddToClassList("unified-action-row__duration");
                row.Add(duration);
            }

            // 区切り
            Label sep = new Label("─");
            sep.AddToClassList("unified-action-row__sep");
            row.Add(sep);

            // 右側: 条件サマリ（補助）
            Label conditions = new Label(FormatRuleConditionSummary(rule, isDefault));
            conditions.AddToClassList("unified-action-row__conditions");
            row.Add(conditions);

            // 右端: 発動確率（通常行かつ100%以外のみ）
            if (!isDefault && rule.probability != 100)
            {
                Label prob = new Label(rule.probability + "%");
                prob.tooltip = "発動確率（条件成立しても確率的にスキップ）";
                prob.AddToClassList("unified-action-row__prob");
                row.Add(prob);
            }

            // 行全体にツールチップでも詳細を再掲
            row.tooltip = isDefault
                ? (actionIndex < 0 ? "どの行動ルールも選ばれなかったときは何もしません。"
                    : $"どの行動ルールも選ばれなかったときは「{actionText}」を使います。")
                : $"優先順位 {priorityIdx + 1}。{FormatRuleConditionSummary(rule, false)}。発動確率 {rule.probability}% で「{actionText}」を選びます。決定で条件と行動を編集できます。";
        }

        /// <summary>
        /// ルールが指す ActionSlot の表示名（"#index" プレフィックスなし）。
        /// index を露出しないのが Phase 5 の方針。
        /// </summary>
        private string FormatRuleActionName(AIRule rule, AIMode mode)
        {
            if (mode.actions != null && rule.actionIndex >= 0 && rule.actionIndex < mode.actions.Length)
            {
                return ResolveActionSlotLabel(mode.actions[rule.actionIndex]);
            }
            return "(未設定)";
        }

        /// <summary>
        /// 条件サマリの1行テキスト。条件数だけ示す簡易版。
        /// デフォルト行は「ルール不一致時の既定行動」固定。
        /// </summary>
        private string FormatRuleConditionSummary(AIRule rule, bool isDefault)
        {
            if (isDefault)
            {
                return "どの条件にも合わない時";
            }
            int condCount = rule.conditions != null ? rule.conditions.Length : 0;
            if (condCount == 0)
            {
                return "無条件（常時成立）";
            }
            return SummarizeConditions(rule.conditions);
        }

        /// <summary>
        /// ResolveInitialTab の安全版。actionIndex が範囲外でも Attack にフォールバックする。
        /// </summary>
        private PickerTabId ResolveInitialTabSafe(AIMode mode, int actionIndex)
        {
            if (mode.actions == null || actionIndex < 0 || actionIndex >= mode.actions.Length)
            {
                return PickerTabId.Attack;
            }
            return ResolveInitialTab(mode.actions[actionIndex]);
        }

        /// <summary>
        /// 行動詳細で保存した内容。差し替えた技も判定順を変える前の規則に適用する。
        /// </summary>
        private struct EditedRuleMeta
        {
            public AICondition[] conditions;
            public byte probability;
            public int priority;
            public ActionSlot? replacement;
        }

        // =========================================================================
        // 統合アクションルール編集ダイアログ（Phase 5）
        //
        // 1クリックで行動詳細ウインドウが開き、その中で「行動」「各条件」「発動確率」を
        // 個別にクリックして編集できる。「別条件で複製」「削除」はフッターに配置。
        //
        // 行動変更・各条件編集はスタック式サブダイアログで開く（このダイアログは残る）。
        // ActionSlot の差し替えは ReplaceActionRuleSlot を経由するため、親UI側で
        // 共有判定と append/in-place の使い分けが自動で行われる。
        // =========================================================================

        private void ShowUnifiedActionRuleEditorDialog(
            AIRule initialRule,
            AIMode parentMode,
            int priority,
            bool isNewlyAdded,
            Action<EditedRuleMeta> onConfirmMeta,
            Action onDuplicate,
            Action onDelete)
        {
            AIRule working = CloneRule(initialRule);
            ActionSlot? replacement = null;

            string titleText = isNewlyAdded ? "追加した行動の条件を設定" : FormatRuleActionName(working, parentMode);
            VisualElement dialog = BuildModalDialog(
                titleText,
                "すべての条件を満たした時に、指定した確率で行動します。行動や条件を選ぶと変更できます。");
            dialog.AddToClassList("unified-action-editor-dialog");

            ScrollView scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("mode-detail-scroll");
            dialog.Add(scroll);

            // === この条件で実行する行動（クリッカブルチップ） ===
            VisualElement actionSection = BuildDetailSection("この条件で実行する行動");
            Label actionHint = new Label("クリックして別の行動に差し替え");
            actionHint.AddToClassList("section-hint");
            actionSection.Add(actionHint);
            scroll.Add(actionSection);

            // 行動チップはクリックで ActionPicker を stacked ダイアログで開く。
            // BuildDialogButton は CloseDialog を挟むので使わず、直接 Button を使う。
            // クロージャ内で chip 自身を参照するため、先に null で宣言してから割当する。
            Button actionChip = null;
            actionChip = new Button(() =>
            {
                ShowActionPickerDialog(
                    ResolveInitialTabSafe(parentMode, working.actionIndex),
                    picked =>
                    {
                        replacement = picked;
                        UpdateActionChipLabel(actionChip, picked);
                    });
            });
            UpdateActionChipLabel(actionChip, ResolveActionSlotFromRule(working, parentMode));
            actionChip.AddToClassList("action-chip");
            actionSection.Add(actionChip);

            // === 条件（クリッカブルチップリスト） ===
            VisualElement conditionsSection = BuildDetailSection("条件（AND結合）");
            Label condHint = new Label("各条件をクリックして詳細を編集。追加・削除もここから。");
            condHint.AddToClassList("section-hint");
            conditionsSection.Add(condHint);
            scroll.Add(conditionsSection);

            VisualElement conditionsList = new VisualElement();
            conditionsList.AddToClassList("condition-chip-list");
            conditionsSection.Add(conditionsList);

            Action rebuildConditions = null;
            rebuildConditions = () => RebuildConditionChipList(
                conditionsList,
                () => working.conditions,
                arr => working.conditions = arr,
                rebuildConditions);
            rebuildConditions();

            Button addCondButton = BuildAddConditionButton(50, updated =>
            {
                Array.Resize(ref working.conditions, working.conditions.Length + 1);
                working.conditions[^1] = updated;
                rebuildConditions();
            });
            addCondButton.text = "＋ 条件を追加";
            addCondButton.tooltip = "新しい条件を追加（すべて AND で結合されます）";
            addCondButton.AddToClassList("mode-detail-add-button");
            conditionsSection.Add(addCondButton);

            VisualElement prioritySection = BuildDetailSection("優先順位");
            var positions = new List<string>();
            for (int i = 0; i < parentMode.actionRules.Length; i++) { positions.Add((i + 1).ToString()); }
            var priorityField = new DropdownField("判定順", positions, priority)
            {
                name = "action-rule-priority",
                tooltip = "先頭から条件を確認します。番号を変更して保存すると、行動と条件が一緒に移動します。",
            };
            priorityField.SetEnabled(positions.Count > 1);
            prioritySection.Add(priorityField);
            scroll.Add(prioritySection);

            // === 発動確率 ===
            VisualElement probSection = BuildDetailSection("発動確率");
            scroll.Add(probSection);

            Slider probSlider = new Slider("発動確率(%)", 0, 100);
            probSlider.value = working.probability;
            probSlider.tooltip = "ルール条件成立時にこの行動を選ぶ確率(0-100)。100未満なら確率的にスキップされ、次のルールに評価が進む。";
            probSlider.showInputField = true;
            probSlider.RegisterValueChangedCallback(evt =>
            {
                working.probability = (byte)Mathf.Clamp(Mathf.RoundToInt(evt.newValue), 0, 100);
            });
            probSection.Add(probSlider);

            // === フッター: 左に 複製/削除、右に 保存/キャンセル ===
            VisualElement footer = new VisualElement();
            footer.AddToClassList("modal-dialog__buttons");
            footer.AddToClassList("modal-dialog__buttons--split");

            VisualElement footerLeft = new VisualElement();
            footerLeft.AddToClassList("modal-dialog__buttons-group");
            footerLeft.Add(BuildDialogButton("別条件で複製", "secondary-button", onDuplicate));
            footerLeft.Add(BuildDialogButton("削除", "danger-button", onDelete));
            footer.Add(footerLeft);

            VisualElement footerRight = new VisualElement();
            footerRight.AddToClassList("modal-dialog__buttons-group");
            footerRight.Add(BuildDialogButton("キャンセル", "secondary-button", null));
            footerRight.Add(BuildDialogButton("保存", "primary-button", () =>
            {
                EditedRuleMeta meta = new EditedRuleMeta
                {
                    conditions = working.conditions,
                    probability = working.probability,
                    priority = priorityField.index,
                    replacement = replacement,
                };
                onConfirmMeta?.Invoke(meta);
            }));
            footer.Add(footerRight);

            dialog.Add(footer);

            ShowDialog(dialog);
        }

        /// <summary>
        /// アクションチップのラベル/tooltipを現在の ActionSlot 内容で更新する。
        /// 行動差し替え時にもこれで即時反映する。
        /// </summary>
        private void UpdateActionChipLabel(Button chip, ActionSlot slot)
        {
            string name = ResolveActionSlotLabel(slot);
            chip.text = string.IsNullOrEmpty(name) ? "(未設定) — 選択してください" : name;
            chip.tooltip = "このルールが成立したときの行動です。決定で行動の候補を開きます。";
        }

        /// <summary>
        /// AIRule の actionIndex から ActionSlot を解決する。範囲外なら default(ActionSlot)。
        /// </summary>
        private ActionSlot ResolveActionSlotFromRule(AIRule rule, AIMode mode)
        {
            if (mode.actions != null && rule.actionIndex >= 0 && rule.actionIndex < mode.actions.Length)
            {
                return mode.actions[rule.actionIndex];
            }
            return default;
        }

        // =========================================================================
        // Mode Transition Dialog
        // =========================================================================

        /// <summary>
        /// モード遷移ルールを編集するダイアログを表示する。
        /// ruleIndex < 0 の場合は新規追加。
        /// </summary>
        private void ShowModeTransitionDialog(int ruleIndex)
        {
            CompanionAIConfig buffer = _logic.EditingBuffer;
            AIMode[] modes = buffer.modes;
            int modeCount = modes != null ? modes.Length : 0;

            if (modeCount == 0)
            {
                ShowInfoDialog("モードが1個もありません。先にモードを追加してください。");
                return;
            }

            bool isNew = ruleIndex < 0;
            ModeTransitionRule working;
            if (isNew)
            {
                working = new ModeTransitionRule
                {
                    sourceModeIndex = -1,
                    targetModeIndex = 0,
                    conditions = new AICondition[0],
                };
            }
            else
            {
                ModeTransitionRule[] rules = buffer.modeTransitionRules;
                if (rules == null || ruleIndex >= rules.Length)
                {
                    return;
                }
                working = CloneTransitionRule(rules[ruleIndex]);
            }

            VisualElement dialog = BuildModalDialog(
                isNew ? "切り替え条件を追加" : "切り替え条件を編集",
                "すべての条件を満たすと、指定したモードに切り替わります。条件が空なら常に切り替えます。");
            dialog.AddToClassList("mode-detail-dialog");

            ScrollView scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("mode-detail-scroll");
            dialog.Add(scroll);

            // === モード選択 ===
            VisualElement modeSection = BuildDetailSection("モード");
            scroll.Add(modeSection);

            // sourceModeIndex (-1 = 任意)
            List<string> sourceChoices = new List<string>();
            sourceChoices.Add("(任意のモード)");
            for (int i = 0; i < modeCount; i++)
            {
                sourceChoices.Add(ModeTitle(modes[i], i));
            }
            int sourceInitial = working.sourceModeIndex < 0 ? 0 : Mathf.Clamp(working.sourceModeIndex + 1, 0, sourceChoices.Count - 1);
            DropdownField sourceDropdown = new DropdownField("切り替え前", sourceChoices, sourceInitial);
            sourceDropdown.tooltip = "「任意のモード」ならどのモードからでも切り替わります。";
            sourceDropdown.RegisterValueChangedCallback(evt =>
            {
                int idx = sourceDropdown.index;
                working.sourceModeIndex = idx <= 0 ? -1 : idx - 1;
            });
            modeSection.Add(sourceDropdown);

            // targetModeIndex
            List<string> targetChoices = new List<string>();
            for (int i = 0; i < modeCount; i++)
            {
                targetChoices.Add(ModeTitle(modes[i], i));
            }
            int targetInitial = Mathf.Clamp(working.targetModeIndex, 0, Mathf.Max(0, targetChoices.Count - 1));
            DropdownField targetDropdown = new DropdownField("切り替え先", targetChoices, targetInitial);
            targetDropdown.tooltip = "条件成立時に切り替え先となるモード";
            targetDropdown.RegisterValueChangedCallback(evt =>
            {
                working.targetModeIndex = targetDropdown.index;
            });
            modeSection.Add(targetDropdown);

            // === 条件 ===
            VisualElement conditionsSection = BuildDetailSection("切り替える条件（すべて満たす時）");
            scroll.Add(conditionsSection);

            VisualElement conditionsList = new VisualElement();
            conditionsList.AddToClassList("condition-chip-list");
            conditionsSection.Add(conditionsList);

            // Phase 5: チップ式（クリックで個別編集ダイアログ）に統一
            Action rebuildConditions = null;
            rebuildConditions = () => RebuildConditionChipList(
                conditionsList,
                () => working.conditions,
                arr => working.conditions = arr,
                rebuildConditions);
            rebuildConditions();

            Button addCondButton = BuildAddConditionButton(30, updated =>
            {
                Array.Resize(ref working.conditions, working.conditions.Length + 1);
                working.conditions[^1] = updated;
                rebuildConditions();
            });
            addCondButton.text = "＋ 条件を追加";
            addCondButton.tooltip = "モードを切り替える条件を追加します。複数あるときは、すべて満たす必要があります。";
            addCondButton.AddToClassList("mode-detail-add-button");
            conditionsSection.Add(addCondButton);

            // === ボタン列 ===
            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("保存", "primary-button", () =>
            {
                ModeTransitionRule[] existing = _logic.EditingBuffer.modeTransitionRules;
                if (isNew)
                {
                    int existingCount = existing != null ? existing.Length : 0;
                    ModeTransitionRule[] newArr = new ModeTransitionRule[existingCount + 1];
                    if (existing != null)
                    {
                        for (int i = 0; i < existingCount; i++)
                        {
                            newArr[i] = existing[i];
                        }
                    }
                    newArr[existingCount] = working;
                    _logic.SetTransitionRulesInBuffer(newArr);
                }
                else
                {
                    if (existing == null || ruleIndex >= existing.Length)
                    {
                        return;
                    }
                    ModeTransitionRule[] newArr = new ModeTransitionRule[existing.Length];
                    for (int i = 0; i < existing.Length; i++)
                    {
                        newArr[i] = i == ruleIndex ? working : existing[i];
                    }
                    _logic.SetTransitionRulesInBuffer(newArr);
                }
                RefreshEditor();
                RefreshDirtyIndicator();
            }));
            if (!isNew)
            {
                buttons.Add(BuildDialogButton("削除", "danger-button", () =>
                {
                    ModeTransitionRule[] existing = _logic.EditingBuffer.modeTransitionRules;
                    if (existing == null || ruleIndex >= existing.Length)
                    {
                        return;
                    }
                    ModeTransitionRule[] newArr = new ModeTransitionRule[existing.Length - 1];
                    int dst = 0;
                    for (int i = 0; i < existing.Length; i++)
                    {
                        if (i == ruleIndex)
                        {
                            continue;
                        }
                        newArr[dst++] = existing[i];
                    }
                    _logic.SetTransitionRulesInBuffer(newArr);
                    RefreshEditor();
                    RefreshDirtyIndicator();
                }));
            }
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));
            dialog.Add(buttons);

            ShowDialog(dialog);
        }

        // =========================================================================
        // Helpers (Mode/Rule clone, action slot label, detail section wrapper)
        // =========================================================================

        private bool IsActionUnlocked(ActionExecType execType, int paramId)
        {
            if (_actionTypeRegistry == null)
            {
                // レジストリ未設定時は全て解放扱い
                return true;
            }
            return _actionTypeRegistry.IsUnlocked(new ActionUnlockKey { execType = execType, paramId = paramId });
        }

        private string ResolveActionSlotLabel(ActionSlot slot)
        {
            // displayName 優先
            if (!string.IsNullOrEmpty(slot.displayName))
            {
                return slot.displayName;
            }

            if (slot.execType == ActionExecType.Attack || slot.execType == ActionExecType.Cast)
            {
                AttackInfo info = ResolveAttackSlot(slot);
                if (info != null) { return string.IsNullOrEmpty(info.attackName) ? info.name : info.attackName; }
            }

            // UseItem は _itemCatalog から paramValue (itemId) で解決
            if (slot.execType == ActionExecType.Instant
                && slot.paramId == (int)InstantAction.UseItem
                && _itemCatalog != null)
            {
                int itemId = Mathf.RoundToInt(slot.paramValue);
                for (int i = 0; i < _itemCatalog.Length; i++)
                {
                    CompanionItemEntry entry = _itemCatalog[i];
                    if (entry == null)
                    {
                        continue;
                    }
                    if (entry.itemId == itemId)
                    {
                        return string.IsNullOrEmpty(entry.itemName)
                            ? ("アイテム使用: #" + itemId)
                            : ("アイテム使用: " + entry.itemName);
                    }
                }
                return "アイテム使用: #" + itemId;
            }

            // fallback
            return ActionSlotLabelTable.GetFallbackLabel(slot);
        }

        private AttackInfo ResolveAttackSlot(ActionSlot slot)
        {
            IReadOnlyList<AttackInfo> attacks = CurrentAttackCatalog;
            if (attacks == null) { return null; }
            if (companion3D != null && !string.IsNullOrEmpty(slot.actionDefinitionId))
            {
                for (int i = 0; i < attacks.Count; i++)
                {
                    AttackInfo attack = attacks[i];
                    if (attack != null && string.Equals(attack.PersistentId, slot.actionDefinitionId, StringComparison.Ordinal))
                    {
                        return attack;
                    }
                }
                return null;
            }
            return slot.paramId >= 0 && slot.paramId < attacks.Count ? attacks[slot.paramId] : null;
        }

        private VisualElement BuildDetailSection(string title)
        {
            VisualElement section = new VisualElement();
            section.AddToClassList("mode-detail-section");

            Label label = new Label(title);
            label.AddToClassList("mode-detail-section__title");
            section.Add(label);

            return section;
        }

        private Button BuildAddConditionButton(int threshold, Action<AICondition> onConfirm)
            => new(() => ShowConditionEditorDialog(new AICondition
            {
                conditionType = AIConditionType.HpRatio,
                compareOp = CompareOp.LessEqual,
                operandA = threshold,
            }, onConfirm));

        private static AITargetSelect NearestEnemy() => new()
        {
            sortKey = TargetSortKey.Distance,
            filter = new TargetFilter { belong = CharacterBelong.Enemy },
        };

        private static AIRule AlwaysTarget(int index) => new()
        {
            conditions = Array.Empty<AICondition>(), actionIndex = index, probability = 100,
        };

        private static bool RequiresTarget(AIMode mode)
        {
            bool NeedsEnemy(int index)
            {
                if ((uint)index >= mode.actions.Length) { return false; }
                ActionSlot slot = mode.actions[index];
                return slot.execType switch
                {
                    ActionExecType.Attack or ActionExecType.Cast => true,
                    ActionExecType.Instant => (InstantAction)slot.paramId is InstantAction.ShootExplosive or InstantAction.PullLever,
                    ActionExecType.Sustained => (SustainedAction)slot.paramId is SustainedAction.MoveToTarget
                        or SustainedAction.Retreat or SustainedAction.Flee,
                    _ => false,
                };
            }
            return NeedsEnemy(mode.EffectiveDefaultActionIndex) || Array.Exists(mode.actionRules, rule => NeedsEnemy(rule.actionIndex));
        }

        private static bool SameModeSettings(AIMode original, AIMode edited)
        {
            static bool SameRules(AIRule[] left, AIRule[] right)
            {
                left ??= Array.Empty<AIRule>();
                if (left.Length != right.Length) { return false; }
                for (int i = 0; i < left.Length; i++)
                {
                    if (left[i].actionIndex != right[i].actionIndex || left[i].probability != right[i].probability
                        || !(left[i].conditions ?? Array.Empty<AICondition>()).SequenceEqual(right[i].conditions ?? Array.Empty<AICondition>()))
                    {
                        return false;
                    }
                }
                return true;
            }

            return original.modeName == edited.modeName && original.judgeInterval.Equals(edited.judgeInterval)
                && original.defaultActionIndex == edited.defaultActionIndex
                && (original.actions ?? Array.Empty<ActionSlot>()).SequenceEqual(edited.actions)
                && (original.targetSelects ?? Array.Empty<AITargetSelect>()).SequenceEqual(edited.targetSelects)
                && SameRules(original.actionRules, edited.actionRules) && SameRules(original.targetRules, edited.targetRules);
        }

        private static AIMode CloneMode(AIMode source)
        {
            AIMode clone = AIConfigurationCopy.Clone(source);
            clone.actions = clone.actions ?? new ActionSlot[0];
            clone.targetSelects = clone.targetSelects ?? new AITargetSelect[0];
            clone.targetRules = clone.targetRules ?? new AIRule[0];
            clone.actionRules = clone.actionRules ?? new AIRule[0];

            return clone;
        }

        private static AIRule CloneRule(AIRule source)
        {
            AIRule clone = AIConfigurationCopy.Clone(source);
            clone.conditions = clone.conditions ?? new AICondition[0];
            return clone;
        }

        private static ModeTransitionRule CloneTransitionRule(ModeTransitionRule source)
        {
            ModeTransitionRule clone = AIConfigurationCopy.Clone(source);
            clone.conditions = clone.conditions ?? new AICondition[0];
            return clone;
        }
    }
}
