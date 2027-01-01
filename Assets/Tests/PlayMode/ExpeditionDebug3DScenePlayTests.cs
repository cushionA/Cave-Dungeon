#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionDebug3DScenePlayTests
    {
        private const string k_Entry = "Assets/Scenes/ExpeditionDebug3DScene.unity";
        private const string k_Mock = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private readonly HashSet<GameObject> _existingSaves = new();
        private ExpeditionDebug3D _debug;
        private CharacterActor3D _knight;
        private Scene _initial;
        private ExpeditionMock3DScenePlayTests.ModalTestInput _routing;
        private Keyboard _keyboard;
        private Mouse _mouse;

        [UnitySetUp]
        public IEnumerator StartDebugExpedition()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _initial = SceneManager.GetActiveScene();
            _existingSaves.UnionWith(ExpeditionEvent3DScenePlayTests.VendorSaveRoots());
            _routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _mouse = InputSystem.AddDevice<Mouse>();
            yield return TestSceneHelper.LoadEditorScene(k_Entry);
            yield return null;
            _debug = ExpeditionDebug3D.Instance;
            Assert.IsNotNull(_debug);
            yield return new WaitUntil(() => _debug.IsReady, System.TimeSpan.FromSeconds(30),
                () => Assert.Fail(_debug.Status));
            Scene world = SceneManager.GetActiveScene();
            Assert.AreEqual(k_Mock, world.path);
            _knight = GameManager.LevelStreaming.FindPersistentKnight(world);
            Assert.IsNotNull(_knight);
            yield return new WaitForFixedUpdate();
        }

        [UnityTearDown]
        public IEnumerator UnloadDebugExpedition()
        {
            if (_initial.isLoaded) { SceneManager.SetActiveScene(_initial); }
            if (_debug != null) { Object.Destroy(_debug.gameObject); }
            yield return null;
            foreach (string path in new[] { "Assets/Scenes/ExpeditionEchoGrotto3D.unity",
                "Assets/Scenes/StreamingAreaA3DTestScene.unity", "Assets/Scenes/StreamingAreaB3DTestScene.unity",
                k_Mock, "Assets/Scenes/ExpeditionTitle.unity", k_Entry })
            {
                Scene scene = SceneManager.GetSceneByPath(path);
                if (scene.isLoaded) { yield return SceneManager.UnloadSceneAsync(scene); }
            }
            foreach (GameObject root in ExpeditionEvent3DScenePlayTests.VendorSaveRoots())
            {
                if (!_existingSaves.Contains(root)) { Object.Destroy(root); }
            }
            _existingSaves.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
            if (_keyboard != null && _keyboard.added) { InputSystem.RemoveDevice(_keyboard); }
            if (_mouse != null && _mouse.added) { InputSystem.RemoveDevice(_mouse); }
            _routing?.Dispose();
        }

        [UnityTest]
        public IEnumerator DebugCommands_OptInSuppliesAndSave_UseCurrentKnightAndPrivateStore()
        {
            Assert.IsFalse(_debug.TryRun("missing"));
            Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked("goblin-engineer"));
            int before = GameManager.Currency.Balance;
            Run("funds");
            Assert.AreEqual(before + 500, GameManager.Currency.Balance);
            Run("allies");
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked("goblin-engineer"));
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked("cave-sentinel"));
            int level = GameManager.PlayerLevel.Level;
            Run("level");
            Assert.AreEqual(level + 1, GameManager.PlayerLevel.Level);
            Run("items");
            Run("gear");
            Run("gear");
            PlayerCombatLoadout3D loadout = _knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.IsTrue(loadout.Shields.All(item => loadout.OwnsShield(item.ItemId)));
            Assert.IsFalse(loadout.Spells.Any(item => loadout.OwnsSpell(item.ItemId)));
            Assert.AreEqual(1, GameManager.Inventory.GetCount(4244, ItemCategory.CompanionMagic));
            Run("sustain");
            Run("weaken");
            Assert.AreEqual(GameManager.Data.GetVitalLimits(_knight.Actor.Hash).maxHp / 4,
                GameManager.Data.GetResources(_knight.Actor.Hash).currentHp);
            Run("poison");
            Assert.IsTrue(GameManager.StatusEffects.Store.IsActive(_knight.Actor.Hash, StatusEffectId.Poison));
            Run("recover");
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(_knight.Actor.Hash, StatusEffectId.Poison));
            yield return Jump("camp");
            ExpeditionSavePoint3D camp = _knight.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<ExpeditionSavePoint3D>()).Single();
            Assert.AreSame(_debug.Store, camp.Store);
            Run("save");
            Assert.IsTrue(_debug.Store.HasSlotFile(GameManager.Saves.ActiveSlotIndex));
            int saved = GameManager.Currency.Balance;
            Run("funds");
            Run("load");
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.AreEqual(saved, GameManager.Currency.Balance);
        }

        [UnityTest]
        public IEnumerator DebugJump_AllCampStations_HaveWalkableLandings()
        {
            foreach (ExpeditionDebug3D.Station station in _debug.Stations)
            {
                if (station.zone == ExpeditionDebug3D.Zone.Camp) { yield return Jump(station.id); }
            }
        }

        [UnityTest]
        public IEnumerator DebugJump_FromCampThroughStreamedRoomsAndBack_ActivatesFloorAndPreservesActor()
        {
            ActorRef original = _knight.Actor;
            foreach (string id in new[] { "passage", "winch", "grotto", "camp" })
            {
                yield return Jump(id);
                Assert.AreEqual(original, _knight.Actor);
                ExpeditionDebug3D.Station station = _debug.Stations.Single(point => point.id == id);
                Assert.AreEqual(station.AreaPath ?? k_Mock, _knight.Motor.Ground.Surface.gameObject.scene.path);
                LevelStreamingOrchestrator areas = GameManager.LevelStreaming.Orchestrator;
                Assert.AreEqual(station.AreaPath ?? areas.PersistentScene, areas.ActiveScene);
            }
        }

        [UnityTest]
        public IEnumerator DebugJump_BridgeRetreatAndBoss_ActivateSeparateEncounters()
        {
            Assert.IsFalse(_debug.TryRun("phase"));
            Run("army");
            yield return Jump("bridge");
            Scene world = _knight.gameObject.scene;
            Assert.IsTrue(EncounterSession3D.IsRunningIn(world));
            yield return Jump("camp");
            Assert.IsFalse(EncounterSession3D.IsRunningIn(world));
            yield return Jump("captain");
            Assert.IsTrue(EncounterSession3D.IsRunningIn(world));
            yield return Jump("boss");
            BossEncounter3D boss = world.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<BossEncounter3D>()).Single();
            Assert.IsTrue(boss.IsRunning);
            Run("phase");
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, boss.CurrentPhase);
            Run("finish");
            Assert.AreEqual(1, GameManager.Data.GetResources(boss.ActiveBoss.Actor.Hash).currentHp);
            yield return Jump("camp");
            Assert.IsFalse(EncounterSession3D.IsRunningIn(world));
        }

        [UnityTest]
        public IEnumerator DebugCommands_Restart_RetiresWorldWithANewPrivateStore()
        {
            SaveDataStore before = _debug.Store;
            Run("restart");
            yield return new WaitUntil(() => GameManager.Instance == null && !_debug.IsReady, System.TimeSpan.FromSeconds(20),
                () => Assert.Fail(_debug.Status));
            Assert.AreNotSame(before, _debug.Store);
            Assert.AreEqual(ExpeditionSceneLoading.TitlePath, SceneManager.GetActiveScene().path);
        }

        private IEnumerator Jump(string id)
        {
            yield return new WaitUntil(() => _debug.IsReady, System.TimeSpan.FromSeconds(15), () => Assert.Fail(_debug.Status));
            Run(id);
            Assert.IsFalse(_debug.TryRun("camp"));
            yield return new WaitUntil(() => !_debug.IsMoving, System.TimeSpan.FromSeconds(20), () => Assert.Fail(_debug.Status));
            Assert.AreEqual(id, _debug.LastLanding, _debug.Status);
            Vector3 target = _debug.Stations.Single(point => point.id == id).feet;
            Assert.That((_knight.Motor.FeetPosition - target).sqrMagnitude, Is.LessThan(.25f), _debug.Status);
            Assert.IsTrue(_knight.Motor.IsGrounded, id);
        }

        private void Run(string id) => Assert.IsTrue(_debug.TryRun(id), _debug.Status);
    }
}
#endif
