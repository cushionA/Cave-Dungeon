using System;

namespace Game.Core
{
    public class CompanionMpManager : IDisposable
    {
        private readonly IExecutionWorld _world;
        private readonly int _ownerHash;
        private readonly CompanionMpSettings _settings;
        private double _reserveMp;
        private double _vanishRecovery;
        private bool _isRecovering;
        private bool _disposed;

        public float CurrentMp => TryGetActor(out ActionActorState actor) ? actor.resources.currentMp : 0f;
        public float MaxMp => TryGetActor(out ActionActorState actor) ? actor.maxMp : 0f;
        public float ReserveMp => (float)_reserveMp;
        public int MaxReserveMp => _settings.maxReserveMp;
        public bool IsVanished => TryGetActor(out ActionActorState actor) && actor.flags.IsVanished;
        public bool IsRecovering => _isRecovering;
        private float VanishRate => _settings.baseRecoveryRate * _settings.vanishRecoveryMultiplier;
        public float ReturnSecondsRemaining => TryGetActor(out ActionActorState actor) && actor.flags.IsVanished && VanishRate > 0f
            ? (float)Math.Max(0d, (actor.maxMp - _vanishRecovery) / VanishRate) : 0f;

        public event Action OnVanish;
        public event Action OnReturn;

        public CompanionMpManager(IExecutionWorld world, int ownerHash, int initialReserveMp, CompanionMpSettings settings)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _ownerHash = ownerHash;
            _settings = settings;
            _reserveMp = Math.Max(0, Math.Min(initialReserveMp, settings.maxReserveMp));
        }

        public float ConsumeMp(float amount)
        {
            if (amount <= 0f || IsVanished || !TryGetActor(out ActionActorState actor)) { return 0f; }
            float consumed = Math.Min(amount, actor.resources.currentMp);
            actor.resources.currentMp -= consumed;
            _world.CommitActor(_ownerHash, actor);
            return consumed;
        }

        public float ApplyBarrierDamage(float mpCost)
        {
            if (IsVanished || !TryGetActor(out _)) { return 0f; }
            float spent = ConsumeMp(mpCost);
            if (CurrentMp <= 0f) { EnterVanishState(); }
            return spent;
        }

        public void Tick(float deltaTime)
        {
            if (!TryGetActor(out ActionActorState actor)) { return; }
            if (!actor.flags.IsVanished && actor.resources.currentMp <= 0f) { EnterVanishState(); }
            if (!TryGetActor(out actor)) { return; }

            bool vanished = actor.flags.IsVanished;
            float rate = vanished ? VanishRate
                : _settings.baseRecoveryRate + (_isRecovering ? _settings.mpRecoverActionRate : 0f);
            float budget = Math.Max(0f, rate * deltaTime);
            // 総MPが尽きても、満タンまで回復できたはずの時間は短縮しない。
            if (vanished) { _vanishRecovery += budget; }
            float before = actor.resources.currentMp;
            double recovery = Math.Min(_reserveMp, Math.Min(budget, Math.Max(0f, actor.maxMp - before)));
            actor.resources.currentMp = (float)(before + recovery);
            // 固定更新ごとの丸め誤差が予備に蓄積しないよう、共有MPの実際の増分だけを移す。
            double transferred = (double)actor.resources.currentMp - before;
            _reserveMp = recovery == _reserveMp ? 0d : Math.Max(0d, _reserveMp - transferred);
            if (vanished && _reserveMp <= 0d)
            {
                float minimum = actor.maxMp * _settings.ResolveExhaustedReturnRatio();
                actor.resources.currentMp += Math.Min(budget - (float)recovery, Math.Max(0f, minimum - actor.resources.currentMp));
            }
            bool returned = vanished && actor.maxMp > 0 && _vanishRecovery >= actor.maxMp;
            if (returned) { actor.flags.IsVanished = false; }
            _world.CommitActor(_ownerHash, actor);
            if (returned) { OnReturn?.Invoke(); }
        }

        public void StartMpRecovery()
        {
            if (!IsVanished && TryGetActor(out _)) { _isRecovering = true; }
        }

        public void StopMpRecovery() => _isRecovering = false;

        public void RestoreReserveMp(int amount)
        {
            if (amount > 0 && !_disposed) { _reserveMp = Math.Min(_reserveMp + amount, _settings.maxReserveMp); }
        }

        private void EnterVanishState()
        {
            if (!TryGetActor(out ActionActorState actor)) { return; }
            actor.flags.IsVanished = true;
            _vanishRecovery = 0d;
            _isRecovering = false;
            actor.resources.currentMp = 0f;
            _world.CommitActor(_ownerHash, actor);
            OnVanish?.Invoke();
        }

        private bool TryGetActor(out ActionActorState actor)
        {
            if (_disposed) { actor = default; return false; }
            return _world.TryGetActor(_ownerHash, out actor);
        }

        public void Dispose()
        {
            _disposed = true;
            _isRecovering = false;
            OnVanish = null;
            OnReturn = null;
        }
    }
}
