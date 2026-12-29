using System.Collections.Generic;
using NUnit.Framework;
using R3;
using Game.Core;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// LevelStreaming Runtime橋渡しテスト。
    /// LevelStreamingOrchestratorの状態管理・キュー処理・イベント発火を検証する。
    /// </summary>
    [TestFixture]
    public class LevelStreamingRuntimeTests
    {
        private GameEvents _events;
        private LevelStreamingOrchestrator _orchestrator;
        private string _lastLoadedScene;
        private string _lastUnloadedScene;
        private int _loadCallCount;
        private int _unloadCallCount;

        [SetUp]
        public void SetUp()
        {
            _events = new GameEvents();
            _lastLoadedScene = null;
            _lastUnloadedScene = null;
            _loadCallCount = 0;
            _unloadCallCount = 0;

            _orchestrator = new LevelStreamingOrchestrator(
                "PersistentScene",
                _events,
                (sceneName) =>
                {
                    _lastLoadedScene = sceneName;
                    _loadCallCount++;
                },
                (sceneName) =>
                {
                    _lastUnloadedScene = sceneName;
                    _unloadCallCount++;
                }
            );
        }

        [TearDown]
        public void TearDown()
        {
            _events.Dispose();
        }

        [Test]
        public void Orchestrator_RetreatDuringLoad_ReleasesLateArrivalWithoutChangingMap()
        {
            string arrival = null;
            _orchestrator.OnAreaLoadCompleted += area => arrival = area;
            Assert.IsTrue(_orchestrator.RequestAreaLoad("Area_Forest"));
            _orchestrator.ProcessQueue();
            _orchestrator.RetreatFromPendingArea("Area_Forest", "PersistentScene");
            _orchestrator.NotifyLoadComplete("Area_Forest");
            Assert.IsNull(arrival);
            Assert.AreEqual("PersistentScene", _orchestrator.ActiveScene);
            Assert.IsFalse(_orchestrator.IsAvailableArea("Area_Forest"));
            _orchestrator.ProcessQueue();
            Assert.AreEqual("Area_Forest", _lastUnloadedScene);
            _orchestrator.NotifyUnloadComplete("Area_Forest");
            Assert.IsFalse(_orchestrator.IsLoaded("Area_Forest"));
        }

        [Test]
        public void Orchestrator_LoadCompletesBetweenLastStayAndExit_RestoresRetainedArea()
        {
            Assert.IsTrue(_orchestrator.RequestAreaLoad("Area_Forest"));
            _orchestrator.ProcessQueue();
            Assert.IsTrue(_orchestrator.IsAreaLoadPending("Area_Forest"));
            _orchestrator.NotifyLoadComplete("Area_Forest");
            _orchestrator.RetreatFromPendingArea("Area_Forest", "PersistentScene");
            Assert.AreEqual("PersistentScene", _orchestrator.ActiveScene);
            Assert.AreEqual("Area_Forest", _lastUnloadedScene);
            _orchestrator.NotifyUnloadComplete("Area_Forest");
            Assert.IsFalse(_orchestrator.IsLoaded("Area_Forest"));
        }

        [Test]
        public void Orchestrator_ReenterBeforeRetreatedLoadCompletes_ReusesTheLoad()
        {
            Assert.IsTrue(_orchestrator.RequestAreaLoad("Area_Forest"));
            _orchestrator.ProcessQueue();
            _orchestrator.RetreatFromPendingArea("Area_Forest", "PersistentScene");
            Assert.IsTrue(_orchestrator.RequestAreaLoad("Area_Forest"));
            _orchestrator.NotifyLoadComplete("Area_Forest");
            _orchestrator.ProcessQueue();
            Assert.AreEqual("Area_Forest", _orchestrator.ActiveScene);
            Assert.AreEqual(1, _loadCallCount);
            Assert.AreEqual(0, _unloadCallCount);
        }

        [Test]
        public void Orchestrator_RequestAreaLoad_CallsLoadCallback()
        {
            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.ProcessQueue();

            Assert.AreEqual("Area_Forest", _lastLoadedScene);
            Assert.AreEqual(1, _loadCallCount);
        }

        [Test]
        public void Orchestrator_RequestAreaLoad_FiresSceneLoadStartedEvent()
        {
            string firedScene = null;
            _events.OnSceneLoadStarted.Subscribe(s => firedScene = s);

            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.ProcessQueue();

            Assert.AreEqual("Area_Forest", firedScene);
        }

        [Test]
        public void Orchestrator_CompleteLoad_FiresSceneLoadCompletedAndAreaTransition()
        {
            string completedScene = null;
            (string from, string to) areaTransition = (null, null);
            _events.OnSceneLoadCompleted.Subscribe(s => completedScene = s);
            _events.OnAreaTransition.Subscribe(t => areaTransition = t);

            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("Area_Forest");

            Assert.AreEqual("Area_Forest", completedScene);
            Assert.AreEqual("PersistentScene", areaTransition.from);
            Assert.AreEqual("Area_Forest", areaTransition.to);
        }

        [Test]
        public void Orchestrator_RequestAreaUnload_CallsUnloadCallback()
        {
            // まずロード完了させてからアンロード
            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("Area_Forest");

            // 新しいエリアをアクティブにする
            _orchestrator.RequestAreaLoad("Area_Cave");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("Area_Cave");

            // 古いエリアをアンロード
            _orchestrator.RequestAreaUnload("Area_Forest");

            Assert.AreEqual("Area_Forest", _lastUnloadedScene);
            Assert.AreEqual(1, _unloadCallCount);
        }

        [Test]
        public void Orchestrator_RequestAreaUnload_ActiveScene_DoesNotUnload()
        {
            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("Area_Forest");

            bool result = _orchestrator.RequestAreaUnload("Area_Forest");

            Assert.IsFalse(result);
            Assert.AreEqual(0, _unloadCallCount);
        }

        [Test]
        public void Orchestrator_CompleteUnload_ReturnsToIdle()
        {
            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("Area_Forest");

            _orchestrator.RequestAreaLoad("Area_Cave");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("Area_Cave");

            _orchestrator.RequestAreaUnload("Area_Forest");
            _orchestrator.NotifyUnloadComplete("Area_Forest");

            Assert.AreEqual(StreamingState.Idle, _orchestrator.State);
            Assert.IsFalse(_orchestrator.IsLoaded("Area_Forest"));
        }

        [Test]
        public void Orchestrator_MultipleLoadRequests_ProcessedSequentially()
        {
            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.RequestAreaLoad("Area_Cave");

            // 1回目のProcessQueueで最初だけ処理
            _orchestrator.ProcessQueue();
            Assert.AreEqual("Area_Forest", _lastLoadedScene);
            Assert.AreEqual(1, _loadCallCount);

            // ロード完了前に2回目はスキップ（Loading状態中）
            _orchestrator.ProcessQueue();
            Assert.AreEqual(1, _loadCallCount, "Loading中はキューを進めない");

            // 完了後に次を処理
            _orchestrator.NotifyLoadComplete("Area_Forest");
            _orchestrator.ProcessQueue();
            Assert.AreEqual("Area_Cave", _lastLoadedScene);
            Assert.AreEqual(2, _loadCallCount);
        }

        [Test]
        public void Orchestrator_DuplicateLoadRequest_Ignored()
        {
            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("Area_Forest");

            bool result = _orchestrator.RequestAreaLoad("Area_Forest");

            Assert.IsFalse(result);
        }

        [Test]
        public void AreaAliases_PreservePublicNamesEventsAndRestoredFlagKeys()
        {
            const string homePath = "Assets/Home.unity";
            const string cavePath = "Assets/Cave.unity";
            const string otherCavePath = "Assets/Other/Cave.unity";
            string Key(string name) => name == "Home" ? homePath : name == "Cave" ? cavePath : name;
            var flags = new FlagManager();
            var oldFlags = new FlagManager();
            oldFlags.SwitchMap("Home");
            oldFlags.SetLocalFlag("door-open", true);
            oldFlags.SwitchMap("Cave");
            oldFlags.SetLocalFlag("chest-open", true);
            oldFlags.SwitchMap(otherCavePath);
            oldFlags.SetLocalFlag("other-door", true);
            ((ISaveable)flags).Deserialize(((ISaveable)oldFlags).Serialize());

            var loads = new List<string>();
            var arrivals = new List<string>();
            var transitions = new List<(string, string)>();
            var streaming = new LevelStreamingOrchestrator("Home", _events, loads.Add, _ => { }, Key);
            _events.OnAreaTransition.Subscribe(transitions.Add);
            streaming.OnAreaLoadCompleted += arrivals.Add;
            streaming.AttachFlagManager(flags);
            Assert.AreEqual("Home", streaming.PersistentScene);
            Assert.IsTrue(flags.GetLocalFlag("door-open"));
            Assert.IsTrue(streaming.RequestAreaLoad("Cave"));
            Assert.IsFalse(streaming.RequestAreaLoad(cavePath));
            streaming.ProcessQueue();
            streaming.NotifyLoadComplete(cavePath);
            Assert.AreEqual("Cave", streaming.ActiveScene);
            Assert.AreEqual("Cave", flags.CurrentMapId);
            Assert.IsTrue(flags.GetLocalFlag("chest-open"));

            Assert.IsTrue(streaming.RequestAreaLoad(otherCavePath));
            streaming.ProcessQueue();
            streaming.NotifyLoadComplete(otherCavePath);
            Assert.IsTrue(flags.GetLocalFlag("other-door"));
            Assert.IsFalse(flags.GetLocalFlag("chest-open"));
            Assert.IsTrue(streaming.TryActivateLoadedArea(homePath));
            Assert.AreEqual("Home", flags.CurrentMapId);
            Assert.IsTrue(flags.GetLocalFlag("door-open"));
            Assert.That(loads, Is.EqualTo(new[] { "Cave", otherCavePath }));
            Assert.That(arrivals, Is.EqualTo(loads));
            Assert.That(transitions, Is.EqualTo(new[] { ("Home", "Cave"), ("Cave", otherCavePath), (otherCavePath, "Home") }));
        }

        [Test]
        public void RefusedUnload_PreservesResidencyAndSendsNoCleanup()
        {
            bool ownsArea = false;
            var departures = new List<string>();
            var streaming = new LevelStreamingOrchestrator("Home", _events, _ => { }, null, null, _ => ownsArea);
            streaming.OnAreaUnloadCompleted += departures.Add;
            Assert.IsTrue(streaming.RequestAreaLoad("A"));
            streaming.ProcessQueue();
            streaming.NotifyLoadComplete("A");
            Assert.IsTrue(streaming.TryActivateLoadedArea("Home"));

            Assert.IsFalse(streaming.RequestAreaUnload("A"));
            Assert.IsTrue(streaming.IsAvailableArea("A"));
            Assert.AreEqual(StreamingState.Loaded, streaming.State);
            Assert.That(departures, Is.Empty);
            ownsArea = true;
            Assert.IsTrue(streaming.RequestAreaUnload("A"));
            streaming.NotifyUnloadComplete("A");
            Assert.That(departures, Is.EqualTo(new[] { "A" }));
        }

        [Test]
        public void OrdinaryUnload_ReversalQueuesOneReloadAfterCompletion()
        {
            _orchestrator.RequestAreaLoad("A");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("A");
            _orchestrator.RequestAreaLoad("B");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("B");
            Assert.IsTrue(_orchestrator.RequestAreaUnload("A"));
            Assert.IsTrue(_orchestrator.RequestAreaLoad("A"));
            Assert.IsFalse(_orchestrator.RequestAreaLoad("A"));
            _orchestrator.ProcessQueue();
            Assert.AreEqual(2, _loadCallCount);

            _orchestrator.NotifyUnloadComplete("A");
            _orchestrator.ProcessQueue();
            Assert.AreEqual("A", _lastLoadedScene);
            Assert.AreEqual(3, _loadCallCount);
            _orchestrator.NotifyLoadComplete("A");
            Assert.AreEqual("A", _orchestrator.ActiveScene);
        }

        [Test]
        public void Orchestrator_UnloadPersistentScene_Blocked()
        {
            bool result = _orchestrator.RequestAreaUnload("PersistentScene");

            Assert.IsFalse(result);
            Assert.AreEqual(0, _unloadCallCount);
        }

        [Test]
        public void Orchestrator_ActiveScene_UpdatesAfterLoad()
        {
            Assert.AreEqual("PersistentScene", _orchestrator.ActiveScene);

            _orchestrator.RequestAreaLoad("Area_Forest");
            _orchestrator.ProcessQueue();
            _orchestrator.NotifyLoadComplete("Area_Forest");

            Assert.AreEqual("Area_Forest", _orchestrator.ActiveScene);
        }
    }
}
