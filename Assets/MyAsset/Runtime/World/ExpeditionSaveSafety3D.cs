using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>保存を確定する瞬間に、騎士が参加している遭遇と通常戦闘を確認する。</summary>
    internal static class ExpeditionSaveSafety3D
    {
        internal static bool IsInCombat(CharacterActor3D knight, bool allowPractice = false)
        {
            if (knight == null || !knight.Actor.IsValid) { return false; }
            if (EncounterSession3D.IsFighting(knight, allowPractice) || GameManager.Projectiles3D?.HasCombatShot(knight) == true) { return true; }

            var world = knight.gameObject.scene.GetPhysicsScene();
            CharacterSpatialTable spatial = GameManager.Spatial;
            for (int i = 0; i < spatial.Count; i++)
            {
                ActorRef actor = spatial.Actors[i];
                if (GameManager.Data.GetManaged(actor.Hash) is not CharacterActor3D body || body == null
                    || !body.IsAlive || body.gameObject.scene.GetPhysicsScene() != world) { continue; }
                if (GameManager.Actions.Execution.GetPrimary(actor.Hash, out ActionExecution action)
                    && (action.definition.gameplay & (ActionGameplayFlags.Attack | ActionGameplayFlags.Cast)) != 0)
                {
                    return true;
                }
                if (body.TryGetComponent(out ProximityAttack3D sentry) && sentry.Threatens(knight)) { return true; }
            }
            return false;
        }
    }
}
