using System;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>同じ3D物理シーンにいる騎士の現在の能力で、通路の遮蔽を切り替える。</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public sealed class AbilityGate3D : MonoBehaviour
    {
        [SerializeField, Tooltip("通行条件を判定する騎士。")]
        private CharacterActor3D knight;
        [SerializeField, Tooltip("閉じている間だけ通路を塞ぐ、このシーンの非Triggerコライダー。")]
        private Collider closedCollider;
        [SerializeField, Tooltip("通行に必要な単一の移動能力。")]
        private AbilityFlag requiredAbility;

        private GateDefinition _definition;

        private void OnEnable()
        {
            _definition = new GateDefinition
            {
                gateType = GateType.Ability,
                requiredAbility = Enum.IsDefined(typeof(AbilityFlag), requiredAbility) ? requiredAbility : AbilityFlag.None,
            };
            RefreshPassage();
        }

        private void FixedUpdate() => RefreshPassage();

        private void OnDisable()
        {
            if (HasBarrier()) { closedCollider.enabled = true; }
        }

        private bool HasBarrier() => closedCollider != null && !closedCollider.isTrigger
            && closedCollider.gameObject.scene == gameObject.scene;

        private void RefreshPassage()
        {
            if (!HasBarrier()) { return; }

            bool blocked = !CanPass();
            if (closedCollider.enabled != blocked) { closedCollider.enabled = blocked; }
        }

        private bool CanPass()
        {
            GameManager world = GameManager.Instance;
            if (_definition.requiredAbility == AbilityFlag.None || world == null
                || knight == null || !knight.isActiveAndEnabled
                || knight.gameObject.scene.GetPhysicsScene() != gameObject.scene.GetPhysicsScene()
                || !world.TryGetRegisteredActor(knight, out ActorRef actor))
            {
                return false;
            }

            SoACharaDataDic data = GameManager.Data;
            CharacterFlags flags = data.GetFlags(actor.Hash);
            return (flags.Feature & CharacterFeature.Player) != 0 && !flags.IsVanished && flags.ActState != ActState.Dead
                && data.GetVitals(actor.Hash).currentHp > 0
                && GateConditionChecker.Evaluate(_definition, flags, null, null);
        }
    }
}
