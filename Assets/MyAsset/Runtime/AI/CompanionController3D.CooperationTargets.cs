using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using CooperationEffect = Game.Runtime.PlayerCombatLoadout3D.CooperationEffect;
using CooperationEffectKind = Game.Runtime.PlayerCombatLoadout3D.CooperationEffectKind;
using CooperationPress = Game.Runtime.PlayerCharacterInput3D.CooperationPress;

namespace Game.Runtime
{
    public sealed partial class CompanionController3D
    {
        [SerializeField, Min(0f)] private float cooperationComboInputWindow = 0.8f;
        private readonly List<int> _cooperationCandidates = new();
        private ulong _comboRevision;
        private int _nextComboStep;
        private float _comboUntil;

        private CharacterActor3D SelectCooperationTarget(CharacterActor3D requester, in CooperationEffect effect,
            in CooperationPress press, PlayerCombatLoadoutSelection settings, int count, int index)
        {
            bool warp = effect.Kind == CooperationEffectKind.Warp;
            if (count == 0)
            {
                if (!warp) { return requester; }
                return effect.WarpDestination == CooperationWarpDestination.BesideSister ? _actor
                    : press.TryGetLockedEnemy(out var enemy) ? enemy : null;
            }
            CooperationTargetStep step = settings.GetCooperationStep(index);
            var primary = ResolveCooperationTarget(step.primary, requester, warp, press);
            if (primary != null) { return primary; }
            var backup = ResolveCooperationTarget(step.backup, requester, warp, press);
            return backup != null ? backup : _actor;
        }

        private bool IsCurrentCooperationTarget(CharacterActor3D requester, CharacterActor3D selected, ActorRef expected,
            in CooperationEffect effect, in CooperationPress press, PlayerCombatLoadoutSelection settings,
            ulong revision, int count, int index)
            => selected != null && selected.IsAlive && selected.Actor == expected && settings == GameManager.CombatLoadout
                && (settings?.CooperationSettingsRevision ?? 0) == revision
                && SelectCooperationTarget(requester, effect, press, settings, count, index) == selected;

        private CharacterActor3D ResolveCooperationTarget(CooperationTarget choice, CharacterActor3D requester,
            bool warp, in CooperationPress press)
        {
            if (choice == CooperationTarget.Sister) { return _actor; }
            if (!warp) { return choice == CooperationTarget.Knight ? requester : null; }
            if (choice == CooperationTarget.LockedEnemy) { return press.TryGetLockedEnemy(out var enemy) ? enemy : null; }
            if (choice is not (CooperationTarget.NearestEnemy or CooperationTarget.LowestHealthEnemy)) { return null; }

            var data = GameManager.Data;
            data.GetAllHashes(_cooperationCandidates);
            var world = _actor.gameObject.scene.GetPhysicsScene();
            var belong = data.GetFlags(_owner.Hash).Belong;
            float bestScore = float.PositiveInfinity;
            CharacterActor3D best = null;
            foreach (int hash in _cooperationCandidates)
            {
                if (!GameManager.Actors.TryGet(hash, out var candidate)
                    || !AttackTargetRules.CanAffect(_owner, belong, candidate, data.GetFlags(hash).Belong, AttackTargetRelation.Hostile)
                    || !MultiLockTargeting3D.TryGetActor(candidate, out var actor) || !actor.IsAlive || !actor.Body.enabled
                    || data.GetFlags(hash).IsVanished || actor.gameObject.scene.GetPhysicsScene() != world
                    || !CompanionTactics3D.CanSee(_actor, actor, sightRange, obstructionLayers)) { continue; }
                var vitals = data.GetVitals(hash);
                float score = choice == CooperationTarget.NearestEnemy ? (_actor.transform.position - actor.transform.position).sqrMagnitude
                    : (float)vitals.currentHp / Mathf.Max(1, vitals.maxHp);
                if (score < bestScore || (score == bestScore && best != null && hash < best.Actor.Hash))
                {
                    best = actor;
                    bestScore = score;
                }
            }
            return best;
        }
    }
}
