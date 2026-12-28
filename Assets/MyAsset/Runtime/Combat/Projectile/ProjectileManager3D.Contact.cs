using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        // 発射待ちを含めた更新内の時刻で比較する。貫通・反射後の次の接触も他弾と競合する。
        private void AdvanceContacts()
        {
            while (TryNextImpact(out Shot first, out Contact contact, out float time))
            {
                // 被弾で壁・個体が移動しても、他弾が通過済みの区間には遡らない。
                foreach (Shot other in _tick)
                {
                    if (other == first || !other.active || other.stepDuration <= 0f || other.stepStart >= time) { continue; }
                    float travel = Mathf.Min(other.remainingDistance, (time - other.stepStart) * other.Speed);
                    if (travel <= 0f) { continue; }
                    AdvanceUnobstructed(other, travel);
                    other.remainingDistance -= travel;
                    other.stepStart = time;
                }

                if (!CanSimulate(first)) { Retire(first); continue; }
                if (first.groundImpact is GroundAttack3D landing)
                {
                    AdvanceGroundImpact(first, landing, contact.distance, allowLanding: true);
                }
                else if (contact.reflector.IsValid) { Reflect(first, contact); }
                else if (contact.actor.IsValid) { ResolveContact(first, contact); }
                else { HitObstruction(first, contact); }

                first.stepStart = time;
                first.remainingDistance -= contact.distance;
                if (first.remainingDistance <= 0f) { first.remainingDistance = 0f; }
                // 通知で消えた標的・遮蔽物の後ろまで、残りの区間を再照会する。
                if (_active.Count > 0) { Physics.SyncTransforms(); }
            }

            foreach (Shot shot in _tick)
            {
                if (!shot.active || shot.stepDuration <= 0f) { continue; }
                if (shot.remainingDistance > 0f) { AdvanceUnobstructed(shot, shot.remainingDistance); }
                float life = shot.profile.lifeTime - shot.elapsed;
                shot.elapsed += shot.stepDuration;
                if (shot.stepDuration >= life) { Retire(shot); }
            }
        }

        private bool TryNextImpact(out Shot first, out Contact impact, out float time)
        {
            first = null;
            impact = default;
            time = float.PositiveInfinity;
            foreach (Shot shot in _tick)
            {
                if (!shot.active || shot.stepDuration <= 0f) { continue; }
                if (!CanSimulate(shot)) { Retire(shot); continue; }
                Contact candidate = NextContact(shot);
                if (!candidate.found) { continue; }
                float arrival = shot.stepStart + (shot.Speed > 0f ? candidate.distance / shot.Speed : 0f);
                if (first != null && (arrival > time || (arrival == time && shot.leaseId > first.leaseId))) { continue; }
                first = shot;
                impact = candidate;
                time = arrival;
            }
            return first != null;
        }

        private void AdvanceUnobstructed(Shot shot, float distance)
        {
            if (shot.groundImpact is GroundAttack3D ground)
            {
                AdvanceGroundImpact(shot, ground, distance, allowLanding: false);
            }
            else { MoveShot(shot, shot.position + shot.direction * distance); }
        }

        private void HitObstruction(Shot shot, in Contact contact)
        {
            Retire(shot);
            if (contact.propCollider != null)
            {
                if (shot.explosiveContact.Allows(contact.propCollider))
                {
                    TryDetonateContact(shot, shot.remainingDistance, contact);
                }
            }
            else if (!shot.reflectedFrom.IsValid && !shot.explosiveContact.TargetsProp)
            {
                shot.obstructionRecipient.Report(shot.context, shot.assignedTarget, shot.shape,
                    shot.profile.speed * shot.profile.lifeTime);
            }
        }

        private void ResolveContact(Shot shot, in Contact contact)
        {
            Vector3 impact = shot.position + shot.direction * contact.distance;
            bool dodged = shot.magicType == MagicType.Attack && shot.profile.hitLimit > 1
                && GameManager.Actions.IsDodging(contact.actor.Hash)
                && GameManager.Actions.Execution.EvaluateEffects(contact.actor.Hash).isInvincible;
            bool continues = dodged || --shot.remainingHits > 0;
            if (continues)
            {
                shot.hitActors ??= new HashSet<ActorRef>();
                shot.hitActors.Add(contact.actor);
                MoveShot(shot, impact);
            }
            else { Retire(shot); }

            CharacterActor3D recipient = GetTarget(shot, contact.actor);
            if (recipient == null || (dodged && shot.profile.explodeRadius <= 0f)) { return; }
            if (shot.magicType != MagicType.Attack)
            {
                ApplyRestoration(shot, recipient, contact.actor);
                return;
            }
            if (shot.profile.explodeRadius <= 0f)
            {
                ApplyDamage(shot, recipient, contact.actor, impact, shot.direction);
                return;
            }

            // 地面着弾と同じく、通知より先に対象の世代を取得してから一人ずつ再検査する。
            CollectBurstTargets(shot, contact.actor, impact);
            try
            {
                if (!dodged) { ApplyDamage(shot, recipient, contact.actor, impact, shot.direction); }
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
