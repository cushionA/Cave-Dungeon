#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Assemblies;
using UnityEngine.AddressableAssets;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.ResourceManagement;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    internal sealed class FailedAddressableSceneLoad : AsyncOperationBase<SceneInstance>
    {
        internal const string ErrorMessage = "Addressable scene provider failed";
        internal bool Released { get; private set; }
        protected override void Execute() { }
        protected override void Destroy() => Released = true;
        internal void Fail() => Complete(default, false, ErrorMessage);
    }

    public sealed class ExpeditionEvent3DScenePlayTests
    {
        private const string k_MockScene = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const string k_EventScene = "Assets/Scenes/ExpeditionEvent3DScene.unity";
        private const string k_CompletionFlag = "expedition.mock.mine-seal-opened";
        private readonly HashSet<GameObject> _existingVendorSaves = new HashSet<GameObject>();
        private Scene _previous;
        private Scene _mock;
        private string _saveDirectory;
        private ExpeditionEventEntry3D _entry;
        private Gamepad _pad;
        private float _originalTimeScale;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _originalTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            _previous = SceneManager.GetActiveScene();
            TestSceneHelper.Cleanup();
            yield return null;
            _existingVendorSaves.Clear();
            _existingVendorSaves.UnionWith(VendorSaveRoots());
            _pad = InputSystem.AddDevice<Gamepad>();
            _saveDirectory = Path.Combine(Application.temporaryCachePath, nameof(ExpeditionEvent3DScenePlayTests),
                Guid.NewGuid().ToString("N"));
            var store = new SaveDataStore(_saveDirectory);
            void Configure(Scene scene, LoadSceneMode _)
            {
                if (scene.path != k_MockScene) { return; }
                _mock = scene;
                UseSaveStore(scene, store);
                Assert.IsTrue(SceneManager.SetActiveScene(scene));
            }

            SceneManager.sceneLoaded += Configure;
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_MockScene, new LoadSceneParameters(LoadSceneMode.Additive));
                yield return new WaitForFixedUpdate();
            }
            finally { SceneManager.sceneLoaded -= Configure; }
            Assert.IsFalse(EncounterSession3D.IsRunningIn(_mock), "モックのボス戦はボス部屋に入るまで始まらない");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_entry != null && _entry.IsPlaying)
            {
                _entry.Skip();
                float deadline = Time.realtimeSinceStartup + 4f;
                while (_entry.IsPlaying && Time.realtimeSinceStartup < deadline) { yield return null; }
            }
            // Quest Machine releases its global restore guard over render frames while its scene is still loaded.
            yield return null;
            yield return null;
            yield return null;
            if (_previous.isLoaded) { SceneManager.SetActiveScene(_previous); }
            Scene playback = SceneManager.GetSceneByPath(k_EventScene);
            if (playback.isLoaded) { yield return SceneManager.UnloadSceneAsync(playback); }
            if (_mock.isLoaded) { yield return SceneManager.UnloadSceneAsync(_mock); }
            foreach (GameObject root in VendorSaveRoots())
            {
                if (!_existingVendorSaves.Contains(root)) { Object.Destroy(root); }
            }
            _existingVendorSaves.Clear();
            Time.timeScale = _originalTimeScale;
            TestSceneHelper.Cleanup();
            yield return null;
            if (_pad != null && _pad.added) { InputSystem.RemoveDevice(_pad); }
            _pad = null;
            if (Directory.Exists(_saveDirectory)) { Directory.Delete(_saveDirectory, recursive: true); }
        }

        [UnityTest]
        public IEnumerator NextCycle_MouseClicksOpenCancelAndConfirmWithoutStartingAnAttack()
        {
            InputSettings.EditorInputBehaviorInPlayMode route = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSettings.BackgroundBehavior focus = InputSystem.settings.backgroundBehavior;
            bool background = Application.runInBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            Application.runInBackground = true;
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            SaveDataStore store = new SaveDataStore(_saveDirectory);
            Scene source = _mock;
            void RecordNextScene(Scene scene, LoadSceneMode mode)
            {
                if (mode != LoadSceneMode.Single || scene.path != k_MockScene) { return; }
                _mock = scene;
                _previous = SceneManager.CreateScene("Next cycle mouse test cleanup");
                UseSaveStore(scene, store);
            }
            SceneManager.sceneLoaded += RecordNextScene;
            try
            {
                CharacterActor3D knight = FindRoot(_mock, "[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
                ActorRef originalKnight = knight.Actor;
                knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                ExpeditionNextPlaythroughPanel panel = FindRoot(_mock, "Expedition next playthrough").GetComponent<ExpeditionNextPlaythroughPanel>();
                panel.MarkCampaignCleared();
                VisualElement root = panel.GetComponent<UIDocument>().rootVisualElement;
                Button open = root.Q<Button>("next-cycle-open");
                Button confirm = root.Q<Button>("next-cycle-confirm");
                Button cancel = root.Q<Button>("next-cycle-cancel");
                int attacks = 0;
                using IDisposable listener = GameManager.Events.OnActionExecution.Subscribe(signal =>
                {
                    if (signal.kind == ActionSignalKind.Started && signal.execution.ownerRef == originalKnight) { attacks++; }
                });
                yield return WaitFor(() => open.worldBound.width > 0 && open.resolvedStyle.display == DisplayStyle.Flex, "Cycle button not displayed.");
                yield return null;
                yield return null;
                yield return ClickMouse(mouse, ButtonPosition(open));
                yield return WaitFor(() => confirm.resolvedStyle.display == DisplayStyle.Flex,
                    $"Open did not receive the mouse click. Button bounds={open.worldBound}, picked={open.panel.Pick(open.worldBound.center)?.name}, mouse={mouse.position.ReadValue()}.");
                Assert.AreEqual(0, attacks);
                yield return ClickMouse(mouse, ButtonPosition(cancel));
                Assert.AreEqual(DisplayStyle.None, confirm.resolvedStyle.display);
                Assert.AreEqual(0, attacks);
                Assert.AreEqual(1, GameManager.Playthrough.CycleNumber);
                Assert.IsFalse(store.HasSlotFile(GameManager.Saves.ActiveSlotIndex));
                yield return ClickMouse(mouse, new Vector2(Screen.width * .5f, Screen.height * .5f));
                Assert.AreEqual(1, attacks, "A click outside the controls must still attack.");
                yield return new WaitForSeconds(1f);
                yield return ClickMouse(mouse, ButtonPosition(open));
                yield return ClickMouse(mouse, ButtonPosition(confirm));
                yield return WaitFor(() => _mock != source && _mock.isLoaded, "Confirm must start the next expedition.");
                Assert.AreEqual(1, attacks, "Open and confirm must not add an attack to the field click.");
                Assert.AreEqual(2, GameManager.Playthrough.CycleNumber);
            }
            finally
            {
                SceneManager.sceneLoaded -= RecordNextScene;
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.editorInputBehaviorInPlayMode = route;
                InputSystem.settings.backgroundBehavior = focus;
                Application.runInBackground = background;
            }
        }

        internal static Vector2 ButtonPosition(Button button)
        {
            Vector2 center = button.worldBound.center;
            Vector2 top = RuntimePanelUtils.ScreenToPanel(button.panel, Vector2.zero);
            Vector2 bottom = RuntimePanelUtils.ScreenToPanel(button.panel, new Vector2(Screen.width, Screen.height));
            return new Vector2((center.x - top.x) * Screen.width / (bottom.x - top.x),
                Screen.height - (center.y - top.y) * Screen.height / (bottom.y - top.y));
        }

        internal static IEnumerator ClickMouse(Mouse mouse, Vector2 position)
        {
            MouseState state = new MouseState { position = position };
            InputSystem.QueueStateEvent(mouse, state);
            InputSystem.Update();
            yield return null;
            InputSystem.QueueStateEvent(mouse, state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
            InputSystem.Update();
            yield return null;
            yield return new WaitForFixedUpdate();
            InputSystem.QueueStateEvent(mouse, state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left, false));
            InputSystem.Update();
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator AuthoredMemorial_RejectsEntryDuringEncounter()
        {
            var entry = FindRoot(_mock, "Expedition event entrance").GetComponent<ExpeditionEventEntry3D>();
            var boss = FindRoot(_mock, "Cave Sentinel encounter").GetComponent<BossEncounter3D>();
            Assert.IsTrue(boss.TryStartEncounter());
            Assert.IsFalse(entry.TryPlay());
            Assert.IsFalse(entry.IsPlaying);
            boss.AbortEncounter();
            yield return null;
            Assert.IsFalse(entry.HasCompleted);
        }

        [UnityTest]
        public IEnumerator AuthoredMemorial_WhenTimelineFinishes_RestoresGameplayForTheSameKnightOnce()
        {
            yield return VerifyEvent(skip: false);
        }

        [UnityTest]
        public IEnumerator AuthoredMemorial_WhenSkipped_RestoresGameplayAndDoesNotReplay()
        {
            yield return VerifyEvent(skip: true);
        }

        [UnityTest]
        public IEnumerator AuthoredMemorial_DisablingTheEntranceDuringLoadUnloadsTheLateScene()
        {
            CharacterActor3D knight = FindRoot(_mock, "[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            PlayerInput input = knight.GetComponent<PlayerInput>();
            Camera gameplayCamera = input.camera;
            InputActionMap playerMap = input.currentActionMap;
            _entry = FindRoot(_mock, "Expedition event entrance").GetComponent<ExpeditionEventEntry3D>();
            Scene lateArrival = default;
            bool arrived = false;

            void CloseDuringActivation(Scene scene, LoadSceneMode mode)
            {
                if (mode != LoadSceneMode.Additive
                    || !string.Equals(scene.path, k_EventScene, StringComparison.OrdinalIgnoreCase)) { return; }
                lateArrival = scene;
                arrived = true;
                _entry.enabled = false;
            }

            SceneManager.sceneLoaded += CloseDuringActivation;
            try
            {
                Assert.IsTrue(_entry.TryPlay());
                Assert.IsFalse(input.inputIsActive);
                yield return WaitFor(() => arrived && !_entry.IsPlaying,
                    "Closing at activation must release the exact event scene.");
            }
            finally { SceneManager.sceneLoaded -= CloseDuringActivation; }

            Assert.IsFalse(lateArrival.isLoaded);
            Assert.IsFalse(_entry.HasCompleted);
            Assert.IsTrue(gameplayCamera.isActiveAndEnabled);
            Assert.IsTrue(input.inputIsActive);
            Assert.AreSame(playerMap, input.currentActionMap);
        }

        [UnityTest]
        public IEnumerator AuthoredMemorial_WhenAddressableSceneLoadFails_ReleasesHandleAndRestoresInput()
        {
            CharacterActor3D knight = FindRoot(_mock, "[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            PlayerInput input = knight.GetComponent<PlayerInput>();
            InputActionMap playerMap = input.currentActionMap;
            InputAction attack = playerMap.FindAction("Attack", throwIfNotFound: true);
            attack.Disable();
            _entry = FindRoot(_mock, "Expedition event entrance").GetComponent<ExpeditionEventEntry3D>();
            var failed = new FailedAddressableSceneLoad();
            AsyncOperationHandle<SceneInstance> load = default;
            _entry.LoadAddressableSceneForTest = _ => load = Addressables.ResourceManager.StartOperation(failed, default);
            Action<AsyncOperationHandle, Exception> previous = ResourceManager.ExceptionHandler;
            Exception providerError = null;
            ResourceManager.ExceptionHandler = (handle, error) =>
            {
                if (handle.Equals((AsyncOperationHandle)load)) { providerError = error; }
                else { previous?.Invoke(handle, error); }
            };
            try
            {
                Assert.IsTrue(_entry.TryPlay());
                Assert.IsFalse(input.inputIsActive);
                yield return WaitFor(() => load.IsValid(), "The event path must reach the Addressable scene provider.");
                failed.Fail();
                yield return WaitFor(() => !_entry.IsPlaying && failed.Released,
                    "A failed scene load must release its handle and end the event.");
            }
            finally
            {
                if (load.IsValid() && !load.IsDone) { failed.Fail(); }
                ResourceManager.ExceptionHandler = previous;
                _entry.LoadAddressableSceneForTest = null;
            }

            Assert.That(providerError?.Message, Is.EqualTo(FailedAddressableSceneLoad.ErrorMessage));
            Assert.IsFalse(load.IsValid());
            Assert.IsFalse(_entry.HasCompleted);
            Assert.IsFalse(SceneManager.GetSceneByPath(k_EventScene).isLoaded);
            Assert.IsTrue(input.camera.isActiveAndEnabled);
            Assert.IsTrue(input.inputIsActive);
            Assert.AreSame(playerMap, input.currentActionMap);
            Assert.IsFalse(attack.enabled);
            Assert.IsTrue(_entry.TryPlay(), "The failed visit must leave the entrance available for retry.");
            yield return WaitFor(() => !input.camera.enabled, "Retry must reach the authored memorial.");
            _entry.Skip();
            yield return WaitFor(() => !_entry.IsPlaying, "Retry must return to exploration.");
        }

        [UnityTest]
        public IEnumerator AuthoredMemorial_SavedVignetteFollowsTheEventCameraAndReturnsToGameplay()
        {
            using DeviceSettingsTestScope preferences = new();
            ExpeditionDeviceSettings.Vignette = true;
            ExpeditionDeviceSettings.SavePending();
            ExpeditionDeviceSettings.ResetPostEffects();
            ExpeditionDeviceSettings.Reload();
            Camera gameplay = FindRoot(_mock, "Main Camera").GetComponent<Camera>();
            float intensity = gameplay.GetComponent<ExpeditionCameraEffects3D>().VignetteIntensity;
            Assert.That(intensity, Is.Positive);
            Volume gameplayVolume = gameplay.GetComponentInChildren<Volume>();

            _entry = FindRoot(_mock, "Expedition event entrance").GetComponent<ExpeditionEventEntry3D>();
            Assert.That(_entry.TryPlay(), Is.True);
            yield return WaitFor(() => !gameplay.enabled && SceneManager.GetSceneByPath(k_EventScene).isLoaded,
                "The memorial must hand rendering to its additive event camera.");
            Scene scene = SceneManager.GetSceneByPath(k_EventScene);
            Camera playback = FindRoot(scene, "Expedition event playback").GetComponent<ExpeditionEventPlayback3D>().EventCamera;
            Assert.That(playback.isActiveAndEnabled, Is.True);
            Assert.That(playback.GetComponent<ExpeditionCameraEffects3D>().VignetteIntensity, Is.EqualTo(intensity));
            Volume eventVolume = playback.GetComponentInChildren<Volume>();
            VolumeProfile eventProfile = eventVolume.sharedProfile;
            Assert.That(eventProfile, Is.Not.SameAs(gameplayVolume.sharedProfile));
            Assert.That(eventVolume.gameObject.layer, Is.EqualTo(gameplayVolume.gameObject.layer));
            Assert.That((eventVolume.weight, gameplayVolume.weight), Is.EqualTo((1f, 1f)));
            UniversalAdditionalCameraData cameraData = playback.GetComponent<UniversalAdditionalCameraData>();
            Assert.That(cameraData.renderPostProcessing, Is.True);
            Assert.That(cameraData.volumeLayerMask.value & (1 << eventVolume.gameObject.layer), Is.Not.Zero);
            VolumeManager volumes = VolumeManager.instance;
            if (volumes.isInitialized)
            {
                VolumeStack stack = volumes.CreateStack();
                try
                {
                    volumes.Update(stack, playback.transform, cameraData.volumeLayerMask);
                    Assert.That(stack.GetComponent<Vignette>().intensity.value, Is.EqualTo(intensity));
                }
                finally { volumes.DestroyStack(stack); }
            }

            _entry.Skip();
            yield return WaitFor(() => !_entry.IsPlaying && !scene.isLoaded, "The event and its private volume must unload.");
            yield return null;
            Assert.That(!eventVolume && !eventProfile, Is.True);
            Assert.That(gameplay.isActiveAndEnabled && gameplayVolume.isActiveAndEnabled, Is.True);
            Assert.That(gameplay.GetComponent<ExpeditionCameraEffects3D>().VignetteIntensity, Is.EqualTo(intensity));
        }

        private IEnumerator VerifyEvent(bool skip)
        {
            Assert.Less(SceneUtility.GetBuildIndexByScenePath(k_EventScene), 0);
            CharacterActor3D knight = FindRoot(_mock, "[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            PlayerInput input = knight.GetComponent<PlayerInput>();
            input.SwitchCurrentControlScheme("Gamepad", _pad);
            Camera gameplayCamera = input.camera;
            Assert.IsNotNull(gameplayCamera);
            Assert.IsTrue(gameplayCamera.isActiveAndEnabled);
            InputActionMap playerMap = input.currentActionMap;
            Assert.AreEqual("Player", playerMap.name);
            InputAction jump = playerMap.FindAction("Jump", throwIfNotFound: true);
            jump.Disable();
            Assert.IsTrue(input.inputIsActive);
            ActorRef owner = knight.Actor;
            Assert.IsTrue(owner.IsValid);

            GameObject marker = FindRoot(_mock, "Expedition event entrance");
            NpcInteraction3D interaction = marker.GetComponent<NpcInteraction3D>();
            _entry = marker.GetComponent<ExpeditionEventEntry3D>();
            Assert.IsNotNull(interaction);
            Assert.IsNotNull(_entry);
            Assert.IsFalse(_entry.IsPlaying);
            Assert.IsFalse(_entry.HasCompleted);
            GameObject interactionSign = marker.transform.Find("Interaction sign").gameObject;
            Assert.IsTrue(interactionSign.activeInHierarchy);
            PlaceAtMarker(knight, marker);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(interaction.CanInteract(owner.Hash));
            GameManager.Saves.Save(0);
            Vector3 before = knight.transform.position;

            yield return HoldInteract();
            ExpeditionEventPlayback3D playback = null;
            yield return WaitFor(() =>
            {
                Scene scene = SceneManager.GetSceneByPath(k_EventScene);
                if (!scene.isLoaded) { return false; }
                playback = FindRoot(scene, "Expedition event playback").GetComponent<ExpeditionEventPlayback3D>();
                return playback != null && playback.Director != null && playback.Director.state == PlayState.Playing;
            }, "The authored interaction must start the dedicated Timeline scene.");
            Assert.AreEqual("UnityEngine.Timeline.TimelineAsset", playback.Director.playableAsset.GetType().FullName);
            Assert.IsTrue(_entry.IsPlaying);
            Assert.IsFalse(_entry.HasCompleted);
            Assert.IsFalse(_entry.TryPlay());
            Assert.IsTrue(_mock.isLoaded);
            Assert.AreEqual(_mock, knight.gameObject.scene);
            Assert.AreEqual(owner, knight.Actor);
            Assert.IsFalse(gameplayCamera.isActiveAndEnabled);
            Assert.IsFalse(input.inputIsActive);
            Assert.AreSame(playerMap, input.currentActionMap);
            Assert.IsFalse(playerMap.enabled);
            Assert.IsTrue(playback.EventCamera.isActiveAndEnabled);

            UIDocument beltDocument = FindRoot(_mock, "Expedition consumable belt").GetComponent<UIDocument>();
            VisualElement belt = beltDocument.rootVisualElement;
            Submit(belt.Q<Button>("consumable-belt-open"));
            Assert.AreEqual(DisplayStyle.None, belt.Q("consumable-belt-editor").style.display.value);
            Assert.IsFalse(input.inputIsActive);
            Assert.AreSame(playerMap, input.currentActionMap);
            Assert.IsFalse(playerMap.enabled);

            SetButton(GamepadButton.LeftShoulder, true);
            yield return null;
            Assert.IsFalse(GameManager.Data.GetDefenseState(owner.Hash).isGuarding);
            SetButton(GamepadButton.LeftShoulder, false);
            Assert.IsTrue(playback.TryGetCastTransform(ExpeditionEventPlayback3D.k_KnightRole, out var cast));
            Assert.AreSame(knight.transform, cast);
            Assert.Greater(Vector3.Distance(before, cast.position), 1f);
            Assert.IsTrue(knight.MotionCatalog.TryResolve("pray_loop", out var prayer) && prayer.loop);
            yield return WaitFor(() => playback.ActiveMotionCount == 1, "封印の前で祈りを始める");
            if (skip)
            {
                UIDocument document = playback.GetComponent<UIDocument>();
                Assert.IsNotNull(document);
                int remaining = -1;
                playback.PresentationEnded += () => remaining = playback.ActiveMotionCount;
                Submit(document.rootVisualElement.Q<Button>("expedition-event-skip"));
                yield return null;
                Assert.AreEqual(0, remaining);
            }

            yield return WaitFor(() => _entry.HasCompleted && !_entry.IsPlaying && !SceneManager.GetSceneByPath(k_EventScene).isLoaded,
                "The event must finish and unload its dedicated scene.");
            Assert.AreEqual(_mock, SceneManager.GetActiveScene());
            Assert.Less(Vector3.Distance(before, knight.transform.position), 0.1f);
            Assert.AreEqual(_mock, knight.gameObject.scene);
            Assert.AreEqual(owner, knight.Actor);
            Assert.IsTrue(GameManager.Actors.IsCurrent(owner));
            Assert.AreSame(knight, GameManager.Data.GetManaged(owner.Hash));
            Assert.IsTrue(knight.IsAlive);
            Assert.IsTrue(gameplayCamera.isActiveAndEnabled);
            Assert.IsTrue(input.inputIsActive);
            Assert.AreSame(playerMap, input.currentActionMap);
            Assert.IsTrue(playerMap.enabled);
            Assert.IsFalse(jump.enabled);
            Assert.AreEqual(1f, Time.timeScale);

            SetButton(GamepadButton.LeftShoulder, true);
            yield return WaitFor(() => GameManager.Data.GetDefenseState(owner.Hash).isGuarding,
                "Fresh gameplay input must be accepted after returning from the event.");
            SetButton(GamepadButton.LeftShoulder, false);
            Assert.IsFalse(_entry.TryPlay());
            Assert.IsFalse(interaction.CanInteract(owner.Hash));
            interaction.Interact(owner.Hash);
            yield return null;
            Assert.IsFalse(_entry.IsPlaying);
            Assert.IsFalse(SceneManager.GetSceneByPath(k_EventScene).isLoaded);
            Assert.IsTrue(GameManager.Flags.GetGlobalFlag(k_CompletionFlag));
            Assert.IsFalse(interaction.enabled);
            Assert.IsFalse(interactionSign.activeInHierarchy, "The memorial must stop advertising an interaction after completion.");

            GameManager.Saves.Save(1);
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.IsFalse(_entry.HasCompleted);
            Assert.IsTrue(interaction.CanInteract(owner.Hash));
            yield return WaitFor(() => interactionSign.activeInHierarchy, "The earlier slot must show the memorial interaction sign.");
            yield return WaitForJournalRestore();
            Assert.IsTrue(GameManager.Saves.Load(1));
            Assert.IsTrue(_entry.HasCompleted);
            Assert.IsFalse(interaction.enabled);
            Assert.IsFalse(_entry.TryPlay());
            yield return WaitFor(() => !interactionSign.activeInHierarchy, "The completed slot must hide the memorial interaction sign.");
            yield return WaitForJournalRestore();
        }

        internal static IEnumerator WaitForJournalRestore()
        {
            PropertyInfo loading = VendorType("PixelCrushers.QuestMachine.QuestMachine").GetProperty("isLoadingGame");
            PropertyInfo receivesNewMessages = VendorType("PixelCrushers.MessageSystem").GetProperty("allowReceiveSameFrameAdded");
            yield return WaitFor(() => !(bool)loading.GetValue(null) && (bool)receivesNewMessages.GetValue(null),
                "The mock's quest restore must settle before the next load or scene unload.");
        }

        internal static void UseSaveStore(Scene scene, SaveDataStore store)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (ExpeditionSavePoint3D point in root.GetComponentsInChildren<ExpeditionSavePoint3D>(true))
                {
                    point.SetStoreForTest(store);
                }
                foreach (ExpeditionNextPlaythroughPanel panel in root.GetComponentsInChildren<ExpeditionNextPlaythroughPanel>(true))
                {
                    panel.SetStoreForTest(store);
                }
            }
        }

        internal static IEnumerable<GameObject> VendorSaveRoots()
        {
            foreach (Object save in Resources.FindObjectsOfTypeAll(VendorType("PixelCrushers.SaveSystem")))
            {
                if (save is Component component && component.gameObject.scene.name == "DontDestroyOnLoad")
                {
                    yield return component.transform.root.gameObject;
                }
            }
        }

        private static Type VendorType(string name) => CurrentAssemblies.GetLoadedAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);

        private static void Submit(Button button)
        {
            Assert.IsNotNull(button);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        private static void PlaceAtMarker(CharacterActor3D knight, GameObject marker)
        {
            knight.Body.enabled = false;
            knight.transform.position = marker.transform.position + Vector3.up * 0.05f;
            knight.Body.enabled = true;
            Physics.SyncTransforms();
        }

        private IEnumerator HoldInteract()
        {
            SetButton(GamepadButton.East, true);
            yield return new WaitForSecondsRealtime(InputSystem.settings.defaultHoldTime + 0.1f);
            SetButton(GamepadButton.East, false);
        }

        private void SetButton(GamepadButton button, bool pressed)
        {
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(button, pressed));
            InputSystem.Update();
        }

        private static IEnumerator WaitFor(Func<bool> condition, string failure)
        {
            float deadline = Time.realtimeSinceStartup + 8f;
            while (!condition() && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsTrue(condition(), failure);
        }

        private static GameObject FindRoot(Scene scene, string name) => scene.GetRootGameObjects().Single(root => root.name == name);
    }
}
#endif
