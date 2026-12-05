using System;
using System.Threading.Tasks;
using System.Collections;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.TestTools;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine.ResourceManagement;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;

namespace Game.Tests.PlayMode
{
    public class AddressablePreloadScopeTests
    {
        [Test]
        public void CombatPrefabs_WhenASecondScopeIsOfferedForTheSameScene_ReleasesTheFirstScope()
        {
            Scene scene = SceneManager.GetActiveScene();
            using var first = new AddressableCombatPrefabs3D();
            using var latest = new AddressableCombatPrefabs3D();
            try
            {
                AddressableCombatPrefabs3D.OfferToWorld(scene, first);
                AddressableCombatPrefabs3D.OfferToWorld(scene, latest);
                Assert.IsTrue(first.IsDisposed);
                AddressableCombatPrefabs3D.OfferToWorld(scene, latest);
                AddressableCombatPrefabs3D.ReleaseUnclaimed(scene, first);
                Assert.IsFalse(latest.IsDisposed);
                Assert.AreSame(latest, AddressableCombatPrefabs3D.ClaimForWorld(scene));
                AddressableCombatPrefabs3D.ReleaseUnclaimed(scene, latest);
                Assert.IsFalse(latest.IsDisposed);
            }
            finally { AddressableCombatPrefabs3D.ClaimForWorld(scene)?.Dispose(); }
        }

        private sealed class DeferredLoad : AsyncOperationBase<string>
        {
            public bool Released { get; private set; }
            protected override void Execute() { }
            protected override void Destroy() => Released = true;
            public void Finish(bool success) => Complete(success ? "loaded" : null, success, success ? null : "provider failed");
        }

        [UnityTest]
        public IEnumerator ConcurrentRequestsWaitForTheSameResultAndRetryAfterFailure()
        {
            using var manager = new ResourceManager();
            using var preloads = new AddressablePreloadScope();
            var first = new DeferredLoad();
            AsyncOperationHandle firstHandle = default;
            Task a = preloads.Load("stage-a", () => firstHandle = manager.StartOperation(first, default)).AsTask();
            Task b = preloads.Load("stage-a", () => throw new AssertionException("duplicate load")).AsTask();
            Assert.IsFalse(a.IsCompleted || b.IsCompleted);
            Exception providerFailure = null;
            Action<AsyncOperationHandle, Exception> previous = ResourceManager.ExceptionHandler;
            try
            {
                ResourceManager.ExceptionHandler = (handle, failure) =>
                {
                    if (handle.Equals(firstHandle)) { providerFailure = failure; }
                    else { previous?.Invoke(handle, failure); }
                };
                first.Finish(false);
            }
            finally { ResourceManager.ExceptionHandler = previous; }

            float end = Time.realtimeSinceStartup + 4f;
            while (!a.IsCompleted && Time.realtimeSinceStartup < end) { yield return null; }
            Assert.IsTrue(a.IsFaulted && b.IsFaulted);
            Assert.That(providerFailure?.Message, Is.EqualTo("provider failed"));
            Assert.That(Assert.CatchAsync(async () => await a), Is.SameAs(providerFailure));
            Assert.That(Assert.CatchAsync(async () => await b), Is.SameAs(providerFailure));
            Assert.IsTrue(first.Released);
            var retry = new DeferredLoad();
            Task ready = preloads.Load("stage-a", () => manager.StartOperation(retry, default)).AsTask();
            retry.Finish(true);
            Assert.IsTrue(ready.IsCompletedSuccessfully);
            Assert.IsFalse(retry.Released);
            preloads.Release("stage-a");
            Assert.IsTrue(retry.Released);
        }

        [Test]
        public void NamedAssetsOfTheSameTypeStayIndependentUntilTheirOwnerReleasesThem()
        {
            using var manager = new ResourceManager();
            using var preloads = new AddressablePreloadScope();
            var first = new TextAsset("地図");
            var second = new TextAsset("別の地図");
            try
            {
                Assert.IsFalse(preloads.TryGetAsset("map", out TextAsset _));
                preloads.Load("map", () => manager.CreateCompletedOperation(first, null)).GetAwaiter().GetResult();
                preloads.Load("another", () => manager.CreateCompletedOperation(second, null)).GetAwaiter().GetResult();
                Assert.IsTrue(preloads.TryGetAsset("map", out TextAsset map));
                Assert.AreSame(first, map);
                Assert.IsFalse(preloads.TryGetAsset("map", out Texture _));
                preloads.Release("map");
                Assert.IsFalse(preloads.TryGetAsset("map", out map));
                Assert.IsTrue(preloads.TryGetAsset("another", out map));
                Assert.AreSame(second, map);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }

        [Test]
        public void AcquisitionThatThrowsSynchronouslyReturnsAFailedTaskAndAllowsRetry()
        {
            using var manager = new ResourceManager();
            using var preloads = new AddressablePreloadScope();
            var failure = new InvalidOperationException("provider could not start");
            UniTask failed = preloads.Load("stage-a", () => throw failure);
            Assert.That(failed.Status, Is.EqualTo(UniTaskStatus.Faulted));
            Assert.That(Assert.Throws<InvalidOperationException>(() => failed.GetAwaiter().GetResult()), Is.SameAs(failure));

            var retry = new DeferredLoad();
            Task ready = preloads.Load("stage-a", () => manager.StartOperation(retry, default)).AsTask();
            Assert.IsFalse(ready.IsCompleted);
            retry.Finish(true);
            Assert.IsTrue(ready.IsCompletedSuccessfully);
            preloads.Release("stage-a");
            Assert.IsTrue(retry.Released);
        }

        [Test]
        public void ReenterWhilePreviousLoadIsFinishingWaitsForTheNewHandle()
        {
            using var manager = new ResourceManager();
            using var preloads = new AddressablePreloadScope();
            var old = new DeferredLoad();
            Task abandoned = preloads.Load("stage-a", () => manager.StartOperation(old, default)).AsTask();
            preloads.Release("stage-a");
            Assert.CatchAsync<OperationCanceledException>(async () => await abandoned);
            var next = new DeferredLoad();
            Task reentry = preloads.Load("stage-a", () => manager.StartOperation(next, default)).AsTask();
            old.Finish(true);
            Assert.IsTrue(old.Released);
            Assert.IsFalse(reentry.IsCompleted);
            next.Finish(true);
            Assert.IsTrue(reentry.IsCompletedSuccessfully);
            preloads.Dispose();
            Assert.IsTrue(next.Released);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OneStageOwnerReleasesAllItsWaitersWithoutReleasingOtherStages(bool finishBeforeRelease)
        {
            using var manager = new ResourceManager();
            using var preloads = new AddressablePreloadScope();
            var stage = new DeferredLoad();
            var neighbor = new DeferredLoad();
            Task first = preloads.Load("stage-a", () => manager.StartOperation(stage, default)).AsTask();
            Task second = preloads.Load("stage-a", () => throw new AssertionException("duplicate load")).AsTask();
            Task other = preloads.Load("stage-b", () => manager.StartOperation(neighbor, default)).AsTask();
            if (finishBeforeRelease)
            {
                stage.Finish(true);
                Assert.IsTrue(first.IsCompletedSuccessfully && second.IsCompletedSuccessfully);
                Task late = preloads.Load("stage-a", () => throw new AssertionException("duplicate load")).AsTask();
                Assert.IsTrue(late.IsCompletedSuccessfully);
            }

            preloads.Release("stage-a");
            if (!finishBeforeRelease)
            {
                Assert.CatchAsync<OperationCanceledException>(async () => await first);
                Assert.CatchAsync<OperationCanceledException>(async () => await second);
                stage.Finish(true);
            }
            Assert.IsTrue(stage.Released);
            Assert.IsFalse(other.IsCompleted);
            neighbor.Finish(true);
            Assert.IsTrue(other.IsCompletedSuccessfully);
            Assert.IsFalse(neighbor.Released);
            preloads.Release("stage-b");
            Assert.IsTrue(neighbor.Released);
        }

        [Test]
        public void DestroyDuringInitializationCancelsWaitersAndPreventsFurtherAcquisition()
        {
            using var manager = new ResourceManager();
            using var preloads = new AddressablePreloadScope();
            var init = new DeferredLoad();
            int labelsStarted = 0;
            async Task Boot()
            {
                await preloads.Load("initialize", () => manager.StartOperation(init, default));
                labelsStarted++;
                await preloads.Load("label", () => manager.CreateCompletedOperation("unused", null));
            }
            Task boot = Boot();
            preloads.Dispose();
            init.Finish(true);
            Assert.CatchAsync<OperationCanceledException>(async () => await boot);
            Assert.AreEqual(0, labelsStarted);
            Assert.IsTrue(init.Released);
            Assert.CatchAsync<OperationCanceledException>(async () => await preloads.Load("late", () => throw new AssertionException("late load")));
        }
    }
}
