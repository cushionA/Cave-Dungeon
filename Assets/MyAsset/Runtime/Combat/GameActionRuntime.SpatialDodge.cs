using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class GameActionRuntime
    {
        internal float RecoveryDodgeWindow(in ActionExecution action)
        {
            if (action.forced || action.released || action.definition.recoveryDuration <= 0f
                || !_catalog.TryGet(action.definitionId, out ActionCatalog.Entry entry)
                || entry.variant != ActionVariant.Default || entry.attack3D.shape != AttackShape3D.Melee) { return 0f; }
            return entry.attackSettings.DodgeBufferBeforeRecovery;
        }

        internal bool TryPlayerDodge3D(ActorRef owner, Vector2 direction, long inputAttack, out long instance)
        {
            instance = 0;
            if (GameManager.Actors == null || !GameManager.Actors.IsCurrent(owner)) { return false; }
            long source = 0;
            if (inputAttack != 0 && Execution.TryGetInstance(inputAttack, out ActionExecution action)
                && action.ownerRef == owner && !action.forced && !action.released)
            {
                bool charging = action.phase == AnimationPhase.Charging && action.holdForCharge;
                bool casting = action.phase == AnimationPhase.Anticipation
                    && (action.definition.gameplay & ActionGameplayFlags.Cast) != 0;
                bool recovering = action.phase == AnimationPhase.Recovery && RecoveryDodgeWindow(action) > 0f;
                if (charging || casting || recovering) { source = action.instanceId; }
            }
            // 消費や他の行動との競合を検査してから、回避が成立した時だけ入力元の技を中断する。
            return StartBuiltin(owner.Hash, Builtin.Dodge, direction.normalized, out instance, sourceInstanceId: source)
                && IsCurrentDodge(owner, instance);
        }

        internal bool TryGetDodge3DMovement(ActorRef owner, long instance, out Vector3 velocity)
        {
            velocity = default;
            if (!IsCurrentDodge(owner, instance) || !Execution.TryGetMovement(owner.Hash, true, out Vector2 planar)) { return false; }
            velocity = new Vector3(planar.x, 0f, planar.y);
            return true;
        }

        internal void CancelDodge3D(ActorRef owner, long instance)
        {
            if (!IsCurrentDodge(owner, instance)) { return; }
            _held.Remove((owner.Hash, Builtin.Dodge));
            Execution.Cancel(instance, force: true);
        }

        private float WeightBasedDodgeSpeedMultiplier(int ownerHash)
        {
            if (_data.GetManaged(ownerHash) is not CharacterActor3D actor || actor == null
                || (_data.GetFlags(ownerHash).Feature & CharacterFeature.Player) == 0
                || actor.Definition == null) { return 1f; }

            Game.Core.CharacterInfo definition = actor.Definition;
            AnimationCurve curve = definition.dodgeSpeedByWeightRatio;
            if (curve == null || curve.length == 0) { return 1f; }

            EquipmentStatus equipment = _data.GetEquipmentStatus(ownerHash);
            float ratio = equipment.weightRatio;
            if (!equipment.usesDerivedWeightCapacity)
            {
                float capacity = definition.dodgeWeightCapacity;
                if (!(capacity > 0f) || !float.IsFinite(capacity)) { return 1f; }
                ratio = Mathf.Max(0f, equipment.totalWeight) / capacity;
            }
            if (!float.IsFinite(ratio)) { return 1f; }
            float multiplier = curve.Evaluate(ratio);
            return multiplier > 0f && float.IsFinite(multiplier) ? multiplier : 1f;
        }

        private bool IsCurrentDodge(ActorRef owner, long instance) => owner.IsValid
            && _held.TryGetValue((owner.Hash, Builtin.Dodge), out long active) && active == instance
            && Execution.TryGetInstance(instance, out ActionExecution current) && current.ownerRef == owner;
    }
}
