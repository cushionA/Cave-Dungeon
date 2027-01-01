using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>この地点と、同じ門の側にある任意の記録範囲に共通の利用条件。</summary>
    [DisallowMultipleComponent]
    public sealed class RecoveryPoint3D : MonoBehaviour
    {
        [SerializeField] private FlagConditionSet conditions;
        [SerializeField, Tooltip("門がある場合、その側の固定床だけを囲む。")]
        private BoxCollider safeArea;

        internal bool HasArea => safeArea != null;
        internal bool Contains(Vector3 feet) => MechanismActors3D.Contains(safeArea, feet);
        internal bool Available(string map) => isActiveAndEnabled && conditions.IsMet(GameManager.Flags, map);
    }
}
