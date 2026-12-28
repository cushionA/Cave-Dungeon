using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    public sealed partial class ProjectileManager3D
    {
        /// <summary>同じ場所に再出現する個体に作用し得る弾を、発射待ちを含めて調べる。</summary>
        internal bool HasPendingImpactOnRespawn(CharacterActor3D recipient)
        {
            PhysicsScene world = recipient.gameObject.scene.GetPhysicsScene();
            CharacterBelong belong = recipient.Definition.belong;
            int layer = 1 << recipient.Body.gameObject.layer;
            foreach (Shot shot in _active)
            {
                // 再登録で生存状態と命中履歴は変わる。物理空間・レイヤー・陣営は再登録後の条件に合わせる。
                if (shot.world == world && CanSimulate(shot) && (shot.shape.targetLayers.value & layer) != 0
                    && AttackTargetRules.CanAffect(shot.context.Belong, belong, false, shot.context.TargetRelations))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
