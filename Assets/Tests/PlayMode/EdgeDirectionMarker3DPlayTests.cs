using System.Collections;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class EdgeDirectionMarker3DPlayTests
    {
        private GameObject _hud;
        private GameObject _camera;
        private PanelSettings _settings;
        private EdgeDirectionMarker3D _marker;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _camera = new GameObject("Marker test camera");
            Camera camera = _camera.AddComponent<Camera>();
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _hud = new GameObject("Marker test");
            _hud.SetActive(false);
            _hud.AddComponent<UIDocument>().panelSettings = _settings;
            _marker = _hud.AddComponent<EdgeDirectionMarker3D>();
            _marker.ConfigureForTest(camera);
            _hud.SetActive(true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Object.Destroy(_hud);
            Object.Destroy(_camera);
            Object.Destroy(_settings);
            yield return null;
        }

        [UnityTest]
        public IEnumerator EdgeDirectionMarker_WhenTargetIsDestroyed_HidesArrow()
        {
            GameObject target = new GameObject("Behind the camera");
            target.transform.position = new Vector3(0f, 0f, -10f);
            _marker.Point(target.transform, 5f);
            yield return null;
            Assert.IsTrue(_marker.IsArrowVisible, "画面外の対象には矢印を出す");

            Object.Destroy(target);
            yield return null;
            yield return null;
            Assert.IsFalse(_marker.IsPointing);
            Assert.IsFalse(_marker.IsArrowVisible, "対象が破棄されたら矢印を消す");
        }

        [UnityTest]
        public IEnumerator EdgeDirectionMarker_HideWithOtherTarget_KeepsArrow()
        {
            GameObject target = new GameObject("Behind the camera");
            target.transform.position = new Vector3(0f, 0f, -10f);
            GameObject other = new GameObject("Other target");
            _marker.Point(target.transform, 5f);
            yield return null;

            _marker.Hide(other.transform);
            Assert.IsTrue(_marker.IsPointing, "ほかの機能が指した矢印は残す");
            _marker.Hide(target.transform);
            Assert.IsFalse(_marker.IsPointing);
            Assert.IsFalse(_marker.IsArrowVisible);

            Object.Destroy(target);
            Object.Destroy(other);
        }
    }
}
