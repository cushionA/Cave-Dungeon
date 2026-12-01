using System;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>同じ遭遇で使う、踏切から指定した着地床への片方向リンク。</summary>
    [Serializable]
    public struct EncounterJumpLink3D
    {
        [SerializeField] private Transform takeoff;
        [SerializeField] private Transform landing;
        [SerializeField] private Collider landingSurface;
        [SerializeField, Min(0f), Tooltip("踏切から下段の着地点まで許容する落差。")]
        private float maxDescent;
        [SerializeField, Min(0f), Tooltip("踏切から上段の着地点まで許容する高低差。")]
        private float maxAscent;

        internal Transform Takeoff => takeoff;
        internal Transform Landing => landing;
        internal Collider LandingSurface => landingSurface;
        internal float MaxDescent => maxDescent;
        internal float MaxAscent => maxAscent;

        internal EncounterJumpLink3D(Transform takeoff, Transform landing, Collider landingSurface,
            float maxDescent = 0f, float maxAscent = 0f)
        {
            this.takeoff = takeoff;
            this.landing = landing;
            this.landingSurface = landingSurface;
            this.maxDescent = maxDescent;
            this.maxAscent = maxAscent;
        }
    }
}
