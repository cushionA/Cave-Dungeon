using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class EncounterCues3DPlayTests
    {
        private const string k_Conversation = "Barks/Test";
        private const float k_WaitSeconds = 3f;

        private sealed class FakeSource : ICombatLineSource
        {
            public bool TryResolve(string conversation, int entryId, out string speaker, out string text)
            {
                speaker = "シスター";
                text = conversation == k_Conversation ? $"台詞{entryId}" : string.Empty;
                return text.Length > 0;
            }
        }

        private readonly List<Object> _assets = new List<Object>();
        private Scene _room;
        private ChallengeDefinition _challenge;
        private MotionCatalog _catalog;
        private CombatLineDisplay3D _display;
        private ICombatLineSource _originalSource;
        private CharacterActor3D _knight;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            _room = SceneManager.CreateScene(nameof(EncounterCues3DPlayTests), new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            _challenge = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _challenge.SetForTest("cue-test", "Cue test", ChallengeType.TimeAttack, timeLimit: 30f);
            _assets.Add(_challenge);
            MotionDefinition pray = ScriptableObject.CreateInstance<MotionDefinition>();
            pray.info = new MotionInfo { activeMotionDuration = 0.5f };
            pray.loop = true;
            pray.resources = ActionResources.None;
            _assets.Add(pray);
            _catalog = ScriptableObject.CreateInstance<MotionCatalog>();
            _catalog.Configure(new[] { new MotionCatalog.Entry { name = "pray", motion = pray } }, null);
            _assets.Add(_catalog);

            _originalSource = CombatLineDisplay3D.SetSource(new FakeSource());
            PanelSettings settings = ScriptableObject.CreateInstance<PanelSettings>();
            _assets.Add(settings);
            GameObject hud = new GameObject("Cue HUD");
            hud.SetActive(false);
            SceneManager.MoveGameObjectToScene(hud, _room);
            hud.AddComponent<UIDocument>().panelSettings = settings;
            _display = hud.AddComponent<CombatLineDisplay3D>();
            hud.SetActive(true);

            _knight = CreateActor("Knight", CharacterFeature.Player, Vector3.zero);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            CombatLineDisplay3D.SetSource(_originalSource);
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (Object asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator EncounterCues_WhenRemainingEnemiesDrop_ShowLineAndMotionOnceAndAgainAfterRestart()
        {
            CharacterActor3D first = CreateActor("Enemy A", CharacterFeature.Minion, new Vector3(4f, 0f, 0f));
            CharacterActor3D second = CreateActor("Enemy B", CharacterFeature.Minion, new Vector3(6f, 0f, 0f));
            CharacterActor3D sister = CreateActor("Sister", CharacterFeature.Minion, new Vector3(-2f, 0f, 0f));
            (EncounterSession3D encounter, EncounterCues3D cues) = CreateEncounter(new EncounterCues3D.Cue
            {
                label = "one left",
                trigger = EncounterCueTrigger.RemainingActors,
                actors = new[] { first, second },
                count = 1,
                actions = new[]
                {
                    new EncounterCues3D.CueAction { type = EncounterCueActionType.Line, conversation = k_Conversation, entryId = 1 },
                    new EncounterCues3D.CueAction { type = EncounterCueActionType.Motion, actor = sister, motionName = "pray" },
                },
            });
            yield return null;
            Assert.IsTrue(encounter.TryStartEncounter());
            yield return null;
            Assert.AreEqual(0, cues.FiredCount, "2体とも生きている間は出さない");

            GameManager.Data.GetResources(first.Actor.Hash).currentHp = 0;
            yield return null;
            Assert.AreEqual(1, cues.FiredCount);
            Assert.AreEqual("台詞1", _display.ShownText);
            Assert.AreEqual(1, cues.ActiveMotionCount);
            Assert.AreEqual(1f, Time.timeScale, "時間を止めない");
            Assert.IsFalse(ConversationState.IsActive, "会話の扱いにしない（操作を止めない）");
            float elapsed = cues.Elapsed;
            yield return null;
            yield return null;
            Assert.Greater(cues.Elapsed, elapsed, "台詞の表示中も遭遇は進む");
            Assert.IsTrue(encounter.IsRunning);
            Assert.AreEqual(0, _display.PendingCount, "同じきっかけは一度だけ");

            cues.enabled = false;
            Assert.IsFalse(_display.IsShowing, "無効にしたら出していた台詞を消す");
            cues.enabled = true;
            yield return null;
            Assert.AreEqual(1, cues.FiredCount, "同じ挑戦の途中で再び有効になっても、出し済みのきっかけは繰り返さない");
            Assert.IsFalse(_display.IsShowing);

            encounter.AbortEncounter();
            Assert.IsFalse(_display.IsShowing, "遭遇が終わったら台詞を消す");
            Assert.AreEqual(0, cues.ActiveMotionCount, "遭遇が終わったらループのモーションを止める");

            Assert.IsTrue(encounter.TryStartEncounter());
            yield return null;
            Assert.AreEqual(1, cues.FiredCount, "やり直すと最初から出す");
            Assert.AreEqual("台詞1", _display.ShownText);
            encounter.AbortEncounter();
        }

        [UnityTest]
        public IEnumerator EncounterCues_ElapsedArrival_ActivatesArrivalAndHidesItWhenEncounterEnds()
        {
            GameObject arrival = new GameObject("Aid arrival");
            SceneManager.MoveGameObjectToScene(arrival, _room);
            arrival.SetActive(false);
            GameObject placed = new GameObject("Aid already placed");
            SceneManager.MoveGameObjectToScene(placed, _room);
            (EncounterSession3D encounter, EncounterCues3D cues) = CreateEncounter(new EncounterCues3D.Cue
            {
                label = "aid",
                trigger = EncounterCueTrigger.Elapsed,
                seconds = 0.2f,
                actions = new[]
                {
                    new EncounterCues3D.CueAction { type = EncounterCueActionType.Arrival, arrival = arrival, markerSeconds = 2f },
                    new EncounterCues3D.CueAction { type = EncounterCueActionType.Arrival, arrival = placed },
                    new EncounterCues3D.CueAction { type = EncounterCueActionType.Line, conversation = k_Conversation, entryId = 2 },
                },
            });
            yield return null;
            Assert.IsTrue(encounter.TryStartEncounter());
            yield return null;
            Assert.IsFalse(arrival.activeSelf, "経過秒数に届くまでは出さない");

            float deadline = Time.realtimeSinceStartup + k_WaitSeconds;
            while (cues.FiredCount == 0 && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsTrue(arrival.activeSelf);
            Assert.AreEqual("台詞2", _display.ShownText);
            _display.Show("騎士", "ほかの機能の台詞");

            encounter.AbortEncounter();
            Assert.IsFalse(arrival.activeSelf, "遭遇が終わったら登場の演出を止める");
            Assert.IsTrue(placed.activeSelf, "最初から有効だったものは無効にしない");
            Assert.AreEqual("ほかの機能の台詞", _display.ShownText, "遭遇が出した台詞だけを消す");
        }

        [UnityTest]
        public IEnumerator EncounterCues_HealthRatio_FiresWhenEnemyDropsBelowRatio()
        {
            CharacterActor3D boss = CreateActor("Boss", CharacterFeature.Minion, new Vector3(5f, 0f, 0f));
            (EncounterSession3D encounter, EncounterCues3D cues) = CreateEncounter(new EncounterCues3D.Cue
            {
                label = "half",
                trigger = EncounterCueTrigger.ActorHealthRatio,
                actors = new[] { boss },
                ratio = 0.5f,
                actions = new[] { new EncounterCues3D.CueAction { type = EncounterCueActionType.Line, conversation = k_Conversation, entryId = 3 } },
            });
            yield return null;
            Assert.IsTrue(encounter.TryStartEncounter());
            yield return null;
            Assert.AreEqual(0, cues.FiredCount);

            ref CharacterResources resources = ref GameManager.Data.GetResources(boss.Actor.Hash);
            int maxHp = GameManager.Data.GetCharacterVitalLimitsByIndex(IndexOf(boss)).maxHp;
            resources.currentHp = maxHp / 2;
            yield return null;
            Assert.AreEqual(1, cues.FiredCount);
            Assert.AreEqual("台詞3", _display.ShownText);
            encounter.AbortEncounter();
        }

        private static int IndexOf(CharacterActor3D actor)
        {
            Assert.IsTrue(GameManager.Data.TryGetValue(actor.Actor.Hash, out int index));
            return index;
        }

        private (EncounterSession3D, EncounterCues3D) CreateEncounter(params EncounterCues3D.Cue[] cueList)
        {
            GameObject root = new GameObject("Encounter");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, _room);
            EncounterSession3D encounter = root.AddComponent<EncounterSession3D>();
            encounter.ConfigureForTest(_knight, _challenge, EncounterTraits.GroupBattle);
            EncounterCues3D cues = root.AddComponent<EncounterCues3D>();
            cues.ConfigureForTest(cueList);
            root.SetActive(true);
            return (encounter, cues);
        }

        private CharacterActor3D CreateActor(string name, CharacterFeature feature, Vector3 position)
        {
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Ally, feature);
            _assets.Add(info);
            GameObject actor = new GameObject(name);
            actor.SetActive(false);
            SceneManager.MoveGameObjectToScene(actor, _room);
            actor.transform.position = position;
            CharacterController body = actor.AddComponent<CharacterController>();
            body.height = 1.6f;
            body.center = Vector3.up * 0.8f;
            body.radius = 0.3f;
            CharacterActor3D character = actor.AddComponent<CharacterActor3D>();
            character.SetCharacterInfoForTest(info);
            character.SetMotionCatalogForTest(_catalog);
            actor.SetActive(true);
            return character;
        }
    }
}
