using System;
using System.Collections.Generic;
using R3;

namespace Game.Core
{
    /// <summary>
    /// ゲーム全体のイベントハブ。
    /// 各システムはこのクラスのObservableを購読し、Fireメソッドで発火する。
    /// R3 Subject<T>ベースでゼロアロケーション通知を実現。
    /// </summary>
    public class GameEvents : IDisposable
    {
        private readonly ActorRegistry _actors;
        private Func<ActorRef, FieldOrderIssuer> _resolveFieldOrderIssuer;
        private Func<FieldOrder, bool> _receiveFieldOrder;
        private readonly Subject<FieldOrderReceipt> _onFieldOrderReceipt = new();
        private long _lastFieldOrderId;

        public Observable<FieldOrderReceipt> OnFieldOrderReceipt => _onFieldOrderReceipt;
        public long AllocateFieldOrderId() => ++_lastFieldOrderId;
        public void FireFieldOrderReceipt(FieldOrderReceipt receipt) => _onFieldOrderReceipt.OnNext(receipt);

        public void SetFieldOrderReceiver(Func<ActorRef, FieldOrderIssuer> resolveIssuer, Func<FieldOrder, bool> receiver)
        {
            _resolveFieldOrderIssuer = resolveIssuer;
            _receiveFieldOrder = receiver;
        }

        internal ActorRef GetCurrentFieldOrderActor(int hash) =>
            _actors != null && _actors.TryGet(hash, out ActorRef actor) ? actor : default;

        public bool TryIssueFieldOrder(in FieldOrder order)
        {
            if (_receiveFieldOrder == null || _resolveFieldOrderIssuer == null || _actors == null
                || !_actors.IsCurrent(order.Source) || !FieldOrderCatalog.Allows(order.Action, order.Issuer)
                || _resolveFieldOrderIssuer(order.Source) != order.Issuer) { return false; }
            if (FieldOrderCatalog.RequiresTarget(order.Action))
            {
                if (!_actors.IsCurrent(order.Target) || order.Target == order.Source) { return false; }
            }
            else if (order.Target != default) { return false; }
            if (FieldOrderCatalog.RequiresPosition(order.Action) != order.Position.HasValue) { return false; }
            if (order.Position is UnityEngine.Vector2 point && (float.IsNaN(point.x) || float.IsInfinity(point.x)
                || float.IsNaN(point.y) || float.IsInfinity(point.y))) { return false; }
            return _receiveFieldOrder(order);
        }

        public GameEvents(ActorRegistry actors = null) { _actors = actors; }
        internal GameEvents(ActorRegistry actors, Action<ActorRef> activateProgression) : this(actors)
        {
            _activateProgression = activateProgression;
        }

        private readonly Subject<ActionExecutionEvent> _onActionExecution = new();
        private readonly Subject<ActionRequest> _onActionRequested = new();
        public Observable<ActionExecutionEvent> OnActionExecution => _onActionExecution;
        public Observable<ActionRequest> OnActionRequested => _onActionRequested;
        public void FireActionExecution(ActionExecutionEvent notification) => _onActionExecution.OnNext(notification);
        public void FireActionRequested(ActionRequest request) => _onActionRequested.OnNext(request);
        // ===== キャラクター登録・削除 =====
        private readonly Subject<int> _onCharacterRegistered = new();
        private readonly Subject<int> _onCharacterRemoved = new();
        private readonly Subject<int> _onCharacterStatsChanged = new();
        public Observable<int> OnCharacterRegistered => _onCharacterRegistered;
        public Observable<int> OnCharacterRemoved => _onCharacterRemoved;
        public Observable<int> OnCharacterStatsChanged => _onCharacterStatsChanged;

        // ===== ゲーム状態 =====
        private readonly Subject<Unit> _onGamePaused = new();
        private readonly Subject<Unit> _onGameResumed = new();
        public Observable<Unit> OnGamePaused => _onGamePaused;
        public Observable<Unit> OnGameResumed => _onGameResumed;

        // ===== シーン =====
        private readonly Subject<string> _onSceneLoadStarted = new();
        private readonly Subject<string> _onSceneLoadCompleted = new();
        public Observable<string> OnSceneLoadStarted => _onSceneLoadStarted;
        public Observable<string> OnSceneLoadCompleted => _onSceneLoadCompleted;

        // ===== 戦闘 =====
        private readonly Subject<(DamageResult result, int attackerHash, int defenderHash)> _onDamageDealt = new();
        private readonly Subject<(int deadHash, int killerHash)> _onCharacterDeath = new();
        private readonly Subject<ActorDeathEvent> _onCharacterDeathResolved = new();
        private readonly Subject<(int defenderHash, int attackerHash, GuardResult result)> _onGuardEvent = new();
        private readonly Subject<(int targetHash, StatusEffectId effectId)> _onStatusEffectApplied = new();
        private readonly Subject<(int targetHash, StatusEffectId effectId, StatusEffectChangeKind kind)> _onStatusEffectChanged = new();
        private readonly Subject<int> _onConfusionCleared = new();
        private readonly Subject<ActorRef> _onCombatFactionChanged = new();
        public Observable<(DamageResult result, int attackerHash, int defenderHash)> OnDamageDealt => _onDamageDealt;
        public Observable<(int deadHash, int killerHash)> OnCharacterDeath => _onCharacterDeath;
        public Observable<ActorDeathEvent> OnCharacterDeathResolved => _onCharacterDeathResolved;
        public Observable<(int defenderHash, int attackerHash, GuardResult result)> OnGuardEvent => _onGuardEvent;
        public Observable<(int targetHash, StatusEffectId effectId)> OnStatusEffectApplied => _onStatusEffectApplied;
        public Observable<(int targetHash, StatusEffectId effectId, StatusEffectChangeKind kind)> OnStatusEffectChanged => _onStatusEffectChanged;
        /// <summary>
        /// 混乱状態が解除された時。AI が保持しているターゲットが無効化されるため、
        /// 受け手は JudgmentLoop.ForceEvaluate() でターゲット再選択を促すべき。
        /// </summary>
        public Observable<int> OnConfusionCleared => _onConfusionCleared;
        public Observable<ActorRef> OnCombatFactionChanged => _onCombatFactionChanged;

        // ===== 成長・経済 =====
        private readonly Subject<(int characterHash, int amount)> _onExpGained = new();
        private readonly Subject<(int characterHash, int newLevel)> _onLevelUp = new();
        private readonly Subject<(int amount, int newTotal)> _onCurrencyChanged = new();
        public Observable<(int characterHash, int amount)> OnExpGained => _onExpGained;
        public Observable<(int characterHash, int newLevel)> OnLevelUp => _onLevelUp;
        public Observable<(int amount, int newTotal)> OnCurrencyChanged => _onCurrencyChanged;

        // ===== 装備・アビリティ =====
        private readonly Subject<(int ownerHash, EquipSlot slot)> _onEquipmentChanged = new();
        private readonly Subject<(int ownerHash, AbilityFlag newFlags)> _onAbilityFlagsChanged = new();
        public Observable<(int ownerHash, EquipSlot slot)> OnEquipmentChanged => _onEquipmentChanged;
        public Observable<(int ownerHash, AbilityFlag newFlags)> OnAbilityFlagsChanged => _onAbilityFlagsChanged;

        // ===== ワールド =====
        private readonly Subject<(string fromAreaId, string toAreaId)> _onAreaTransition = new();
        private readonly Subject<string> _onSavePointUsed = new();
        private readonly Subject<(int characterHash, string itemId, int count)> _onItemAcquired = new();
        public Observable<(string fromAreaId, string toAreaId)> OnAreaTransition => _onAreaTransition;
        public Observable<string> OnSavePointUsed => _onSavePointUsed;
        public Observable<(int characterHash, string itemId, int count)> OnItemAcquired => _onItemAcquired;

        // ===== カメラ・演出フィードバック =====
        private readonly Subject<CameraShakeParams> _onCameraShakeRequested = new();
        /// <summary>
        /// カメラシェイク要求。被弾・爆発・着地強調などで発火。
        /// Runtime 側の <c>CameraShakeController</c> が購読し、Main Camera の
        /// localPosition に Perlin ノイズベースの揺れを加算する。
        /// </summary>
        public Observable<CameraShakeParams> OnCameraShakeRequested => _onCameraShakeRequested;

        // ===== Section 2: 敵・仲間・連携 =====
        private readonly Subject<(int enemyHash, int killerHash)> _onEnemyDefeated = new();
        private readonly Subject<Unit> _onCustomRulesChanged = new();
        private readonly Subject<int> _onCoopActivated = new();
        private readonly Subject<string> _onGateOpened = new();
        private readonly Subject<int> _onCooldownReady = new();
        private readonly Subject<Unit> _onFreeCoopActivated = new();
        private readonly Subject<Unit> _onRest = new();
        private readonly Subject<int> _onCompanionVanish = new();
        private readonly Subject<int> _onCompanionReturn = new();
        public Observable<(int enemyHash, int killerHash)> OnEnemyDefeated => _onEnemyDefeated;
        public Observable<Unit> OnCustomRulesChanged => _onCustomRulesChanged;
        public Observable<int> OnCoopActivated => _onCoopActivated;
        public Observable<string> OnGateOpened => _onGateOpened;
        public Observable<int> OnCooldownReady => _onCooldownReady;
        public Observable<Unit> OnFreeCoopActivated => _onFreeCoopActivated;
        public Observable<Unit> OnRest => _onRest;
        public Observable<int> OnCompanionVanish => _onCompanionVanish;
        public Observable<int> OnCompanionReturn => _onCompanionReturn;

        // ===== C# Standard Events (Integration層専用) =====
        // 使い分けルール:
        //   - Game.Core asmdef 内: R3 Observable を使用（OnDamageDealt, OnCharacterDeath等）
        //   - Integration層 (LoveHateBridge, MasterAudioBridge等): C# event を使用
        //     理由: Integration層はGame.Coreのasmdefに含まれず、R3依存を避けるため
        // 新規購読時は上記ルールに従うこと。
        // 登録変更時だけ一覧を作る。毎打撃の割当を避け、同期中の登録変更と例外を購読ごとに分離する。
        private Action<DamageResult, int, int> _damageListeners;
        private Delegate[] _damageSnapshot = Array.Empty<Delegate>();
        public event Action<DamageResult, int, int> OnDamageDealtEvent
        {
            add { _damageListeners += value; RefreshDamageListeners(); }
            remove { _damageListeners -= value; RefreshDamageListeners(); }
        }
        private void RefreshDamageListeners() =>
            _damageSnapshot = _damageListeners?.GetInvocationList() ?? Array.Empty<Delegate>();

        public event Action<int, int> OnCharacterDeathEvent;
        public event Action<ActorDeathEvent> OnCharacterDeathResolvedEvent;

        // 死亡の裁定は表示用の購読順から独立させる。解除済みの世代に権限はない。
        private readonly Dictionary<ActorRef, Func<ActorDeathEvent, Action>> _progression = new();
        private Action<ActorRef> _activateProgression;
        private ActorRef _progressionOwner;
        public ActorRef ProgressionOwner => _actors?.IsCurrent(_progressionOwner) == true ? _progressionOwner : default;

        public void BindProgression(ActorRef owner, Func<ActorDeathEvent, Action> resolve)
        {
            if (_actors?.IsCurrent(owner) != true || resolve == null) { return; }
            _progression[owner] = resolve;
            if (owner.Generation <= ProgressionOwner.Generation) { return; }
            _progressionOwner = owner;
            _activateProgression?.Invoke(owner);
        }

        public void UnbindProgression(ActorRef owner)
        {
            if (!_progression.Remove(owner) || _progressionOwner != owner) { return; }
            _progressionOwner = default;
            // 再接続した順ではなく、登録世代が最も新しい有効な騎士に戻す。
            foreach (ActorRef candidate in _progression.Keys)
            {
                if (_actors.IsCurrent(candidate) && candidate.Generation > _progressionOwner.Generation)
                {
                    _progressionOwner = candidate;
                }
            }
            if (_progressionOwner.IsValid) { _activateProgression?.Invoke(_progressionOwner); }
        }

        public readonly struct ResolvedDeath
        {
            internal readonly ActorDeathEvent Death;
            internal readonly Action NotifyRewards;
            internal ResolvedDeath(ActorDeathEvent death, Action notifyRewards)
            {
                Death = death;
                NotifyRewards = notifyRewards;
            }
        }

        public ResolvedDeath ResolveDefeat(ActorRef dead, ActorRef killer)
        {
            ActorDeathEvent death = new ActorDeathEvent(dead, killer);
            Action notifyRewards = ProgressionOwner.IsValid && _actors.IsCurrent(dead)
                ? _progression[_progressionOwner](death) : null;
            return new ResolvedDeath(death, notifyRewards);
        }

        // ===== Fire methods =====

        public void FireCharacterRegistered(int hash) => _onCharacterRegistered.OnNext(hash);
        public void FireCharacterRemoved(int hash) => _onCharacterRemoved.OnNext(hash);
        public void FireCharacterStatsChanged(int hash) => _onCharacterStatsChanged.OnNext(hash);
        public void FireGamePaused() => _onGamePaused.OnNext(Unit.Default);
        public void FireGameResumed() => _onGameResumed.OnNext(Unit.Default);
        public void FireSceneLoadStarted(string sceneName) => _onSceneLoadStarted.OnNext(sceneName);
        public void FireSceneLoadCompleted(string sceneName) => _onSceneLoadCompleted.OnNext(sceneName);

        public void FireDamageDealt(DamageResult result, int attackerHash, int defenderHash)
        {
            if (result.attackerRef.IsValid) { attackerHash = LiveHash(result.attackerRef); }
            else if (_actors != null)
            {
                _actors.TryGet(attackerHash, out result.attackerRef);
                attackerHash = LiveHash(result.attackerRef);
            }
            if (result.defenderRef.IsValid) { defenderHash = LiveHash(result.defenderRef); }
            else if (_actors != null)
            {
                _actors.TryGet(defenderHash, out result.defenderRef);
                defenderHash = LiveHash(result.defenderRef);
            }
            _onDamageDealt.OnNext((result, attackerHash, defenderHash));
            foreach (Action<DamageResult, int, int> listener in _damageSnapshot)
            {
                if (result.attackerRef.IsValid) { attackerHash = LiveHash(result.attackerRef); }
                if (result.defenderRef.IsValid) { defenderHash = LiveHash(result.defenderRef); }
                try { listener(result, attackerHash, defenderHash); }
                catch (Exception error) { UnityEngine.Debug.LogException(error); }
            }
        }
        public void FireCharacterDeath(int deadHash, int killerHash)
        {
            ActorRef dead = default;
            ActorRef killer = default;
            if (_actors != null)
            {
                _actors.TryGet(deadHash, out dead);
                _actors.TryGet(killerHash, out killer);
                deadHash = LiveHash(dead);
                killerHash = LiveHash(killer);
            }
            PublishDeath(ResolveDefeat(dead, killer), deadHash, killerHash);
        }

        public void FireCharacterDeath(ActorRef dead, ActorRef killer) => FireResolvedDeath(ResolveDefeat(dead, killer));

        // 被弾中のロードや登録変更で、確定済みの撃破を後任に渡さない。
        public void FireResolvedDeath(ResolvedDeath death) => PublishDeath(death, 0, 0);

        private void PublishDeath(ResolvedDeath resolved, int deadHash, int killerHash)
        {
            ActorDeathEvent notification = resolved.Death;
            ActorRef dead = notification.Dead;
            ActorRef killer = notification.Killer;
            _onCharacterDeathResolved.OnNext(notification);
            if (OnCharacterDeathResolvedEvent != null)
            {
                foreach (Action<ActorDeathEvent> listener in OnCharacterDeathResolvedEvent.GetInvocationList())
                {
                    try { listener(notification); }
                    catch (Exception error) { UnityEngine.Debug.LogException(error); }
                }
            }
            _onCharacterDeath.OnNext((dead.IsValid ? LiveHash(dead) : deadHash, killer.IsValid ? LiveHash(killer) : killerHash));
            if (OnCharacterDeathEvent != null)
            {
                foreach (Action<int, int> listener in OnCharacterDeathEvent.GetInvocationList())
                {
                    try { listener(dead.IsValid ? LiveHash(dead) : deadHash, killer.IsValid ? LiveHash(killer) : killerHash); }
                    catch (Exception error) { UnityEngine.Debug.LogException(error); }
                }
            }
            resolved.NotifyRewards?.Invoke();
        }

        private int LiveHash(ActorRef actor) => _actors != null && _actors.IsCurrent(actor) ? actor.Hash : 0;
        public void FireGuardEvent(int defenderHash, int attackerHash, GuardResult result)
            => _onGuardEvent.OnNext((defenderHash, attackerHash, result));
        public void FireStatusEffectApplied(int targetHash, StatusEffectId effectId)
            => _onStatusEffectApplied.OnNext((targetHash, effectId));
        public void FireStatusEffectChanged(int targetHash, StatusEffectId effectId, StatusEffectChangeKind kind)
            => _onStatusEffectChanged.OnNext((targetHash, effectId, kind));
        public void FireConfusionCleared(int targetHash)
            => _onConfusionCleared.OnNext(targetHash);
        internal void FireCombatFactionChanged(ActorRef actor) => _onCombatFactionChanged.OnNext(actor);

        public void FireExpGained(int characterHash, int amount) => _onExpGained.OnNext((characterHash, amount));
        public void FireLevelUp(int characterHash, int newLevel) => _onLevelUp.OnNext((characterHash, newLevel));
        public void FireCurrencyChanged(int amount, int newTotal) => _onCurrencyChanged.OnNext((amount, newTotal));

        public void FireEquipmentChanged(int ownerHash, EquipSlot slot) => _onEquipmentChanged.OnNext((ownerHash, slot));
        public void FireAbilityFlagsChanged(int ownerHash, AbilityFlag newFlags)
            => _onAbilityFlagsChanged.OnNext((ownerHash, newFlags));

        public void FireAreaTransition(string fromAreaId, string toAreaId) => _onAreaTransition.OnNext((fromAreaId, toAreaId));
        public void FireSavePointUsed(string savePointId) => _onSavePointUsed.OnNext(savePointId);
        public void FireItemAcquired(int characterHash, string itemId, int count)
            => _onItemAcquired.OnNext((characterHash, itemId, count));

        public void FireCameraShakeRequested(CameraShakeParams shakeParams)
            => _onCameraShakeRequested.OnNext(shakeParams);

        public void FireEnemyDefeated(int enemyHash, int killerHash) => _onEnemyDefeated.OnNext((enemyHash, killerHash));
        public void FireCustomRulesChanged() => _onCustomRulesChanged.OnNext(Unit.Default);
        public void FireCoopActivated(int companionHash) => _onCoopActivated.OnNext(companionHash);
        public void FireGateOpened(string gateId) => _onGateOpened.OnNext(gateId);
        public void FireCooldownReady(int actionId) => _onCooldownReady.OnNext(actionId);
        public void FireFreeCoopActivated() => _onFreeCoopActivated.OnNext(Unit.Default);
        public void FireRest() => _onRest.OnNext(Unit.Default);
        public void FireCompanionVanish(int companionHash) => _onCompanionVanish.OnNext(companionHash);
        public void FireCompanionReturn(int companionHash) => _onCompanionReturn.OnNext(companionHash);

        public void Dispose()
        {
            SetFieldOrderReceiver(null, null);
            _progression.Clear();
            _progressionOwner = default;
            _activateProgression = null;
            _damageListeners = null;
            _damageSnapshot = Array.Empty<Delegate>();
            OnCharacterDeathEvent = null;
            OnCharacterDeathResolvedEvent = null;
            _onFieldOrderReceipt.Dispose();
            _onActionExecution.Dispose();
            _onActionRequested.Dispose();
            _onCharacterRegistered.Dispose();
            _onCharacterRemoved.Dispose();
            _onCharacterStatsChanged.Dispose();
            _onGamePaused.Dispose();
            _onGameResumed.Dispose();
            _onSceneLoadStarted.Dispose();
            _onSceneLoadCompleted.Dispose();
            _onDamageDealt.Dispose();
            _onCharacterDeath.Dispose();
            _onCharacterDeathResolved.Dispose();
            _onGuardEvent.Dispose();
            _onStatusEffectApplied.Dispose();
            _onStatusEffectChanged.Dispose();
            _onConfusionCleared.Dispose();
            _onCombatFactionChanged.Dispose();
            _onExpGained.Dispose();
            _onLevelUp.Dispose();
            _onCurrencyChanged.Dispose();
            _onEquipmentChanged.Dispose();
            _onAbilityFlagsChanged.Dispose();
            _onAreaTransition.Dispose();
            _onSavePointUsed.Dispose();
            _onItemAcquired.Dispose();
            _onEnemyDefeated.Dispose();
            _onCustomRulesChanged.Dispose();
            _onCoopActivated.Dispose();
            _onGateOpened.Dispose();
            _onCooldownReady.Dispose();
            _onFreeCoopActivated.Dispose();
            _onRest.Dispose();
            _onCompanionVanish.Dispose();
            _onCompanionReturn.Dispose();
            _onCameraShakeRequested.Dispose();
        }
    }
}
