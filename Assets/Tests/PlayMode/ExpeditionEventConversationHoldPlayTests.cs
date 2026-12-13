using System.Collections;
using System.Collections.Generic;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;

namespace Game.Tests.PlayMode
{
    /// <summary>イベントの会話の間は Timeline を止め、会話が終われば続きから進める（#352）。</summary>
    public sealed class ExpeditionEventConversationHoldPlayTests
    {
        private const float k_WaitSeconds = 3f;

        private readonly List<Object> _assets = new List<Object>();
        private Scene _room;
        private ExpeditionEventPlayback3D _playback;
        private PlayableDirector _director;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _room = SceneManager.CreateScene("EventConversationHold", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            GameObject playback = new GameObject("Event playback");
            playback.SetActive(false);
            SceneManager.MoveGameObjectToScene(playback, _room);
            _director = playback.AddComponent<PlayableDirector>();
            _director.playOnAwake = false;
            TimelineAsset timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            _assets.Add(timeline);
            timeline.fixedDuration = 10d;
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            _director.playableAsset = timeline;
            Camera camera = new GameObject("Event camera").AddComponent<Camera>();
            camera.transform.SetParent(playback.transform, false);
            camera.enabled = false;
            _playback = playback.AddComponent<ExpeditionEventPlayback3D>();
            _playback.ConfigureForTest(_director, camera);
            playback.SetActive(true);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_playback != null) { _playback.EndPresentation(); }
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (Object asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator EventConversation_WhileHeld_PausesTimelineAndResumesFromSameTime()
        {
            Assert.IsTrue(_playback.TryBegin());
            yield return WaitUntil(() => _director.time > 0.1d);

            Assert.IsTrue(_playback.TryHoldForConversation());
            Assert.AreEqual(PlayState.Paused, _director.state, "会話の間は Timeline を止める");
            double held = _director.time;
            yield return new WaitForSeconds(0.3f);
            Assert.AreEqual(held, _director.time, 1e-6, "止めている間は進まない");

            Assert.IsTrue(_playback.TryHoldForConversation(), "重ねて保持できる");
            _playback.ReleaseConversationHold();
            Assert.AreEqual(PlayState.Paused, _director.state, "保持が残っている間は再開しない");

            _playback.ReleaseConversationHold();
            Assert.AreEqual(PlayState.Playing, _director.state, "最後の保持を外すと再開する");
            yield return WaitUntil(() => _director.time > held + 0.1d);
            Assert.Greater(_director.time, held, "続きから進む");
            Assert.AreEqual(0, _playback.ConversationHoldCount);
        }

        [UnityTest]
        public IEnumerator EventConversation_WhenEventEnds_ClearsHoldAndNotifies()
        {
            int ended = 0;
            _playback.PresentationEnded += () => ended++;
            Assert.IsTrue(_playback.TryBegin());
            yield return null;
            Assert.IsTrue(_playback.TryHoldForConversation());

            _playback.EndPresentation();

            Assert.AreEqual(1, ended, "スキップや終了で、会話を終える側に知らせる");
            Assert.AreEqual(0, _playback.ConversationHoldCount);
            Assert.IsFalse(_playback.TryHoldForConversation(), "イベントの外では保持しない");
            _playback.ReleaseConversationHold();
            Assert.AreEqual(0, _playback.ConversationHoldCount);
            _playback.EndPresentation();
            Assert.AreEqual(1, ended, "終了の通知は1回だけ");
        }

        private static IEnumerator WaitUntil(System.Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + k_WaitSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline) { yield return null; }
        }
    }
}
