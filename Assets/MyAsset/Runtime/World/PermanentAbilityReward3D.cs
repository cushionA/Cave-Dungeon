using System;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>作者が指定した移動能力を、操作した遠征騎士の恒久能力に加える。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed class PermanentAbilityReward3D : MonoBehaviour
    {
        [SerializeField] private AbilityFlag ability;

        internal bool CanClaim(CharacterActor3D knight)
        {
            GameManager world = GameManager.Instance;
            return isActiveAndEnabled && knight != null && knight.isActiveAndEnabled && knight.IsAlive
                && knight.gameObject.scene == gameObject.scene && knight.TryGetComponent<PlayerProgression3D>(out _)
                && ability != AbilityFlag.None && Enum.IsDefined(typeof(AbilityFlag), ability)
                && world != null && world.TryGetRegisteredActor(knight, out ActorRef actor)
                && !GameManager.Data.GetFlags(actor.Hash).IsVanished
                && GameManager.Stats.CanGrantPermanentAbilityFlags(actor.Hash, ability);
        }

        internal bool TryClaim(CharacterActor3D knight) =>
            CanClaim(knight) && GameManager.Stats.GrantAbilityFlags(knight.Actor.Hash, ability);
    }
}
