using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionEventMotionPlayTests
    {
        private const int k_InitialHp = 100;
        private const float k_WaitSeconds = 3f;

        private readonly List<Object> _assets = new List<Object>();
        private Scene _room;
        private MotionCatalog _catalog;
        private ExpeditionEventPlayback3D _playback;
        private PlayableDirector _director;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            GameObject gameManager = new GameObject("Event motion game manager");
            gameManager.SetActive(false);
            gameManager.AddComponent<GameManager>();
            gameManager.SetActive(true);
            GameManager.Instance.enabled = false;
            _room = SceneManager.CreateScene("EventMotions", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            _catalog = ScriptableObject.CreateInstance<MotionCatalog>();
            _catalog.Configure(new[]
            {
                new MotionCatalog.Entry { name = "bow", motion = CreateMotion(loop: false) },
                new MotionCatalog.Entry { name = "pray", motion = CreateMotion(loop: true) },
            }, null);
            _assets.Add(_catalog);

            GameObject playback = new GameObject("Event playback");
            playback.SetActive(false);
            SceneManager.MoveGameObjectToScene(playback, _room);
            _director = playback.AddComponent<PlayableDirector>();
            _director.playOnAwake = false;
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
        public IEnumerator EventMotion_WhenClipStartsAndEnds_PlaysCatalogMotionAndStopsLoopAtClipEnd()
        {
            CharacterActor3D knight = CreateActor("Knight");
            yield return null;
            _playback.AssignCast(ExpeditionEventPlayback3D.k_KnightRole, knight);
            UseTimeline(ExpeditionEventPlayback3D.k_KnightRole, "pray", start: 0d, duration: 0.3d, length: 5d);

            Assert.IsTrue(_playback.TryBegin());
            yield return WaitUntil(() => _playback.ActiveMotionCount == 1);
            Assert.AreEqual(1, _playback.ActiveMotionCount, "クリップの開始でモーション一覧の祈りを始める");

            yield return WaitUntil(() => _director.time > 0.5d && _playback.ActiveMotionCount == 0);
            Assert.AreEqual(0, _playback.ActiveMotionCount, "ループする祈りはクリップの終わりで止める");
        }

        [UnityTest]
        public IEnumerator EventMotion_WhenSkipped_StopsEventLoopsAndReturnsCast()
        {
            CharacterActor3D knight = CreateActor("Knight");
            CharacterActor3D sister = CreateActor("Sister");
            knight.transform.position = new Vector3(2f, 0f, 0f);
            sister.transform.position = new Vector3(-2f, 0f, 0f);
            Transform knightMark = CreateMark("Knight mark", new Vector3(10f, 0f, 3f));
            Transform sisterMark = CreateMark("Sister mark", new Vector3(12f, 0f, 3f));
            Transform sisterEnd = CreateMark("Sister end", new Vector3(-6f, 0f, 1f));
            _playback.AddRoleForTest(ExpeditionEventPlayback3D.k_KnightRole, null, knightMark, null);
            _playback.AddRoleForTest(ExpeditionEventPlayback3D.k_SisterRole, null, sisterMark, sisterEnd);
            yield return null;
            Assert.IsTrue(_catalog.TryResolve("pray", out MotionDefinition pray));
            Assert.IsTrue(GameManager.Actions.PlayMotion(sister.Actor.Hash, pray, out long unrelated));
            _playback.AssignCast(ExpeditionEventPlayback3D.k_KnightRole, knight);
            _playback.AssignCast(ExpeditionEventPlayback3D.k_SisterRole, sister);
            UseTimeline(ExpeditionEventPlayback3D.k_KnightRole, "pray", start: 0d, duration: 5d, length: 5d);

            Assert.IsTrue(_playback.TryBegin());
            Assert.That(Vector3.Distance(knight.transform.position, knightMark.position), Is.LessThan(0.01f), "立ち位置へ移す");
            yield return WaitUntil(() => _playback.ActiveMotionCount == 1);
            Assert.AreEqual(1, _playback.ActiveMotionCount);

            _playback.EndPresentation();

            Assert.AreEqual(0, _playback.ActiveMotionCount, "イベントで始めたループを止める");
            Assert.IsTrue(ScriptedMotionTracker.IsPlaying(unrelated), "イベントの外で始めたループは止めない");
            Assert.That(Vector3.Distance(knight.transform.position, new Vector3(2f, 0f, 0f)), Is.LessThan(0.01f),
                "終了後の位置がなければ開始前の位置に戻す");
            Assert.That(Vector3.Distance(sister.transform.position, sisterEnd.position), Is.LessThan(0.01f),
                "終了後の位置があればそこへ移す");
        }

        [UnityTest]
        public IEnumerator EventMotion_WhenSisterIsAbsent_TrackDoesNothingUnlessRoleCancelsTheEvent()
        {
            CharacterActor3D knight = CreateActor("Knight");
            yield return null;
            _playback.AssignCast(ExpeditionEventPlayback3D.k_KnightRole, knight);
            _playback.AssignCast(ExpeditionEventPlayback3D.k_SisterRole, null);
            UseTimeline(ExpeditionEventPlayback3D.k_SisterRole, "pray", start: 0d, duration: 5d, length: 5d);

            Assert.IsTrue(_playback.TryBegin(), "不在の役は既定ではイベントを止めない");
            yield return null;
            yield return null;
            Assert.AreEqual(0, _playback.ActiveMotionCount, "不在のシスターのトラックは何もしない");
            _playback.EndPresentation();

            _playback.AddRoleForTest(ExpeditionEventPlayback3D.k_SisterRole, null, null, null, cancelWhenAbsent: true);
            Assert.IsFalse(_playback.TryBegin(), "不在ならイベントを始めない役");
        }

        private void UseTimeline(string role, string motionName, double start, double duration, double length)
        {
            TimelineAsset timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            _assets.Add(timeline);
            CharacterMotionTrack track = timeline.CreateTrack<CharacterMotionTrack>(null, role);
            track.role = role;
            TimelineClip clip = track.CreateClip<CharacterMotionClip>();
            clip.start = start;
            clip.duration = duration;
            ((CharacterMotionClip)clip.asset).motionName = motionName;
            timeline.fixedDuration = length;
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            _director.playableAsset = timeline;
        }

        private static IEnumerator WaitUntil(System.Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + k_WaitSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline) { yield return null; }
        }

        private Transform CreateMark(string name, Vector3 position)
        {
            GameObject mark = new GameObject(name);
            SceneManager.MoveGameObjectToScene(mark, _room);
            mark.transform.position = position;
            return mark.transform;
        }

        private CharacterActor3D CreateActor(string name)
        {
            GameObject actor = new GameObject(name);
            actor.SetActive(false);
            SceneManager.MoveGameObjectToScene(actor, _room);
            CharacterController body = actor.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.center = Vector3.up * (body.height * 0.5f);
            body.radius = 0.3f;
            actor.AddComponent<CharacterMotor3D>();
            actor.AddComponent<DamageReceiver>();
            CharacterActor3D managed = actor.AddComponent<CharacterActor3D>();
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(
                CharacterBelong.Ally, CharacterFeature.Minion, k_InitialHp);
            _assets.Add(info);
            managed.SetCharacterInfoForTest(info);
            managed.SetMotionCatalogForTest(_catalog);
            actor.SetActive(true);
            return managed;
        }

        private MotionDefinition CreateMotion(bool loop)
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { activeMotionDuration = 0.5f };
            motion.loop = loop;
            motion.resources = ActionResources.None;
            _assets.Add(motion);
            return motion;
        }
    }
}
