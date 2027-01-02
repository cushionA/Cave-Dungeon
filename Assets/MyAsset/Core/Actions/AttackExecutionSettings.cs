using System;
using UnityEngine;

namespace Game.Core
{
    /// <summary>入力受付・空中物理・演出が使う、登録時に確定した攻撃設定。</summary>
    public readonly struct AttackExecutionSettings
    {
        public bool HeldSweep { get; }
        public float InputWindow { get; }
        public float ForwardLightExtraTime { get; }
        public float SprintLightExtraTime { get; }
        public float DodgeBufferBeforeRecovery { get; }
        public float AirHangDuration { get; }
        public float AirHangGravityScale { get; }
        public float AerialMoveSpeedDefault { get; }
        public Vector2 AerialMoveDirection { get; }
        public bool Retreat { get; }
        public float MovementSpeed { get; }
        public float DivingGravityMultiplier { get; }
        public float DivingForwardSpeed { get; }
        public float DivingLandingRecoveryDuration { get; }
        public AudioClip LandingSound { get; }
        public AudioClip GuardWarningSound { get; }
        public AudioClip ChargeStartSound { get; }
        public AudioClip ChargeReadySound { get; }
        public AttackPresentationCue ActivationPresentation { get; }

        private AttackExecutionSettings(AttackInfo source)
        {
            HeldSweep = source.heldSweep;
            InputWindow = source.inputWindow;
            ForwardLightExtraTime = source.forwardLightExtraTime;
            SprintLightExtraTime = source.sprintLightExtraTime;
            DodgeBufferBeforeRecovery = source.dodgeBufferBeforeRecovery;
            AirHangDuration = source.airHangDuration;
            AirHangGravityScale = source.airHangGravityScale;
            AerialMoveSpeedDefault = source.aerialMoveSpeedDefault;
            AerialMoveDirection = source.aerialMoveDirection;
            Retreat = source.retreat;
            MovementSpeed = source.movement.speed;
            DivingGravityMultiplier = source.divingGravityMultiplier;
            DivingForwardSpeed = source.divingForwardSpeed;
            DivingLandingRecoveryDuration = source.divingLandingRecoveryDuration;
            LandingSound = source.effectSoundInfo.landingSound;
            GuardWarningSound = source.effectSoundInfo.guardWarningSound;
            ChargeStartSound = source.effectSoundInfo.chargeSound;
            ChargeReadySound = source.effectSoundInfo.chargeCompleteSound;
            ActivationPresentation = new AttackPresentationCue(source.effectSoundInfo.castEffect,
                source.effectSoundInfo.attackSound);
        }

        public static AttackExecutionSettings Capture(AttackInfo source)
        {
            if (source == null) { throw new ArgumentNullException(nameof(source)); }
            return new AttackExecutionSettings(source);
        }
    }
}
