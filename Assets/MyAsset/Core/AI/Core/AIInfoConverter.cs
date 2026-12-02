using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// AIInfo ScriptableObject (旧設計) から
    /// ランタイムAI構造体 (AIMode[], ModeTransitionRule[]) への変換アダプター。
    /// 旧フィールド (CharacterModeData[], ActData[]) を新設計に橋渡しする。
    /// </summary>
    public static class AIInfoConverter
    {
        private const float k_DefaultTargetJudgeInterval = 0.5f;
        private const float k_DefaultActionJudgeInterval = 0.3f;

        /// <summary>
        /// AIInfo の modes と actDataList を AIMode[] に変換する。
        /// </summary>
        public static AIMode[] ConvertModes(AIInfo info)
        {
            if (info == null || info.modes == null || info.modes.Length == 0)
            {
                return new AIMode[0];
            }

            AIMode[] result = new AIMode[info.modes.Length];
            for (int i = 0; i < info.modes.Length; i++)
            {
                result[i] = ConvertSingleMode(info.modes[i], info.actDataList);
            }
            return result;
        }

        /// <summary>
        /// AIInfo の modes 内の TransitionCondition[] を ModeTransitionRule[] に変換する。
        /// モードのインデックスは modes 配列内の CharacterMode enum 値で解決する。
        /// </summary>
        public static ModeTransitionRule[] ConvertTransitions(AIInfo info)
        {
            if (info == null || info.modes == null || info.modes.Length == 0)
            {
                return new ModeTransitionRule[0];
            }

            // Build mode enum -> index map
            Dictionary<CharacterMode, int> modeIndexMap = new Dictionary<CharacterMode, int>();
            for (int i = 0; i < info.modes.Length; i++)
            {
                modeIndexMap[info.modes[i].mode] = i;
            }

            List<ModeTransitionRule> rules = new List<ModeTransitionRule>();
            for (int i = 0; i < info.modes.Length; i++)
            {
                CharacterModeData modeData = info.modes[i];
                if (modeData.transitions == null)
                {
                    continue;
                }

                for (int j = 0; j < modeData.transitions.Length; j++)
                {
                    TransitionCondition tc = modeData.transitions[j];
                    if (!modeIndexMap.TryGetValue(tc.targetMode, out int targetIdx))
                    {
                        continue;
                    }

                    ModeTransitionRule rule = new ModeTransitionRule
                    {
                        targetModeIndex = targetIdx,
                        sourceModeIndex = i,
                        conditions = new AICondition[] { ConvertTriggerToCondition(tc) },
                    };
                    rules.Add(rule);
                }
            }

            return rules.ToArray();
        }

        private static AIMode ConvertSingleMode(CharacterModeData modeData, ActData[] actDataList)
        {
            // Collect valid actions
            List<ActionSlot> actions = new List<ActionSlot>();
            List<int> validOriginalIndices = new List<int>();

            if (modeData.availableActIndices != null && actDataList != null)
            {
                for (int i = 0; i < modeData.availableActIndices.Length; i++)
                {
                    int idx = modeData.availableActIndices[i];
                    if (idx >= 0 && idx < actDataList.Length)
                    {
                        actions.Add(ConvertAction(actDataList[idx]));
                        validOriginalIndices.Add(idx);
                    }
                }
            }

            // Build action rules from act data weights and conditions
            List<AIRule> actionRules = new List<AIRule>();
            for (int i = 0; i < validOriginalIndices.Count; i++)
            {
                ActData act = actDataList[validOriginalIndices[i]];
                if (!TryBuildActConditions(act, out AICondition[] conditions)) { continue; }
                AIRule rule = new AIRule
                {
                    conditions = conditions,
                    actionIndex = i,
                    probability = (byte)Mathf.Clamp(Mathf.RoundToInt(act.weight), 0, 255),
                };
                actionRules.Add(rule);
            }

            // Choose the default from executable slots in authoring order.
            int defaultIdx = FindDefaultActionIndex(actions, actionRules);
            // Sort by weight descending (higher priority first)
            actionRules.Sort((a, b) => b.probability.CompareTo(a.probability));

            // Build target rules from detection/combat range
            List<AIRule> targetRules = new List<AIRule>();
            List<AITargetSelect> targetSelects = new List<AITargetSelect>();

            if (modeData.detectionRange > 0f || modeData.combatRange > 0f)
            {
                // Primary target select: nearest hostile in detection range
                // 敵AIから見た攻撃対象はAlly陣営（プレイヤー・仲間）
                AITargetSelect nearestEnemy = new AITargetSelect
                {
                    sortKey = TargetSortKey.Distance,
                    isDescending = false,
                    filter = new TargetFilter
                    {
                        belong = CharacterBelong.Ally,
                        distanceRange = new Vector2(0f, modeData.detectionRange > 0f ? modeData.detectionRange : modeData.combatRange),
                        includeSelf = false,
                    },
                };
                AIRule targetRule = new AIRule
                {
                    conditions = new AICondition[0], // Always evaluate
                    actionIndex = 0,
                    probability = 100,
                };
                if (modeData.targetsProtectedPlayer || modeData.lockedByPlayer || modeData.stunMustLastBeyondSeconds > 0f)
                {
                    AITargetSelect priority = nearestEnemy;
                    priority.filter.targetsProtectedPlayer = modeData.targetsProtectedPlayer;
                    priority.filter.lockedByPlayer = modeData.lockedByPlayer;
                    priority.filter.stunMustLastBeyondSeconds = modeData.stunMustLastBeyondSeconds;
                    priority.continueIfEmpty = true;
                    targetSelects.Add(priority);
                    targetRules.Add(targetRule);
                }
                targetRule.actionIndex = targetSelects.Count;
                targetSelects.Add(nearestEnemy);
                targetRules.Add(targetRule);
            }

            return new AIMode
            {
                modeName = modeData.mode.ToString(),
                targetRules = targetRules.ToArray(),
                actionRules = actionRules.ToArray(),
                targetSelects = targetSelects.ToArray(),
                actions = actions.ToArray(),
                defaultActionIndex = defaultIdx,
                judgeInterval = new Vector2(k_DefaultTargetJudgeInterval, k_DefaultActionJudgeInterval),
            };
        }

        /// <summary>作者向け行動種別を共通実行の識別子と引数へ変換する。</summary>
        public static ActionSlot ConvertAction(in ActData act)
        {
            ActionExecType execType = MapActType(act.actType);

            // Sustainedアクション（Wait/Guard/Move等）は適切な持続時間を設定する。
            // coolTime > 0 ならその値を使用、なければデフォルト1秒。
            // paramValue=0 は無限持続となり、AIの再評価でキャンセルされるまで終わらない。
            float paramValue = 0f;
            if (execType == ActionExecType.Sustained)
            {
                paramValue = act.coolTime > 0f ? act.coolTime : 1f;
            }

            return new ActionSlot
            {
                execType = execType,
                actionDefinitionId = execType == ActionExecType.Attack || execType == ActionExecType.Cast ? act.actionDefinitionId : null,
                paramId = act.actType == ActType.FieldOrder ? (int)act.fieldOrder : MapActionParameter(act.actType, act.attackInfoIndex),
                paramValue = paramValue,
                displayName = act.actName,
            };
        }

        private static ActionExecType MapActType(ActType actType)
        {
            switch (actType)
            {
                case ActType.Attack:      return ActionExecType.Attack;
                case ActType.Guard:       return ActionExecType.Sustained;
                case ActType.Dodge:       return ActionExecType.Instant;
                case ActType.Heal:        return ActionExecType.Cast;
                case ActType.Buff:
                case ActType.FieldOrder:  return ActionExecType.Broadcast;
                case ActType.Wait:        return ActionExecType.Sustained;
                case ActType.Flee:        return ActionExecType.Sustained;
                case ActType.Move:        return ActionExecType.Sustained;
                case ActType.FeintCancel: return ActionExecType.Instant;
                case ActType.InteractObject: return ActionExecType.Instant;
                default:                  return ActionExecType.Broadcast;
            }
        }

        private static int MapActionParameter(ActType type, int legacyAttackIndex)
        {
            switch (type)
            {
                case ActType.Attack:
                case ActType.Heal: return legacyAttackIndex;
                case ActType.Guard: return (int)SustainedAction.Guard;
                case ActType.Wait: return (int)SustainedAction.Idle;
                case ActType.Move: return (int)SustainedAction.MoveToTarget;
                case ActType.Flee: return (int)SustainedAction.Flee;
                case ActType.Dodge: return (int)InstantAction.Dodge;
                case ActType.InteractObject: return (int)InstantAction.InteractObject;
                default: return -1;
            }
        }

        private static bool TryBuildActConditions(ActData act, out AICondition[] result)
        {
            AICondition trigger = ConvertTriggerJudge(act.triggerJudge);
            if ((act.triggerJudge.condition != TriggerConditionType.Always && trigger.conditionType == AIConditionType.None)
                || !float.IsFinite(act.actJudge.requiredStamina) || !float.IsFinite(act.actJudge.requiredMp))
            {
                result = null;
                return false;
            }

            List<AICondition> conditions = new List<AICondition>();
            if (trigger.conditionType != AIConditionType.None) { conditions.Add(trigger); }

            if (act.actJudge.requireLineOfSight)
            {
                conditions.Add(new AICondition
                {
                    conditionType = AIConditionType.TargetLineOfSight,
                    compareOp = CompareOp.Equal,
                    operandA = 1,
                });
            }

            // Convert ActJudge: stamina requirement
            if (act.actJudge.requiredStamina > 0f)
            {
                conditions.Add(new AICondition
                {
                    conditionType = AIConditionType.StaminaAmount,
                    compareOp = CompareOp.GreaterEqual,
                    amountOperandA = act.actJudge.requiredStamina,
                    filter = new TargetFilter { includeSelf = true },
                });
            }

            // Convert ActJudge: MP requirement
            if (act.actJudge.requiredMp > 0f)
            {
                conditions.Add(new AICondition
                {
                    conditionType = AIConditionType.MpAmount,
                    compareOp = CompareOp.GreaterEqual,
                    amountOperandA = act.actJudge.requiredMp,
                    filter = new TargetFilter { includeSelf = true },
                });
            }

            // Convert ActJudge: HP range
            if (act.actJudge.minHpRatio > 0f || (act.actJudge.maxHpRatio > 0f && act.actJudge.maxHpRatio < 1f))
            {
                int minHp = Mathf.RoundToInt(act.actJudge.minHpRatio * 100f);
                int maxHp = Mathf.RoundToInt(act.actJudge.maxHpRatio * 100f);
                if (maxHp == 0)
                {
                    maxHp = 100;
                }

                conditions.Add(new AICondition
                {
                    conditionType = AIConditionType.HpRatio,
                    compareOp = CompareOp.InRange,
                    operandA = minHp,
                    operandB = maxHp,
                    filter = new TargetFilter { includeSelf = true },
                });
            }

            result = conditions.ToArray();
            return true;
        }

        private static AICondition ConvertTriggerJudge(TriggerJudgeData trigger)
        {
            switch (trigger.condition)
            {
                case TriggerConditionType.EnemyInRange:
                    return new AICondition
                    {
                        conditionType = AIConditionType.Distance,
                        compareOp = MapComparison(trigger.comparison),
                        operandA = Mathf.RoundToInt(trigger.value),
                        filter = new TargetFilter { includeSelf = false },
                    };

                case TriggerConditionType.HpBelow:
                    return new AICondition
                    {
                        conditionType = AIConditionType.HpRatio,
                        compareOp = CompareOp.Less,
                        operandA = Mathf.RoundToInt(trigger.value),
                        filter = new TargetFilter { includeSelf = true },
                    };

                case TriggerConditionType.MpAbove:
                    return new AICondition
                    {
                        conditionType = AIConditionType.MpRatio,
                        compareOp = CompareOp.GreaterEqual,
                        operandA = Mathf.RoundToInt(trigger.value),
                        filter = new TargetFilter { includeSelf = true },
                    };

                case TriggerConditionType.AllyHpBelow:
                    return new AICondition
                    {
                        conditionType = AIConditionType.HpRatio,
                        compareOp = CompareOp.Less,
                        operandA = Mathf.RoundToInt(trigger.value),
                        filter = new TargetFilter
                        {
                            includeSelf = false,
                            belong = CharacterBelong.Ally,
                        },
                    };

                default:
                    return default;
            }
        }

        private static AICondition ConvertTriggerToCondition(TransitionCondition tc)
        {
            switch (tc.trigger)
            {
                case TriggerType.EnemyDetected:
                    return new AICondition
                    {
                        conditionType = AIConditionType.Distance,
                        compareOp = CompareOp.LessEqual,
                        operandA = Mathf.RoundToInt(tc.threshold),
                        filter = new TargetFilter { includeSelf = false },
                    };

                case TriggerType.EnemyLost:
                    return new AICondition
                    {
                        conditionType = AIConditionType.Distance,
                        compareOp = CompareOp.Greater,
                        operandA = Mathf.RoundToInt(tc.threshold),
                        filter = new TargetFilter { includeSelf = false },
                    };

                case TriggerType.HpBelowThreshold:
                    return new AICondition
                    {
                        conditionType = AIConditionType.HpRatio,
                        compareOp = CompareOp.Less,
                        operandA = Mathf.RoundToInt(tc.threshold),
                        filter = new TargetFilter { includeSelf = true },
                    };

                case TriggerType.HpAboveThreshold:
                    return new AICondition
                    {
                        conditionType = AIConditionType.HpRatio,
                        compareOp = CompareOp.GreaterEqual,
                        operandA = Mathf.RoundToInt(tc.threshold),
                        filter = new TargetFilter { includeSelf = true },
                    };

                case TriggerType.AllyInDanger:
                    return new AICondition
                    {
                        conditionType = AIConditionType.HpRatio,
                        compareOp = CompareOp.Less,
                        operandA = Mathf.RoundToInt(tc.threshold),
                        filter = new TargetFilter
                        {
                            includeSelf = false,
                            belong = CharacterBelong.Ally,
                        },
                    };

                default:
                    return default;
            }
        }

        private static CompareOp MapComparison(ComparisonOperator op)
        {
            switch (op)
            {
                case ComparisonOperator.LessThan:       return CompareOp.Less;
                case ComparisonOperator.LessOrEqual:    return CompareOp.LessEqual;
                case ComparisonOperator.Equal:          return CompareOp.Equal;
                case ComparisonOperator.GreaterOrEqual: return CompareOp.GreaterEqual;
                case ComparisonOperator.GreaterThan:    return CompareOp.Greater;
                default:                                return CompareOp.Less;
            }
        }

        private static int FindDefaultActionIndex(List<ActionSlot> actions, List<AIRule> executableRules)
        {
            int firstOrdinaryAction = -1;
            int firstInteraction = -1;
            foreach (AIRule rule in executableRules)
            {
                if (Array.Exists(rule.conditions, AICompiledMode.IsFallbackGate)) { continue; }
                int index = rule.actionIndex;
                if (actions[index].execType == ActionExecType.Sustained)
                {
                    return index;
                }
                if (ActionCommand.IsGimmickInteraction(actions[index]))
                {
                    if (firstInteraction < 0) { firstInteraction = index; }
                }
                else if (firstOrdinaryAction < 0) { firstOrdinaryAction = index; }
            }
            if (firstOrdinaryAction >= 0) { return firstOrdinaryAction; }
            // A mode containing only interactions can still select one when a usable prop is observed.
            return firstInteraction;
        }
    }
}
