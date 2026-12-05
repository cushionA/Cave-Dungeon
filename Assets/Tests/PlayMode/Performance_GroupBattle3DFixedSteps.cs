#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Threading;
using Game.Runtime;
using NUnit.Framework;
using Unity.PerformanceTesting;
using Unity.Profiling;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed class Performance_GroupBattle3DFixedSteps
    {
        private const string k_ScenePath = "Assets/Scenes/GroupBattle3DTestScene.unity";
        private const string k_PhysicsStepMarker = "FixedUpdate.PhysicsFixedUpdate";
        private const float k_PreviousMaximumDelta = 0.33333334f;
        private const float k_MaximumDelta = 0.1f;
        private const int k_FirstLegacyLayer = 10;
        private const int k_LastLegacyLayer = 14;
        private const int k_LayerCount = 32;
        private const int k_StallMilliseconds = 150;

        private Scene _scene;

        [Test]
        public void ProjectSettings_Keep3DGameplayContactsAndBoundFixedStepCatchup()
        {
            Assert.That(Time.fixedDeltaTime, Is.EqualTo(0.02f).Within(0.00001f));
            Assert.That(Time.maximumDeltaTime, Is.EqualTo(k_MaximumDelta).Within(0.00001f));

            int[] gameplayLayers = { 0, 6, 7, 8, 9 };
            for (int i = 0; i < gameplayLayers.Length; i++)
            {
                for (int j = i; j < gameplayLayers.Length; j++)
                {
                    Assert.IsFalse(Physics.GetIgnoreLayerCollision(gameplayLayers[i], gameplayLayers[j]),
                        $"3D gameplay contact {gameplayLayers[i]} ↔ {gameplayLayers[j]}");
                }
            }

            for (int first = k_FirstLegacyLayer; first <= k_LastLegacyLayer; first++)
            {
                for (int second = 0; second < k_LayerCount; second++)
                {
                    Assert.IsTrue(Physics.GetIgnoreLayerCollision(first, second),
                        $"Legacy 2D layer {first} in the 3D matrix, paired with {second}");
                }
            }
        }

        [UnityTest, Performance, Explicit("Injects main-thread stalls to measure fixed-step catch-up.")]
        public IEnumerator AuthoredGroupBattle_CompareFixedStepPolicies()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            float originalMaximumDelta = Time.maximumDeltaTime;
            int originalFrameRate = Application.targetFrameRate;
            int originalVSync = QualitySettings.vSyncCount;
            bool[,] originalLegacyPairs = new bool[k_LastLegacyLayer - k_FirstLegacyLayer + 1, k_LayerCount];
            for (int first = k_FirstLegacyLayer; first <= k_LastLegacyLayer; first++)
            {
                for (int second = 0; second < k_LayerCount; second++)
                {
                    originalLegacyPairs[first - k_FirstLegacyLayer, second] = Physics.GetIgnoreLayerCollision(first, second);
                }
            }

            try
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                Time.maximumDeltaTime = k_PreviousMaximumDelta;
                ApplyLegacyPairs((_, _) => false);
                yield return SamplePolicy("Previous");

                Time.maximumDeltaTime = k_MaximumDelta;
                ApplyLegacyPairs((_, _) => true);
                yield return SamplePolicy("Current");
            }
            finally
            {
                ApplyLegacyPairs((first, second) => originalLegacyPairs[first - k_FirstLegacyLayer, second]);
                Time.maximumDeltaTime = originalMaximumDelta;
                Application.targetFrameRate = originalFrameRate;
                QualitySettings.vSyncCount = originalVSync;
            }
        }

        [UnityTearDown]
        public IEnumerator UnloadRoom()
        {
            if (_scene.isLoaded) { yield return SceneManager.UnloadSceneAsync(_scene); }
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private static void ApplyLegacyPairs(System.Func<int, int, bool> ignore)
        {
            for (int first = k_FirstLegacyLayer; first <= k_LastLegacyLayer; first++)
            {
                for (int second = 0; second < k_LayerCount; second++)
                {
                    if (second >= k_FirstLegacyLayer && second < first) { continue; }
                    bool desired = ignore(first, second);
                    if (Physics.GetIgnoreLayerCollision(first, second) != desired)
                    {
                        Physics.IgnoreLayerCollision(first, second, desired);
                    }
                }
            }
        }

        private IEnumerator SamplePolicy(string name)
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            GameObject[] roots = _scene.GetRootGameObjects();
            var player = roots.SelectMany(root => root.GetComponentsInChildren<PlayerCharacterInput3D>()).Single();
            var encounter = roots.SelectMany(root => root.GetComponentsInChildren<EncounterGoal3D>()).Single();
            player.enabled = false;

            var fixedStep = new WaitForFixedUpdate();
            for (int i = 0; i < 12; i++) { yield return fixedStep; }
            Assert.IsTrue(encounter.IsRunning);

            yield return SampleFrames(name + ".Steady", count: 90, stall: false);
            yield return SampleFrames(name + ".Recovery", count: 8, stall: true);
            yield return SceneManager.UnloadSceneAsync(_scene);
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private static IEnumerator SampleFrames(string name, int count, bool stall)
        {
            var frameGroup = new SampleGroup(name + ".PlayerLoop", SampleUnit.Millisecond);
            var physicsGroup = new SampleGroup(name + ".PhysicsFixedUpdate", SampleUnit.Millisecond);
            var fixedStepGroup = new SampleGroup(name + ".FixedSteps", SampleUnit.Undefined);
            const ProfilerRecorderOptions options = ProfilerRecorderOptions.WrapAroundWhenCapacityReached
                | ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.StartImmediately
                | ProfilerRecorderOptions.CollectOnlyOnCurrentThread;
            using var frame = new ProfilerRecorder("PlayerLoop", 1, options);
            using var physics = new ProfilerRecorder(k_PhysicsStepMarker, 1, options);
            Assert.IsTrue(frame.Valid && physics.Valid, "The Editor must expose both PlayerLoop and 3D physics timing.");
            int peakSteps = 0;

            for (int i = 0; i < count; i++)
            {
                double previousFixedTime = Time.fixedTimeAsDouble;
                if (stall) { Thread.Sleep(k_StallMilliseconds); }
                yield return null;
                int steps = Mathf.RoundToInt((float)((Time.fixedTimeAsDouble - previousFixedTime) / Time.fixedDeltaTime));
                peakSteps = Mathf.Max(peakSteps, steps);

                // The recorder publishes the previous frame after it ends. The injected stall was one frame earlier.
                yield return null;
                Measure.Custom(frameGroup, frame.LastValue / 1_000_000d);
                Measure.Custom(physicsGroup, steps > 0 ? physics.LastValue / 1_000_000d : 0d);
                Measure.Custom(fixedStepGroup, steps);
            }

            Assert.That(frame.Count, Is.Positive);
            Assert.That(physics.Count, Is.Positive);
            Assert.That(peakSteps, Is.Positive);
        }
    }
}
#endif
