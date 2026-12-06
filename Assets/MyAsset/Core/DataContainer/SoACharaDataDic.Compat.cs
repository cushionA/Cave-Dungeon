using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    public partial class SoACharaDataDic
    {
        internal CharacterSpatialTable Spatial { private get; set; }

        /// <summary>個体の移動平面の位置を返す。3DはワールドXZ、旧2DはワールドXY。</summary>
        /// <remarks>空間サンプルのない旧データでは <see cref="CharacterVitals.position"/> を使う。</remarks>
        public Vector2 GetPlanarPosition(int hash) =>
            Spatial != null && Spatial.TryGetPlanarPosition(hash, out Vector2 position)
                ? position : GetVitals(hash).position;

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(SoACharaDataDic));
            }
        }

        public ref CharacterVitals GetVitals(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetCharacterVitalsByIndex(idx);
        }

        /// <summary>
        /// Vitals を値コピーで取得する。hash 不在時は false を返し例外を投げない (Issue #78 M3)。
        /// OnTriggerEnter2D など Unity が例外を握り潰すコンテキストで攻撃判定全体を喪失するのを防ぐ。
        /// 書き込みが必要な場合は ref ベースの GetVitals を使うこと。
        /// </summary>
        public bool TryGetVitals(int hash, out CharacterVitals vitals)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int idx))
            {
                vitals = default;
                return false;
            }
            vitals = GetCharacterVitalsByIndex(idx);
            return true;
        }

        public ref readonly CombatStats GetCombatStats(int hash) =>
            ref GetCombatStatsByIndex(GetCombatIndex(hash));

        /// <summary>現在の戦闘値とAI向けの要約を同じ行に確定する。生成アクセサへの更新はここに集約する。</summary>
        public void SetCombatStats(int hash, in CombatStats combat)
        {
            int index = GetCombatIndex(hash);
            ActorCombatSummary summary = ActorCombatSummary.From(combat);
            GetCombatStatsByIndex(index) = combat;
            GetActorCombatSummaryByIndex(index) = summary;
        }

        /// <summary>登録済み個体の標的選択用の戦闘要約を返す。</summary>
        public ActorCombatSummary GetActorCombatSummary(int hash) =>
            GetActorCombatSummaryByIndex(GetCombatIndex(hash));

        private int GetCombatIndex(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int index))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return index;
        }

        public ref CharacterFlags GetFlags(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetCharacterFlagsByIndex(idx);
        }

        public ref MoveParams GetMoveParams(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetMoveParamsByIndex(idx);
        }

        public ref EquipmentStatus GetEquipmentStatus(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetEquipmentStatusByIndex(idx);
        }

        public ref CharacterStatusEffects GetStatusEffects(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetCharacterStatusEffectsByIndex(idx);
        }

        public ref AnimationStateData GetAnimationState(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetAnimationStateDataByIndex(idx);
        }

        public bool TryGetValue(int hash, out int index)
        {
            ThrowIfDisposed();
            return TryGetIndexByHash(hash, out index);
        }

        public void GetAllHashes(List<int> output)
        {
            ThrowIfDisposed();
            for (int i = 0; i < _count; i++)
            {
                output.Add(_hashCodes[i]);
            }
        }

        public ManagedCharacter GetManaged(int hash)
        {
            ThrowIfDisposed();
            if (TryGetIndexByHash(hash, out int idx))
            {
                ManagedCharacter mc = GetManagedCharacterByIndex(idx);
                // Unity bool 変換で破棄済み MonoBehaviour (fake null) を C# native null に変換する。
                // 呼び出し側は ?. / == null で安全に分岐できる (Issue #73)。
                return mc ? mc : null;
            }
            return null;
        }

        public bool TryGetManaged(int hash, out ManagedCharacter managed)
        {
            ThrowIfDisposed();
            managed = GetManaged(hash);
            return managed != null;
        }

        public bool Uses3DPhysics(int hash) => GetManaged(hash)?.Uses3DPhysics == true;

        public int Add(int hash, CharacterVitals vitals, CombatStats combatStats,
            CharacterFlags flags, MoveParams moveParams,
            EquipmentStatus equipmentStatus = default, CharacterStatusEffects statusEffects = default,
            AnimationStateData animationState = default, ManagedCharacter managed = null,
            CharacterDefenseState defenseState = default)
        {
            ThrowIfDisposed();
            vitals.level = Math.Max(1, vitals.level);
            return AddByHash(hash, vitals, combatStats, ActorCombatSummary.From(combatStats), flags, moveParams,
                equipmentStatus, statusEffects, animationState, defenseState,
                CharacterBaseStats.FromValues(vitals, combatStats, flags, moveParams),
                new CharacterGrowth { level = vitals.level }, managed);
        }

        public ref CharacterBaseStats GetBaseStats(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int index))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetCharacterBaseStatsByIndex(index);
        }

        public ref CharacterGrowth GetGrowth(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int index))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetCharacterGrowthByIndex(index);
        }

        public StatModifier GetAttributes(int hash)
        {
            StatModifier attributes = CharacterStatCalculator.CalculateAttributes(GetBaseStats(hash), GetGrowth(hash));
            StatModifier equipment = GetEquipmentStatus(hash).attributeModifiers;
            attributes.str += equipment.str;
            attributes.dex += equipment.dex;
            attributes.intel += equipment.intel;
            attributes.vit += equipment.vit;
            attributes.mnd += equipment.mnd;
            attributes.end += equipment.end;
            return attributes;
        }

        public ref CharacterDefenseState GetDefenseState(int hash)
        {
            ThrowIfDisposed();
            if (!TryGetIndexByHash(hash, out int index))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref GetCharacterDefenseStateByIndex(index);
        }

        public void Remove(int hash)
        {
            ThrowIfDisposed();
            if (!RemoveByHash(hash))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
        }
    }
}
