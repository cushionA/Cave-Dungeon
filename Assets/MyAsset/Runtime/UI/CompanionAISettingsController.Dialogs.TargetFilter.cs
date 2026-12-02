// ターゲット選定/切替ルール/TargetFilter 編集 UI (JudgmentLoop 第1層) を担当する partial。
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using Game.Core;

namespace Game.Runtime
{
    /// <summary>
    /// CompanionAISettingsController の partial。
    /// TargetFilter Foldout、AITargetSelect/AIRule リスト、編集ダイアログを担当する。
    /// </summary>
    public partial class CompanionAISettingsController
    {
        /// <summary>
        /// TargetFilter の編集 UI を Foldout で構築する。
        /// 陣営/特徴/弱点属性/距離範囲を編集可能。
        /// 「自分を参照」は仲間AI設定では特徴=Companion（コンパニオンは1体のみ）で代替できるため、includeSelf UI は提供しない。
        /// </summary>
        private VisualElement BuildTargetFilterSection(TargetFilter initial, Action<TargetFilter> onChanged)
        {
            TargetFilter current = initial;

            Foldout foldout = new Foldout();
            foldout.AddToClassList("target-filter-foldout");
            foldout.value = false;
            foldout.text = "対象キャラクター: " + FormatFilterSummary(current);
            foldout.tooltip = "陣営、特徴、弱点、距離などを指定して、判定の対象になる相手を絞り込みます。";

            Action updateSummary = () =>
            {
                foldout.text = "対象キャラクター: " + FormatFilterSummary(current);
            };

            // 陣営/特徴のチェック欄で対象を絞り込むため、"自分 / プレイヤー / 周囲" のトップレベル選択は持たない。
            // IsSelf / IsPlayer ビットは現状 TargetSelector 側で参照されていない（自己除外は includeSelf で判定）。
            // 当 UI では扱わない方針のため、保存時にクリアする。将来セマンティクスが確定したら別 UI で公開する想定。
            FilterBitFlag beforeClear = current.filterFlags;
            current.filterFlags &= ~(FilterBitFlag.IsSelf | FilterBitFlag.IsPlayer);
            if (beforeClear != current.filterFlags)
            {
                // 実際にビットが立っていた場合のみ親へ通知（既にクリーンなデータへの不要な Dirty 化を避ける）
                onChanged?.Invoke(current);
            }

            // includeSelf は UI で提供しない。
            // 自分を参照したい場合は下の「特徴」で Companion にチェックを入れる（コンパニオンは1体のみ）。
            // 既存データの includeSelf 値はそのまま保持される。

            // 陣営フィルター
            VisualElement belongSection = new VisualElement();
            belongSection.AddToClassList("target-filter-subsection");
            Label belongLabel = new Label("陣営");
            belongLabel.AddToClassList("target-filter-subsection__label");
            belongSection.Add(belongLabel);

            Toggle belongAndToggle = new Toggle("全ての陣営に一致（AND）");
            belongAndToggle.tooltip = "オンにすると、選んだ陣営にすべて属する相手が候補になります。オフではひとつでも一致すれば候補になります。";
            belongAndToggle.value = (current.filterFlags & FilterBitFlag.BelongAnd) != 0;
            belongAndToggle.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue)
                {
                    current.filterFlags |= FilterBitFlag.BelongAnd;
                }
                else
                {
                    current.filterFlags &= ~FilterBitFlag.BelongAnd;
                }
                onChanged?.Invoke(current);
                updateSummary();
            });
            belongSection.Add(belongAndToggle);

            VisualElement belongFlags = new VisualElement();
            belongFlags.AddToClassList("condition-row__flags");
            CharacterBelong[] belongValues = s_CachedCharacterBelongValues;
            for (int bi = 0; bi < belongValues.Length; bi++)
            {
                CharacterBelong belong = belongValues[bi];
                if ((int)belong == 0)
                {
                    continue;
                }
                CharacterBelong captured = belong;
                Toggle t = new Toggle(belong.ToString());
                t.tooltip = $"{GetFactionName(belong)}のキャラクターを候補にします。";
                t.value = (current.belong & captured) != 0;
                t.AddToClassList("condition-row__flag-toggle");
                t.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue)
                    {
                        current.belong |= captured;
                    }
                    else
                    {
                        current.belong &= ~captured;
                    }
                    onChanged?.Invoke(current);
                    updateSummary();
                });
                belongFlags.Add(t);
            }
            belongSection.Add(belongFlags);
            foldout.Add(belongSection);

            // 特徴フィルター
            VisualElement featureSection = new VisualElement();
            featureSection.AddToClassList("target-filter-subsection");
            Label featureLabel = new Label("特徴");
            featureLabel.AddToClassList("target-filter-subsection__label");
            featureSection.Add(featureLabel);

            Toggle featureAndToggle = new Toggle("全ての特徴に一致（AND）");
            featureAndToggle.tooltip = "オンにすると、選んだ特徴をすべて持つ相手が候補になります。オフではひとつでも持っていれば候補になります。";
            featureAndToggle.value = (current.filterFlags & FilterBitFlag.FeatureAnd) != 0;
            featureAndToggle.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue)
                {
                    current.filterFlags |= FilterBitFlag.FeatureAnd;
                }
                else
                {
                    current.filterFlags &= ~FilterBitFlag.FeatureAnd;
                }
                onChanged?.Invoke(current);
                updateSummary();
            });
            featureSection.Add(featureAndToggle);

            VisualElement featureFlags = new VisualElement();
            featureFlags.AddToClassList("condition-row__flags");
            CharacterFeature[] featureValues = s_CachedCharacterFeatureValues;
            for (int fi = 0; fi < featureValues.Length; fi++)
            {
                CharacterFeature feat = featureValues[fi];
                if ((int)feat == 0)
                {
                    continue;
                }
                CharacterFeature captured = feat;
                Toggle t = new Toggle(feat.ToString());
                t.tooltip = $"「{GetFeatureName(feat)}」の特徴を持つキャラクターを候補にします。";
                t.value = (current.feature & captured) != 0;
                t.AddToClassList("condition-row__flag-toggle");
                t.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue)
                    {
                        current.feature |= captured;
                    }
                    else
                    {
                        current.feature &= ~captured;
                    }
                    onChanged?.Invoke(current);
                    updateSummary();
                });
                featureFlags.Add(t);
            }
            featureSection.Add(featureFlags);
            foldout.Add(featureSection);

            // 弱点属性フィルター
            VisualElement weakSection = new VisualElement();
            weakSection.AddToClassList("target-filter-subsection");
            Label weakLabel = new Label("弱点属性");
            weakLabel.AddToClassList("target-filter-subsection__label");
            weakSection.Add(weakLabel);

            Toggle weakAndToggle = new Toggle("全ての属性に一致（AND）");
            weakAndToggle.tooltip = "オンにすると、選んだ属性がすべて弱点の相手が候補になります。オフではどれかひとつが弱点なら候補になります。";
            weakAndToggle.value = (current.filterFlags & FilterBitFlag.WeakPointAnd) != 0;
            weakAndToggle.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue)
                {
                    current.filterFlags |= FilterBitFlag.WeakPointAnd;
                }
                else
                {
                    current.filterFlags &= ~FilterBitFlag.WeakPointAnd;
                }
                onChanged?.Invoke(current);
                updateSummary();
            });
            weakSection.Add(weakAndToggle);

            VisualElement weakFlags = new VisualElement();
            weakFlags.AddToClassList("condition-row__flags");
            Element[] elementValues = s_CachedElementValues;
            for (int ei = 0; ei < elementValues.Length; ei++)
            {
                Element elem = elementValues[ei];
                if ((int)elem == 0)
                {
                    continue;
                }
                Element captured = elem;
                Toggle t = new Toggle(GetElementLabel(elem));
                t.tooltip = $"{GetElementLabel(elem)}属性を弱点に持つ相手を候補にします。";
                t.value = (current.weakPoint & captured) != 0;
                t.AddToClassList("condition-row__flag-toggle");
                t.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue)
                    {
                        current.weakPoint |= captured;
                    }
                    else
                    {
                        current.weakPoint &= ~captured;
                    }
                    onChanged?.Invoke(current);
                    updateSummary();
                });
                weakFlags.Add(t);
            }
            weakSection.Add(weakFlags);
            foldout.Add(weakSection);

            // 距離範囲
            VisualElement distSection = new VisualElement();
            distSection.AddToClassList("target-filter-subsection");
            Label distLabel = new Label("距離範囲 [m] (0,0 = 無制限)");
            distLabel.AddToClassList("target-filter-subsection__label");
            distSection.Add(distLabel);

            VisualElement distRow = new VisualElement();
            distRow.AddToClassList("mode-detail-inline-row");

            FloatField distMin = new FloatField("最小");
            distMin.tooltip = "シスターからこの距離以上にいる相手を候補にします。0mで下限を外します。";
            distMin.value = current.distanceRange.x;
            distMin.RegisterValueChangedCallback(evt =>
            {
                UnityEngine.Vector2 r = current.distanceRange;
                r.x = Mathf.Max(0f, evt.newValue);
                current.distanceRange = r;
                onChanged?.Invoke(current);
                updateSummary();
            });
            distRow.Add(distMin);

            FloatField distMax = new FloatField("最大");
            distMax.tooltip = "シスターからこの距離以内にいる相手を候補にします。";
            distMax.value = current.distanceRange.y;
            distMax.RegisterValueChangedCallback(evt =>
            {
                UnityEngine.Vector2 r = current.distanceRange;
                r.y = Mathf.Max(r.x, evt.newValue);
                current.distanceRange = r;
                onChanged?.Invoke(current);
                updateSummary();
            });
            distRow.Add(distMax);
            distSection.Add(distRow);
            foldout.Add(distSection);

            Toggle lockedByPlayer = new Toggle("騎士がロックオン中の敵") { name = "filter-locked-by-player" };
            lockedByPlayer.tooltip = "シスターが見つけた敵のうち、騎士が現在ロックオンしている敵に絞ります。複数マークした場合はほかの条件にも合う敵がすべて候補になり、マークがなければ候補は0体です。";
            lockedByPlayer.value = current.lockedByPlayer;
            lockedByPlayer.RegisterValueChangedCallback(evt =>
            {
                current.lockedByPlayer = evt.newValue;
                onChanged?.Invoke(current);
                updateSummary();
            });
            foldout.Add(lockedByPlayer);

            Toggle targetsPlayer = new Toggle("騎士を狙っている相手") { name = "filter-targets-player" };
            targetsPlayer.tooltip = "自分の攻撃対象に騎士を選んでいる相手だけを候補にします。";
            targetsPlayer.value = current.targetsProtectedPlayer;
            targetsPlayer.RegisterValueChangedCallback(evt =>
            {
                current.targetsProtectedPlayer = evt.newValue;
                onChanged?.Invoke(current);
                updateSummary();
            });
            foldout.Add(targetsPlayer);

            FloatField stunSeconds = new FloatField("スタン残り時間（秒）");
            stunSeconds.tooltip = "残り時間が設定値を超える相手を選びます。0秒で条件を解除します。";
            stunSeconds.value = current.stunMustLastBeyondSeconds;
            stunSeconds.RegisterValueChangedCallback(evt =>
            {
                float seconds = float.IsFinite(evt.newValue) ? Mathf.Max(0f, evt.newValue) : 0f;
                stunSeconds.SetValueWithoutNotify(seconds);
                current.stunMustLastBeyondSeconds = seconds;
                onChanged?.Invoke(current);
                updateSummary();
            });
            foldout.Add(stunSeconds);

            return foldout;
        }

        private static string GetFactionName(CharacterBelong belong) => belong switch
        {
            CharacterBelong.Ally => "味方陣営",
            CharacterBelong.Enemy => "敵陣営",
            CharacterBelong.Neutral => "中立陣営",
            _ => belong.ToString(),
        };

        private static string GetFeatureName(CharacterFeature feature) => feature switch
        {
            CharacterFeature.Player => "プレイヤー",
            CharacterFeature.Companion => "仲間",
            CharacterFeature.Summon => "召喚",
            CharacterFeature.NPC => "NPC",
            CharacterFeature.Minion => "手下",
            CharacterFeature.MiniBoss => "中ボス",
            CharacterFeature.Boss => "ボス",
            CharacterFeature.Ghost => "霊体",
            CharacterFeature.Flying => "飛行",
            _ => feature.ToString(),
        };

        /// <summary>
        /// TargetFilter の概要を1行で返す（Foldout ヘッダー用）。
        /// </summary>
        private static string FormatFilterSummary(TargetFilter f)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            if (f.belong != 0)
            {
                sb.Append("陣営=").Append(f.belong.ToString());
            }
            if (f.feature != 0)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("特徴=").Append(f.feature.ToString());
            }
            if (f.weakPoint != 0)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("弱点=").Append(f.weakPoint.ToString());
            }
            if (f.distanceRange.x > 0f || f.distanceRange.y > 0f)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("距離=")
                  .Append(f.distanceRange.x.ToString("0.#"))
                  .Append("〜")
                  .Append(f.distanceRange.y.ToString("0.#"))
                  .Append("m");
            }
            if (f.targetsProtectedPlayer)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("騎士を狙っている相手");
            }
            if (f.lockedByPlayer)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("騎士がロックオン中の敵");
            }
            if (f.stunMustLastBeyondSeconds > 0f)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append("スタン残り > ").Append(f.stunMustLastBeyondSeconds).Append("秒");
            }
            // includeSelf は UI 編集廃止（Companion 特徴で代替）したため、サマリでも表示しない。
            if (sb.Length == 0)
            {
                return "条件なし（全員が対象）";
            }
            return sb.ToString();
        }

        /// <summary>
        /// Element enum の日本語表示名。
        /// </summary>
        private static string GetElementLabel(Element elem)
        {
            switch (elem)
            {
                case Element.Slash:   return "斬撃";
                case Element.Strike:  return "打撃";
                case Element.Pierce:  return "刺突";
                case Element.Fire:    return "炎";
                case Element.Thunder: return "雷";
                case Element.Light:   return "聖";
                case Element.Dark:    return "闇";
                default:              return elem.ToString();
            }
        }

        // =========================================================================
        // Target Select / Target Rule 編集UI (JudgmentLoop 第1層: ターゲット選択)
        // =========================================================================

        private static string GetSortKeyLabel(TargetSortKey k)
        {
            switch (k)
            {
                case TargetSortKey.Distance:        return "距離";
                case TargetSortKey.HpRatio:         return "HP割合";
                case TargetSortKey.HpValue:         return "HP値";
                case TargetSortKey.AttackPower:     return "攻撃力";
                case TargetSortKey.DefensePower:    return "防御力";
                case TargetSortKey.TargetingCount:  return "狙われ数";
                case TargetSortKey.LastAttacker:    return "最終攻撃者";
                case TargetSortKey.DamageScore:     return "ダメージスコア";
                case TargetSortKey.Self:            return "自分";
                case TargetSortKey.Player:          return "プレイヤー";
                case TargetSortKey.Sister:          return "妹";
                default:                            return k.ToString();
            }
        }

        /// <summary>
        /// AITargetSelect の概要を1行で返す。リスト表示・ドロップダウンラベル用。
        /// </summary>
        private static string FormatTargetSelectSummary(AITargetSelect ts)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(GetSortKeyLabel(ts.sortKey));
            sb.Append(ts.isDescending ? "↓" : "↑");
            if (ts.continueIfEmpty) { sb.Append("・候補なしで次へ"); }
            string filterSummary = FormatFilterSummary(ts.EffectiveFilter);
            if (filterSummary != "条件なし（全員が対象）")
            {
                sb.Append(" / ").Append(filterSummary);
            }
            return sb.ToString();
        }

        /// <summary>
        /// ターゲット切替ルールの概要を1行で返す。参照先 targetSelects の内容もプレビューする。
        /// </summary>
        private static string FormatTargetRuleSummary(AIRule rule, AIMode mode)
        {
            int condCount = rule.conditions != null ? rule.conditions.Length : 0;
            string condText = condCount == 0 ? "常時" : condCount + "個の条件(AND)";
            string tsName = "#" + rule.actionIndex;
            if (mode.targetSelects != null && rule.actionIndex >= 0 && rule.actionIndex < mode.targetSelects.Length)
            {
                tsName = "#" + rule.actionIndex + " " + FormatTargetSelectSummary(mode.targetSelects[rule.actionIndex]);
            }
            string prob = rule.probability == 100 ? "" : " (" + rule.probability + "%)";
            return condText + " → " + tsName + prob;
        }

        /// <summary>
        /// ターゲット選定リスト (AITargetSelect[]) を描画する。
        /// 削除時に targetRules の actionIndex を自動補正する（参照ルール破棄 + より大きい index の decrement）。
        /// </summary>
        private void RebuildTargetSelectList(
            VisualElement container,
            Func<AITargetSelect[]> getSelects,
            Action<AITargetSelect[]> setSelects,
            Action rebuild,
            Func<AIRule[]> getTargetRules,
            Action<AIRule[]> setTargetRules)
        {
            container.Clear();

            AITargetSelect[] selects = getSelects();
            int count = selects != null ? selects.Length : 0;
            if (count == 0)
            {
                Label empty = new Label("(ターゲット選定が空です - 第1層判定が機能しません)");
                empty.AddToClassList("mode-detail-empty");
                container.Add(empty);
                return;
            }

            for (int i = 0; i < count; i++)
            {
                int idx = i;
                AITargetSelect ts = selects[idx];
                VisualElement row = new VisualElement();
                row.AddToClassList("mode-detail-row");

                Label indexLabel = new Label("[" + idx + "]");
                indexLabel.AddToClassList("mode-detail-row__index");
                row.Add(indexLabel);

                Label label = new Label(FormatTargetSelectSummary(ts));
                label.AddToClassList("mode-detail-row__label");
                row.Add(label);

                Button editButton = new Button(() =>
                {
                    AITargetSelect[] arr = getSelects();
                    if (arr == null || idx >= arr.Length)
                    {
                        return;
                    }
                    ShowTargetSelectEditDialog(arr[idx], edited =>
                    {
                        // Remove 経路と同じ「新配列生成→setter」パターンに揃える。
                        // in-place 書き換え（current[idx] = edited）だと setter が呼ばれないため、
                        // 親スコープが配列参照を差し替えて監視している場合に検出漏れする。
                        AITargetSelect[] current = getSelects();
                        if (current == null || idx >= current.Length)
                        {
                            return;
                        }
                        AITargetSelect[] newArr = new AITargetSelect[current.Length];
                        for (int k = 0; k < current.Length; k++)
                        {
                            newArr[k] = k == idx ? edited : current[k];
                        }
                        setSelects(newArr);
                        rebuild();
                    });
                });
                editButton.text = "編集";
                editButton.tooltip = "この選定で候補にする相手と、その中で誰を優先するかを変更します。";
                editButton.AddToClassList("mode-detail-row__button");
                editButton.AddToClassList("secondary-button");
                row.Add(editButton);

                Button removeButton = new Button(() =>
                {
                    AITargetSelect[] arr = getSelects();
                    if (arr == null || arr.Length == 0)
                    {
                        return;
                    }
                    AITargetSelect[] newArr = new AITargetSelect[arr.Length - 1];
                    int dst = 0;
                    for (int k = 0; k < arr.Length; k++)
                    {
                        if (k == idx)
                        {
                            continue;
                        }
                        newArr[dst++] = arr[k];
                    }
                    setSelects(newArr);

                    // targetRules のインデックス整合: Logic 層の純粋関数を経由（テストで直接検証される）
                    AIRule[] rules = getTargetRules();
                    if (rules != null && rules.Length > 0)
                    {
                        setTargetRules(CompanionAISettingsLogic.AdjustTargetRulesForRemovedSelect(rules, idx));
                    }

                    rebuild();
                });
                removeButton.text = "×";
                removeButton.tooltip = "このターゲット選定を削除（参照するルールも自動調整）";
                removeButton.AddToClassList("mode-detail-row__button");
                removeButton.AddToClassList("danger-button");
                row.Add(removeButton);

                container.Add(row);
            }
        }

        /// <summary>
        /// ターゲット切替ルールリスト (AIRule[]) を描画する。actionRules と同型の getter/setter closure パターン。
        /// </summary>
        private void RebuildTargetRuleList(
            VisualElement container,
            Func<AIRule[]> getRules,
            Action<AIRule[]> setRules,
            Func<AIMode> getParentMode,
            Action rebuild)
        {
            container.Clear();

            AIRule[] rules = getRules();
            int count = rules != null ? rules.Length : 0;
            if (count == 0)
            {
                Label empty = new Label("(ルールなし - 第1層判定は何もしません)");
                empty.AddToClassList("mode-detail-empty");
                container.Add(empty);
                return;
            }

            AIMode parentMode = getParentMode();

            // ルールはあるが targetSelects が空の場合、このモードの第1層判定は機能しない状態。警告を出す。
            if (parentMode.targetSelects == null || parentMode.targetSelects.Length == 0)
            {
                Label warn = new Label("⚠ ターゲット選定が空のため、これらのルールは参照先が無く機能しません");
                warn.AddToClassList("mode-detail-empty");
                container.Add(warn);
            }

            for (int i = 0; i < count; i++)
            {
                int idx = i;
                AIRule rule = rules[idx];
                VisualElement row = new VisualElement();
                row.AddToClassList("mode-detail-row");

                Label priority = new Label("#" + (idx + 1));
                priority.AddToClassList("mode-detail-row__index");
                row.Add(priority);

                Label summary = new Label(FormatTargetRuleSummary(rule, parentMode));
                summary.AddToClassList("mode-detail-row__label");
                row.Add(summary);

                Button editButton = new Button(() =>
                {
                    AIRule[] arr = getRules();
                    if (arr == null || idx >= arr.Length)
                    {
                        return;
                    }
                    ShowTargetRuleEditDialog(arr[idx], getParentMode(), edited =>
                    {
                        // Remove 経路と同じ「新配列生成→setter」パターンに揃える。
                        // setter 経由にすることで親 closure の再代入・Dirty 通知経路が一貫する。
                        AIRule[] current = getRules();
                        if (current == null || idx >= current.Length)
                        {
                            return;
                        }
                        AIRule[] newArr = new AIRule[current.Length];
                        for (int k = 0; k < current.Length; k++)
                        {
                            newArr[k] = k == idx ? edited : current[k];
                        }
                        setRules(newArr);
                        rebuild();
                    });
                });
                editButton.text = "編集";
                editButton.tooltip = "このルールの条件と発動確率、成立時に使うターゲット選定を変更します。上のルールから順に判定します。";
                editButton.AddToClassList("mode-detail-row__button");
                editButton.AddToClassList("secondary-button");
                row.Add(editButton);

                Button removeButton = new Button(() =>
                {
                    AIRule[] arr = getRules();
                    if (arr == null || arr.Length == 0)
                    {
                        return;
                    }
                    AIRule[] newArr = new AIRule[arr.Length - 1];
                    int dst = 0;
                    for (int k = 0; k < arr.Length; k++)
                    {
                        if (k == idx)
                        {
                            continue;
                        }
                        newArr[dst++] = arr[k];
                    }
                    setRules(newArr);
                    rebuild();
                });
                removeButton.text = "×";
                removeButton.tooltip = "このルールを削除";
                removeButton.AddToClassList("mode-detail-row__button");
                removeButton.AddToClassList("danger-button");
                row.Add(removeButton);

                container.Add(row);
            }
        }

        /// <summary>
        /// AITargetSelect 1件の編集ダイアログ。並び順・対象フィルター・候補が空の場合の扱いを編集。
        /// </summary>
        private void ShowTargetSelectEditDialog(AITargetSelect initial, Action<AITargetSelect> onConfirm)
        {
            AITargetSelect working = initial;

            VisualElement dialog = BuildModalDialog("ターゲット選定編集", "並び順 + 属性/陣営フィルタで候補を絞り込みます。");
            dialog.AddToClassList("target-select-edit-dialog");

            ScrollView scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("mode-detail-scroll");
            dialog.Add(scroll);

            // === 並び順 ===
            VisualElement sortSection = BuildDetailSection("並び順");
            scroll.Add(sortSection);

            TargetSortKey[] allSortKeys = s_CachedTargetSortKeyValues;
            List<string> sortChoices = new List<string>(allSortKeys.Length);
            for (int i = 0; i < allSortKeys.Length; i++)
            {
                sortChoices.Add(GetSortKeyLabel(allSortKeys[i]));
            }
            int initialSortIndex = Array.IndexOf(allSortKeys, working.sortKey);
            if (initialSortIndex < 0) initialSortIndex = 0;

            DropdownField sortDropdown = new DropdownField("並び順キー", sortChoices, initialSortIndex);
            sortDropdown.tooltip = "候補を比べる基準を選びます。例えばHP割合を昇順にすると、残りHPの割合が最も低い相手を選びます。";
            sortDropdown.RegisterValueChangedCallback(evt =>
            {
                int newIdx = sortDropdown.index;
                if (newIdx >= 0 && newIdx < allSortKeys.Length)
                {
                    working.sortKey = allSortKeys[newIdx];
                }
            });
            sortSection.Add(sortDropdown);

            Toggle descToggle = new Toggle("降順 (大きい順)");
            descToggle.tooltip = "OFF: 小さい順（例: 距離の昇順 = 近い順） / ON: 大きい順";
            descToggle.value = working.isDescending;
            descToggle.RegisterValueChangedCallback(evt => working.isDescending = evt.newValue);
            sortSection.Add(descToggle);

            Toggle continueIfEmpty = new Toggle("候補がいないときは次の選定ルールへ");
            continueIfEmpty.tooltip = "候補がいないとき、オンなら次の切替ルールを調べます。オフなら標的なしで選定を終えます。";
            continueIfEmpty.value = working.continueIfEmpty;
            continueIfEmpty.RegisterValueChangedCallback(evt => working.continueIfEmpty = evt.newValue);
            sortSection.Add(continueIfEmpty);

            // === 対象キャラクターフィルタ (既存 BuildTargetFilterSection 再利用) ===
            VisualElement filterSection = BuildDetailSection("対象キャラクターフィルタ");
            scroll.Add(filterSection);

            VisualElement filterUi = BuildTargetFilterSection(working.EffectiveFilter, updated =>
            {
                working.EffectiveFilter = updated;
            });
            filterSection.Add(filterUi);

            // === ボタン列 ===
            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("保存", "primary-button", () => onConfirm?.Invoke(working)));
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));
            dialog.Add(buttons);

            ShowDialog(dialog);
        }

        /// <summary>
        /// AIRule (ターゲット切替ルール) 1件の編集ダイアログ。
        /// actionIndex の選択肢は parentMode.targetSelects を参照する。
        /// </summary>
        private void ShowTargetRuleEditDialog(AIRule initialRule, AIMode parentMode, Action<AIRule> onConfirm)
        {
            AIRule working = CloneRule(initialRule);

            VisualElement dialog = BuildModalDialog("ターゲット切替ルール編集", "条件はすべて AND 結合されます。ルール配列の順序が優先度（先勝ち）です。");
            dialog.AddToClassList("target-rule-edit-dialog");

            ScrollView scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("mode-detail-scroll");
            dialog.Add(scroll);

            // === 使用するターゲット選定 (actionIndex) ===
            VisualElement targetSection = BuildDetailSection("使用するターゲット選定");
            scroll.Add(targetSection);

            List<string> tsChoices = new List<string>();
            int tsCount = parentMode.targetSelects != null ? parentMode.targetSelects.Length : 0;
            for (int i = 0; i < tsCount; i++)
            {
                tsChoices.Add("#" + i + " " + FormatTargetSelectSummary(parentMode.targetSelects[i]));
            }
            if (tsChoices.Count == 0)
            {
                tsChoices.Add("(ターゲット選定が空です)");
            }

            DropdownField tsDropdown = new DropdownField("ターゲット選定", tsChoices, Mathf.Clamp(working.actionIndex, 0, tsChoices.Count - 1));
            tsDropdown.tooltip = "このルールが満たされた時に使うターゲット選定パターン";
            tsDropdown.RegisterValueChangedCallback(evt =>
            {
                int newIndex = tsDropdown.index;
                if (newIndex >= 0)
                {
                    working.actionIndex = newIndex;
                }
            });
            targetSection.Add(tsDropdown);

            Slider probSlider = new Slider("発動確率(%)", 0, 100);
            probSlider.value = working.probability;
            probSlider.tooltip = "ルール条件成立時にこのターゲット選定を使う確率(0-100)";
            probSlider.showInputField = true;
            probSlider.RegisterValueChangedCallback(evt =>
            {
                working.probability = (byte)Mathf.Clamp(Mathf.RoundToInt(evt.newValue), 0, 100);
            });
            targetSection.Add(probSlider);

            // === 条件（Phase 5: チップ式） ===
            VisualElement conditionsSection = BuildDetailSection("条件 (AND結合)");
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

            Button addCondButton = new Button(() =>
            {
                int newCount = (working.conditions != null ? working.conditions.Length : 0) + 1;
                AICondition[] newArr = new AICondition[newCount];
                if (working.conditions != null)
                {
                    for (int i = 0; i < working.conditions.Length; i++)
                    {
                        newArr[i] = working.conditions[i];
                    }
                }
                AICondition blank = new AICondition
                {
                    conditionType = AIConditionType.HpRatio,
                    compareOp = CompareOp.LessEqual,
                    operandA = 50,
                    operandB = 0,
                    filter = new TargetFilter(),
                };
                newArr[newCount - 1] = blank;
                working.conditions = newArr;
                rebuildConditions();

                int addedIdx = newCount - 1;
                ShowConditionEditorDialog(blank, updated =>
                {
                    if (working.conditions != null && addedIdx < working.conditions.Length)
                    {
                        working.conditions[addedIdx] = updated;
                    }
                    rebuildConditions();
                });
            });
            addCondButton.text = "＋ 条件を追加";
            addCondButton.tooltip = "ターゲット切替に必要な条件を追加します。ルール内の条件はすべて満たす必要があります。";
            addCondButton.AddToClassList("mode-detail-add-button");
            conditionsSection.Add(addCondButton);

            VisualElement buttons = BuildButtonRow();
            buttons.Add(BuildDialogButton("保存", "primary-button", () => onConfirm?.Invoke(working)));
            buttons.Add(BuildDialogButton("キャンセル", "secondary-button", null));
            dialog.Add(buttons);

            ShowDialog(dialog);
        }
    }
}
