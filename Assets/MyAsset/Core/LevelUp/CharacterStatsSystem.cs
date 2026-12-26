using System;
using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>キャラ能力の再導出・恒久能力・変更通知を所有する。装備は補正の入力元として読む。</summary>
    public sealed class CharacterStatsSystem
    {
        private readonly IEquipmentWorld _world;
        private readonly EquipmentStore _equipment;
        private readonly GameEvents _events;
        private readonly Dictionary<int, AbilityFlag> _notifiedFlags = new Dictionary<int, AbilityFlag>();

        private int _permanentOwner;
        private PermanentPlayerAbilities _permanentAbilities;

        internal CharacterStatsSystem(IEquipmentWorld world, EquipmentStore equipment, GameEvents events)
        {
            _world = world;
            _equipment = equipment;
            _events = events;
        }

        internal void Register(int ownerHash)
        {
            Recalculate(ownerHash, false);
            _notifiedFlags.Add(ownerHash, TryGetActor(ownerHash, out EquipmentActorState actor)
                ? actor.publishedFlags : AbilityFlag.None);
        }

        internal void SetPermanentAbilityOwner(int ownerHash, PermanentPlayerAbilities abilities, CharacterGrowth? growth = null)
        {
            int previousOwner = _permanentOwner;
            _permanentOwner = ownerHash;
            _permanentAbilities = abilities;
            // 所有者が切り替わる場合は、どちらの通知からも両者の確定後の能力が見えるようにする。
            EquipmentHolder previous = null;
            if (previousOwner != 0 && previousOwner != ownerHash && _equipment.TryGetMutableHolder(previousOwner, out previous))
            {
                Recalculate(previousOwner, false);
            }
            if (growth.HasValue) { ApplyGrowth(ownerHash, growth.Value); }
            else if (Recalculate(ownerHash, false) && TryGetActor(ownerHash, out EquipmentActorState actor))
            {
                _notifiedFlags[ownerHash] = actor.publishedFlags;
            }
            if (previous != null) { PublishChanges(previousOwner, previous); }
        }

        internal void RefreshPermanentAbilityOwner()
        {
            if (_permanentOwner != 0) { Recalculate(_permanentOwner); }
        }

        internal void Unregister(int ownerHash)
        {
            _notifiedFlags.Remove(ownerHash);
            if (ownerHash != _permanentOwner) { return; }
            _permanentOwner = 0;
            _permanentAbilities = null;
        }

        internal void ClearEquipment(int ownerHash)
        {
            if (TryGetActor(ownerHash, out EquipmentActorState actor)) { Commit(ownerHash, null, ref actor); }
        }

        public bool Recalculate(int ownerHash) => Recalculate(ownerHash, true);

        internal bool Recalculate(int ownerHash, bool notify, GripMode? grip = null)
        {
            if (!_equipment.TryGetMutableHolder(ownerHash, out EquipmentHolder holder)
                || !TryGetActor(ownerHash, out EquipmentActorState actor)) { return false; }
            if (grip.HasValue) { actor.equipment.gripMode = grip.Value; }
            Commit(ownerHash, holder, ref actor);
            if (notify) { PublishChanges(ownerHash, holder); }
            return true;
        }

        /// <summary>
        /// 持ち方と有効な装備を切り替え、能力値を再導出してから通知する。
        /// 同じ持ち方なら何もしない。持ち主が見つからなければ false。
        /// </summary>
        public bool SetGripMode(int ownerHash, GripMode grip)
        {
            if (!TryGetActor(ownerHash, out EquipmentActorState actor)) { return false; }
            if (actor.equipment.gripMode == grip) { return true; }

            actor.equipment.gripMode = grip;
            if (!_equipment.TryGetMutableHolder(ownerHash, out EquipmentHolder holder))
            {
                // 装備の持ち主として登録されていなければ、持ち方だけを書き戻す。
                _world.CommitActor(ownerHash, actor);
                return true;
            }
            holder.ThrowIfNotifying();
            Commit(ownerHash, holder, ref actor);
            PublishChanges(ownerHash, holder);
            return true;
        }

        public bool ApplyGrowth(int ownerHash, in CharacterGrowth growth)
        {
            if (!_equipment.TryGetMutableHolder(ownerHash, out EquipmentHolder holder)
                || !TryGetActor(ownerHash, out EquipmentActorState actor)) { return false; }
            actor.growth = growth;
            Commit(ownerHash, holder, ref actor);
            PublishChanges(ownerHash, holder);
            return true;
        }

        /// <summary>現在の遠征騎士が、指定した能力をスロットに追加できるか。</summary>
        public bool CanGrantPermanentAbilityFlags(int ownerHash, AbilityFlag flags) =>
            ownerHash != 0 && ownerHash == _permanentOwner && _permanentAbilities.CanGrant(flags);

        public bool GrantAbilityFlags(int ownerHash, AbilityFlag flags)
        {
            if (!_equipment.TryGetMutableHolder(ownerHash, out EquipmentHolder holder)
                || !TryGetActor(ownerHash, out EquipmentActorState actor)) { return false; }
            if (ownerHash == _permanentOwner)
            {
                if (!_permanentAbilities.Grant(flags)) { return false; }
            }
            else
            {
                AbilityFlag intrinsic = actor.intrinsicFlags | flags.WithoutRetiredBits();
                if (intrinsic == actor.intrinsicFlags) { return false; }
                actor.intrinsicFlags = intrinsic;
            }
            Commit(ownerHash, holder, ref actor);
            PublishChanges(ownerHash, holder);
            return true;
        }

        internal void PublishChanges(int ownerHash, EquipmentHolder holder)
        {
            if (!_equipment.IsCurrentHolder(ownerHash, holder)) { return; }
            // 同期購読から再着脱・再登録しても、過去のフラグを通知し直さない。
            if (_notifiedFlags.TryGetValue(ownerHash, out AbilityFlag before)
                && TryGetActor(ownerHash, out EquipmentActorState actor) && before != actor.publishedFlags)
            {
                _notifiedFlags[ownerHash] = actor.publishedFlags;
                _events?.FireAbilityFlagsChanged(ownerHash, actor.publishedFlags);
            }
            if (_equipment.IsCurrentHolder(ownerHash, holder) && TryGetActor(ownerHash, out _))
            {
                _events?.FireCharacterStatsChanged(ownerHash);
            }
        }

        private bool TryGetActor(int ownerHash, out EquipmentActorState actor)
        {
            if (_world != null) { return _world.TryGetActor(ownerHash, out actor); }
            actor = default;
            return false;
        }

        private void Commit(int ownerHash, EquipmentHolder holder, ref EquipmentActorState actor)
        {
            if (holder != null) { holder.IsTwoHanded = actor.equipment.gripMode == GripMode.TwoHanded; }
            EquipmentDerivedStats derived = CharacterStatCalculator.CalculateDerived(actor.basis, actor.growth,
                actor.vitals, GetModifiers(holder, EquipSlot.Weapon), GetModifiers(holder, EquipSlot.Shield),
                GetModifiers(holder, EquipSlot.Core), actor.equipment.gripMode);
            actor.vitals = derived.vitals;
            actor.combat = derived.combat;
            actor.equipment.attributeModifiers = derived.attributeModifiers;
            actor.equipment.activeFlags = holder != null ? holder.GetCombinedAbilityFlags() : AbilityFlag.None;
            actor.equipment.totalWeight = holder != null ? holder.GetTotalWeight() : 0;
            actor.equipment.usesDerivedWeightCapacity = derived.maxWeightCapacity.HasValue;
            if (derived.maxWeightCapacity is float capacity)
            {
                actor.equipment.maxWeightCapacity = capacity;
                // 容量0で重量がある場合も、カーブへ渡せる最大の有限比率を保つ。
                double weight = Math.Max(0f, actor.equipment.totalWeight);
                actor.equipment.weightRatio = weight == 0d ? 0f : (float)Math.Min(float.MaxValue, weight / capacity);
            }
            AbilityFlag permanent = ownerHash == _permanentOwner ? _permanentAbilities.PublishedFlags : AbilityFlag.None;
            actor.publishedFlags = actor.intrinsicFlags.WithoutRetiredBits() | actor.equipment.activeFlags | permanent;
            _world.CommitActor(ownerHash, actor);
        }

        /// <summary>装着時に写し取った補正を読む。定義の後からの変更は付け直すまで反映しない。</summary>
        internal static EquipmentStatModifiers GetModifiers(EquipmentHolder holder, EquipSlot slot) =>
            holder != null ? holder.GetStatModifiers(slot) : default;
    }
}
