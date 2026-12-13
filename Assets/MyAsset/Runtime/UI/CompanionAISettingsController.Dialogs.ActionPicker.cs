// 行動ピッカーダイアログ関連 (タブ: 攻撃/詠唱/即時/継続/アイテム) を担当する partial。
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using Game.Core;

namespace Game.Runtime
{
    /// <summary>
    /// CompanionAISettingsController の partial。
    /// 行動ピッカーポップアップと各タブ内容の構築、Sustained 継続時間ダイアログを担う。
    /// ダイアログ本体は Dialogs.cs 側から <see cref="ShowActionPickerDialog"/> 経由で開かれる。
    /// </summary>
    public partial class CompanionAISettingsController
    {
        // =========================================================================
        // Action Picker Popup (Tabs: 攻撃/詠唱/即時/継続/アイテム使用)
        // 号令(Broadcast)タブは仲間AIでは使わないため非表示。
        // UseItem は Instant タブから分離して独立したアイテム選択タブにする。
        // =========================================================================

        /// <summary>
        /// 行動ピッカーのタブ識別子。ActionExecType と 1:1 ではなく、
        /// アイテム使用は InstantAction.UseItem の別タブとして扱う。
        /// </summary>
        private enum PickerTabId : byte
        {
            Attack,
            Cast,
            Instant,
            Sustained,
            Item,
        }

        /// <summary>
        /// タブ識別子 → ラベル。
        /// </summary>
        private static string GetPickerTabLabel(PickerTabId tab)
        {
            switch (tab)
            {
                case PickerTabId.Attack:    return "攻撃";
                case PickerTabId.Cast:      return "詠唱/発射";
                case PickerTabId.Instant:   return "即時行動";
                case PickerTabId.Sustained: return "継続行動";
                case PickerTabId.Item:      return "アイテム使用";
                default:                    return "?";
            }
        }

        private static string GetPickerTabTooltip(PickerTabId tab) => tab switch
        {
            PickerTabId.Attack => "近接攻撃と遠距離攻撃から、ルールで使う技を選びます。",
            PickerTabId.Cast => "魔法、スキル、支援、召喚から、ルールで使う技を選びます。",
            PickerTabId.Instant => "回避や爆発物への射撃など、その場で一度行う行動を選びます。",
            PickerTabId.Sustained => "移動やガードなどを選び、その行動を続ける時間を指定します。",
            PickerTabId.Item => "ルールの条件を満たしたときに使うアイテムを選びます。",
            _ => string.Empty,
        };

        /// <summary>
        /// 既存 ActionSlot から、ピッカーを開くときの初期タブを決める。
        /// Instant.UseItem はアイテムタブへ、それ以外は該当 ActionExecType へマップ。
        /// </summary>
        private static PickerTabId ResolveInitialTab(ActionSlot slot)
        {
            switch (slot.execType)
            {
                case ActionExecType.Attack:    return PickerTabId.Attack;
                case ActionExecType.Cast:      return PickerTabId.Cast;
                case ActionExecType.Sustained: return PickerTabId.Sustained;
                case ActionExecType.Instant:
                    return slot.paramId == (int)InstantAction.UseItem ? PickerTabId.Item : PickerTabId.Instant;
                // Broadcast や未対応タイプは攻撃タブ扱い（仲間AIでは Broadcast 未使用）
                default: return PickerTabId.Attack;
            }
        }

        /// <summary>
        /// 行動ピッカーポップアップを表示する。
        /// 選択された ActionSlot を onPicked で返す。
        /// </summary>
        private void ShowActionPickerDialog(PickerTabId initialTab, Action<ActionSlot> onPicked)
        {
            VisualElement dialog = BuildModalDialog("行動を選択", "タブで行動タイプを切り替え、候補から選択してください。");
            dialog.AddToClassList("action-picker-dialog");

            // タブバー
            VisualElement tabBar = new VisualElement();
            tabBar.AddToClassList("action-picker-tabs");
            dialog.Add(tabBar);

            // コンテンツエリア
            VisualElement content = new VisualElement();
            content.AddToClassList("action-picker-content");
            dialog.Add(content);

            PickerTabId[] tabs = new PickerTabId[]
            {
                PickerTabId.Attack,
                PickerTabId.Cast,
                PickerTabId.Instant,
                PickerTabId.Sustained,
                PickerTabId.Item,
            };

            Dictionary<PickerTabId, Button> tabButtons = new Dictionary<PickerTabId, Button>();
            PickerTabId selectedTab = initialTab;

            Action rebuildContent = null;
            rebuildContent = () =>
            {
                foreach (KeyValuePair<PickerTabId, Button> kv in tabButtons)
                {
                    if (kv.Key == selectedTab)
                    {
                        kv.Value.AddToClassList("action-picker-tab--active");
                    }
                    else
                    {
                        kv.Value.RemoveFromClassList("action-picker-tab--active");
                    }
                }

                content.Clear();
                BuildActionPickerContent(content, selectedTab, picked =>
                {
                    CloseDialog();
                    onPicked?.Invoke(picked);
                });
            };

            for (int i = 0; i < tabs.Length; i++)
            {
                PickerTabId tab = tabs[i];
                Button tabButton = new Button(() =>
                {
                    selectedTab = tab;
                    rebuildContent();
                });
                tabButton.text = GetPickerTabLabel(tab);
                tabButton.tooltip = GetPickerTabTooltip(tab);
                tabButton.AddToClassList("action-picker-tab");
                tabBar.Add(tabButton);
                tabButtons[tab] = tabButton;
            }

            rebuildContent();

            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));
            dialog.Add(buttons);

            ShowDialog(dialog);
        }

        private void BuildActionPickerContent(VisualElement container, PickerTabId tab, Action<ActionSlot> onPicked)
        {
            switch (tab)
            {
                case PickerTabId.Attack:
                    BuildAttackPickerContent(container, onlyCasters: false, onPicked);
                    break;
                case PickerTabId.Cast:
                    BuildAttackPickerContent(container, onlyCasters: true, onPicked);
                    break;
                case PickerTabId.Instant:
                    BuildInstantPickerContent(container, onPicked);
                    break;
                case PickerTabId.Sustained:
                    BuildSustainedPickerContent(container, onPicked);
                    break;
                case PickerTabId.Item:
                    BuildItemPickerContent(container, onPicked);
                    break;
            }
        }

        /// <summary>
        /// 即時行動（Instant）のピッカー。アイテム使用は専用タブに並べる。
        /// </summary>
        private void BuildInstantPickerContent(VisualElement container, Action<ActionSlot> onPicked)
        {
            InstantAction[] values = s_CachedInstantActionValues;
            for (int vi = 0; vi < values.Length; vi++)
            {
                InstantAction action = values[vi];
                if (action == InstantAction.UseItem || action == InstantAction.InteractObject)
                {
                    continue;
                }
                // レバーは、シーンでこのシスターにレバーがつながっているときだけ選択肢に出す。
                if (action == InstantAction.PullLever && (companion3D == null || !companion3D.HasLeverTacticSetup))
                {
                    continue;
                }
                int paramId = (int)action;
                string label = ActionSlotLabelTable.GetInstantActionLabel(action);

                Button item = new Button(() =>
                {
                    ActionSlot slot = new ActionSlot
                    {
                        execType = ActionExecType.Instant,
                        paramId = paramId,
                        paramValue = 0f,
                        displayName = label,
                    };
                    onPicked?.Invoke(slot);
                });
                item.text = label;
                item.tooltip = action switch
                {
                    InstantAction.Dodge => "攻撃をかわすために回避行動を取ります。",
                    InstantAction.ShootExplosive => "射線が通り、狙った敵に爆風が届く爆発物を撃ちます。味方を巻き込まずに撃てる爆発物がない場合は、次のルールへ進みます。",
                    InstantAction.PullLever => "狙った敵に爆風が届き、味方を巻き込まないレバーの操作地点まで行って引きます。そのようなレバーがない場合は、次のルールへ進みます。",
                    _ => string.Empty,
                };
                item.AddToClassList("action-picker-item");
                if (action == InstantAction.ShootExplosive && (companion3D == null || !companion3D.HasExplosiveTacticSetup))
                {
                    item.SetEnabled(false);
                    item.tooltip = "シーンで射撃と爆発物が設定されたシスターで使えます。";
                }
                else if (!IsRuntimeActionSupported(ActionExecType.Instant, paramId))
                {
                    DisableUnsupportedAction(item);
                }
                else if (!IsActionUnlocked(ActionExecType.Instant, paramId))
                {
                    DisableLockedAction(item);
                }
                AddPickerItem(container, item);
            }
        }

        /// <summary>
        /// アイテム使用ピッカー。_itemCatalog から候補を並べる。
        /// 選択された ActionSlot は InstantAction.UseItem + paramValue=itemId の形で返す。
        /// </summary>
        private void BuildItemPickerContent(VisualElement container, Action<ActionSlot> onPicked)
        {
            if (_itemCatalog == null || _itemCatalog.Length == 0)
            {
                Label empty = new Label("(アイテムカタログが未設定です)");
                empty.AddToClassList("mode-detail-empty");
                container.Add(empty);
                return;
            }

            // UseItem アクション自体が未解放ならアイテム全体も使用不可扱い
            bool unlocked = IsActionUnlocked(ActionExecType.Instant, (int)InstantAction.UseItem);

            for (int i = 0; i < _itemCatalog.Length; i++)
            {
                CompanionItemEntry entry = _itemCatalog[i];
                if (entry == null)
                {
                    continue;
                }
                int itemId = entry.itemId;
                string displayName = string.IsNullOrEmpty(entry.itemName)
                    ? ("アイテム#" + itemId)
                    : entry.itemName;

                Button item = new Button(() =>
                {
                    ActionSlot slot = new ActionSlot
                    {
                        execType = ActionExecType.Instant,
                        paramId = (int)InstantAction.UseItem,
                        paramValue = itemId,
                        displayName = displayName,
                    };
                    onPicked?.Invoke(slot);
                });
                item.text = displayName;
                item.tooltip = string.IsNullOrEmpty(entry.description)
                    ? $"条件を満たしたときに「{displayName}」を使います。" : entry.description;
                item.AddToClassList("action-picker-item");
                if (!IsRuntimeActionSupported(ActionExecType.Instant, (int)InstantAction.UseItem))
                {
                    DisableUnsupportedAction(item);
                }
                else if (!unlocked)
                {
                    DisableLockedAction(item);
                }
                AddPickerItem(container, item);
            }
        }

        private void BuildAttackPickerContent(VisualElement container, bool onlyCasters, Action<ActionSlot> onPicked)
        {
            IReadOnlyList<AttackInfo> attacks = CurrentAttackCatalog;
            if (attacks == null || attacks.Count == 0)
            {
                Label empty = new Label("(AttackInfo カタログが未設定です)");
                empty.AddToClassList("mode-detail-empty");
                container.Add(empty);
                return;
            }

            // カテゴリ別にグルーピング
            Dictionary<AttackCategory, List<int>> byCategory = new Dictionary<AttackCategory, List<int>>();
            for (int i = 0; i < attacks.Count; i++)
            {
                AttackInfo info = attacks[i];
                if (info == null)
                {
                    continue;
                }
                bool isCaster = IsCasterCategory(info.category);
                if (onlyCasters != isCaster)
                {
                    continue;
                }
                if (!byCategory.TryGetValue(info.category, out List<int> list))
                {
                    list = new List<int>();
                    byCategory[info.category] = list;
                }
                list.Add(i);
            }

            if (byCategory.Count == 0)
            {
                Label empty = new Label("(候補がありません)");
                empty.AddToClassList("mode-detail-empty");
                container.Add(empty);
                return;
            }

            foreach (KeyValuePair<AttackCategory, List<int>> kv in byCategory)
            {
                Label header = new Label(ActionSlotLabelTable.GetAttackCategoryLabel(kv.Key));
                header.AddToClassList("action-picker-category-header");
                container.Add(header);

                foreach (int idx in kv.Value)
                {
                    int paramId = idx;
                    AttackInfo info = attacks[idx];
                    string definitionId = info.PersistentId;
                    string displayName = string.IsNullOrEmpty(info.attackName) ? info.name : info.attackName;

                    Button item = new Button(() =>
                    {
                        ActionExecType execType = onlyCasters ? ActionExecType.Cast : ActionExecType.Attack;
                        ActionSlot slot = new ActionSlot
                        {
                            execType = execType,
                            actionDefinitionId = definitionId,
                            paramId = paramId,
                            paramValue = 0f,
                            displayName = displayName,
                        };
                        onPicked?.Invoke(slot);
                    });
                    item.text = displayName;
                    item.tooltip = "カテゴリ: " + ActionSlotLabelTable.GetAttackCategoryLabel(info.category)
                        + "\nMPコスト: " + info.mpCost
                        + "\nスタミナコスト: " + info.staminaCost;
                    item.AddToClassList("action-picker-item");
                    if (companion3D != null && info.attack3D.shape == AttackShape3D.None)
                    {
                        DisableUnsupportedAction(item);
                    }
                    else if (string.IsNullOrEmpty(definitionId))
                    {
                        item.SetEnabled(false);
                        item.tooltip = "技の登録情報がそろっていないため、ルールに指定できません。";
                    }
                    if (!IsActionUnlocked(onlyCasters ? ActionExecType.Cast : ActionExecType.Attack, paramId))
                    {
                        DisableLockedAction(item);
                    }
                    AddPickerItem(container, item);
                }
            }
        }

        private void BuildEnumPickerContent<TEnum>(VisualElement container, ActionExecType execType, Action<ActionSlot> onPicked, Func<TEnum, string> labelFunc)
            where TEnum : struct, Enum
        {
            TEnum[] values = (TEnum[])Enum.GetValues(typeof(TEnum));
            for (int i = 0; i < values.Length; i++)
            {
                TEnum value = values[i];
                int paramId = Convert.ToInt32(value);
                string label = labelFunc(value);

                Button item = new Button(() =>
                {
                    ActionSlot slot = new ActionSlot
                    {
                        execType = execType,
                        paramId = paramId,
                        paramValue = 0f,
                        displayName = label,
                    };
                    onPicked?.Invoke(slot);
                });
                item.text = label;
                item.AddToClassList("action-picker-item");
                if (!IsRuntimeActionSupported(execType, paramId))
                {
                    DisableUnsupportedAction(item);
                }
                else if (!IsActionUnlocked(execType, paramId))
                {
                    DisableLockedAction(item);
                }
                AddPickerItem(container, item);
            }
        }

        /// <summary>
        /// Sustained 行動は選択後に「最大継続時間」の入力ダイアログを経由する。
        /// </summary>
        private void BuildSustainedPickerContent(VisualElement container, Action<ActionSlot> onPicked)
        {
            SustainedAction[] values = s_CachedSustainedActionValues;
            for (int vi = 0; vi < values.Length; vi++)
            {
                SustainedAction action = values[vi];
                int paramId = (int)action;
                string label = ActionSlotLabelTable.GetSustainedActionLabel(action);
                string endCondition = SustainedActionMetadata.GetNaturalEndCondition(action);

                Button item = new Button(() =>
                {
                    // 継続時間入力サブダイアログへ
                    ShowSustainedDurationDialog(action, label, duration =>
                    {
                        ActionSlot slot = new ActionSlot
                        {
                            execType = ActionExecType.Sustained,
                            paramId = paramId,
                            paramValue = duration,
                            displayName = label,
                        };
                        onPicked?.Invoke(slot);
                    });
                });
                item.text = label;
                item.tooltip = "自然終了: " + endCondition;
                item.AddToClassList("action-picker-item");

                if (!IsRuntimeActionSupported(ActionExecType.Sustained, paramId))
                {
                    DisableUnsupportedAction(item);
                }
                else if (!IsActionUnlocked(ActionExecType.Sustained, paramId))
                {
                    DisableLockedAction(item);
                }
                AddPickerItem(container, item);
            }
        }

        private IReadOnlyList<AttackInfo> CurrentAttackCatalog => ReferenceEquals(companion3D, null)
            ? _attackCatalog : companion3D != null ? companion3D.AvailableAttacks : null;

        private bool IsRuntimeActionSupported(ActionExecType type, int parameter)
        {
            ActionSlot slot = new ActionSlot { execType = type, paramId = parameter };
            if (companion3D != null) { return CompanionController3D.SupportsAIAction(slot); }
            ActionCommand command = ActionCommand.FromLegacySlot(slot);
            return command.kind != ActionCommandKind.Unsupported;
        }

        private void DisableUnsupportedAction(Button item)
        {
            item.SetEnabled(false);
            item.text += "  [未対応]";
            string reason = companion3D != null ? "3D遠征では、この行動を戦術に指定できません。"
                : "この行動は現在の戦術に指定できません。";
            item.tooltip = string.IsNullOrEmpty(item.tooltip) ? reason : item.tooltip + "\n" + reason;
        }

        private static void DisableLockedAction(Button item)
        {
            item.SetEnabled(false);
            item.AddToClassList("action-picker-item--locked");
            item.text += "  [未解放]";
            item.tooltip += "\nこの行動は解放後に選べます。";
        }

        private static void AddPickerItem(VisualElement container, Button item)
        {
            if (item.enabledSelf)
            {
                container.Add(item);
                return;
            }

            // 無効ボタンの外にフォーカスを置くと、選択を禁止したまま理由を確認できる。
            VisualElement explanation = new VisualElement { focusable = true, tooltip = item.tooltip };
            explanation.AddToClassList("action-picker-unavailable");
            explanation.Add(item);
            container.Add(explanation);
        }

        private void ShowSustainedDurationDialog(SustainedAction action, string label, Action<float> onConfirm)
        {
            VisualElement dialog = BuildModalDialog(
                "継続時間: " + label,
                SustainedActionMetadata.GetNaturalEndCondition(action) + "\n\n0秒=無制限(自然終了まで継続)、それ以外=指定秒数で強制終了");

            FloatField durationField = new FloatField("最大継続時間(秒)");
            durationField.value = 0f;
            durationField.tooltip = "この秒数を過ぎると行動を終了します。0秒を指定すると時間制限を設けません。";
            durationField.AddToClassList("modal-dialog__input");
            dialog.Add(durationField);

            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("決定", "primary-button", () =>
            {
                float v = Mathf.Max(0f, durationField.value);
                onConfirm?.Invoke(v);
            }));
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));
            dialog.Add(buttons);

            // 「戻る」ボタン相当でピッカーに戻るのは複雑なのでキャンセルのみサポート
            ShowDialog(dialog);
            durationField.schedule.Execute(() => durationField.Focus()).ExecuteLater(k_DialogFocusDelayMs);
        }

        private static bool IsCasterCategory(AttackCategory category)
        {
            // Magic/Skill/Support/Summon は Cast タブに出す
            return category == AttackCategory.Magic
                || category == AttackCategory.Skill
                || category == AttackCategory.Support
                || category == AttackCategory.Summon;
        }
    }
}
