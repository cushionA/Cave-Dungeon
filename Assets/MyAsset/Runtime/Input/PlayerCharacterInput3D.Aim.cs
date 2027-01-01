using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class PlayerCharacterInput3D
    {
        private RaycastHit[] _aimHits = new RaycastHit[8];
        private bool _manualAim;
        private AttackInfo _chargeAim;
        private AttackInfo PointAttack => _chargeAim != null ? _chargeAim : _multiLockDefinition;
        internal bool IsAiming => _aimingFire.Requester.IsValid || _chargeAim != null || _multiLockButton != null;

        private static bool CanAimShot(AttackInfo attack) => attack.attack3D.shape == AttackShape3D.Projectile
            && attack.magicType == MagicType.Attack && attack.projectileInfo.hasProjectile;

        private void BeginCameraAim()
        {
            _manualAim = false;
            Camera camera = GameplayCamera;
            if (camera != null && camera.TryGetComponent(out CameraFollow3D follow)) { follow.AlignAim(this, _motor.Facing); }
        }

        internal bool TryPreviewImpact(out Vector3 point, out float radius)
        {
            if (!TryAimPoint(out point, out radius)) { return false; }
            ProjectileManager3D manager = GameManager.Projectiles3D;
            if (manager == null) { return false; }
            if (_aimingFire.Requester.IsValid)
            {
                if (companion == null || !MultiLockTargeting3D.TryGetActor(companion.Caster, out var sister)) { return false; }
                point = manager.PredictContact(sister, ProjectileManager3D.FireShape, point);
            }
            else if (PointAttack.projectileInfo.groundImpactRange <= 0f)
            {
                point = manager.PredictContact(_actor, PointAttack.attack3D, point);
            }
            return true;
        }

        internal bool TryAimPoint(out Vector3 point, out float radius)
        {
            point = default;
            radius = 0f;
            Camera camera = GameplayCamera;
            bool fire = _aimingFire.Requester.IsValid;
            AttackInfo attack = PointAttack;
            if (camera == null || HasAimRing || (!fire && attack == null)) { return false; }
            float range = fire ? ProjectileManager3D.FireRange : attack.projectileInfo.speed * attack.projectileInfo.lifetime;
            radius = fire ? ProjectileManager3D.FireRadius : attack.projectileInfo.aoeRadius;
            float ground = fire ? 0f : attack.projectileInfo.groundImpactRange;
            Vector3 center = _actor.Body.bounds.center;
            PhysicsScene world = gameObject.scene.GetPhysicsScene();
            AttackProfile3D shape = fire ? ProjectileManager3D.FireShape : attack.attack3D;
            int layers = shape.targetLayers.value | shape.obstructionLayers.value;
            if (_manualAim || !TryGetMarkPosition(CameraLockTarget, out point))
            {
                Ray ray = camera.ScreenPointToRay(camera.pixelRect.center);
                float length = range + Vector3.Dot(center - ray.origin, ray.direction);
                int count;
                while ((count = world.Raycast(ray.origin, ray.direction, _aimHits, Mathf.Max(0f, length),
                    layers, QueryTriggerInteraction.Ignore)) == _aimHits.Length)
                {
                    System.Array.Resize(ref _aimHits, count * 2);
                }
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = _aimHits[i];
                    if (hit.distance >= length || (GameManager.TryGetCharacterCollider(hit.collider, out ActorRef actor)
                        && (actor == _actor.Actor || actor == companion?.Caster))) { continue; }
                    length = hit.distance;
                }
                point = ray.GetPoint(length);
            }
            if (ground > 0f)
            {
                if (!GroundAttack3D.TryBelow(_actor, point, ground, radius, out GroundAttack3D floor)) { return false; }
                point = floor.Center;
                return true;
            }
            point = center + Vector3.ClampMagnitude(point - center, range);
            return true;
        }
    }
}
