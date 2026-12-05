using UnityEngine;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class ExpeditionStageFloor3D : MonoBehaviour
    {
        public void Apply(Material material) => GetComponent<MeshRenderer>().sharedMaterial = material;

        internal void Retire()
        {
            MeshRenderer floor = GetComponent<MeshRenderer>();
            floor.enabled = false;
            floor.sharedMaterial = null;
        }
    }
}
