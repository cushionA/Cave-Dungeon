using System;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class CharacterActor3D
    {
        [Serializable]
        private struct AttackMotionBinding
        {
            public AttackInfo attack;
            public MotionDefinition motion;
            [NonSerialized] public MotionPresentationData presentation;
        }

        [SerializeField, Tooltip("この身体のリグ専用の技モーション。未指定の技は技本体のモーションを使う。")]
        private AttackMotionBinding[] attackMotions = Array.Empty<AttackMotionBinding>();
        [SerializeField, Tooltip("会話やイベントから名前で再生するモーションの一覧。同じ骨格のキャラは同じ一覧を参照する。")]
        private MotionCatalog motionCatalog;
        [Header("身体の被弾姿勢")]
        [SerializeField] private AnimationClip flinchPose;
        [SerializeField] private AnimationClip guardBreakPose;
        [SerializeField] private AnimationClip knockbackPose;
        [SerializeField] private AnimationClip wakeUpPose;
        [SerializeField, Tooltip("致死時に最終ポーズを保持する。")] private AnimationClip deathPose;

        public MotionCatalog MotionCatalog => motionCatalog;

        internal void SetMotionCatalogForTest(MotionCatalog catalog) { motionCatalog = catalog; }

        private void CaptureBodyMotions()
        {
            for (int i = 0; i < attackMotions.Length; i++)
            {
                ref AttackMotionBinding binding = ref attackMotions[i];
                if (binding.motion != null)
                {
                    binding.presentation = MotionPresentationData.Capture(binding.motion, binding.motion.info);
                }
            }
        }

        internal MotionPresentationData BodyAttackMotion(ActionCatalog catalog, int definitionId, ActionCatalog.Entry entry)
        {
            if (attackMotions is { Length: > 0 } && catalog.SourceAttack(definitionId) is { } source)
            {
                foreach (AttackMotionBinding binding in attackMotions)
                {
                    if (binding.attack == source && binding.motion != null)
                    {
                        return binding.presentation;
                    }
                }
            }
            return entry.presentation;
        }

        internal AnimationClip ReactionPose(ActState state) => state switch
        {
            ActState.Flinch => flinchPose,
            ActState.GuardBroken => guardBreakPose,
            ActState.Knockbacked => knockbackPose,
            ActState.WakeUp => wakeUpPose,
            _ => null,
        };

        internal bool PresentDeathPose(ActorRef owner)
        {
            if (animationController == null || deathPose == null || !owner.IsValid || Actor != owner) { return false; }
            if (!IsAlive)
            {
                animationController.HoldDeathPose(owner, deathPose);
                return true;
            }
            animationController.ReleaseDeathPose();
            return false;
        }
    }
}
