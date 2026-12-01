using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionQuestDefeatSubject3DPlayTests
    {
        private const string k_QuestId = "defeat-subject-test";
        private const string k_NodeId = "defeat";
        private const string k_SubjectId = "mine.sentinel";
        private const string k_PrecedingNodeId = "reach-mine";
        private readonly List<ScriptableObject> _assets = new();
        private GameObject _serializer;
        private Component _journal;
        private ScriptableObject _questAsset;
        private Scene _room;
        private Scene _otherRoom;

        [UnityTest]
        public IEnumerator DefeatSubject_WhenAttemptIsRestored_OnlyCountsItsRegisteredEnemyOnce()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager().GetComponent<GameManager>().enabled = false;
            _room = SceneManager.CreateScene("Quest defeat attempt");
            _otherRoom = SceneManager.CreateScene("Other quest room");
            CharacterActor3D knight = CreateActor("Knight", _room, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D target = CreateActor("Sentinel", _room, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D decoy = CreateActor("Same kind", _room, CharacterBelong.Enemy, CharacterFeature.Minion);
            CharacterActor3D remote = CreateActor("Other area's sentinel", _otherRoom, CharacterBelong.Enemy, CharacterFeature.Minion);
            CreateQuest(target);
            yield return null;
            yield return null;

            AcceptQuest();
            SetState(ActiveNode(), "Active");
            SaveManager saves = GameManager.Saves;
            Assert.IsTrue(saves.Save(0).entries.ContainsKey("PixelCrushers.Story"));
            ActorRef original = target.Actor;
            Assert.IsTrue(original.IsValid);
            GameManager.Events.FireCharacterDeath(original, knight.Actor);
            Assert.IsTrue(Strike(knight, decoy).isKill);
            Assert.IsTrue(Strike(knight, remote).isKill);
            Assert.AreEqual(0, CountCompletedConditions());

            Cycle(target);
            Assert.AreNotEqual(original, target.Actor);
            Assert.IsTrue(Strike(knight, target).isKill);
            GameManager.Events.FireCharacterDeath(original, knight.Actor);
            Assert.AreEqual(0, CountCompletedConditions());

            Cycle(target);
            Assert.IsTrue(saves.Load(0));
            yield return WaitForRestore();
            GameManager.Events.FireCharacterDeath(original, knight.Actor);
            Assert.AreEqual(0, CountCompletedConditions());
            ActorRef eligible = target.Actor;
            Assert.IsTrue(Strike(knight, target).isKill);
            GameManager.Events.FireCharacterDeath(eligible, knight.Actor);
            Assert.AreEqual(1, CountCompletedConditions());

            Assert.IsNotNull(saves.Save(1));
            Cycle(target);
            Assert.IsTrue(saves.Load(1));
            yield return WaitForRestore();
            Assert.IsTrue(Strike(knight, target).isKill);
            Assert.AreEqual(1, CountCompletedConditions());
        }

        [UnityTest]
        public IEnumerator DefeatSubject_WhenPrecedingNodeCompletes_BindsWhileQuestRemainsActive()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager().GetComponent<GameManager>().enabled = false;
            _room = SceneManager.CreateScene("Quest defeat after reaching mine");
            CharacterActor3D knight = CreateActor("Knight", _room, CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D target = CreateActor("Sentinel", _room, CharacterBelong.Enemy, CharacterFeature.Minion);
            CreateQuest(target, withPrecedingNode: true);
            yield return null;
            yield return null;

            object started = AcceptQuest();
            Assert.That(State(started), Is.EqualTo("Active"));
            Assert.That(State(FindNode(k_PrecedingNodeId)), Is.EqualTo("Active"));
            Assert.That(State(ActiveNode()), Is.EqualTo("Inactive"));
            Assert.That(CountCompletedConditions(), Is.Zero);
            object preceding = FindNode(k_PrecedingNodeId);
            object condition = Conditions(preceding)[0];
            condition.GetType().GetMethod("SetTrue").Invoke(condition, null);
            Assert.That(State(preceding), Is.EqualTo("True"));
            Assert.That(State(ActiveNode()), Is.EqualTo("Active"));
            Assert.That(State(started), Is.EqualTo("Active"));

            Assert.IsTrue(Strike(knight, target).isKill);
            Assert.That(CountCompletedConditions(), Is.EqualTo(1));
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_otherRoom.isLoaded) { yield return SceneManager.UnloadSceneAsync(_otherRoom); }
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            if (_questAsset != null)
            {
                FindType("PixelCrushers.QuestMachine.QuestMachine")
                    .GetMethod("UnregisterQuestAsset", new[] { _questAsset.GetType() }).Invoke(null, new object[] { _questAsset });
            }
            Object.Destroy(_serializer);
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private void CreateQuest(CharacterActor3D target, bool withPrecedingNode = false)
        {
            _serializer = new GameObject("Quest save serializer");
            _serializer.AddComponent(FindType("PixelCrushers.SaveSystem"));
            _serializer.AddComponent(FindType("PixelCrushers.JsonDataSerializer"));

            GameObject story = AddToScene("Quest journal", _room);
            story.SetActive(false);
            Component configuration = story.AddComponent(FindType("PixelCrushers.QuestMachine.QuestMachineConfiguration"));
            Property(configuration, "allowOnlyOneInstance").SetValue(configuration, false);
            _journal = story.AddComponent(FindType("PixelCrushers.QuestMachine.QuestJournal"));
            Property(_journal, "includeInSavedGameData").SetValue(_journal, true);
            Property(_journal, "saveQuestsToJson").SetValue(_journal, true);

            Type questType = FindType("PixelCrushers.QuestMachine.Quest");
            _questAsset = ScriptableObject.CreateInstance(questType);
            _assets.Add(_questAsset);
            questType.GetMethod("Initialize").Invoke(_questAsset, null);
            Property(_questAsset, "id").SetValue(_questAsset, StringField(k_QuestId));
            object startNode = Property(_questAsset, "startNode").GetValue(_questAsset);
            Property(startNode, "id").SetValue(startNode, StringField(k_QuestId + ".start"));

            Type nodeType = FindType("PixelCrushers.QuestMachine.QuestNode");
            Type conditionNode = FindType("PixelCrushers.QuestMachine.QuestNodeType");
            object node = Activator.CreateInstance(nodeType, StringField(k_NodeId), StringField(k_NodeId),
                Enum.Parse(conditionNode, "Condition"), false);
            IList conditions = Conditions(node);
            conditions.Add(CreateCondition(k_SubjectId));
            conditions.Add(CreateCondition("mine.another-subject"));
            IList nodes = (IList)Property(_questAsset, "nodeList").GetValue(_questAsset);
            if (withPrecedingNode)
            {
                object preceding = Activator.CreateInstance(nodeType, StringField(k_PrecedingNodeId), StringField(k_PrecedingNodeId),
                    Enum.Parse(conditionNode, "Condition"), false);
                Conditions(preceding).Add(CreateCondition(k_PrecedingNodeId));
                int precedingIndex = nodes.Add(preceding);
                ((IList)Property(startNode, "childIndexList").GetValue(startNode)).Add(precedingIndex);
                ((IList)Property(preceding, "childIndexList").GetValue(preceding)).Add(nodes.Count);
            }
            nodes.Add(node);

            Component saveBridge = story.AddComponent(FindType("Game.Runtime.PixelCrushersSaveSlotBridge"));
            SetField(saveBridge, "questJournal", _journal);
            Component subject = story.AddComponent(FindType("Game.Runtime.ExpeditionQuestDefeatSubject3D"));
            SetField(subject, "quest", _questAsset);
            SetField(subject, "journal", _journal);
            SetField(subject, "target", target);
            SetField(subject, "subjectId", k_SubjectId);
            SetField(subject, "nodeId", k_NodeId);
            story.SetActive(true);
        }

        private ScriptableObject CreateCondition(string subjectId)
        {
            ScriptableObject condition = ScriptableObject.CreateInstance(FindType("Game.Runtime.ExpeditionDefeatQuestCondition"));
            SetField(condition, "subjectId", subjectId);
            _assets.Add(condition);
            return condition;
        }

        private object AcceptQuest()
        {
            Type questMachine = FindType("PixelCrushers.QuestMachine.QuestMachine");
            Type questType = _questAsset.GetType();
            questMachine.GetMethod("RegisterQuestAsset", new[] { questType }).Invoke(null, new object[] { _questAsset });
            object accepted = questMachine.GetMethod("GiveQuestToQuester", new[] { questType, _journal.GetType() })
                .Invoke(null, new object[] { _questAsset, _journal });
            Assert.IsNotNull(accepted);
            Assert.AreSame(accepted, FindQuest());
            return accepted;
        }

        private int CountCompletedConditions()
        {
            object node = ActiveNode();
            object set = Property(node, "conditionSet").GetValue(node);
            return (int)Property(set, "numTrueConditions").GetValue(set);
        }

        private object FindQuest() => _journal.GetType().GetMethod("FindQuest", new[] { typeof(string) })
            .Invoke(_journal, new object[] { k_QuestId });

        private object ActiveNode() => FindNode(k_NodeId);

        private object FindNode(string id)
        {
            object quest = FindQuest();
            return quest.GetType().GetMethod("GetNode", new[] { typeof(string) }).Invoke(quest, new object[] { id });
        }

        private static IList Conditions(object node)
        {
            object set = Property(node, "conditionSet").GetValue(node);
            return (IList)Property(set, "conditionList").GetValue(set);
        }

        private static string State(object owner) => owner.GetType().GetMethod("GetState").Invoke(owner, null).ToString();

        private static IEnumerator WaitForRestore()
        {
            yield return null;
            yield return null;
            yield return null;
        }

        private CharacterActor3D CreateActor(string name, Scene scene, CharacterBelong belong, CharacterFeature feature)
        {
            GameObject owner = AddToScene(name, scene);
            owner.SetActive(false);
            owner.AddComponent<CharacterController>();
            CharacterActor3D actor = owner.AddComponent<CharacterActor3D>();
            CharacterInfo definition = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
            _assets.Add(definition);
            actor.SetCharacterInfoForTest(definition);
            owner.SetActive(true);
            return actor;
        }

        private static GameObject AddToScene(string name, Scene scene)
        {
            GameObject root = new GameObject(name);
            SceneManager.MoveGameObjectToScene(root, scene);
            return root;
        }

        private static void Cycle(CharacterActor3D actor)
        {
            actor.gameObject.SetActive(false);
            actor.gameObject.SetActive(true);
        }

        private static DamageResult Strike(CharacterActor3D source, CharacterActor3D target)
        {
            AttackMotionData motion = new AttackMotionData { attackElement = Element.Slash, motionValue = 100f };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(source.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext capture));
            DamageData hit = CombatDataHelper.BuildDamageData(source.ObjectHash, target.ObjectHash, motion, capture.AttackStats);
            capture.ApplyTo(ref hit, target.Actor);
            return target.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, source.transform.position);
        }

        private static void SetState(object owner, string state)
        {
            Type stateType = owner.GetType().GetMethod("GetState").ReturnType;
            owner.GetType().GetMethod("SetState", new[] { stateType, typeof(bool) })
                .Invoke(owner, new[] { Enum.Parse(stateType, state), true });
        }

        private static object StringField(string value) => Activator.CreateInstance(FindType("PixelCrushers.StringField"), value);
        private static PropertyInfo Property(object target, string name) => target.GetType().GetProperty(name);
        private static void SetField(object target, string name, object value) => target.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private static Type FindType(string name) => Type.GetType($"{name}, Assembly-CSharp")
            ?? Type.GetType($"{name}, Assembly-CSharp-firstpass", throwOnError: true);
    }
}
