using System.Collections.Generic;
using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        // 発射待ちを含めた更新内の時刻で比較する。貫通・反射後の次の接触も他弾と競合する。
        private void AdvanceContacts(float deltaTime)
        {
            while (TryNextImpact(deltaTime, out Shot first, out Contact contact, out float time))
            {
                // 被弾で壁・個体が移動しても、他弾が通過済みの区間には遡らない。
                foreach (Shot other in _tick)
                {
                    if (other == first || !other.active || other.stepDuration <= 0f || other.stepStart >= time) { continue; }
                    // 先に寿命を終えた弾は、この接触で対象の状態が変わっても再検査しない。
                    if (other.stepEnd < time) { FinishFlightStep(other); continue; }
                    float travel = Mathf.Min(other.remainingDistance, (time - other.stepStart) * other.Speed);
                    if (travel <= 0f) { continue; }
                    AdvanceUnobstructed(other, travel);
                    other.remainingDistance -= travel;
                    other.stepStart = time;
                }

                if (!CanSimulate(first)) { Retire(first); continue; }
                if (first.IsWaiting)
                {
                    BeginFlight(first, deltaTime);
                    continue;
                }
                if (contact.continueArc)
                {
                    FinishFlightStep(first);
                    first.stepStart = time;
                    if (first.active) { BeginFlight(first, deltaTime); }
                    continue;
                }
                if (contact.emitTimed)
                {
                    AdvanceUnobstructed(first, contact.distance);
                    first.childClock.Consume();
                    EmitChildren(first, first.position);
                }
                else if (first.groundImpact is GroundAttack3D landing)
                {
                    AdvanceGroundImpact(first, landing, contact.distance, allowLanding: true);
                }
                else if (contact.reflector.IsValid) { Reflect(first, contact); }
                else if (contact.actor.IsValid) { ResolveContact(first, contact); }
                else { HitObstruction(first, contact); }

                first.stepStart = time;
                first.remainingDistance -= contact.distance;
                if (first.active && first.remainingDistance <= 0f && (!contact.emitTimed || time >= first.stepEnd))
                {
                    first.remainingDistance = 0f;
                    FinishFlightStep(first);
                }
                // 通知で消えた標的・遮蔽物の後ろまで、残りの区間を再照会する。
                if (_active.Count > 0 && !contact.reflector.IsValid) { Physics.SyncTransforms(); }
            }

            foreach (Shot shot in _tick)
            {
                if (!shot.active) { continue; }
                if (shot.IsWaiting && shot.stepStart < deltaTime) { BeginFlight(shot, deltaTime); }
                if (shot.stepDuration > 0f) { FinishFlightStep(shot); }
            }
        }

        private void FinishFlightStep(Shot shot)
        {
            if (shot.remainingDistance > 0f) { AdvanceUnobstructed(shot, shot.remainingDistance); }
            float life = shot.profile.lifeTime - shot.elapsed;
            shot.elapsed += shot.stepDuration;
            if (shot.stepDuration >= life)
            {
                Retire(shot);
                if (shot.burstOnStop && !shot.throwVelocity.HasValue) { BurstAtContact(shot, shot.position); }
                if (shot.child.trigger == ChildBulletTrigger.OnDestroy) { EmitChildren(shot, shot.position); }
            }
            shot.stepDuration = 0f;
        }

        private bool TryNextImpact(float deltaTime, out Shot first, out Contact impact, out float time)
        {
            first = null;
            impact = default;
            time = float.PositiveInfinity;
            foreach (Shot shot in _tick)
            {
                if (!shot.active) { continue; }
                if (!CanSimulate(shot)) { Retire(shot); continue; }
                Contact candidate = default;
                float arrival;
                if (shot.IsWaiting)
                {
                    if (shot.NextDelay > deltaTime - shot.stepStart) { continue; }
                    arrival = shot.stepStart + shot.NextDelay;
                }
                else
                {
                    if (shot.stepDuration <= 0f) { continue; }
                    candidate = NextContact(shot);
                    arrival = candidate.found ? Mathf.Min(shot.stepEnd,
                        shot.stepStart + (shot.Speed > 0f ? candidate.distance / shot.Speed : 0f)) : float.PositiveInfinity;
                    // 接触と同じ時間軸で比較し、反射や壁を越えた位置から時間指定の子弾を出さない。
                    if (TryNextEmission(shot, out float emission) && emission < arrival)
                    {
                        arrival = emission;
                        candidate = new Contact
                        {
                            emitTimed = true,
                            distance = Mathf.Min(shot.remainingDistance, (emission - shot.stepStart) * shot.Speed),
                        };
                    }
                    else if (!candidate.found && shot.throwVelocity.HasValue && shot.stepEnd < deltaTime)
                    {
                        candidate.continueArc = true;
                        arrival = shot.stepEnd;
                    }
                    else if (!candidate.found) { continue; }
                }
                if (first != null && (arrival > time || (arrival == time && shot.leaseId > first.leaseId))) { continue; }
                first = shot;
                impact = candidate;
                time = arrival;
            }
            return first != null;
        }

        private static bool TryNextEmission(Shot shot, out float time)
        {
            time = 0f;
            if (!shot.childClock.TryGetDue(out float remaining)) { return false; }
            time = Mathf.Max(shot.stepStart, shot.stepEnd - remaining);
            return true;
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
            if (shot.burstOnStop)
            {
                BurstAtContact(shot, shot.position + shot.direction * contact.distance);
                return;
            }
            if (shot.child.trigger == ChildBulletTrigger.OnDestroy)
            {
                EmitChildren(shot, shot.position + shot.direction * contact.distance);
            }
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
            if (shot.burstOnStop)
            {
                Retire(shot);
                BurstAtContact(shot, impact, contact.actor);
                return;
            }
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
                ResolveDirectHit(shot, recipient, contact.actor, impact);
                return;
            }

            // 地面着弾と同じく、通知より先に対象の世代を取得してから一人ずつ再検査する。
            CollectBurstTargets(shot, contact.actor, impact);
            try
            {
                if (!dodged) { ResolveDirectHit(shot, recipient, contact.actor, impact); }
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

        private void ResolveDirectHit(Shot shot, CharacterActor3D recipient, ActorRef target, Vector3 impact)
        {
            DamageResult result = ApplyDamage(shot, recipient, target, impact, shot.direction);
            // 回避・無敵は世代付きの命中結果を返さない。完全防御はダメージ0でも直撃。
            if (shot.child.EmitsOnContact(result.defenderRef == target, shot.remainingHits == 0))
            {
                EmitChildren(shot, impact, target);
            }
        }

        private void EmitChildren(Shot parent, Vector3 origin, ActorRef target = default)
        {
            ChildBulletConfig config = parent.child;
            for (int i = 0; i < config.count; i++)
            {
                // 命中通知や表示の有効化中に ClearAll・再登録が起き得る。
                if (!_visualPools.TryGetValue(parent.scene, out ProjectileVisualPool3D pool) || pool != parent.visualPool
                    || (target.IsValid && GameManager.Actors?.IsCurrent(target) != true)) { return; }
                float angle = SpreadOffset(i, config.count, config.spreadAngle);
                Vector3 heading = Quaternion.AngleAxis(angle, Vector3.up) * parent.direction;
                Shot child = CreateShot(parent.scene, origin, heading, parent.shape, default, config.profile,
                    parent.attack, parent.context, default);
                if (child == null) { return; }
                child.splitTargetHash = target.Hash;
                child.assignedTarget = parent.assignedTarget;
                child.reflectedFrom = parent.reflectedFrom;
                child.explosiveContact = parent.explosiveContact;
                GroundAttackWarning3D.Lease warning = default;
                if (!ActivateShot(child, parent.visualPrefab, ref warning, parent)) { return; }
            }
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
