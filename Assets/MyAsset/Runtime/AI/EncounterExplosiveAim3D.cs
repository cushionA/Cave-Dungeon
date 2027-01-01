using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine;
using UnityEngine.Pool;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>実際に目撃した敵への攻撃を、味方から離れた爆発物への直撃弾に切り替える。</summary>
    internal sealed class EncounterExplosiveAim3D
    {
        private const int k_MaxProps = 12;

        internal readonly struct Selection
        {
            private readonly EncounterExplosiveAim3D _aim;

            internal ActorRef Owner { get; }
            internal ActorRef Enemy { get; }
            internal ExplosiveProp3D Prop { get; }
            internal Collider HitCollider { get; }
            internal Scene Scene { get; }
            internal float SightRange { get; }
            internal ulong PropGeneration { get; }
            internal Action<ActorRef, long> ConfirmAssignedDetonation { get; }

            internal Selection(EncounterExplosiveAim3D aim, CharacterActor3D owner, ActorRef enemy,
                ExplosiveProp3D prop, float sightRange,
                ulong? assignedPropGeneration = null, Action<ActorRef, long> confirmAssignedDetonation = null)
            {
                _aim = aim;
                Owner = owner.Actor;
                Enemy = enemy;
                Prop = prop;
                HitCollider = prop.HitCollider;
                Scene = owner.gameObject.scene;
                SightRange = sightRange;
                PropGeneration = assignedPropGeneration ?? prop.Generation;
                ConfirmAssignedDetonation = confirmAssignedDetonation;
            }

            internal bool TryGetLaunchDirection(CharacterActor3D owner, in AttackProfile3D shape, in BulletProfile profile,
                in AttackContext context, out Vector3 direction)
            {
                direction = default;
                return _aim != null && _aim.TryGetLaunchDirection(this, owner, shape, profile, context, out direction);
            }
        }

        private readonly List<int> _actorHashes = new();

        internal bool TrySelect(CharacterActor3D owner, ActorRef enemy, Vector3 targetCenter, AttackInfo attack,
            ExplosiveProp3D[] props, float sightRange, GameActionRuntime actions, out Selection selection,
            bool requireResources = false)
        {
            selection = default;
            float closest = float.PositiveInfinity;
            Vector3 ownerCenter = owner.Body.bounds.center;
            for (int i = 0; i < Mathf.Min(props.Length, k_MaxProps); i++)
            {
                ExplosiveProp3D prop = props[i];
                if (prop == null || prop.gameObject.scene != owner.gameObject.scene
                    || !ChainReaches(prop, targetCenter)) { continue; }

                Selection candidate = new(this, owner, enemy, prop, sightRange);
                float distance = (candidate.HitCollider.bounds.center - ownerCenter).sqrMagnitude;
                if (!float.IsFinite(distance) || distance > closest
                    || (distance == closest && selection.HitCollider != null
                        && ExplosiveProp3D.CompareContactOrder(candidate.HitCollider, selection.HitCollider) >= 0)
                    || !actions.CanAimExplosiveShot3D(owner, attack, candidate, requireResources)) { continue; }

                closest = distance;
                selection = candidate;
            }
            return selection.Prop != null;
        }

        private bool TryGetLaunchDirection(in Selection selection, CharacterActor3D owner, in AttackProfile3D shape,
            in BulletProfile profile, in AttackContext context, out Vector3 direction)
        {
            direction = default;
            ExplosiveProp3D prop = selection.Prop;
            if (owner == null || owner.Actor != selection.Owner || context.Owner != selection.Owner || !owner.IsAlive
                || owner.gameObject.scene != selection.Scene || !selection.Scene.isLoaded || prop == null
                || prop.gameObject.scene != selection.Scene || prop.HitCollider != selection.HitCollider
                || prop.Generation != selection.PropGeneration
                || !prop.TryGetBlast(out _, out _)
                || !GameManager.TryGetTargetSpatial(selection.Enemy, out _, out ActorMotion3D enemyMotion, out ActorBody3D enemyBody)
                || !GameManager.Spatial.Scenes.TryGetScene(enemyMotion.sceneSlot, out Scene enemyScene, out _)
                || (enemyScene != selection.Scene
                    && GameManager.LevelStreaming?.IsLoadedAreaOf(enemyScene, selection.Scene, requireActive: true) != true)
                || !AttackTargetRules.CanAffect(selection.Owner, context.Belong, selection.Enemy,
                    GameManager.Data.GetFlags(selection.Enemy.Hash).Belong, AttackTargetRelation.Hostile)) { return false; }

            PhysicsScene world = selection.Scene.GetPhysicsScene();
            // 消滅を伴う詠唱でも、無効になったコライダーの bounds に頼らず射程を確認する。
            Vector3 ownerCenter = owner.Body.transform.TransformPoint(owner.Body.center);
            Vector3 enemyCenter = enemyBody.center;
            if (!world.IsValid() || !((enemyCenter - ownerCenter).sqrMagnitude <= selection.SightRange * selection.SightRange))
            {
                return false;
            }

            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            Vector3 origin = MultiLockTargeting3D.Origin(owner, shape);
            Vector3 offset = selection.HitCollider.bounds.center - origin;
            float length = offset.magnitude;
            float distance = Mathf.Min(length, profile.speed * profile.lifeTime);
            if (projectiles == null || !(distance > 0f) || !float.IsFinite(length)
                || !projectiles.CanHitExplosiveFirst(owner, prop, origin, offset / length, distance, shape, context)
                || !ChainReaches(prop, enemyCenter, context, world, checkAllies: true)) { return false; }

            direction = offset / length;
            return true;
        }

        private bool ChainReaches(ExplosiveProp3D prop, Vector3 target, AttackContext shooter = default,
            PhysicsScene world = default, bool checkAllies = false)
        {
            using (ListPool<ExplosiveProp3D>.Get(out List<ExplosiveProp3D> chain))
            {
                prop.CaptureChain(chain);
                if (checkAllies)
                {
                    _actorHashes.Clear();
                    GameManager.Data.GetAllHashes(_actorHashes);
                }
                bool reaches = false;
                foreach (ExplosiveProp3D linked in chain)
                {
                    if (!linked.TryGetBlast(out Vector3 center, out float radiusSquared)) { continue; }
                    if (checkAllies && HasAllyInBlast(shooter, world, center, radiusSquared)) { return false; }
                    reaches |= (target - center).sqrMagnitude <= radiusSquared;
                    if (!checkAllies && reaches) { return true; }
                }
                return reaches;
            }
        }

        private bool HasAllyInBlast(in AttackContext shooter, PhysicsScene world, Vector3 center, float radiusSquared)
        {
            SoACharaDataDic data = GameManager.Data;
            ActorRegistry actors = GameManager.Actors;
            foreach (int hash in _actorHashes)
            {
                if (!actors.TryGet(hash, out ActorRef candidate)
                    || !AttackTargetRules.CanAffect(shooter.Owner, shooter.Belong, candidate, data.GetFlags(hash).Belong,
                        AttackTargetRelation.Friendly | AttackTargetRelation.Self)
                    || !GameManager.TryGetTargetSpatial(candidate, out _, out ActorMotion3D motion, out ActorBody3D body)
                    || !GameManager.Spatial.Scenes.TryGetScene(motion.sceneSlot, out _, out PhysicsScene targetWorld)
                    || targetWorld != world) { continue; }

                if ((body.center - center).sqrMagnitude <= radiusSquared) { return true; }
            }
            return false;
        }
    }
}
