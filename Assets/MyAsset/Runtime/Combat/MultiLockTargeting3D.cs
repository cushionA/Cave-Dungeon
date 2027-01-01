using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>3Dの入力と発射で現行世代・陣営・距離を検査し、手動ロックと近接命中には射線も要求する。</summary>
    internal sealed class MultiLockTargeting3D
    {
        private readonly List<int> _hashes = new List<int>(32);
        private readonly List<(ActorRef actor, float distance)> _candidates = new List<(ActorRef, float)>(16);

        internal static float GetRange(AttackInfo definition)
        {
            if (definition == null || !SupportsLock(definition.attack3D.shape)
                || !float.IsFinite(definition.multiLockRange) || definition.multiLockRange <= 0f
                || (definition.targetPolicy.Resolve(definition.magicType) & AttackTargetRelation.Hostile) == 0)
            {
                return 0f;
            }

            ProjectileInfo projectile = definition.projectileInfo;
            if (definition.attack3D.shape == AttackShape3D.Projectile
                && ((projectile.trajectory != BulletMoveType.Straight && projectile.trajectory != BulletMoveType.Homing)
                    || projectile.groundImpactRange != 0f || !(projectile.speed > 0f)))
            {
                return 0f;
            }
            return definition.multiLockRange;
        }

        internal static bool SupportsLock(AttackShape3D shape) =>
            shape == AttackShape3D.Projectile || shape == AttackShape3D.Melee;

        internal bool TryGetCandidate(CharacterActor3D owner, ActorRef target, AttackInfo definition, out Vector3 position)
        {
            position = default;
            float range = GetRange(definition);
            return range > 0f && TryGetCandidate(owner, target, definition.attack3D,
                definition.targetPolicy.Resolve(definition.magicType) & AttackTargetRelation.Hostile, range, requireSight: true, out position);
        }

        internal bool TryGetCandidate(CharacterActor3D owner, ActorRef target, in AttackProfile3D shape,
            AttackTargetRelation relations, float range, bool requireSight, out Vector3 position)
        {
            position = default;
            if (owner == null || !owner.IsAlive) { return false; }
            return TryGetCandidate(owner.Actor, GameManager.Data.GetFlags(owner.ObjectHash).Belong,
                owner.gameObject.scene.GetPhysicsScene(), Origin(owner, shape), target,
                shape, relations, range, requireSight, out position);
        }

        internal static bool TryGetCandidate(ActorRef owner, CharacterBelong faction, PhysicsScene world, Vector3 origin,
            ActorRef target, in AttackProfile3D shape, AttackTargetRelation relations, float range, bool requireSight,
            out Vector3 position)
        {
            position = default;
            if (target == owner || !GameManager.TryGetTargetSpatial(target, out _, out ActorMotion3D motion, out ActorBody3D body)
                || ((1 << motion.BodyLayer) & shape.targetLayers.value) == 0
                || !GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene targetWorld)
                || targetWorld != world
                || !AttackTargetRules.CanAffect(owner, faction, target, GameManager.Data.GetFlags(target.Hash).Belong, relations))
            {
                return false;
            }

            position = body.center;
            Vector3 offset = position - origin;
            float distance = offset.magnitude;
            return distance <= range && (!requireSight || distance <= 0f || !world.Raycast(origin,
                offset / distance, distance, shape.obstructionLayers, QueryTriggerInteraction.Ignore));
        }

        internal static bool CanLockPrimaryForAI(CharacterActor3D owner, ActorRef primary, AttackInfo attack)
        {
            float range = GetRange(attack);
            return range <= 0f || TryGetCandidate(owner.Actor, GameManager.Data.GetFlags(owner.ObjectHash).Belong,
                owner.gameObject.scene.GetPhysicsScene(), Origin(owner, attack.attack3D), primary,
                attack.attack3D, AttackTargetRelation.Hostile, range, requireSight: false, out _);
        }

        internal ActionTargetSelection SelectForAI(CharacterActor3D owner, ActorRef primary,
            in AttackProfile3D shape, float range)
        {
            const AttackTargetRelation hostile = AttackTargetRelation.Hostile;
            ActionTargetSelection result = default;
            if (owner == null || !owner.IsAlive) { return result; }
            ActorRef ownerRef = owner.Actor;
            CharacterBelong faction = GameManager.Data.GetFlags(ownerRef.Hash).Belong;
            PhysicsScene world = owner.gameObject.scene.GetPhysicsScene();
            Vector3 origin = Origin(owner, shape);
            Vector3 forward = owner.Motor.Facing;
            if (TryGetCandidate(ownerRef, faction, world, origin, primary, shape, hostile, range,
                requireSight: false, out Vector3 first))
            {
                result.TryAdd(primary);
                Vector3 towardPrimary = first - origin;
                if (towardPrimary.sqrMagnitude > 0f) { forward = towardPrimary; }
            }

            _hashes.Clear();
            _candidates.Clear();
            if (!EncounterCombat3D.TryCollectKnownLockTargets(owner, _hashes)) { GameManager.Data.GetAllHashes(_hashes); }
            foreach (int hash in _hashes)
            {
                if (hash == primary.Hash || !GameManager.Actors.TryGet(hash, out ActorRef candidate)
                    || !TryGetCandidate(ownerRef, faction, world, origin, candidate, shape, hostile, range,
                        requireSight: false, out Vector3 position))
                {
                    continue;
                }
                Vector3 offset = position - origin;
                if (Vector3.Dot(forward, offset) >= 0f)
                {
                    _candidates.Add((candidate, offset.sqrMagnitude));
                }
            }

            _candidates.Sort(CompareCandidates);
            for (int i = 0; i < _candidates.Count && result.Count < ActionTargetSelection.MaxTargets; i++)
            {
                result.TryAdd(_candidates[i].actor);
            }
            return result;
        }

        internal static bool TryGetActor(ActorRef target, out CharacterActor3D actor)
            => TryGetLiveActor(target, out actor) && actor.Body.enabled;

        internal static bool TryGetLiveActor(ActorRef target, out CharacterActor3D actor)
        {
            actor = null;
            if (GameManager.Actors == null || !GameManager.Actors.IsCurrent(target)) { return false; }
            actor = GameManager.Data.GetManaged(target.Hash) as CharacterActor3D;
            return actor != null && actor.IsAlive && actor.Actor == target
                && !GameManager.Data.GetFlags(target.Hash).IsVanished;
        }

        internal static Vector3 Origin(CharacterActor3D owner, in AttackProfile3D shape, Vector3? fallback = null)
        {
            if (shape.shape != AttackShape3D.Projectile) { return owner.Body.bounds.center; }
            Transform root = owner.VisualRoot != null ? owner.VisualRoot : owner.transform;
            Transform anchor = root.Find("ShotAnchor");
            return anchor != null && anchor.gameObject.activeInHierarchy
                ? anchor.position : fallback ?? owner.transform.TransformPoint(shape.localCenter);
        }

        private static int CompareCandidates((ActorRef actor, float distance) left, (ActorRef actor, float distance) right)
        {
            int distance = left.distance.CompareTo(right.distance);
            return distance != 0 ? distance : left.actor.Hash.CompareTo(right.actor.Hash);
        }
    }
}
