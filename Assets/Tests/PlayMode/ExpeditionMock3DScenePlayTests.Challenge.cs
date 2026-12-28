#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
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
        public IEnumerator DrillChallenge_UnrelatedAllyArrowKeepsFlyingWhenTimingStarts()
        {
            yield return OpenTrainingPost();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D opponent = Find<CharacterActor3D>("[PLACEHOLDER] Drill opponent");
            ActorRef practice = opponent.Actor;
            GameManager.Instance.enabled = false;
            var shape = new AttackProfile3D { shape = AttackShape3D.Projectile,
                targetLayers = LayerMask.GetMask("Player"), projectileRadius = .1f };
            var heal = new MagicDefinition { magicType = MagicType.Recover, healAmount = 10,
                bulletProfile = new BulletProfile { speed = 4, lifeTime = 2, moveType = BulletMoveType.Straight } };
            var context = AttackContext.Capture(knight.Actor, default, 1f, CharacterBelong.Ally, null,
                targetRelations: AttackTargetRelation.Friendly);
            Assert.IsTrue(GameManager.Projectiles3D.Spawn(knight.gameObject.scene, knight.Body.bounds.center,
                Vector3.up, shape, heal, default, context, default));
            int arrows = GameManager.Projectiles3D.ActiveCount;
            Submit(TrainingDocument(), "drill-time-attack");
            Assert.AreNotEqual(practice, opponent.Actor);
            Assert.AreEqual(arrows, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator DrillChallenge_EnterConfirmsWithoutQueuingAnAttack()
        {
            using ModalTestInput routing = new();
            Keyboard keys = AddDeviceBeforeLoad<Keyboard>();
            Mouse mouse = AddDeviceBeforeLoad<Mouse>();
            yield return OpenTrainingPost();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D opponent = Find<CharacterActor3D>("[PLACEHOLDER] Drill opponent");
            ActorRef practice = opponent.Actor;
            var control = knight.GetComponent<PlayerCharacterInput3D>();
            control.enabled = true;
            var input = knight.GetComponent<PlayerInput>();
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
            yield return null;
            TrainingDocument().Q<Button>("drill-time-attack").Focus();
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Enter));
            yield return null;
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            yield return null;
            yield return new WaitForFixedUpdate();
            Assert.AreNotEqual(practice, opponent.Actor);
            Assert.IsFalse(control.HasQueuedAttack);
            Assert.IsFalse(GameManager.Actions.Execution.HasPendingAttack(knight.Actor));
        }

        [UnityTest]
        public IEnumerator DrillChallenge_QueuedStanceSpellMustResolveInPractice()
        {
            using ModalTestInput routing = new();
            Gamepad pad = AddDeviceBeforeLoad<Gamepad>();
            yield return OpenTrainingPost();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D opponent = Find<CharacterActor3D>("[PLACEHOLDER] Drill opponent");
            ActorRef practice = opponent.Actor;
            var control = knight.GetComponent<PlayerCharacterInput3D>();
            control.enabled = true;
            var input = knight.GetComponent<PlayerInput>();
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Gamepad", pad);
            Assert.IsTrue(knight.GetComponent<PlayerCombatLoadout3D>().TryEquipWeapon(4205));
            yield return new WaitForFixedUpdate();
            InputSystem.QueueStateEvent(pad, new GamepadState { leftTrigger = 1 }.WithButton(GamepadButton.RightShoulder));
            InputSystem.Update();
            Submit(TrainingDocument(), "drill-time-attack");
            Assert.AreEqual(practice, opponent.Actor);
            Assert.IsTrue(control.HasQueuedAttack);
            InputSystem.QueueStateEvent(pad, new GamepadState());
            InputSystem.Update();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.Execution.HasPendingAttack(knight.Actor));
        }

        private static readonly bool[] s_BeforeLaunch = { true, false };

        [UnityTest]
        public IEnumerator DrillChallenge_PrefireStaysInPracticeUntilShotFinishes(
            [ValueSource(nameof(s_BeforeLaunch))] bool beforeLaunch)
        {
            yield return OpenTrainingPost();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D opponent = Find<CharacterActor3D>("[PLACEHOLDER] Drill opponent");
            EncounterGoal3D session = Find<EncounterGoal3D>("Reinforcement drill");
            PlayerCombatLoadout3D loadout = knight.GetComponent<PlayerCombatLoadout3D>();
            VisualElement root = TrainingDocument();
            GameManager.Instance.enabled = false;
            Assert.IsTrue(loadout.TryEquipWeapon(4202));
            AttackInfo shot = loadout.ResolveWeaponAttack();
            float windup = shot.GetMotion().preMotionDuration;
            Vector3 aim = Vector3.ProjectOnPlane(opponent.transform.position - knight.transform.position, Vector3.up);
            knight.transform.rotation = Quaternion.LookRotation(aim);
            Physics.SyncTransforms();
            ActorRef practiceOpponent = opponent.Actor;
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, shot, out _));
            GameManager.Actions.Execution.Tick(beforeLaunch ? windup * 0.7f : windup + 0.003f);
            if (!beforeLaunch)
            {
                GameManager.Actions.Execution.Tick(2f);
                Assert.Greater(GameManager.Projectiles3D.ActiveCount, 0);
                Assert.IsFalse(GameManager.Actions.Execution.GetPrimary(knight.Actor.Hash, out _));
            }
            Submit(root, "drill-time-attack");
            Assert.AreEqual(practiceOpponent, opponent.Actor);
            StringAssert.Contains("攻撃", root.Q<Label>("drill-rules").text);
            Assert.AreEqual(DisplayStyle.None, root.Q("drill-clock").style.display.value);
            if (beforeLaunch)
            {
                GameManager.Actions.Execution.Tick(windup * 0.3f + 0.003f);
                GameManager.Actions.Execution.Tick(2f);
            }
            AdvanceDrillShots();
            Assert.AreEqual(25, GameManager.Data.GetResources(opponent.Actor.Hash).currentHp);
            Assert.IsEmpty(TrainingRecords(0));

            Submit(root, "drill-time-attack");
            Assert.AreNotEqual(practiceOpponent, opponent.Actor);
            Assert.AreEqual(50, GameManager.Data.GetResources(opponent.Actor.Hash).currentHp);
            Physics.SyncTransforms();
            Assert.IsTrue(GameManager.Actions.Execute3D(knight, shot, out _));
            GameManager.Actions.Execution.Tick(windup + 0.003f);
            AdvanceDrillShots();
            Assert.AreEqual(25, GameManager.Data.GetResources(opponent.Actor.Hash).currentHp);
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            DamageData strike = DefenseDrillHit(sister, opponent);
            strike.motionValue = 20f;
            Assert.IsTrue(opponent.Damageable.ReceiveDamage3D(strike, sister.Body.bounds.center).isKill);
            PlaceKnight(knight, Find<Transform>("Drill goal").position);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(ChallengeState.Completed, session.Result.state);
            Assert.AreEqual(25, session.Result.totalDamageDealt, "開始前の射撃と仲間の攻撃は騎士の与ダメージに含めない");
            Assert.AreEqual(1, TrainingRecords(0)[0].attemptCount);
        }

        private static void AdvanceDrillShots()
        {
            for (int i = 0; i < 90 && GameManager.Projectiles3D.ActiveCount > 0; i++)
            {
                GameManager.Projectiles3D.SimulationTick(0.02f);
            }
        }

        [UnityTest]
        public IEnumerator DrillChallenge_RestIsUnavailableOnlyDuringTimedRunAndNextSavePersistsResult()
        {
            yield return OpenTrainingPost();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            CharacterActor3D opponent = Find<CharacterActor3D>("[PLACEHOLDER] Drill opponent");
            ExpeditionSavePoint3D point = MoveToCheckpoint(knight);
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp = 21;
            Assert.IsTrue(point.TrySaveCurrentSlot(), "通常訓練では休息可能");
            Assert.Greater(GameManager.Data.GetResources(knight.Actor.Hash).currentHp, 21);
            PlaceKnight(knight, Find<Transform>("Drill muster post").position);
            Submit(TrainingDocument(), "drill-time-attack");
            MoveToCheckpoint(knight);
            GameManager.Data.GetResources(knight.Actor.Hash).currentHp = 21;
            ulong generation = GameManager.Saves.ActiveSlotContentRevision;
            Assert.IsFalse(point.GetComponent<NpcInteraction3D>().CanInteract(knight.Actor.Hash));
            Assert.IsFalse(point.TrySaveCurrentSlot());
            Assert.AreEqual(generation, GameManager.Saves.ActiveSlotContentRevision);
            Assert.AreEqual(21, GameManager.Data.GetResources(knight.Actor.Hash).currentHp);

            DamageData strike = DefenseDrillHit(knight, opponent);
            strike.motionValue = 20f;
            Assert.IsTrue(opponent.Damageable.ReceiveDamage3D(strike, knight.Body.bounds.center).isKill);
            PlaceKnight(knight, Find<Transform>("Drill goal").position);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(ChallengeState.Completed, Find<EncounterGoal3D>("Reinforcement drill").Result.state);
            MoveToCheckpoint(knight);
            Assert.IsTrue(point.TrySaveCurrentSlot());
            Assert.Greater(GameManager.Data.GetResources(knight.Actor.Hash).currentHp, 21);
            ExpeditionSlot saved = ExpeditionLaunch.ReadSlot(point.Store, 0, p => p == k_Mock);
            Assert.IsTrue(point.TryRestoreFromTitle(GameManager.Saves, saved));
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            LeaderboardEntry record = TrainingRecords(0)[0];
            Assert.AreEqual(1, record.attemptCount);
            Assert.AreEqual(1, record.clearCount);
            Assert.Greater(record.bestScore, 0);
        }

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
