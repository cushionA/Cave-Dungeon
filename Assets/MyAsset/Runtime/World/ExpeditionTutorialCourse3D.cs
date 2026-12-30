using UnityEngine;

namespace Game.Runtime
{
    /// <summary>訓練区画に置かれた二つの出口と、通常の攻撃が届く練習用の的。</summary>
    [DisallowMultipleComponent]
    public sealed class ExpeditionTutorialCourse3D : MonoBehaviour
    {
        [SerializeField] private Lever3D skip;
        [SerializeField] private Lever3D finish;
        [SerializeField] private ExplosiveProp3D target;

        internal bool IsReady => skip != null && finish != null && target != null;
        internal bool Leaving => skip.HasBeenPulled || finish.HasBeenPulled;
        internal bool Hit => target.HasDetonated;
        internal Vector3 StartPosition => new(0, .04f, skip.transform.position.z - 1f);
        internal float TargetZ => target.transform.position.z;
    }
}
