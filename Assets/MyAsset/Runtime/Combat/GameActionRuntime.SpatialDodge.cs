using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class GameActionRuntime
    {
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
