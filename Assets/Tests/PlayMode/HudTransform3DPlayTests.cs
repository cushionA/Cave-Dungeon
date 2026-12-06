using System.Collections;
using System.Collections.Generic;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class HudTransform3DPlayTests
    {
        private GameObject _hud;
        private PanelSettings _settings;
        private VisualElement _root;
        private GameObject _cameraObject;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _hud = new GameObject("HUD transform test");
            _hud.SetActive(false);
            UIDocument document = _hud.AddComponent<UIDocument>();
            document.panelSettings = _settings;
            _hud.SetActive(true);
            yield return null;
            _root = document.rootVisualElement;
            Assert.That(_root.panel, Is.Not.Null);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_cameraObject);
            Object.Destroy(_hud);
            Object.Destroy(_settings);
            yield return null;
        }

        [UnityTest]
        public IEnumerator MultiLockMarker_WhenTargetMoves_TransformsWithoutChangingLayout()
        {
            VisualElement marker = MultiLockMarkerHud3D.CreateMultiLockMarker();
            _root.Add(marker);
            Vector2 first = new Vector2(60f, 80f);
            MultiLockMarkerHud3D.PlaceMultiLockMarker(_root, marker, first);
            yield return null;
            Rect originalLayout = marker.layout;
            Assert.That(Vector2.Distance(marker.worldBound.center, ToPanel(first)), Is.LessThan(0.1f));

            int geometryChanges = 0;
            marker.RegisterCallback<GeometryChangedEvent>(_ => geometryChanges++);
            Vector2 second = new Vector2(140f, 120f);
            MultiLockMarkerHud3D.PlaceMultiLockMarker(_root, marker, second);
            yield return null;

            Assert.That(marker.usageHints & UsageHints.DynamicTransform, Is.EqualTo(UsageHints.DynamicTransform));
            Assert.That(marker.layout, Is.EqualTo(originalLayout));
            Assert.That(geometryChanges, Is.Zero);
            Assert.That(Vector2.Distance(marker.worldBound.center, ToPanel(second)), Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator ProjectileWarnings_WhenBearingChanges_ReuseArcsWithoutRepainting()
        {
            _cameraObject = new GameObject("Warning transform camera");
            Camera camera = _cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            ProjectileWarningOverlay overlay = new ProjectileWarningOverlay();
            overlay.style.width = 400f;
            overlay.style.height = 300f;
            _root.Add(overlay);
            yield return null;

            VisualElement arc = overlay[0];
            int repaintCount = 0;
            arc.generateVisualContent += _ => repaintCount++;
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>
            {
                new ProjectileLockWarning(1, Vector3.right)
            };
            overlay.UpdateWarnings(camera, warnings);
            yield return null;
            yield return null;
            Assert.That(repaintCount, Is.Positive);
            Assert.That(arc.usageHints & UsageHints.DynamicTransform, Is.EqualTo(UsageHints.DynamicTransform));
            Assert.That(arc.worldBound.center.x, Is.EqualTo(overlay.worldBound.x + 328f).Within(0.1f));
            int warmedRepaintCount = repaintCount;

            warnings[0] = new ProjectileLockWarning(1, Vector3.up);
            overlay.UpdateWarnings(camera, warnings);
            yield return null;
            Assert.That(arc.style.rotate.value.angle.ToDegrees(), Is.EqualTo(-90f).Within(0.1f));
            Assert.That(arc.worldBound.center.y, Is.EqualTo(overlay.worldBound.y + 72f).Within(0.1f));
            Assert.That(repaintCount, Is.EqualTo(warmedRepaintCount));

            int warningCount = overlay.childCount + 1;
            for (int i = warnings.Count; i < warningCount; i++)
            {
                warnings.Add(new ProjectileLockWarning((ulong)i + 1, Vector3.left));
            }
            overlay.UpdateWarnings(camera, warnings);
            Assert.That(overlay.childCount, Is.EqualTo(warningCount));
            Assert.That(overlay[warningCount - 1].style.display.value, Is.EqualTo(DisplayStyle.Flex));

            warnings.Clear();
            overlay.UpdateWarnings(camera, warnings);
            Assert.That(arc.style.display.value, Is.EqualTo(DisplayStyle.None));
            warnings.Add(new ProjectileLockWarning(1, Vector3.down));
            overlay.UpdateWarnings(camera, warnings);
            Assert.That(overlay[0], Is.SameAs(arc));
            Assert.That(overlay.childCount, Is.EqualTo(warningCount));
            Assert.That(arc.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(overlay[1].style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        private Vector2 ToPanel(Vector2 screen)
        {
            return RuntimePanelUtils.ScreenToPanel(_root.panel, new Vector2(screen.x, Screen.height - screen.y));
        }
    }
}
