using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Core
{
    public partial class SoACharaDataDic
    {
        internal CharacterSpatialTable Spatial { private get; set; }

        /// <summary>足元のワールドXZを返す。空間サンプルのないデータでは既定値を返す。</summary>
        public Vector2 GetPlanarPosition(int hash)
        {
            ThrowIfDisposed();
            return Spatial != null && Spatial.TryGetPlanarPosition(hash, out Vector2 position)
                ? position : default;
        }

        private void ThrowIfDisposed()
        {
            if (_storage.IsDisposed)
            {
                throw new ObjectDisposedException(nameof(SoACharaDataDic));
            }
        }

        private void ValidateIndex(int index)
        {
            ThrowIfDisposed();
            if ((uint)index >= (uint)_storage.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index,
                    $"SoA row index must be within [0, {_storage.Count}).");
            }
        }

        public CharacterVitals GetVitals(int hash) => ReadVitals(GetIndex(hash));

        internal CharacterVitals GetCharacterVitalsByIndex(int index)
        {
            ValidateIndex(index);
            return ReadVitals(index);
        }

        public ref CharacterResources GetResources(int hash) => ref _storage.GetCharacterResourcesByIndex(GetIndex(hash));

        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public ref CharacterResources GetCharacterResourcesByIndex(int index)
        {
            ValidateIndex(index);
            return ref _storage.GetCharacterResourcesByIndex(index);
        }

        public ref CharacterVitalLimits GetVitalLimits(int hash) => ref _storage.GetCharacterVitalLimitsByIndex(GetIndex(hash));

        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public ref readonly CharacterVitalLimits GetCharacterVitalLimitsByIndex(int index)
        {
            ValidateIndex(index);
            return ref _storage.GetCharacterVitalLimitsByIndex(index);
        }

        public ref CharacterStaminaRecovery GetStaminaRecovery(int hash) =>
            ref _storage.GetCharacterStaminaRecoveryByIndex(GetIndex(hash));

        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public ref readonly CharacterStaminaRecovery GetCharacterStaminaRecoveryByIndex(int index)
        {
            ValidateIndex(index);
            return ref _storage.GetCharacterStaminaRecoveryByIndex(index);
        }

        public void SetVitals(int hash, in CharacterVitals vitals)
        {
            int index = GetIndex(hash);
            _storage.GetCharacterResourcesByIndex(index) = vitals.Resources;
            _storage.GetCharacterVitalLimitsByIndex(index) = vitals.Limits;
            _storage.GetCharacterStaminaRecoveryByIndex(index) = vitals.Recovery;
        }

        private CharacterVitals ReadVitals(int index) => CharacterVitals.FromColumns(
            _storage.GetCharacterResourcesByIndex(index), _storage.GetCharacterVitalLimitsByIndex(index),
            _storage.GetCharacterStaminaRecoveryByIndex(index));

        /// <summary>現在値と設定を取得する。未登録のハッシュでは false を返す。</summary>
        public bool TryGetVitals(int hash, out CharacterVitals vitals)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int idx))
            {
                vitals = default;
                return false;
            }
            vitals = ReadVitals(idx);
            return true;
        }

        public CombatStats GetCombatStats(int hash) => ReadCombatStats(GetIndex(hash));

        internal CombatStats GetCombatStatsByIndex(int index)
        {
            ValidateIndex(index);
            return ReadCombatStats(index);
        }

        private CombatStats ReadCombatStats(int index) => CombatStats.FromColumns(
            _storage.GetCombatValuesByIndex(index), _storage.GetStatusEffectDefenseProfileByIndex(index));

        public ref readonly CombatValues GetCombatValues(int hash) => ref _storage.GetCombatValuesByIndex(GetIndex(hash));

        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public ref readonly CombatValues GetCombatValuesByIndex(int index)
        {
            ValidateIndex(index);
            return ref _storage.GetCombatValuesByIndex(index);
        }

        public ref readonly StatusEffectDefenseProfile GetStatusDefense(int hash) =>
            ref _storage.GetStatusEffectDefenseProfileByIndex(GetIndex(hash));

        /// <summary>戦闘値・状態異常耐性・AI向けの要約を同じ行に確定する。</summary>
        public void SetCombatStats(int hash, in CombatStats combat)
        {
            int index = GetIndex(hash);
            ActorCombatSummary summary = ActorCombatSummary.From(combat);
            _storage.GetCombatValuesByIndex(index) = combat.Values;
            _storage.GetStatusEffectDefenseProfileByIndex(index) = combat.statusDefense;
            _storage.GetActorCombatSummaryByIndex(index) = summary;
        }

        /// <summary>登録済み個体の標的選択用の戦闘要約を返す。</summary>
        public ActorCombatSummary GetActorCombatSummary(int hash) =>
            _storage.GetActorCombatSummaryByIndex(GetIndex(hash));

        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public ref readonly ActorCombatSummary GetActorCombatSummaryByIndex(int index)
        {
            ValidateIndex(index);
            return ref _storage.GetActorCombatSummaryByIndex(index);
        }

        private int GetIndex(int hash)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int index))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return index;
        }

        public ref CharacterFlags GetFlags(int hash)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref _storage.GetCharacterFlagsByIndex(idx);
        }

        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public ref CharacterFlags GetCharacterFlagsByIndex(int index)
        {
            ValidateIndex(index);
            return ref _storage.GetCharacterFlagsByIndex(index);
        }

        public ref MoveParams GetMoveParams(int hash)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref _storage.GetMoveParamsByIndex(idx);
        }

        public ref EquipmentStatus GetEquipmentStatus(int hash)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref _storage.GetEquipmentStatusByIndex(idx);
        }

        public ref CharacterStatusEffects GetStatusEffects(int hash)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref _storage.GetCharacterStatusEffectsByIndex(idx);
        }

        public ref AnimationStateData GetAnimationState(int hash)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int idx))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref _storage.GetAnimationStateDataByIndex(idx);
        }

        public bool TryGetValue(int hash, out int index)
        {
            ThrowIfDisposed();
            return _storage.TryGetIndexByHash(hash, out index);
        }

        public void GetAllHashes(List<int> output)
        {
            ThrowIfDisposed();
            _storage.AppendHashes(output);
        }

        public ManagedCharacter GetManaged(int hash)
        {
            ThrowIfDisposed();
            if (_storage.TryGetIndexByHash(hash, out int idx))
            {
                ManagedCharacter mc = _storage.GetManagedCharacterByIndex(idx);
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

        public int Add(int hash, CharacterVitals vitals, CombatStats combatStats,
            CharacterFlags flags, MoveParams moveParams,
            EquipmentStatus equipmentStatus = default, CharacterStatusEffects statusEffects = default,
            AnimationStateData animationState = default, ManagedCharacter managed = null,
            CharacterDefenseState defenseState = default)
        {
            EnsureCanChangeStructure();
            vitals.level = Math.Max(1, vitals.level);
            CharacterBaseStats basis = CharacterBaseStats.FromValues(vitals, combatStats, flags, moveParams);
            bool existed = _storage.TryGetIndexByHash(hash, out _);
            int index = _storage.AddByHash(hash, vitals.Resources, vitals.Limits, vitals.Recovery,
                combatStats.Values, combatStats.statusDefense, ActorCombatSummary.From(combatStats), flags, moveParams,
                equipmentStatus, statusEffects, animationState, defenseState, new CharacterInnateCombatInputs(basis),
                new CharacterGrowth { level = vitals.level }, managed);
            try
            {
                _baseStats[hash] = basis;
            }
            catch
            {
                if (!existed) { _storage.RemoveByHash(hash); }
                throw;
            }
            return index;
        }

        public CharacterBaseStats GetBaseStats(int hash)
        {
            ThrowIfDisposed();
            if (!_baseStats.TryGetValue(hash, out CharacterBaseStats basis))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return basis;
        }

        public void SetBaseStats(int hash, in CharacterBaseStats basis)
        {
            int index = GetIndex(hash);
            _baseStats[hash] = basis;
            _storage.GetCharacterInnateCombatInputsByIndex(index) = new CharacterInnateCombatInputs(basis);
        }

        internal void SetBaseAbilityFlags(int hash, AbilityFlag flags)
        {
            CharacterBaseStats basis = GetBaseStats(hash);
            basis.abilityFlags = flags;
            _baseStats[hash] = basis;
        }

        public ref readonly ElementalStatus GetBaseAttack(int hash) =>
            ref _storage.GetCharacterInnateCombatInputsByIndex(GetIndex(hash)).Attack;

        public ref CharacterGrowth GetGrowth(int hash)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int index))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref _storage.GetCharacterGrowthByIndex(index);
        }

        public StatModifier GetAttributes(int hash)
        {
            int index = GetIndex(hash);
            return CharacterStatCalculator.CalculateAttributes(
                _storage.GetCharacterInnateCombatInputsByIndex(index).Attributes, _storage.GetCharacterGrowthByIndex(index),
                _storage.GetEquipmentStatusByIndex(index).attributeModifiers);
        }

        public ref CharacterDefenseState GetDefenseState(int hash)
        {
            ThrowIfDisposed();
            if (!_storage.TryGetIndexByHash(hash, out int index))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            return ref _storage.GetCharacterDefenseStateByIndex(index);
        }

        public void Remove(int hash)
        {
            EnsureCanChangeStructure();
            if (!_storage.RemoveByHash(hash))
            {
                throw new KeyNotFoundException($"Hash {hash} is not registered.");
            }
            _baseStats.Remove(hash);
        }

#if UNITY_INCLUDE_TESTS
        internal int BaseStatsCountForTest => _baseStats.Count;

        internal bool HasConsistentBaseStatsForTest()
        {
            ThrowIfDisposed();
            if (_storage.Count != _baseStats.Count) { return false; }
            List<int> hashes = new List<int>(_storage.Count);
            _storage.AppendHashes(hashes);
            if (hashes.Count != _baseStats.Count) { return false; }
            for (int i = 0; i < hashes.Count; i++)
            {
                if (!_baseStats.ContainsKey(hashes[i])) { return false; }
            }
            return true;
        }
#endif
    }
}
