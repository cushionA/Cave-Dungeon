using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>同じ固定時刻にシスターが読む個体の観測値を、空間表と同じスロットに保持する。</summary>
    internal sealed class CompanionActorObservations3D
    {
        private struct Entry
        {
            public AIActorObservation observation;
            public double fixedTime;
            public int maxHp;
            public int maxMp;
            public float maxStamina;
            public float currentArmor;
            public float maxArmor;
            public ElementalStatus attack;
            public ElementalStatus defense;

            public readonly bool Matches(ActorRef actor, Vector2 position, double time, in CharacterVitals vitals,
                in CombatStats combat, in CharacterFlags flags) =>
                fixedTime == time && observation.actor == actor && observation.position.Equals(position)
                    && observation.flags.flags == flags.flags
                    && observation.currentHp == vitals.currentHp && maxHp == vitals.maxHp
                    && observation.currentMp.Equals(vitals.currentMp) && maxMp == vitals.maxMp
                    && observation.currentStamina.Equals(vitals.currentStamina) && maxStamina.Equals(vitals.maxStamina)
                    && currentArmor.Equals(vitals.currentArmor) && maxArmor.Equals(vitals.maxArmor)
                    && SameElements(attack, combat.attack) && SameElements(defense, combat.defense);

            public void Capture(ActorRef actor, Vector2 position, double time, in CharacterVitals vitals,
                in CombatStats combat, in CharacterFlags flags)
            {
                CharacterVitals projected = vitals;
                projected.position = position;
                observation = AIActorObservation.Capture(actor, projected, combat, flags);
                fixedTime = time;
                maxHp = vitals.maxHp;
                maxMp = vitals.maxMp;
                maxStamina = vitals.maxStamina;
                currentArmor = vitals.currentArmor;
                maxArmor = vitals.maxArmor;
                attack = combat.attack;
                defense = combat.defense;
            }

            private static bool SameElements(in ElementalStatus left, in ElementalStatus right) =>
                left.slash == right.slash && left.strike == right.strike && left.pierce == right.pierce
                    && left.fire == right.fire && left.thunder == right.thunder && left.light == right.light
                    && left.dark == right.dark;
        }

        private readonly CharacterSpatialTable _spatial;
        private readonly SoACharaDataDic _data;
        private Entry[] _entries = Array.Empty<Entry>();

        internal CompanionActorObservations3D(CharacterSpatialTable spatial, SoACharaDataDic data)
        {
            _spatial = spatial;
            _data = data;
        }

        internal ref readonly AIActorObservation GetOrCapture(int slot, ActorRef actor, Vector2 position, double fixedTime,
            out bool built)
        {
            if (!_data.TryGetValue(actor.Hash, out int index))
            {
                throw new KeyNotFoundException($"Hash {actor.Hash} is not registered.");
            }
            if (slot >= _entries.Length) { Array.Resize(ref _entries, _spatial.Capacity); }
            ref Entry entry = ref _entries[slot];
            ref readonly CharacterVitals vitals = ref _data.GetCharacterVitalsByIndex(index);
            ref readonly CombatStats combat = ref _data.GetCombatStatsByIndex(index);
            ref readonly CharacterFlags flags = ref _data.GetCharacterFlagsByIndex(index);
            // SoA は ref で直接変更できる。同じ固定時刻でも被弾や装備変更があれば再取得する。
            built = !entry.Matches(actor, position, fixedTime, vitals, combat, flags);
            if (built) { entry.Capture(actor, position, fixedTime, vitals, combat, flags); }
            return ref entry.observation;
        }
    }
}
