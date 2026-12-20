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
        [SerializeField, Tooltip("上段の縁を登る専用経路。ジャンプには使用しない。")]
        private bool climbOnly;

        internal Transform Takeoff => takeoff;
        internal Transform Landing => landing;
        internal Collider LandingSurface => landingSurface;
        internal float MaxDescent => maxDescent;
        internal float MaxAscent => maxAscent;
        internal bool ClimbOnly => climbOnly;
        internal bool Generated { get; }

        internal EncounterJumpLink3D(Transform takeoff, Transform landing, Collider landingSurface,
            float maxDescent = 0f, float maxAscent = 0f, bool climbOnly = false, bool generated = false)
        {
            this.takeoff = takeoff;
            this.landing = landing;
            this.landingSurface = landingSurface;
            this.maxDescent = maxDescent;
            this.maxAscent = maxAscent;
            this.climbOnly = climbOnly;
            Generated = generated;
        }
    }
}
