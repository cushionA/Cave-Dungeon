#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private IEnumerator OpenTrainingPost()
        {
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            NpcInteraction3D muster = Find<NpcInteraction3D>("Drill muster post");
            PlaceKnight(knight, muster.transform.position);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(muster.CanInteract(knight.Actor.Hash));
            muster.Interact(knight.Actor.Hash);
            Assert.IsFalse(Find<EncounterGoal3D>("Reinforcement drill").IsRunning);
            const string quest = "test.mine-survey.report";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(quest,
                new[] { new ExpeditionAidUnlocks.Completion(quest, "goblin-engineer") }));
            muster.Interact(knight.Actor.Hash);
            Assert.IsTrue(Find<EncounterGoal3D>("Reinforcement drill").IsRunning);
        }

        private VisualElement TrainingDocument() => Find<ExpeditionSquadPanel>("Expedition squad panel")
            .GetComponent<UIDocument>().rootVisualElement;

        private static LeaderboardEntry[] TrainingRecords(int slot)
            => (LeaderboardEntry[])GameManager.Saves.Save(slot).entries["LeaderboardManager"];

        [UnityTest]
        public IEnumerator DrillChallenge_ChooseTimeAttack_RequiresNewOpponentAndGoalThenSavesResult()
        {
            yield return OpenTrainingPost();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D opponent = Find<CharacterActor3D>("[PLACEHOLDER] Drill opponent");
            EncounterGoal3D session = Find<EncounterGoal3D>("Reinforcement drill");
            VisualElement root = TrainingDocument();
            ActorRef practiceOpponent = opponent.Actor;
            GameManager.Data.GetResources(practiceOpponent.Hash).currentHp = 1;
            Submit(root, "drill-time-attack");
            Assert.IsTrue(session.IsRunning);
            Assert.AreNotEqual(practiceOpponent, opponent.Actor);
            Assert.Greater(GameManager.Data.GetResources(opponent.Actor.Hash).currentHp, 1);
            Assert.AreEqual(DisplayStyle.Flex, root.Q("drill-clock").style.display.value);
            Assert.AreEqual(DisplayStyle.None, root.Q("expedition-squad").style.display.value);

            PlaceKnight(knight, Find<Transform>("Drill goal").position);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(session.IsRunning, "ゴール到着だけで相手を素通りできない");
            DamageData strike = DefenseDrillHit(knight, opponent);
            strike.motionValue = 20f;
            DamageResult hit = opponent.Damageable.ReceiveDamage3D(strike, knight.Body.bounds.center);
            Assert.IsTrue(hit.isKill);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(ChallengeState.Completed, session.Result.state);
            Assert.AreEqual(hit.totalDamage, session.Result.totalDamageDealt);
            Assert.IsFalse(opponent.gameObject.activeSelf);
            Assert.AreEqual(DisplayStyle.Flex, root.Q("drill-result").style.display.value);
            StringAssert.Contains("自己ベスト更新", root.Q<Label>("drill-outcome").text);
            StringAssert.Contains("秒", root.Q<Label>("drill-score").text);
            StringAssert.Contains("スコア", root.Q<Label>("drill-score").text);
            StringAssert.Contains("ランク", root.Q<Label>("drill-score").text);
            LeaderboardEntry[] records = TrainingRecords(0);
            Assert.AreEqual(1, records.Length);
            Assert.AreEqual(session.Result.challengeId, records[0].challengeId);
            Assert.AreEqual(session.Result.clearTime, records[0].bestTime);
            Assert.Greater(records[0].bestScore, 0);
            Assert.AreNotEqual(ChallengeRank.None, records[0].rank);
            Assert.AreEqual(1, records[0].attemptCount);
            Assert.AreEqual(1, records[0].clearCount);
            Submit(root, "drill-dismiss");
            Assert.AreEqual(DisplayStyle.None, root.Q("drill-result").style.display.value);

            NpcInteraction3D muster = Find<NpcInteraction3D>("Drill muster post");
            PlaceKnight(knight, muster.transform.position);
            muster.Interact(knight.Actor.Hash);
            StringAssert.Contains("クリア 1", root.Q<Label>("drill-best").text);
            Submit(root, "drill-time-attack");
            NpcInteraction3D retreat = Find<NpcInteraction3D>("Drill retreat post");
            PlaceKnight(knight, retreat.transform.position);
            retreat.Interact(knight.Actor.Hash);
            Assert.AreEqual(ChallengeState.Failed, session.Result.state);
            StringAssert.Contains("退出", root.Q<Label>("drill-outcome").text);
            LeaderboardEntry afterExit = TrainingRecords(1)[0];
            Assert.AreEqual(2, afterExit.attemptCount);
            Assert.AreEqual(1, afterExit.clearCount);
            Assert.AreEqual(records[0].bestTime, afterExit.bestTime);
            Assert.AreEqual(records[0].bestScore, afterExit.bestScore);
            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return null;
            Assert.AreEqual(DisplayStyle.None, root.Q("drill-result").style.display.value);
            Assert.AreEqual(1, TrainingRecords(0)[0].attemptCount);
        }

        [UnityTest]
        public IEnumerator DrillChallenge_KnightDeath_EndsTrialAndCountsFailureOnce()
        {
            yield return OpenTrainingPost();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D opponent = Find<CharacterActor3D>("[PLACEHOLDER] Drill opponent");
            EncounterGoal3D session = Find<EncounterGoal3D>("Reinforcement drill");
            VisualElement root = TrainingDocument();
            Submit(root, "drill-time-attack");
            DamageData strike = DefenseDrillHit(opponent, knight);
            strike.motionValue = 100f;
            DamageResult hit = knight.Damageable.ReceiveDamage3D(strike, opponent.Body.bounds.center);
            Assert.IsTrue(hit.isKill);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(ChallengeState.Failed, session.Result.state);
            Assert.AreEqual(1, session.Result.deathCount);
            Assert.AreEqual(hit.totalDamage, session.Result.totalDamageTaken);
            Assert.AreEqual(0, session.Result.score);
            Assert.IsFalse(opponent.gameObject.activeSelf);
            StringAssert.Contains("挑戦失敗", root.Q<Label>("drill-outcome").text);
            session.AbortEncounter();
            LeaderboardEntry failure = TrainingRecords(0)[0];
            Assert.AreEqual(1, failure.attemptCount);
            Assert.AreEqual(0, failure.clearCount);
        }

        [UnityTest]
        public IEnumerator DrillChallenge_TimeLimit_FailsWithoutBestAndLeavesPracticeUntimed()
        {
            yield return OpenTrainingPost();
            ExpeditionReinforcementDrill3D drill = Find<ExpeditionReinforcementDrill3D>("Reinforcement drill");
            EncounterGoal3D session = drill.GetComponent<EncounterGoal3D>();
            SerializedObject setup = new SerializedObject(drill);
            SerializedProperty challenge = setup.FindProperty("timeAttack");
            Assert.IsNotNull(challenge);
            ChallengeDefinition authored = (ChallengeDefinition)challenge.objectReferenceValue;
            Assert.IsNotNull(authored);
            ChallengeDefinition shortTrial = Object.Instantiate(authored);
            try
            {
                shortTrial.SetForTest(authored.ChallengeId, authored.ChallengeName, ChallengeType.TimeAttack,
                    timeLimit: Time.fixedDeltaTime * 0.5f);
                challenge.objectReferenceValue = shortTrial;
                setup.ApplyModifiedPropertiesWithoutUndo();
                VisualElement root = TrainingDocument();
                Submit(root, "drill-time-attack");
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(ChallengeState.Failed, session.Result.state);
                StringAssert.Contains("時間切れ", root.Q<Label>("drill-outcome").text);
                LeaderboardEntry failure = TrainingRecords(0)[0];
                Assert.AreEqual(1, failure.attemptCount);
                Assert.AreEqual(0, failure.clearCount);
                Assert.AreEqual(float.MaxValue, failure.bestTime);
                Assert.AreEqual(ChallengeRank.None, failure.rank);

                drill.Open();
                yield return new WaitForFixedUpdate();
                Assert.IsTrue(session.IsRunning);
                drill.Withdraw();
                Assert.AreEqual(1, TrainingRecords(0)[0].attemptCount);
            }
            finally { Object.Destroy(shortTrial); }
        }

        [UnityTest]
        public IEnumerator DrillChallenge_ChangingSlots_DiscardsPendingAttempt()
        {
            yield return OpenTrainingPost();
            Assert.IsNotNull(GameManager.Saves.Save(1));
            VisualElement root = TrainingDocument();
            Submit(root, "drill-time-attack");
            Assert.IsTrue(GameManager.Saves.Load(1));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(Find<EncounterGoal3D>("Reinforcement drill").IsRunning);
            Assert.AreEqual(DisplayStyle.None, root.Q("drill-clock").style.display.value);
            Assert.AreEqual(DisplayStyle.None, root.Q("drill-result").style.display.value);
            Assert.IsEmpty(TrainingRecords(1));
        }
    }
}
#endif
