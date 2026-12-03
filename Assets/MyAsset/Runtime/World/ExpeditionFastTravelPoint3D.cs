using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>遠征の区画に置く、同じ遠征内のファストトラベル地点。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NpcInteraction3D))]
    public sealed class ExpeditionFastTravelPoint3D : MonoBehaviour
    {
        [SerializeField] private string pointId;
        [SerializeField] private Transform arrivalAnchor;

        private static readonly Dictionary<string, List<ExpeditionFastTravelPoint3D>> s_ById = new();

        private string _registeredId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegistry() => s_ById.Clear();

        private void OnEnable()
        {
            if (string.IsNullOrWhiteSpace(pointId)) { return; }
            _registeredId = pointId;
            if (!s_ById.TryGetValue(_registeredId, out var points))
            {
                points = new List<ExpeditionFastTravelPoint3D>();
                s_ById.Add(_registeredId, points);
            }
            points.Add(this);
        }

        private void OnDisable()
        {
            if (_registeredId == null || !s_ById.TryGetValue(_registeredId, out var points)) { return; }
            points.Remove(this);
            if (points.Count == 0) { s_ById.Remove(_registeredId); }
            _registeredId = null;
        }

        internal static ExpeditionFastTravelPoint3D FindUnique(Scene scene, string id)
        {
            if (!scene.isLoaded || id == null || !s_ById.TryGetValue(id, out var points)) { return null; }
            ExpeditionFastTravelPoint3D found = null;
            foreach (var point in points)
            {
                if (point == null || point.gameObject.scene != scene) { continue; }
                if (found != null) { return null; }
                found = point;
            }
            return found;
        }

        internal string PointId => pointId;
        internal Transform ArrivalAnchor => arrivalAnchor;

        internal bool IsAvailableTo(CharacterActor3D actor) => TryGetTravel(actor, out ExpeditionFastTravel3D travel)
            && travel.OwnsPoint(this);

        internal bool TryGetVisitKey(CharacterActor3D actor, out string key)
        {
            key = null;
            return TryGetTravel(actor, out ExpeditionFastTravel3D travel) && travel.TryGetVisitKey(this, out key);
        }

        internal bool TryOpen(CharacterActor3D actor) => TryGetTravel(actor, out ExpeditionFastTravel3D travel)
            && travel.TryOpen(this);

        private bool TryGetTravel(CharacterActor3D actor, out ExpeditionFastTravel3D travel)
        {
            travel = null;
            return isActiveAndEnabled && actor != null && actor.TryGetComponent(out travel) && travel.isActiveAndEnabled;
        }
    }
}
