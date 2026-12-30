using System;
using System.Collections.Generic;
using Game.Core;
using Unity.Scripting.LifecycleManagement;

namespace Game.Runtime
{
    internal sealed partial class EncounterObservation3D
    {
        // 同じ敵の報告が複数ある場合は最も新しいものを陣営で共有する。
        private readonly Dictionary<ActorRef, int> _targetIndices = new();

        [NoAutoStaticsCleanup]
        private static readonly Comparison<EncounterSighting3D> s_CompareSightings = CompareSightings;

        private static int CompareSightings(EncounterSighting3D left, EncounterSighting3D right)
        {
            int result = CompareActors(left.Observer, right.Observer);
            return result != 0 ? result : CompareActors(left.Target, right.Target);
        }

        private void IndexReports(List<EncounterSighting3D> reports)
        {
            reports.Sort(s_CompareSightings);
            for (int start = 0; start < reports.Count;)
            {
                ActorRef observer = reports[start].Observer;
                int end = start;
                do
                {
                    _targetIndices.Add(reports[end].Target, end);
                    end++;
                }
                while (end < reports.Count && reports[end].Observer == observer);
                _reportRows.Add(observer, (start, end));
                start = end;
            }
        }

        internal ObserverSightings SightingsFrom(ActorRef observer, CharacterBelong faction)
            => new ObserverSightings(this, observer, BattleFaction(faction));

        internal readonly struct ObserverSightings
        {
            private readonly EncounterObservation3D _source;
            private readonly ActorRef _observer;
            private readonly CharacterBelong _faction;

            internal ObserverSightings(EncounterObservation3D source, ActorRef observer, CharacterBelong faction)
            {
                _source = source;
                _observer = observer;
                _faction = faction;
            }

            public SightingEnumerator GetEnumerator()
            {
                var span = _source._participants.TryGetValue(_observer, out Participant actor) && actor.faction == _faction
                    && _source._reportRows.TryGetValue(_observer, out var row) ? row : default;
                return new SightingEnumerator(_source, _source.KnownTargetsFor(_faction), span.start, span.end);
            }
        }

        internal struct SightingEnumerator
        {
            private readonly EncounterObservation3D _source;
            private readonly List<EncounterSighting3D> _reports;
            private readonly long _tick;
            private readonly int _end;
            private int _next;

            internal SightingEnumerator(EncounterObservation3D source, List<EncounterSighting3D> reports, int start, int end)
            {
                _source = source;
                _reports = reports;
                _tick = source.Tick;
                _end = end;
                _next = start;
                Current = default;
            }

            public EncounterSighting3D Current { get; private set; }

            public bool MoveNext()
            {
                if (_source.Tick != _tick) { throw new InvalidOperationException("目撃の列挙中に観測が更新されました。"); }
                if (_next >= _end) { return false; }
                Current = _reports[_next++];
                return true;
            }
        }
    }
}
