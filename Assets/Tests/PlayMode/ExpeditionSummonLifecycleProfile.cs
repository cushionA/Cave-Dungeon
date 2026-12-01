#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;

namespace Game.Tests.PlayMode
{
    internal sealed class ExpeditionSummonLifecycleProfile
    {
        internal const int Warmup = 4;
        internal const int Samples = 100;
        internal const string Species = "goblin-engineer";

        private readonly SampleGroup _elapsed;
        private readonly SampleGroup _allocated;
        private readonly SampleGroup _models;
        private readonly SampleGroup _frame;
        private readonly List<MeshRenderer> _modelsSeen = new();
        private long _start;
        private long _startBytes;

        internal ExpeditionSummonLifecycleProfile(string operation)
        {
            _elapsed = new SampleGroup(operation + ".Synchronous", SampleUnit.Millisecond);
            _allocated = new SampleGroup(operation + ".ManagedAlloc", SampleUnit.Byte);
            _models = new SampleGroup(operation + ".NewModelInstances", SampleUnit.Undefined);
            _frame = new SampleGroup(operation + ".EditorFrame", SampleUnit.Millisecond);
        }

        internal static void PrepareTwoEngineers()
        {
            const string completion = "test.mine-survey.report";
            GameManager.ExpeditionAid.TryComplete(completion, new[] { new ExpeditionAidUnlocks.Completion(completion, Species) });
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked(Species));
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(Species, 2) }));
        }

        internal void Begin()
        {
            _startBytes = GC.GetAllocatedBytesForCurrentThread();
            _start = Stopwatch.GetTimestamp();
        }

        internal void End(bool measured)
        {
            long elapsed = Stopwatch.GetTimestamp() - _start;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - _startBytes;
            if (!measured) { return; }
            Measure.Custom(_elapsed, elapsed * 1000d / Stopwatch.Frequency);
            Measure.Custom(_allocated, bytes);
        }

        internal void ObserveModel(CharacterActor3D unit, bool measured)
        {
            // The combat actor has a new registration each time. Track the actual rendered mesh separately.
            MeshRenderer model = unit.GetComponentInChildren<MeshRenderer>();
            Assert.IsNotNull(model);
            bool isNew = true;
            foreach (MeshRenderer previous in _modelsSeen)
            {
                if (!ReferenceEquals(previous, model)) { continue; }
                isNew = false;
                break;
            }
            if (isNew) { _modelsSeen.Add(model); }
            if (measured) { Measure.Custom(_models, isNew ? 1d : 0d); }
        }

        internal void ObserveEditorFrame(bool measured)
        {
            if (measured) { Measure.Custom(_frame, UnityEngine.Time.unscaledDeltaTime * 1000d); }
        }
    }
}
#endif
