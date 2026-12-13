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
        private readonly List<(ActorRef actor, Vector3 center, float score)> _rankedWarpEnemies = new();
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

            CharacterSpatialTable spatial = GameManager.Spatial;
            if (!spatial.TryGetSampled(_owner, out ActorPose3D ownerPose, out ActorMotion3D ownerMotion, out ActorBody3D ownerBody)
                || !spatial.Scenes.TryGetScene(ownerMotion.sceneSlot, out _, out PhysicsScene world)) { return null; }

            SoACharaDataDic data = GameManager.Data;
            _cooperationCandidates.Clear();
            data.GetAllHashes(_cooperationCandidates);
            CharacterBelong belong = data.GetFlags(_owner.Hash).Belong;
            float range = PerceptionLogic.ResolveSightDistance(CompanionTactics3D.PerceptionOf(_actor), sightRange);
            float rangeSquared = range * range;
            _rankedWarpEnemies.Clear();
            foreach (int hash in _cooperationCandidates)
            {
                if (!GameManager.Actors.TryGet(hash, out ActorRef candidate)
                    || !AttackTargetRules.CanAffect(_owner, belong, candidate, data.GetFlags(hash).Belong, AttackTargetRelation.Hostile)
                    || !GameManager.TryGetTargetSpatial(candidate, out ActorPose3D pose, out ActorMotion3D motion, out ActorBody3D body)
                    || !spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene targetWorld) || targetWorld != world
                    || !((body.center - ownerBody.center).sqrMagnitude <= rangeSquared)) { continue; }
                float score;
                if (choice == CooperationTarget.NearestEnemy)
                {
                    score = (ownerPose.feet - pose.feet).sqrMagnitude;
                }
                else
                {
                    score = (float)data.GetResources(hash).currentHp / Mathf.Max(1, data.GetVitalLimits(hash).maxHp);
                }
                if (float.IsFinite(score)) { _rankedWarpEnemies.Add((candidate, body.center, score)); }
            }

            _rankedWarpEnemies.Sort(CompareWarpEnemies);
            foreach ((ActorRef actor, Vector3 center, float _) in _rankedWarpEnemies)
            {
                if (CompanionTactics3D.CanSee(world, ownerBody.center, center, actor, range, obstructionLayers)
                    && MultiLockTargeting3D.TryGetActor(actor, out CharacterActor3D chosen)) { return chosen; }
            }
            return null;
        }

        private static int CompareWarpEnemies((ActorRef actor, Vector3 center, float score) left,
            (ActorRef actor, Vector3 center, float score) right)
        {
            int score = left.score.CompareTo(right.score);
            return score != 0 ? score : left.actor.Hash.CompareTo(right.actor.Hash);
        }
    }
}
