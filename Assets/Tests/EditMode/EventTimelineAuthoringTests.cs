using System;
using System.IO;
using System.Linq;
using Game.Editor;
using Game.Runtime;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.Timeline;

namespace Game.Tests.EditMode
{
    public sealed class EventTimelineAuthoringTests
    {
        private string _folder;
        private string _path;
        private JObject _plan;

        [SetUp]
        public void SetUp()
        {
            _folder = "Assets/" + nameof(EventTimelineAuthoringTests) + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(_folder));
            _path = _folder + "/Event.playable";
            _plan = JObject.Parse(File.ReadAllText("designs/events/mock-mine-seal-opens.timeline.json"));
        }

        [TearDown]
        public void TearDown() => AssetDatabase.DeleteAsset(_folder);

        [Test]
        public void Create_WithMineSealTracksAndDialogue_PersistsNamesReferencesAndTimes()
        {
            _plan["conversations"] = new JArray(new JObject { ["start"] = 1, ["title"] = "Expedition/Mine Foreman" });
            string json = _plan.ToString();
            string preview = EventTimelineAuthoring.Preview(json);
            StringAssert.Contains("9170103787758352902", preview);
            Assert.IsFalse(File.Exists(_path));
            EventTimelineAuthoring.Create(json, _path);
            TimelineAsset timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(_path);
            Assert.That(timeline.name, Is.EqualTo(Path.GetFileNameWithoutExtension(_path)));
            Assert.That(timeline.fixedDuration, Is.EqualTo(2.8).Within(1e-6));
            CharacterMotionTrack actor = timeline.GetRootTracks().OfType<CharacterMotionTrack>().Single();
            Assert.That(actor.role, Is.EqualTo("knight"));
            TimelineClip motion = actor.GetClips().Single();
            Assert.That(((CharacterMotionClip)motion.asset).motionName, Is.EqualTo("pray_loop"));
            Assert.That(motion.duration, Is.EqualTo(2.65).Within(1e-6));
            AnimationTrack prop = timeline.GetRootTracks().OfType<AnimationTrack>().Single();
            Assert.That(prop.name, Is.EqualTo("Gate mechanism"));
            Assert.That(prop.GetClips().Single().animationClip.name, Is.EqualTo("Mine seal opens"));
            SignalTrack signals = timeline.GetRootTracks().OfType<SignalTrack>().Single();
            SignalEmitter[] markers = signals.GetMarkers().Cast<SignalEmitter>().OrderBy(m => m.time).ToArray();
            Assert.That(markers.Length, Is.EqualTo(2));
            StringAssert.Contains("Expedition/Mine Foreman", markers[0].asset.name);
            Assert.That(markers[1].asset.name, Is.EqualTo("Finish"));
            Assert.That(markers[1].emitOnce, Is.True);
            Assert.That(EventTimelineAuthoring.Verify(json, _path), Is.EqualTo(preview));
            actor.role = "sister";
            Assert.Throws<InvalidOperationException>(() => EventTimelineAuthoring.Verify(json, _path));
        }

        [Test]
        public void Create_MotionWithoutLoop_UsesDefinitionAndRefusesOverwrite()
        {
            JObject bow = (JObject)_plan["motions"][0];
            bow.Remove("duration");
            bow["name"] = "bow";
            _plan.Remove("props");
            _plan.Remove("finish");
            EventTimelineAuthoring.Create(_plan.ToString(), _path);
            TimelineAsset timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(_path);
            Assert.That(timeline.GetRootTracks().Single().GetClips().Single().duration, Is.EqualTo(0.95).Within(1e-5));
            byte[] before = File.ReadAllBytes(_path);
            Assert.Throws<InvalidOperationException>(() => EventTimelineAuthoring.Create(_plan.ToString(), _path));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_path));
        }

        [TestCase("catalog", "Assets/Missing.asset")]
        [TestCase("name", "unknown_motion")]
        [TestCase("start", -1)]
        [TestCase("duration", 0)]
        [TestCase("duration", 2.71)]
        [TestCase("role", "")]
        [TestCase("duraton", 1.5)]
        public void Create_BadMotion_LeavesNoFile(string key, object value)
        {
            _plan["motions"][0][key] = JToken.FromObject(value);
            Assert.Throws<InvalidOperationException>(() => EventTimelineAuthoring.Create(_plan.ToString(), _path));
            Assert.IsFalse(File.Exists(_path));
            Assert.IsFalse(File.Exists(_path + ".meta"));
        }

        [Test]
        public void Preview_OverlappingMotions_RejectsOnlySameRole()
        {
            JArray motions = (JArray)_plan["motions"];
            motions.Add(motions[0].DeepClone());
            Assert.Throws<InvalidOperationException>(() => EventTimelineAuthoring.Preview(_plan.ToString()));
            motions[1]["role"] = "sister";
            StringAssert.Contains("sister", EventTimelineAuthoring.Preview(_plan.ToString()));
        }

        [Test]
        public void Preview_InvalidSubassetOrCharacterAsProp_RejectsBeforeWriting()
        {
            _plan["props"][0]["localId"] = "9170103787758352901";
            Assert.Throws<InvalidOperationException>(() => EventTimelineAuthoring.Preview(_plan.ToString()));
            _plan["props"][0]["localId"] = "9170103787758352902";
            _plan["props"][0]["target"] = "knight";
            Assert.Throws<InvalidOperationException>(() => EventTimelineAuthoring.Preview(_plan.ToString()));
        }

        [Test]
        public void Preview_ConversationAtFinishOrDuplicateJsonKey_RejectsAmbiguity()
        {
            _plan["conversations"] = new JArray(new JObject { ["start"] = 2.65, ["title"] = "Events/Test" });
            Assert.Throws<InvalidOperationException>(() => EventTimelineAuthoring.Preview(_plan.ToString()));
            Assert.Catch<JsonException>(() => EventTimelineAuthoring.Preview("{\"duration\":1,\"duration\":2}"));
        }

        [TestCase("Assets/../Temp/X.playable")]
        [TestCase("Assets/StreamingAssets/X.playable")]
        [TestCase("Assets/Event.asset")]
        public void Create_InvalidDestination_RejectsBeforeWriting(string path)
        {
            Assert.Throws<InvalidOperationException>(() => EventTimelineAuthoring.Create(_plan.ToString(), path));
        }
    }
}
