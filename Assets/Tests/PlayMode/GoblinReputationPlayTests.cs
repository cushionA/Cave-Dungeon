#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed class GoblinReputationPlayTests
    {
        private GameObject _root;
        private Scene _room;
        private Component _trial;
        private PanelSettings _panel;
        private CombatLineDisplay3D _lines;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            _root = new GameObject("Goblin trial");
            _root.SetActive(false);
            _panel = ScriptableObject.CreateInstance<PanelSettings>();
            _root.AddComponent<UIDocument>().panelSettings = _panel;
            _lines = _root.AddComponent<CombatLineDisplay3D>();
            // Love/Hate と試行用のコンポーネントは Assembly-CSharp にある。
            Type type = Type.GetType("Game.Runtime.GoblinReputationTrial, Assembly-CSharp");
            Assert.IsNotNull(type);
            _trial = _root.AddComponent(type);
            _root.SetActive(true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_room.IsValid() && _room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            Object.Destroy(_root);
            Object.Destroy(_panel);
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private void Run(string action) => _trial.GetType().GetMethod(action).Invoke(_trial, null);
        private float Read(string name) => (float)_trial.GetType().GetProperty(name).GetValue(_trial);

        [Test]
        public void Rescue_OnlyWitnessesReactUntilTheRumorIsShared()
        {
            Run("Rescue");
            Assert.Greater(Read("Patient"), Read("Witness"));
            Assert.Greater(Read("Sister"), Read("Witness"), "同じ親しさでも思いやりの強さが違う");
            Assert.Greater(Read("Witness"), 0);
            Assert.Zero(Read("Listener"));
            Assert.AreEqual("シスター", _lines.ShownSpeaker);
            StringAssert.Contains("助け", _lines.ShownText);
            Run("Tell");
            float heard = Read("Listener");
            Assert.That(heard, Is.GreaterThan(0).And.LessThan(Read("Witness")));
            Run("Tell");
            Assert.AreEqual(heard, Read("Listener"));
        }

        [UnityTest]
        public IEnumerator Attack_DoesNotChangeSummonUnlocksOrConfusion()
        {
            var info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D guard = TestSceneHelper.CreateActor3D(info, Vector3.zero);
            try
            {
                yield return null;
                Assert.IsTrue(GameManager.StatusEffects.Apply(guard.Actor.Hash,
                    new StatusEffectInfo { effect = StatusEffectId.Confusion, duration = 5f }));
                Run("Attack");
                Assert.Less(Read("Patient"), Read("Witness"));
                Assert.Less(Read("Sister"), 0);
                Assert.Less(Read("Witness"), 0);
                StringAssert.Contains("傷", _lines.ShownText);
                Run("Tell");
                Assert.That(Read("Listener"), Is.GreaterThan(Read("Witness")).And.LessThan(0));
                Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(guard.Actor.Hash).Belong);
                Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked("engineer"));
                Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("rescue",
                    new[] { new ExpeditionAidUnlocks.Completion("rescue", "engineer") }));
                GameManager.StatusEffects.Tick(6f);
                Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(guard.Actor.Hash).Belong);
                Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked("engineer"));
                Assert.Less(Read("Patient"), 0);
            }
            finally
            {
                Object.Destroy(guard.gameObject);
                Object.Destroy(info);
            }
        }

        [UnityTest]
        public IEnumerator ExpiredMemory_CannotSpreadButReputationRemains()
        {
            _trial.GetType().GetField("memorySeconds").SetValue(_trial, 0.01f);
            Run("Rescue");
            Assert.Greater(Read("Mood"), 0);
            yield return new WaitForSeconds(0.05f);
            Run("Tell");
            Assert.Zero(Read("Listener"));
            Assert.Zero(Read("Mood"));
            Assert.Greater(Read("Witness"), 0);
        }

        [UnityTest]
        public IEnumerator UnloadingRoom_RestoresReputationWithoutTransmittingAnOldRumor()
        {
            _room = SceneManager.CreateScene("Goblin trial room");
            SceneManager.MoveGameObjectToScene(_root, _room);
            Run("Rescue");
            var saved = ((ISaveable)_trial).Serialize();
            float witness = Read("Witness");
            Type type = _trial.GetType();
            yield return SceneManager.UnloadSceneAsync(_room);
            Assert.IsTrue(_trial == null);

            _room = SceneManager.CreateScene("Goblin trial room");
            _root = new GameObject("Reentered room");
            SceneManager.MoveGameObjectToScene(_root, _room);
            _trial = _root.AddComponent(type);
            yield return null;
            ((ISaveable)_trial).Deserialize(saved);
            Run("Rescue");
            Run("Tell");
            Assert.AreEqual(witness, Read("Witness"));
            Assert.Zero(Read("Listener"));
            Assert.Zero(Read("Mood"));
        }

        [Test]
        public void ReentryAndDiskLoad_RestoreReputationOnlyAndRejectReplays()
        {
            string path = Path.Combine(Path.GetTempPath(), "GoblinTrial-" + Guid.NewGuid().ToString("N"));
            var saves = new SaveManager();
            try
            {
                var store = new SaveDataStore(path);
                saves.Save(1);
                saves.Register((ISaveable)_trial);
                Run("Rescue");
                Run("Tell");
                float direct = Read("Witness");
                float heard = Read("Listener");
                Assert.Greater(heard, 0);
                Assert.IsTrue(store.TryWriteToDisk(saves.Save(0)));
                _root.SetActive(false);
                _root.SetActive(true);
                Run("Rescue");
                Assert.AreEqual(direct, Read("Witness"));
                Assert.IsTrue(saves.Load(1));
                Assert.Zero(Read("Witness"));
                Run("Attack");
                Assert.Less(Read("Mood"), 0);
                saves.SetSlotData(0, store.ReadFromDisk(0));
                Assert.IsTrue(saves.Load(0));
                Assert.Zero(Read("Mood"));
                Assert.IsFalse(_lines.IsShowing);
                Run("Rescue");
                Run("Tell");
                Assert.AreEqual(direct, Read("Witness"));
                Assert.AreEqual(heard, Read("Listener"));
                Assert.IsFalse(_lines.IsShowing);
            }
            finally
            {
                saves.Dispose();
                if (Directory.Exists(path)) { Directory.Delete(path, true); }
            }
        }
    }
}
#endif
