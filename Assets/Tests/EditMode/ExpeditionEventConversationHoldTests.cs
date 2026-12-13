using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Playables;

namespace Game.Tests.EditMode
{
    /// <summary>イベントの再生外では、会話のための Timeline の保持や配役の参照をしない（#352）。</summary>
    public class ExpeditionEventConversationHoldTests
    {
        private GameObject _root;
        private ExpeditionEventPlayback3D _playback;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Event playback");
            PlayableDirector director = _root.AddComponent<PlayableDirector>();
            director.playOnAwake = false;
            Camera camera = new GameObject("Event camera").AddComponent<Camera>();
            camera.transform.SetParent(_root.transform, false);
            _playback = _root.AddComponent<ExpeditionEventPlayback3D>();
            _playback.ConfigureForTest(director, camera);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        [Test]
        public void EventConversation_WhenEventIsNotPlaying_DoesNotHoldOrResolveCast()
        {
            Assert.IsFalse(_playback.IsPlaying);
            Assert.IsFalse(_playback.TryHoldForConversation());
            Assert.AreEqual(0, _playback.ConversationHoldCount);
            Assert.IsFalse(_playback.TryGetCastTransform(ExpeditionEventPlayback3D.k_KnightRole, out Transform cast));
            Assert.IsNull(cast);
        }

        [Test]
        public void EventConversation_ReleaseWithoutHold_StaysAtZero()
        {
            _playback.ReleaseConversationHold();
            _playback.ReleaseConversationHold();
            Assert.AreEqual(0, _playback.ConversationHoldCount);
        }

        [Test]
        public void EventConversation_EndingAnIdleEvent_DoesNotNotify()
        {
            int ended = 0;
            _playback.PresentationEnded += () => ended++;
            _playback.EndPresentation();
            Assert.AreEqual(0, ended, "再生していないイベントの終了は知らせない");
            Assert.IsFalse(ExpeditionEventEntry3D.IsAnyPlaying);
        }
    }
}
