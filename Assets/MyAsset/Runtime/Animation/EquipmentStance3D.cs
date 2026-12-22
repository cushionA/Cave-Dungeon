using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Game.Runtime
{
    [Serializable]
    internal struct EquipmentStance3D
    {
        [SerializeField] private AnimationClip idle;
        [SerializeField] private AnimationClip walk;
        [SerializeField] private AnimationClip guard;

        internal bool IsEmpty => idle == null && walk == null && guard == null;

        internal bool Matches(in EquipmentStance3D other)
            => idle == other.idle && walk == other.walk && guard == other.guard;

        internal void Overlay(in EquipmentStance3D shield)
        {
            if (shield.idle != null) { idle = shield.idle; }
            if (shield.walk != null) { walk = shield.walk; }
            if (shield.guard != null) { guard = shield.guard; }
        }

        internal AnimationClip Resolve(AnimationClip key, in EquipmentStance3D clips, AnimationClip fallback)
        {
            if (key == idle && clips.idle != null) { return clips.idle; }
            if (key == walk && clips.walk != null) { return clips.walk; }
            if (key == guard && clips.guard != null) { return clips.guard; }
            return fallback;
        }
    }

    // 同じControllerを使う他の個体に波及しないよう、元の割り当てと個体用のコピーを分ける。
    internal sealed class EquipmentStanceOverrides
    {
        private readonly RuntimeAnimatorController _original;
        private readonly List<KeyValuePair<AnimationClip, AnimationClip>> _defaults;
        private readonly List<KeyValuePair<AnimationClip, AnimationClip>> _changes = new(3);
        private EquipmentStance3D _applied;

        internal AnimatorOverrideController Controller { get; }

        internal EquipmentStanceOverrides(RuntimeAnimatorController original)
        {
            _original = original;
            Controller = original is AnimatorOverrideController existing
                ? Object.Instantiate(existing) : new AnimatorOverrideController(original);
            _defaults = new(Controller.overridesCount);
            Controller.GetOverrides(_defaults);
        }

        internal void Apply(in EquipmentStance3D slots, in EquipmentStance3D desired)
        {
            if (desired.Matches(_applied)) { return; }
            _changes.Clear();
            foreach (KeyValuePair<AnimationClip, AnimationClip> entry in _defaults)
            {
                AnimationClip next = slots.Resolve(entry.Key, desired, entry.Value);
                if (next != slots.Resolve(entry.Key, _applied, entry.Value))
                {
                    _changes.Add(new(entry.Key, next));
                }
            }
            if (_changes.Count != 0) { Controller.ApplyOverrides(_changes); }
            _applied = desired;
        }

        internal void Release(Animator animator)
        {
            if (animator != null && animator.runtimeAnimatorController == Controller)
            {
                animator.runtimeAnimatorController = _original;
            }
            Object.Destroy(Controller);
        }
    }
}
