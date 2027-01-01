using System.Collections.Generic;
using Game.Core;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace Game.Runtime
{
    internal enum CombatRole3D : byte { Standard, Retaliate, Suppress, Finish, Custom }

    /// <summary>召喚種や敵の作戦を設定し、遭遇の固定更新から身体を動かす。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterActor3D))]
    public sealed class EncounterCombatant3D : MonoBehaviour
    {
        private const ushort k_DefaultGuardMode = 1;
        private const int k_FirstOrderGuardMode = k_DefaultGuardMode + 1;

        internal sealed class GuardMode
        {
            internal readonly ushort Id;
            internal readonly AIObservedActionPolicy Policy;

            internal GuardMode(ushort id, in AIMode mode)
            {
                Id = id;
                Policy = new AIObservedActionPolicy(mode);
            }
        }

        [SerializeField, Tooltip("自律時の標的選択。未設定なら遭遇の標準判断を使う。")]
        private EnemyTactics3D tactics;
        internal EnemyTactics3D CustomTactics => combatRole == CombatRole3D.Custom ? tactics : default;
        [SerializeField] private CombatRole3D combatRole;

        private static readonly AIMode s_Retaliate = Priority(TargetSortKey.LastAttacker, true);
        private static readonly AIMode s_Suppress = Priority(TargetSortKey.DamageScore, true);
        private static readonly AIMode s_Finish = Priority(TargetSortKey.HpRatio, false);

        private static AIMode Priority(TargetSortKey key, bool descending) => new AIMode
        {
            judgeInterval = new Vector2(0.25f, 0.45f),
            targetRules = new[] { new AIRule { probability = 100 } },
            targetSelects = new[] { new AITargetSelect { sortKey = key, isDescending = descending } },
        };

        internal AIMode Tactics => combatRole switch
        {
            CombatRole3D.Retaliate => s_Retaliate,
            CombatRole3D.Suppress => s_Suppress,
            CombatRole3D.Finish => s_Finish,
            _ => default,
        };
        [SerializeField] private AttackInfo attack;
        [SerializeField, Min(0.1f)] private float attackRange = 1.8f;
        [SerializeField, Tooltip("複数ロックの発射時に、同じ身体に先に当たると予測した副弾を控える。")]
        private bool avoidOverlappingShots;
        internal bool AvoidOverlappingShots => avoidOverlappingShots;
        [SerializeField] private bool prefersFrontStation;
        [SerializeField] private int assignmentPriority;
        [SerializeField, Tooltip("同じ陣営の分隊指揮官。未指定なら陣営の指揮官に従う。自身を指定すると、単独でも分隊指揮官になる。")]
        private CharacterActor3D squadCommander;
        [SerializeField] private Transform home;
        [SerializeField] private bool canUseJumpLinks;
        [SerializeField, Tooltip("同じ遭遇で守る味方。見失った敵を探した後、この味方へ戻る。")]
        private CharacterActor3D escortTarget;
        [SerializeField, Min(0f)] private float searchSeconds = 3f;
        [SerializeField, Min(0f), Tooltip("盾が味方を向く間に側面へ回る秒数。0なら回り込まない。")]
        private float flankSeconds;
        [SerializeField, Min(0f), Tooltip("接近する脅威に反応してガードする時間。0なら反応ガードを無効にする。")]
        private float projectileGuardDuration;
        [SerializeField, Tooltip("自己の観測値に基づく飛翔体ガードのルール。行動が未設定なら上の反応時間を使う。")]
        private AIMode projectileGuardPolicy;
        [SerializeField, Tooltip("指揮官のモード同期で使用できる飛翔体ガードのルール。各モードに固有のIDを指定する。")]
        private AIMode[] projectileGuardOrderModes;
        [SerializeField, Tooltip("自分を狙っている既知の敵の近接予備動作にも反応する。")]
        private bool guardVisibleMeleeWindup;

        private CharacterActor3D _actor;
        private GameActionRuntime _reactiveGuardActions;
        private long _reactiveGuard;
        private AIObservedActionPolicy _guardPolicy;
        private AIRuleChance _guardRuleChance;
        private ActorRef _guardRuleChanceOwner;
        private AIObservationContext _guardObservation;
        private EncounterCombat3D _guardModeEncounter;
        private ActorRef _guardModeOwner;
        private ModeArbiter _guardArbiter;
        private Dictionary<string, ushort> _guardModeIds;
        private GuardMode _orderedGuardMode;

        internal CharacterActor3D Actor => _actor != null ? _actor : _actor = GetComponent<CharacterActor3D>();
        private TacticalAttack3D PhaseAttack => GameManager.AI?.AttackOf(Actor.Actor) ?? default;
        internal AttackInfo Attack => PhaseAttack.attack is { } selected ? selected : attack;
        internal float AttackRange => PhaseAttack is { attack: not null } selected ? selected.range : attackRange;
        internal bool PrefersFrontStation => prefersFrontStation;
        internal int AssignmentPriority => assignmentPriority;
        internal CharacterActor3D SquadCommander => squadCommander;
        internal Transform Home => home;
        internal bool CanUseJumpLinks => canUseJumpLinks;
        internal CharacterActor3D EscortTarget => escortTarget;
        internal float SearchSeconds => float.IsFinite(searchSeconds) ? Mathf.Max(0f, searchSeconds) : 0f;
        internal float FlankSeconds => float.IsFinite(flankSeconds) ? flankSeconds : 0f;
        internal EncounterCombat3D.BlockedShot ProjectileBlocked { get; set; }

        internal bool ObservesMeleeWindup => guardVisibleMeleeWindup
            && projectileGuardDuration > 0f && float.IsFinite(projectileGuardDuration);

        internal bool TryResolveGuardMode(string modeId, out GuardMode mode)
        {
            mode = null;
            if (projectileGuardOrderModes == null || string.IsNullOrWhiteSpace(modeId)) { return false; }
            AIMode? match = null;
            foreach (AIMode candidate in projectileGuardOrderModes)
            {
                if (!string.Equals(candidate.modeId, modeId, System.StringComparison.Ordinal)) { continue; }
                if (match.HasValue) { return false; }
                match = candidate;
            }
            if (!match.HasValue) { return false; }

            _guardModeIds ??= new Dictionary<string, ushort>(System.StringComparer.Ordinal);
            if (!_guardModeIds.TryGetValue(modeId, out ushort runtimeId))
            {
                if (_guardModeIds.Count > ushort.MaxValue - k_FirstOrderGuardMode) { return false; }
                runtimeId = (ushort)(k_FirstOrderGuardMode + _guardModeIds.Count);
                _guardModeIds.Add(modeId, runtimeId);
            }
            mode = new GuardMode(runtimeId, match.Value);
            return true;
        }

        internal bool HasGuardMode(EncounterCombat3D encounter) => _guardModeEncounter == encounter;

        internal bool UpdateGuardMode(EncounterCombat3D encounter, ActorRef owner, GuardMode orderedMode, long observationTick,
            GameActionRuntime actions, bool jumping, bool hasTacticalOrder)
        {
            if (!GameManager.Actors.IsCurrent(owner)) { return false; }
            int tick = (int)System.Math.Min(observationTick, int.MaxValue);
            if (_guardModeEncounter != encounter || _guardModeOwner != owner)
            {
                if (orderedMode == null)
                {
                    ResetGuardMode(encounter);
                    return false;
                }
                _guardModeEncounter = encounter;
                _guardModeOwner = owner;
                _guardArbiter ??= new ModeArbiter();
                _guardArbiter.Reset(k_DefaultGuardMode, tick);
                _orderedGuardMode = null;
            }

            ushort requestedMode = orderedMode?.Id ?? k_DefaultGuardMode;
            _guardArbiter.Submit(new ModeProposal(requestedMode, ModeProposalSource.Order), tick);
            bool canChange = (orderedMode == null || !hasTacticalOrder)
                && (ReferenceEquals(_orderedGuardMode, orderedMode)
                    || !jumping && Actor.Body.enabled && !GameManager.Data.GetStatusEffects(owner.Hash).BlocksActions
                    && !HasActiveReactiveGuard(actions, owner)
                    && (!actions.Execution.GetPrimary(owner.Hash, out ActionExecution primary) || primary.ownerRef != owner || primary.canCancel));
            _guardArbiter.Resolve(tick, canChange, 0, waitForBoundaryWhenUnchanged: true);

            if (!canChange || _guardArbiter.State.CurrentModeId != requestedMode) { return false; }
            _orderedGuardMode = orderedMode;
            if (orderedMode == null) { ResetGuardMode(encounter); }
            return true;
        }

        internal void ResetGuardMode(EncounterCombat3D encounter)
        {
            if (_guardModeEncounter != encounter) { return; }
            _guardModeEncounter = null;
            _guardModeOwner = default;
            _orderedGuardMode = null;
        }

        private bool HasActiveReactiveGuard(GameActionRuntime actions, ActorRef owner)
            => ReferenceEquals(_reactiveGuardActions, actions) && _reactiveGuard != 0
                && actions.Execution.TryGetInstance(_reactiveGuard, out ActionExecution held) && held.ownerRef == owner;

        internal bool HoldReactiveGuard(EncounterCombat3D encounter, GameActionRuntime actions,
            IReadOnlyList<(ActorRef target, AIObservedAttackWindup3D windup)> targetedMeleeWindups,
            long observationTick, bool hasOrder)
        {
            ActorRef owner = Actor.Actor;
            AIObservedActionPolicy orderedPolicy = !hasOrder && HasGuardMode(encounter) && _guardModeOwner == owner
                ? _orderedGuardMode?.Policy : null;
            bool hasPolicy = orderedPolicy != null || projectileGuardPolicy.actions is { Length: > 0 };
            if (_reactiveGuard == 0 && !hasPolicy && !(projectileGuardDuration > 0f)) { return false; }
            if (HasActiveReactiveGuard(actions, owner)) { return true; }

            _reactiveGuardActions = null;
            _reactiveGuard = 0;
            if (!owner.IsValid || GameManager.Data.GetDefenseState(owner.Hash).isGuarding
                || actions.IsPrimaryExecuting(owner.Hash))
            {
                return false;
            }

            float duration = projectileGuardDuration;
            bool projectileAllowed = !hasPolicy || (!hasOrder && TrySelectGuardDuration(owner, observationTick, orderedPolicy, out duration));
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            bool incoming = projectileAllowed && duration > 0f && projectiles != null
                && projectiles.HasIncomingGuardableShot(Actor, duration);
            if (!incoming && ObservesMeleeWindup && HasCurrentMeleeWindup(actions, owner, targetedMeleeWindups))
            {
                incoming = true;
                duration = projectileGuardDuration;
            }
            if (!incoming || !actions.TrySetGuarding(owner.Hash, true, out long guard, duration) || guard == 0)
            {
                return false;
            }

            _reactiveGuardActions = actions;
            _reactiveGuard = guard;
            return true;
        }

        private bool TrySelectGuardDuration(ActorRef owner, long observationTick, AIObservedActionPolicy orderedPolicy, out float duration)
        {
            duration = 0f;
            if (GameManager.Spatial == null || !GameManager.Spatial.TryGetSampled(owner, out ActorPose3D pose, out _, out _))
            {
                return false;
            }

            AIObservedActionPolicy policy = orderedPolicy ?? (_guardPolicy ??= new AIObservedActionPolicy(projectileGuardPolicy));
            _guardObservation ??= new AIObservationContext();
            _guardObservation.BeginSnapshot(observationTick, Time.fixedTime);
            SoACharaDataDic data = GameManager.Data;
            _guardObservation.AddActor(AIActorObservation.CaptureFromSummary(owner, pose, data.GetResources(owner.Hash),
                data.GetVitalLimits(owner.Hash), data.GetActorCombatSummary(owner.Hash), data.GetFlags(owner.Hash)));
            if (_guardRuleChanceOwner != owner)
            {
                _guardRuleChance = AIRuleChance.ForOwner(owner.Hash);
                _guardRuleChanceOwner = owner;
            }
            if (!policy.TryChoose(_guardObservation, owner, out ActionSlot slot, _guardRuleChance)) { return false; }

            ActionCommand command = ActionCommand.FromLegacySlot(slot);
            if (command.kind != ActionCommandKind.Guard) { return false; }
            duration = command.sustained.duration;
            return true;
        }

        private bool HasCurrentMeleeWindup(GameActionRuntime actions, ActorRef owner,
            IReadOnlyList<(ActorRef target, AIObservedAttackWindup3D windup)> targetedMeleeWindups)
        {
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (!spatial.TryGetSampled(owner, out ActorPose3D pose, out ActorMotion3D motion, out ActorBody3D receiver)
                || !spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene world)) { return false; }
            GuardStats guard = GameManager.Data.GetCombatValues(owner.Hash).guardStats;
            CharacterBelong faction = GameManager.Data.GetFlags(owner.Hash).Belong;
            Vector3 facing = pose.HorizontalForward;
            foreach (var (target, windup) in targetedMeleeWindups)
            {
                if (target != owner || !actions.Execution.TryGetInstance(windup.ExecutionId, out ActionExecution action)
                    || action.ownerRef != windup.Source || action.targetRef != owner || action.phase != AnimationPhase.Anticipation
                    || !GameManager.TryGetTargetSpatial(windup.Source, out _, out ActorMotion3D sourceMotion, out ActorBody3D source)
                    || !spatial.Scenes.TryGetScene(sourceMotion.sceneSlot, out _, out PhysicsScene sourceWorld) || sourceWorld != world
                    || AttackTargetRules.GetRelation(faction, GameManager.Data.GetFlags(windup.Source.Hash).Belong, false)
                        != AttackTargetRelation.Hostile)
                {
                    continue;
                }

                Vector3 offset = source.center - receiver.center;
                if (GuardJudgmentLogic.CanGuardFrom3D(guard, facing, offset))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
