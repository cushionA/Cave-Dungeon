// 旧ツール/テスト用SoA互換入口。Runtimeの判断は確定AIObservationContextを使用する。
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// Evaluates AICondition structs against SoA character data.
    /// Pure static utility - no allocations, no state.
    /// </summary>
    public static partial class ConditionEvaluator
    {
        /// <summary>
        /// Evaluates a single AICondition against the data container.
        /// </summary>
        public static bool Evaluate(AICondition condition, int ownerHash, int targetHash,
            SoACharaDataDic data, float currentTime, DamageScoreTracker scoreTracker = null,
            List<int> allHashes = null, List<int> allyHashes = null)
        {
            float value = GetConditionValue(condition, ownerHash, targetHash, data, currentTime, scoreTracker, allHashes, allyHashes);
            return !float.IsNaN(value) && Compare(value, condition);
        }

        /// <summary>
        /// Evaluates all conditions with AND logic. Returns true if all pass.
        /// Null or empty array returns true (no conditions = always valid).
        /// </summary>
        public static bool EvaluateAll(AICondition[] conditions, int ownerHash, int targetHash,
            SoACharaDataDic data, float currentTime, DamageScoreTracker scoreTracker = null,
            List<int> allHashes = null, List<int> allyHashes = null)
        {
            if (conditions == null || conditions.Length == 0)
            {
                return true;
            }

            for (int i = 0; i < conditions.Length; i++)
            {
                if (!Evaluate(conditions[i], ownerHash, targetHash, data, currentTime, scoreTracker, allHashes, allyHashes))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Extracts the numeric value for a condition from the data container.
        /// TargetFilter in the condition determines which characters to evaluate.
        /// allHashes/allyHashes: CharacterRegistryから渡されるキャラクターリスト（Count/NearbyFaction用）。
        /// </summary>
        public static float GetConditionValue(AICondition condition, int ownerHash, int targetHash,
            SoACharaDataDic data, float currentTime, DamageScoreTracker scoreTracker = null,
            List<int> allHashes = null, List<int> allyHashes = null)
        {
            if ((condition.conditionType == AIConditionType.Count || condition.conditionType == AIConditionType.NearbyFaction)
                && condition.filter.RequiresObservedTargetFacts) { return float.NaN; }
            switch (condition.conditionType)
            {
                case AIConditionType.TargetLineOfSight:
                    return float.NaN;

                case AIConditionType.HpRatio:
                {
                    int hash = ResolveTargetHash(condition.filter, ownerHash, targetHash);
                    if (!data.TryGetValue(hash, out int index))
                    {
                        return 0f;
                    }
                    int maxHp = data.GetCharacterVitalLimitsByIndex(index).maxHp;
                    return maxHp > 0 ? (float)data.GetCharacterResourcesByIndex(index).currentHp / maxHp * 100f : 0f;
                }

                case AIConditionType.MpRatio:
                {
                    int hash = ResolveTargetHash(condition.filter, ownerHash, targetHash);
                    if (!data.TryGetValue(hash, out int index))
                    {
                        return 0f;
                    }
                    int maxMp = data.GetCharacterVitalLimitsByIndex(index).maxMp;
                    return maxMp > 0 ? data.GetCharacterResourcesByIndex(index).currentMp / maxMp * 100f : 0f;
                }

                case AIConditionType.StaminaRatio:
                {
                    int hash = ResolveTargetHash(condition.filter, ownerHash, targetHash);
                    if (!data.TryGetValue(hash, out int index))
                    {
                        return 0f;
                    }
                    float maxStamina = data.GetCharacterVitalLimitsByIndex(index).maxStamina;
                    return maxStamina > 0f ? data.GetCharacterResourcesByIndex(index).currentStamina / maxStamina * 100f : 0f;
                }

                case AIConditionType.MpAmount:
                case AIConditionType.StaminaAmount:
                {
                    int hash = ResolveTargetHash(condition.filter, ownerHash, targetHash);
                    if (!data.TryGetValue(hash, out int index)) { return float.NaN; }
                    ref readonly CharacterResources resources = ref data.GetCharacterResourcesByIndex(index);
                    return condition.conditionType == AIConditionType.MpAmount ? resources.currentMp : resources.currentStamina;
                }

                case AIConditionType.ArmorRatio:
                {
                    int hash = ResolveTargetHash(condition.filter, ownerHash, targetHash);
                    if (!data.TryGetValue(hash, out int index))
                    {
                        return 0f;
                    }
                    float maxArmor = data.GetCharacterVitalLimitsByIndex(index).maxArmor;
                    return maxArmor > 0f ? data.GetCharacterResourcesByIndex(index).currentArmor / maxArmor * 100f : 0f;
                }

                case AIConditionType.Distance:
                {
                    if (!data.TryGetValue(ownerHash, out int _) ||
                        !data.TryGetValue(targetHash, out int _))
                    {
                        return float.MaxValue;
                    }
                    return Vector2.Distance(data.GetPlanarPosition(ownerHash), data.GetPlanarPosition(targetHash));
                }

                case AIConditionType.DamageScore:
                {
                    if (scoreTracker == null)
                    {
                        return 0f;
                    }
                    int scoreTargetHash = ResolveTargetHash(condition.filter, ownerHash, targetHash);
                    return scoreTracker.GetScore(scoreTargetHash, currentTime);
                }

                case AIConditionType.Count:
                {
                    // フィルタのbelong条件に一致するキャラクター数を返す
                    if (allHashes == null)
                    {
                        return 0f;
                    }
                    int count = 0;
                    for (int i = 0; i < allHashes.Count; i++)
                    {
                        int h = allHashes[i];
                        if (h == ownerHash && !condition.filter.includeSelf)
                        {
                            continue;
                        }
                        if (!data.TryGetValue(h, out int _))
                        {
                            continue;
                        }
                        ref CharacterFlags f = ref data.GetFlags(h);
                        if (condition.filter.belong != 0 && (f.Belong & condition.filter.belong) == 0)
                        {
                            continue;
                        }
                        count++;
                    }
                    return count;
                }

                case AIConditionType.NearbyFaction:
                {
                    // 指定距離内の同陣営キャラ数を返す（operandAを距離閾値として使用）
                    if (allHashes == null)
                    {
                        return 0f;
                    }
                    if (!data.TryGetValue(ownerHash, out int _))
                    {
                        return 0f;
                    }
                    float threshold = condition.operandA > 0 ? condition.operandA : 10f;
                    float thresholdSq = threshold * threshold;
                    int factionCount = 0;
                    Vector2 ownerPosition = data.GetPlanarPosition(ownerHash);
                    List<int> allies = allyHashes ?? allHashes;
                    for (int i = 0; i < allies.Count; i++)
                    {
                        int h = allies[i];
                        if (h == ownerHash)
                        {
                            continue;
                        }
                        if (!data.TryGetValue(h, out int _))
                        {
                            continue;
                        }
                        if ((ownerPosition - data.GetPlanarPosition(h)).sqrMagnitude <= thresholdSq)
                        {
                            factionCount++;
                        }
                    }
                    return factionCount;
                }

                case AIConditionType.ProjectileNear:
                case AIConditionType.NearbyHostileProjectileCount:
                    return float.NaN;

                case AIConditionType.ObjectNearby:
                {
                    // オブジェクト検出はランタイム物理システム依存
                    // 将来的にインタラクタブルオブジェクトレジストリ連携予定
                    return 0f;
                }

                case AIConditionType.EventFired:
                {
                    // イベントフラグ判定: BrainEventFlagsからoperandAのビットが立っているか
                    if (!data.TryGetValue(ownerHash, out int _))
                    {
                        return 0f;
                    }
                    ref CharacterFlags flags = ref data.GetFlags(ownerHash);
                    return (flags.BrainEventFlags & (byte)condition.operandA) != 0 ? 1f : 0f;
                }

                case AIConditionType.SelfActState:
                {
                    if (!data.TryGetValue(ownerHash, out int _))
                    {
                        return 0f;
                    }
                    ref CharacterFlags flags = ref data.GetFlags(ownerHash);
                    return (float)(int)flags.ActState;
                }

                default:
                    return 0f;
            }
        }


        /// <summary>
        /// Resolves which hash to use based on the filter's includeSelf flag.
        /// </summary>
        private static int ResolveTargetHash(TargetFilter filter, int ownerHash, int targetHash)
        {
            return filter.includeSelf ? ownerHash : targetHash;
        }

        /// <summary>
        /// Reserved: damage score evaluation is now handled by DamageScoreTracker + DecayingScoreContainer.
        /// </summary>
        private static float GetMaxDamageScore(float currentTime)
        {
            return 0f;
        }
    }
}
