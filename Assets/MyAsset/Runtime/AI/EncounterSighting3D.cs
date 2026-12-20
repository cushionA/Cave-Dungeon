using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    internal enum EncounterEvidence3D { Contact, Sight, Sound }

    /// <summary>遭遇で報告された相手と、その時点の足元・胴中心・支持床。</summary>
    internal readonly struct EncounterSighting3D
    {
        public ActorRef Observer { get; }
        public ActorRef Target { get; }
        public long ObservationTick { get; }
        public EncounterEvidence3D Evidence { get; }
        public Vector3 Position { get; }
        public Vector3 TargetCenter { get; }
        public PhysicsScene World { get; }
        public Collider GroundSurface { get; }

        public EncounterSighting3D(ActorRef observer, ActorRef target, long observationTick, Vector3 position,
            Vector3 targetCenter, PhysicsScene world = default, Collider groundSurface = null,
            EncounterEvidence3D evidence = EncounterEvidence3D.Contact)
        {
            Observer = observer;
            Target = target;
            ObservationTick = observationTick;
            Evidence = evidence;
            Position = position;
            TargetCenter = targetCenter;
            World = world;
            GroundSurface = groundSurface;
        }
    }
}
