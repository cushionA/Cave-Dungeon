using System;

namespace Game.Core
{
    public class CompanionMpManager : IDisposable
    {
        private readonly IExecutionWorld _world;
        private readonly int _ownerHash;
        private readonly CompanionMpSettings _settings;
        private readonly ExpeditionCompanionReserve _reserve;
        private readonly SisterProgression _blessing;
        private readonly int _initialReserveMp;
        private double Reserve
        {
            get => Math.Min(_reserve.Remaining ?? _initialReserveMp, Math.Max(0, MaxReserveMp));
            set => _reserve.Remaining = value;
        }

        private double _vanishRecovery;
        private float _focusRemaining;
        private bool _disposed;

        public float CurrentMp => TryGetActor(out ActionActorState actor) ? actor.resources.currentMp : 0f;
        public float MaxMp => TryGetActor(out ActionActorState actor) ? actor.maxMp : 0f;
        public float ReserveMp => (float)Reserve;
        public int MaxReserveMp => (int)Math.Min(int.MaxValue, (long)_settings.maxReserveMp + (_blessing?.ReserveMpBonus ?? 0));
        public bool IsVanished => TryGetActor(out ActionActorState actor) && actor.flags.IsVanished;
        public bool IsRecovering => _focusRemaining > 0f;
        public bool CanFocus => TryGetActor(out ActionActorState actor) && CanFocusWith(actor);
        private bool CanFocusWith(in ActionActorState actor) => Reserve > 0d && _settings.mpRecoverActionRate > 0f
            && float.IsFinite(_settings.mpRecoverActionRate)
            && !actor.flags.IsVanished && actor.resources.currentMp > 0f && actor.resources.currentMp < actor.maxMp;
        private float VanishRate => _settings.baseRecoveryRate * _settings.vanishRecoveryMultiplier;
        public float ReturnSecondsRemaining => TryGetActor(out ActionActorState actor) && actor.flags.IsVanished && VanishRate > 0f
            ? (float)Math.Max(0d, (actor.maxMp - _vanishRecovery) / VanishRate) : 0f;

        public event Action OnVanish;
        public event Action OnReturn;

        public CompanionMpManager(IExecutionWorld world, int ownerHash, int initialReserveMp,
            CompanionMpSettings settings, ExpeditionCompanionReserve reserve = null, SisterProgression blessing = null)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
            _ownerHash = ownerHash;
            _settings = settings;
            _blessing = blessing;
            _initialReserveMp = Math.Max(0, initialReserveMp);
            _reserve = reserve ?? new ExpeditionCompanionReserve();
            _reserve.Remaining ??= Math.Min(_initialReserveMp, Math.Max(0, MaxReserveMp));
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
            if (spent > 0f) { StopMpRecovery(); }
            if (CurrentMp <= 0f) { EnterVanishState(); }
            return spent;
        }

        public void Tick(float deltaTime)
        {
            if (!TryGetActor(out ActionActorState actor)) { return; }
            if (!actor.flags.IsVanished && actor.resources.currentMp <= 0f) { EnterVanishState(); }
            if (!TryGetActor(out actor)) { return; }

            bool vanished = actor.flags.IsVanished;
            float budget = Math.Max(0f, (vanished ? VanishRate : _settings.baseRecoveryRate) * deltaTime);
            if (IsRecovering)
            {
                if (!CanFocusWith(actor)) { StopMpRecovery(); }
                else
                {
                    // 期限をまたぐ固定更新では、専念していた時間だけ加算する。
                    float focused = Math.Min(_focusRemaining, Math.Max(deltaTime, 0f));
                    budget += _settings.mpRecoverActionRate * focused;
                    _focusRemaining -= focused;
                }
            }
            // 総MPが尽きても、満タンまで回復できたはずの時間は短縮しない。
            if (vanished) { _vanishRecovery += budget; }
            float before = actor.resources.currentMp;
            double available = Reserve;
            double recovery = Math.Min(available, Math.Min(budget, Math.Max(0f, actor.maxMp - before)));
            actor.resources.currentMp = (float)(before + recovery);
            // 固定更新ごとの丸め誤差が予備に蓄積しないよう、共有MPの実際の増分だけを移す。
            double transferred = (double)actor.resources.currentMp - before;
            double remaining = recovery == available ? 0d : Math.Max(0d, available - transferred);
            Reserve = remaining;
            if (actor.resources.currentMp >= actor.maxMp || remaining <= 0d) { StopMpRecovery(); }
            if (vanished && remaining <= 0d)
            {
                float minimum = actor.maxMp * _settings.ResolveExhaustedReturnRatio();
                actor.resources.currentMp += Math.Min(budget - (float)recovery, Math.Max(0f, minimum - actor.resources.currentMp));
            }
            bool returned = vanished && actor.maxMp > 0 && _vanishRecovery >= actor.maxMp;
            if (returned) { actor.flags.IsVanished = false; }
            _world.CommitActor(_ownerHash, actor);
            if (returned) { OnReturn?.Invoke(); }
        }

        public void StartMpRecovery(float timeout = 0f)
        {
            if (IsRecovering || !CanFocus || !float.IsFinite(timeout) || timeout < 0f) { return; }
            _focusRemaining = SustainedActionMetadata.IsUnlimited(timeout) ? float.PositiveInfinity : timeout;
        }

        public void StopMpRecovery() => _focusRemaining = 0f;

        public void RestoreReserveMp(int amount)
        {
            if (amount > 0 && !_disposed) { Reserve = Math.Min(Reserve + amount, MaxReserveMp); }
        }

        private void EnterVanishState()
        {
            if (!TryGetActor(out ActionActorState actor)) { return; }
            actor.flags.IsVanished = true;
            _vanishRecovery = 0d;
            StopMpRecovery();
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
            StopMpRecovery();
            OnVanish = null;
            OnReturn = null;
        }
    }
}
