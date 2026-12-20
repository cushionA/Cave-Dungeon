#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Game.Tests.PlayMode
{
    public class RavenManorPlayTests
    {
        [UnityTest]
        public IEnumerator RavenManor_EntranceCounterAndGalleries_AreConnected()
        {
            const string path = "Assets/Scenes/RavenManor.unity";
            var scene = EditorSceneManager.LoadSceneInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var roots = scene.GetRootGameObjects();
            var walker = roots.Single(o => o.TryGetComponent<CharacterController>(out _));
            var motor = walker.GetComponent<CharacterController>();
            var map = roots.Single(o => o.name == "RavenManor");
            Assert.That(map.GetComponentsInChildren<MeshRenderer>().Length, Is.GreaterThan(20));
            Assert.That(walker.GetComponentInChildren<Camera>().enabled, Is.True);
            foreach (var renderer in map.GetComponentsInChildren<MeshRenderer>())
            {
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.Not.Null);
                Assert.That(renderer.sharedMaterials.All(m => m && m.shader.isSupported), Is.True);
            }
            Physics.SyncTransforms();
            Walk(motor, 0, -6, 0);
            Walk(motor, -3.25f, -1, 0);
            Walk(motor, 0, -2.4f, 0);
            Walk(motor, 4, -1.75f, 0);
            Walk(motor, 0, -2.4f, 0);
            Walk(motor, 0, 4.6f, 1.8f);
            Walk(motor, -6.55f, 4.6f, 3.6f);
            Walk(motor, -6.55f, -7.4f, 3.6f);
            Walk(motor, 6.55f, -7.4f, 3.6f);
            Walk(motor, 6.55f, 4.6f, 3.6f);
            Walk(motor, 0, 4.6f, 1.8f);
            Walk(motor, 0, -6, 0);
            Walk(motor, 0, -19, -.64f);
            Walk(motor, 0, -6, 0);
            Walk(motor, 0, -2.4f, 0);
            for (int i = 0; i < 70; i++) motor.Move(new Vector3(0, -.04f, .09f));
            Assert.That(motor.transform.position.y, Is.GreaterThan(.7f));
        }

        [UnityTest]
        public IEnumerator RavenManor_DeskRailAndOuterGate_StopTheWalker()
        {
            var scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/RavenManor.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var motor = scene.GetRootGameObjects().Single(o => o.TryGetComponent<CharacterController>(out _))
                .GetComponent<CharacterController>();
            Physics.SyncTransforms();
            Walk(motor, 0, -4, 0);
            Walk(motor, -3.45f, -1.4f, 0);
            for (int i = 0; i < 45; i++) motor.Move(new Vector3(0, -.04f, .05f));
            Assert.That(motor.transform.position.z, Is.LessThan(.12f));
            Walk(motor, -3.45f, -1.4f, 0);
            Walk(motor, 0, -4, 0);
            Walk(motor, 0, 4.6f, 1.8f);
            Walk(motor, 6.55f, 4.6f, 3.6f);
            Walk(motor, 6.55f, 0, 3.6f);
            for (int i = 0; i < 50; i++) motor.Move(new Vector3(-.06f, -.04f, 0));
            Assert.That(motor.transform.position.x, Is.GreaterThan(5.4f));
            Assert.That(motor.transform.position.y, Is.GreaterThan(3.5f));
            Walk(motor, 6.55f, 4.6f, 3.6f);
            Walk(motor, 0, 4.6f, 1.8f);
            Walk(motor, 0, -6, 0);
            Walk(motor, 0, -23.3f, -.64f);
            for (int i = 0; i < 60; i++) motor.Move(new Vector3(0, -.04f, -.07f));
            Assert.That(motor.transform.position.z, Is.InRange(-24.7f, -24f));
            Walk(motor, 0, -7.92f, 0);
        }

        [UnityTest]
        public IEnumerator RavenManor_RightGalleryLeadsToBedsideAndBack()
        {
            var scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/RavenManor.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var roots = scene.GetRootGameObjects();
            var motor = roots.Single(o => o.TryGetComponent<CharacterController>(out _))
                .GetComponent<CharacterController>();
            Physics.SyncTransforms();
            Walk(motor, 0, 4.6f, 1.8f);
            Walk(motor, 6.55f, 4.6f, 3.6f);
            Walk(motor, 6.55f, -.57f, 3.6f);
            motor.transform.rotation = Quaternion.Euler(0, 90, 0);
            yield return PressInteract();
            Walk(motor, 8.25f, -.57f, 3.6f);
            yield return PressInteract();
            Assert.That(motor.transform.position.x, Is.EqualTo(8.25f).Within(.08f));
            Walk(motor, 9.4f, -.57f, 3.6f);
            for (int i = 0; i < 50; i++) motor.Move(new Vector3(.06f, -.04f, 0));
            Assert.That(motor.transform.position.x, Is.InRange(10.25f, 10.55f));
            Walk(motor, 9.6f, -.57f, 3.6f);
            Walk(motor, 9.8f, -1.77f, 3.6f);
            Walk(motor, 12.1f, -1.77f, 3.6f);
            for (int i = 0; i < 38; i++) motor.Move(new Vector3(0, -.04f, .055f));
            Assert.That(motor.transform.position.z, Is.InRange(-1.62f, -1.35f));
            Walk(motor, 9.65f, -1.77f, 3.6f);
            Walk(motor, 9.65f, .62f, 3.6f);
            Walk(motor, 11.4f, .62f, 3.6f);
            for (int i = 0; i < 24; i++) motor.Move(new Vector3(.055f, -.04f, 0));
            Assert.That(motor.transform.position.x, Is.InRange(11.74f, 12.05f));
            Walk(motor, 9.4f, .62f, 3.6f);
            Walk(motor, 9.6f, -.57f, 3.6f);
            motor.transform.rotation = Quaternion.Euler(0, -90, 0);
            yield return PressInteract(true);
            for (int i = 0; i < 52; i++) motor.Move(new Vector3(-.05f, -.04f, 0));
            Assert.That(motor.transform.position.x, Is.InRange(8.48f, 8.73f));
            yield return PressInteract(true);
            Walk(motor, 6.55f, -.57f, 3.6f);
            motor.transform.rotation = Quaternion.Euler(0, 90, 0);
            yield return PressInteract();
            for (int i = 0; i < 48; i++) motor.Move(new Vector3(.05f, -.04f, 0));
            Assert.That(motor.transform.position.x, Is.InRange(7.78f, 8.015f));
            Walk(motor, 6.55f, -.57f, 3.6f);
            Walk(motor, 6.55f, 4.6f, 3.6f);
            Walk(motor, 0, 4.6f, 1.8f);
            Walk(motor, 0, -7.92f, 0);
        }

        [UnityTest]
        public IEnumerator RavenManor_ClosedDoorBlocksPassageAndIgnoresDistantInput()
        {
            var scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/RavenManor.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var motor = scene.GetRootGameObjects().Single(o => o.TryGetComponent<CharacterController>(out _))
                .GetComponent<CharacterController>();
            Physics.SyncTransforms();
            Walk(motor, 0, 4.6f, 1.8f);
            Walk(motor, 6.55f, 4.6f, 3.6f);
            motor.transform.rotation = Quaternion.Euler(0, 90, 0);
            yield return PressInteract();
            Walk(motor, 6.55f, -.57f, 3.6f);
            for (int i = 0; i < 60; i++) motor.Move(new Vector3(.05f, -.04f, 0));
            Assert.That(motor.transform.position.x, Is.InRange(7.78f, 8.015f));
            yield return PressInteract();
            Walk(motor, 9.65f, -.57f, 3.6f);
        }

        private static IEnumerator PressInteract(bool gamepad = false)
        {
            var settings = InputSystem.settings;
            var previousFocus = settings.editorInputBehaviorInPlayMode;
            var previousBackground = settings.backgroundBehavior;
            InputDevice device = null;
            try
            {
                // Batch mode has no focused Game view to receive simulated input.
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                device = gamepad ? InputSystem.AddDevice<Gamepad>() : InputSystem.AddDevice<Keyboard>();
                yield return null;
                if (gamepad) InputSystem.QueueStateEvent(device, new GamepadState().WithButton(GamepadButton.North));
                else InputSystem.QueueStateEvent(device, new KeyboardState(Key.E));
                yield return new WaitForSeconds(.76f);
                if (gamepad) InputSystem.QueueStateEvent(device, new GamepadState());
                else InputSystem.QueueStateEvent(device, new KeyboardState());
                yield return null;
            }
            finally
            {
                if (device != null) InputSystem.RemoveDevice(device);
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousFocus;
            }
        }

        [UnityTest]
        public IEnumerator RavenManor_HallLeadsToVaultAndBack()
        {
            var scene = EditorSceneManager.LoadSceneInPlayMode("Assets/Scenes/RavenManor.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var motor = scene.GetRootGameObjects().Single(o => o.TryGetComponent<CharacterController>(out _))
                .GetComponent<CharacterController>();
            Physics.SyncTransforms();
            Walk(motor, 0, -4.16f, 0);
            Walk(motor, -9.94f, -4.16f, 0);
            Walk(motor, -9.94f, 4.65f, -4);
            Walk(motor, -6.36f, 4.45f, -4);
            for (int i = 0; i < 28; i++) motor.Move(new Vector3(0, -.05f, .06f));
            Assert.That(motor.transform.position.z, Is.InRange(4.7f, 4.95f));
            Walk(motor, -4.9f, 3.8f, -4);
            Walk(motor, -4.9f, .66f, -4);
            Walk(motor, -4.9f, 3.35f, -4);
            Walk(motor, 3.95f, 3.35f, -4);
            for (int i = 0; i < 70; i++) motor.Move(new Vector3(.06f, -.05f, 0));
            Assert.That(motor.transform.position.x, Is.InRange(4.2f, 5.6f));
            Walk(motor, -6.36f, 4.45f, -4);
            Walk(motor, -9.94f, 4.65f, -4);
            Walk(motor, -9.94f, -4.16f, 0);
            Walk(motor, 0, -4.16f, 0);
        }

        private static void Walk(CharacterController motor, float x, float z, float floor)
        {
            var target = new Vector2(x, z);
            for (int i = 0; i < 450; i++)
            {
                var p = motor.transform.position;
                var delta = target - new Vector2(p.x, p.z);
                if (delta.sqrMagnitude < .0025f) break;
                var step = Vector2.ClampMagnitude(delta, .065f);
                motor.Move(new Vector3(step.x, -.055f, step.y));
            }
            motor.Move(Vector3.down * .1f);
            var end = motor.transform.position;
            Assert.That(Vector3.Distance(end, new Vector3(x, floor, z)), Is.LessThan(.12f),
                $"Stopped at {end} on the way to {target} on floor {floor}");
        }
    }
}
#endif