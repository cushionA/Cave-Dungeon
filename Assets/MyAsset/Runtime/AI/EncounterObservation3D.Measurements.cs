#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.Diagnostics;
using Game.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
#endif

namespace Game.Runtime
{
    internal sealed partial class EncounterObservation3D
    {
        private enum CaptureStep { SyncBegin, SyncEnd, SpatialBegin, SpatialEnd, PairLoopBegin, PairLoopEnd, DistanceCheck, RaycastBegin, RaycastEnd }

        // テストを含まないビルドでは partial の実装がなく、計測の呼び出しもコンパイル時に消える。
        partial void Mark(CaptureStep step);

#if UNITY_INCLUDE_TESTS
        internal struct CaptureMeasurements
        {
            internal long SyncTicks;
            internal long SpatialTicks;
            internal long PairLoopTicks;
            internal long RaycastTicks;
            internal int DistanceChecks;
            internal int Raycasts;
        }

        private bool _measuring;
        private CaptureMeasurements _measurements;
        private long _phaseStart;
        private long _pairLoopStart;
        private long _raycastStart;

        internal CaptureMeasurements CaptureMeasured(IReadOnlyList<ActorRef> participants, float sightRange,
            LayerMask obstructionLayers, Scene encounterScope = default, ActorRef sister = default)
        {
            _measurements = default;
            _measuring = true;
            try
            {
                Capture(participants, sightRange, obstructionLayers, encounterScope, sister);
                return _measurements;
            }
            finally { _measuring = false; }
        }

        partial void Mark(CaptureStep step)
        {
            if (!_measuring) { return; }
            if (step == CaptureStep.DistanceCheck)
            {
                _measurements.DistanceChecks++;
                return;
            }

            long now = Stopwatch.GetTimestamp();
            switch (step)
            {
                case CaptureStep.SyncBegin:
                case CaptureStep.SpatialBegin:
                    _phaseStart = now;
                    break;
                case CaptureStep.SyncEnd:
                    _measurements.SyncTicks = now - _phaseStart;
                    _phaseStart = now;
                    break;
                case CaptureStep.SpatialEnd:
                    _measurements.SpatialTicks += now - _phaseStart;
                    break;
                case CaptureStep.PairLoopBegin:
                    _pairLoopStart = now;
                    break;
                case CaptureStep.PairLoopEnd:
                    // 候補を絞ってから同期するため、同期にかかった区間は両方に計上しない。
                    _measurements.PairLoopTicks = now - _pairLoopStart - _measurements.SyncTicks;
                    break;
                case CaptureStep.RaycastBegin:
                    _raycastStart = now;
                    break;
                case CaptureStep.RaycastEnd:
                    _measurements.RaycastTicks += now - _raycastStart;
                    _measurements.Raycasts++;
                    break;
            }
        }
#endif
    }
}
