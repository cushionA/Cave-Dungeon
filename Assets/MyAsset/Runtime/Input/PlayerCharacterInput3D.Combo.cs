using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private ComboManager _combo;
        private AttackInfo[] _lightChain;
        private ActorRef _lightOwner;
        private long _lightInstance;
        private ActionExecutionSystem _lightExecution;
        private ActionExecutionSystem _techniqueExecution;
        private long _techniqueInstance;

        private bool TryBufferTechniqueInput(ActorRef owner, ActionSignalKind kind)
        {
            return _techniqueExecution != null && ReferenceEquals(GameManager.Actions?.Execution, _techniqueExecution)
                && !GameManager.Data.GetStatusEffects(owner.Hash).BlocksActions
                && _techniqueExecution.HandleAttackInput(_techniqueInstance, owner, kind,
                    new Vector2(_motor.Facing.x, _motor.Facing.z));
        }

        private void ResetTechniqueInput()
        {
            if (_techniqueExecution != null && ReferenceEquals(GameManager.Actions?.Execution, _techniqueExecution))
            {
                _techniqueExecution.ClearBufferedAttackInput(_techniqueInstance);
            }
            _techniqueExecution = null;
            _techniqueInstance = 0;
        }

        private void StartLightCombo(GameActionRuntime runtime, AttackInfo first, in ActionExecution execution)
        {
            AttackInfo[] chain = _combatLoadout.ResolveWeaponActions().lightCombo;
            if (chain == null || chain.Length < 2 || first != chain[0] || execution.ownerRef != _actor.Actor
                || !runtime.TryGetAttackSettings(execution.instanceId, out AttackExecutionSettings settings)) { return; }

            if (_combo == null || _combo.MaxSteps != chain.Length) { _combo = new ComboManager(chain.Length); }
            _combo.Reset();
            _combo.Advance();
            _combo.OpenInputWindow(settings.InputWindow);
            _lightOwner = execution.ownerRef;
            _lightInstance = execution.instanceId;
            _lightChain = chain;
            _lightExecution = runtime.Execution;
            _lightExecution.Changed += OnLightAction;
        }

        private void OnLightAction(ActionExecutionEvent change)
        {
            if (change.execution.ownerRef != _lightOwner || change.execution.definition.motionOnly) { return; }
            if (change.execution.instanceId == _lightInstance)
            {
                if (change.kind == ActionSignalKind.Interrupted) { ResetLightCombo(); }
                else if (change.kind == ActionSignalKind.Completed) { _lightInstance = 0; }
            }
            else if (change.kind == ActionSignalKind.Started && (change.execution.definition.resources & ActionResources.Hands) != 0)
            {
                ResetLightCombo();
            }
        }

        private bool TryBufferLightAttack(ActorRef owner)
        {
            if (_lightExecution == null || owner != _lightOwner) { return false; }
            if (_lightInstance != 0 && (!_lightExecution.TryGetInstance(_lightInstance, out ActionExecution current)
                || current.phase == AnimationPhase.Anticipation)) { return true; }
            _combo.QueueChain();
            return true;
        }

        private void ContinueLightCombo(GameActionRuntime runtime)
        {
            if (_lightExecution == null) { return; }
            if (runtime == null || !ReferenceEquals(runtime.Execution, _lightExecution)
                || _actor == null || _actor.Actor != _lightOwner || _combatLoadout == null
                || GameManager.Data.GetStatusEffects(_lightOwner.Hash).BlocksActions)
            {
                ResetLightCombo();
                return;
            }
            if (_lightInstance != 0) { return; }
            // 次段は前段の自然終了後にだけ開始する。追加入力の猶予もここから進める。
            if (!_combo.TryConsumeChain())
            {
                _combo.Tick(Time.fixedDeltaTime);
                if (!_combo.InInputWindow) { ResetLightCombo(); }
                return;
            }

            // 装備同期自体が予約を解除することがある。同期後の予約と照合する。
            AttackInfo[] current = _combatLoadout.ResolveWeaponActions().lightCombo;
            if (_lightExecution == null || !ReferenceEquals(_lightChain, current)) { ResetLightCombo(); return; }
            AttackInfo next = current[_combo.CurrentStep - 1];
            if (next == null)
            {
                ResetLightCombo();
                return;
            }
            _lightExecution.Changed -= OnLightAction;
            if (!runtime.ExecutePlayerAttack3D(_actor, next, false, out long id, ActionVariant.Aerial)
                || _lightExecution == null || !runtime.TryGetAttackSettings(id, out AttackExecutionSettings settings))
            {
                ResetLightCombo();
                return;
            }
            TrackInputAttack(runtime, id);
            if (_combo.CurrentStep == _combo.MaxSteps)
            {
                ResetLightCombo();
                return;
            }
            _lightInstance = id;
            _combo.OpenInputWindow(settings.InputWindow);
            _lightExecution.Changed += OnLightAction;
        }

        internal void ResetLightCombo()
        {
            if (_lightExecution != null) { _lightExecution.Changed -= OnLightAction; }
            _lightExecution = null;
            _lightOwner = default;
            _lightInstance = 0;
            _lightChain = null;
            _combo?.Reset();
        }
    }
}
