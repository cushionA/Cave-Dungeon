using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        private void AdvanceContacts(Shot shot, float distance)
        {
            while (CanSimulate(shot))
            {
                Contact contact = FindFirstContact(shot, distance);
                if (TryReflect(shot, distance, contact, out float distanceToShield))
                {
                    distance -= distanceToShield;
                    if (distance <= 0f) { return; }
                    continue;
                }
                if (!contact.found)
                {
                    MoveShot(shot, shot.position + shot.direction * distance);
                    return;
                }
                if (!contact.actor.IsValid)
                {
                    Retire(shot);
                    if (contact.propCollider != null)
                    {
                        if (shot.explosiveContact.Allows(contact.propCollider))
                        {
                            TryDetonateContact(shot, distance, contact);
                        }
                    }
                    else if (!shot.reflectedFrom.IsValid && !shot.explosiveContact.TargetsProp)
                    {
                        shot.obstructionRecipient.Report(shot.context, shot.assignedTarget, shot.shape,
                            shot.profile.speed * shot.profile.lifeTime);
                    }
                    return;
                }

                ResolveContact(shot, contact);
                distance -= contact.distance;
                if (!shot.active || distance <= 0f) { return; }
                // 被弾通知で対象や壁が動き得る。残距離だけを、命中済みの世代を除いて再照会する。
                Physics.SyncTransforms();
            }
        }

        private void ResolveContact(Shot shot, in Contact contact)
        {
            Vector3 origin = shot.position;
            Vector3 impact = origin + shot.direction * contact.distance;
            bool continues = --shot.remainingHits > 0;
            if (continues)
            {
                shot.hitActors ??= new HashSet<ActorRef>();
                shot.hitActors.Add(contact.actor);
                MoveShot(shot, impact);
            }
            else { Retire(shot); }

            CharacterActor3D recipient = GetTarget(shot, contact.actor);
            if (recipient == null) { return; }
            if (shot.magicType != MagicType.Attack)
            {
                ApplyRestoration(shot, recipient, contact.actor);
                return;
            }
            if (shot.profile.explodeRadius <= 0f)
            {
                ApplyDamage(shot, recipient, contact.actor, origin);
                return;
            }

            // 地面着弾と同じく、通知より先に対象の世代を取得してから一人ずつ再検査する。
            CollectBurstTargets(shot, contact.actor, impact);
            try
            {
                ApplyDamage(shot, recipient, contact.actor, origin);
                foreach (ActorRef actor in _impactTargets)
                {
                    if (continues && !shot.active) { break; }
                    CharacterActor3D target = GetTarget(shot, actor);
                    if (target == null) { continue; }
                    shot.hitActors?.Add(actor);
                    ApplyDamage(shot, target, actor, impact);
                }
            }
            finally { _impactTargets.Clear(); }
        }

        private void CollectBurstTargets(Shot shot, ActorRef direct, Vector3 impact)
        {
            _impactHashes.Clear();
            _impactTargets.Clear();
            _data.GetAllHashes(_impactHashes);
            float radius = shot.profile.explodeRadius;
            foreach (int hash in _impactHashes)
            {
                if (!GameManager.Actors.TryGet(hash, out ActorRef actor) || actor == direct
                    || !TryGetTargetBody(shot, actor, out ActorBody3D body)) { continue; }
                Vector3 offset = body.center - impact;
                float distance = offset.magnitude;
                if (distance > radius || (distance > 0f && shot.world.Raycast(impact, offset / distance, distance,
                    shot.shape.obstructionLayers, QueryTriggerInteraction.Ignore))) { continue; }
                _impactTargets.Add(actor);
            }
        }
    }
}
