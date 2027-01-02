using System;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    [Flags]
    public enum MechanismTargets
    {
        Knight = 1,
        Sister = 2,
        Summon = 4,
        Enemy = 8,
        Crate = 16,
        Actors = Knight | Sister | Summon | Enemy,
    }

    /// <summary>Collider 単位で数えず、空間表の登録世代から現在の身体を一度だけ調べる。</summary>
    internal static class MechanismActors3D
    {
        internal static int Count => GameManager.Spatial?.Count ?? 0;

        internal static bool TryGet(int index, Scene area, MechanismTargets targets, out CharacterActor3D actor)
        {
            actor = null;
            CharacterSpatialTable spatial = GameManager.Spatial;
            if (spatial == null || index < 0 || index >= spatial.Count
                || !MultiLockTargeting3D.TryGetActor(spatial.Actors[index], out actor)
                || !actor.isActiveAndEnabled || !actor.Motor.isActiveAndEnabled
                || !LevelStreamingController.CanUseExpeditionScene(actor.gameObject.scene, area)
                || actor.gameObject.scene.GetPhysicsScene() != area.GetPhysicsScene()) { return false; }

            ref readonly CharacterFlags flags = ref GameManager.Data.GetFlags(actor.Actor.Hash);
            if (flags.ActState == ActState.Dead) { return false; }
            if (flags.OriginalBelong == CharacterBelong.Enemy) { return (targets & MechanismTargets.Enemy) != 0; }
            if (flags.OriginalBelong != CharacterBelong.Ally) { return false; }
            CharacterFeature feature = flags.Feature;
            if ((feature & CharacterFeature.Player) != 0) { return (targets & MechanismTargets.Knight) != 0; }
            if ((feature & CharacterFeature.Companion) != 0) { return (targets & MechanismTargets.Sister) != 0; }
            return (feature & CharacterFeature.Summon) != 0 && (targets & MechanismTargets.Summon) != 0;
        }

        internal static bool Contains(BoxCollider volume, Vector3 point)
        {
            if (volume == null || !volume.enabled || !volume.gameObject.activeInHierarchy) { return false; }
            Vector3 local = volume.transform.InverseTransformPoint(point) - volume.center;
            Vector3 half = volume.size * .5f;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        internal static bool IsStanding(CharacterActor3D actor, Collider surface)
            => surface != null && surface.enabled && surface.gameObject.activeInHierarchy && !surface.isTrigger
                && actor.Motor.Ground.Surface == surface;

        internal static bool Occupied(BoxCollider box)
        {
            if (box == null) { return false; }
            Scene area = box.gameObject.scene;
            for (int i = 0; i < Count; i++)
            {
                if (TryGet(i, area, MechanismTargets.Actors, out CharacterActor3D actor)
                    && AbilityGate3D.Overlaps(box, actor.Body)) { return true; }
            }
            return PushCrate3D.Overlaps(box);
        }
    }
}
