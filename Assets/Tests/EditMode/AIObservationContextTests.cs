using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public class AIObservationContextTests
    {
        [Test]
        public void ObservedPolicy_FinalSentinelCountersRepeatedHitsThenReturnsToThreat()
        {
            var room = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(
                "Assets/Scenes/LongExpedition/Reach72.unity");
            try
            {
                var battle = System.Array.Find(room.GetRootGameObjects(),
                    root => root.GetComponentInChildren<Game.Runtime.BossEncounter3D>(true) != null)
                    .GetComponentInChildren<Game.Runtime.BossEncounter3D>(true);
                using var serialized = new UnityEditor.SerializedObject(battle);
                var phase = (BossPhaseData)serialized.FindProperty("phases").GetArrayElementAtIndex(2).boxedValue;
                var policy = new AIObservedActionPolicy(phase.modes, phase.modeTransitionRules);
                var observation = new AIObservationContext();
                var owner = new ActorRef(1, 1);
                var threat = new ActorRef(2, 1);
                var recent = new ActorRef(3, 1);
                var log = new AIEventLog();
                log.Reset(owner);
                log.SetInterest(AIEventKinds.InterestOf(phase.modes, phase.modeTransitionRules));
                var chance = AIRuleChance.ForOwner(owner.Hash);
                void Decide(int tick, ActorRef expected, int mode, int slot)
                {
                    observation.BeginSnapshot(tick, tick);
                    observation.AddActor(Actor(1, 1, CharacterBelong.Enemy, Vector2.zero));
                    observation.AddActor(Actor(2, 1, CharacterBelong.Ally, Vector2.right * 4f));
                    observation.AddActor(Actor(3, 1, CharacterBelong.Ally, Vector2.left));
                    observation.SetDamageScoresAvailable();
                    observation.RecordDamageScore(owner, threat, 30f);
                    observation.RecordLastAttacker(owner, recent);
                    observation.SetEventLog(log);
                    Assert.IsTrue(policy.TryDecide(observation, owner, threat, true, chance, out var target, out var action));
                    Assert.AreEqual(mode, policy.CurrentModeIndex);
                    Assert.AreEqual(expected, target);
                    Assert.AreEqual(phase.modes[mode].actions[slot].actionDefinitionId, action.actionDefinitionId);
                }
                Assert.IsTrue(log.Record(new AIEvent { kind = AIEventKind.DamageTaken, time = 1 }));
                Decide(1, threat, 0, 0);
                Assert.IsTrue(log.Record(new AIEvent { kind = AIEventKind.DamageTaken, time = 2 }));
                Decide(2, recent, 1, 1);
                Decide(5, recent, 1, 1);
                Decide(6, threat, 0, 0);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(room); }
        }

        [Test]
        public void ObservedPolicy_UsesSelectedAttackersDistanceAndRejectsReusedHash()
        {
            var owner = new ActorRef(1, 1);
            var nearest = new ActorRef(2, 1);
            var attacker = new ActorRef(3, 1);
            var observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Enemy, Vector2.zero));
            observation.AddActor(Actor(2, 1, CharacterBelong.Ally, Vector2.right));
            observation.AddActor(Actor(3, 1, CharacterBelong.Ally, Vector2.right * 4f));
            observation.RecordLastAttacker(owner, attacker);
            var policy = new AIObservedActionPolicy(new AIMode
            {
                targetRules = new[] { new AIRule { probability = 100 } },
                targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.LastAttacker, isDescending = true } },
                actions = new[] { new ActionSlot { actionDefinitionId = "shot" }, new ActionSlot { actionDefinitionId = "burst" } },
                actionRules = new[] { new AIRule
                {
                    actionIndex = 1, probability = 100,
                    conditions = new[] { new AICondition { conditionType = AIConditionType.Distance,
                        compareOp = CompareOp.LessEqual, operandA = 1 } },
                } },
            });
            var chance = AIRuleChance.ForOwner(owner.Hash);
            Assert.IsTrue(policy.TryDecide(observation, owner, nearest, true, chance, out ActorRef target, out ActionSlot action));
            Assert.AreEqual(attacker, target);
            Assert.AreEqual("shot", action.actionDefinitionId);

            observation.BeginSnapshot(2, 1f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Enemy, Vector2.zero));
            observation.AddActor(Actor(3, 2, CharacterBelong.Ally, Vector2.right));
            observation.RecordLastAttacker(owner, attacker);
            Assert.IsTrue(policy.TryDecide(observation, owner, attacker, true, chance, out target, out action));
            Assert.IsFalse(target.IsValid);
        }

        [Test]
        public void CharacterElements_LegacyFieldsStaySerializedAndPointAuthorsToTheActiveSettings()
        {
            Game.Core.CharacterInfo enemy = ScriptableObject.CreateInstance<Game.Core.CharacterInfo>();
            try
            {
                using UnityEditor.SerializedObject serialized = new(enemy);
                foreach (string field in new[] { "weakPoint", "attackElement" })
                {
                    Assert.IsNotNull(serialized.FindProperty(field), field);
                    Assert.IsTrue(typeof(Game.Core.CharacterInfo).GetField(field).IsDefined(typeof(HideInInspector), false), field);
                }
                string Hint(string field) => ((TooltipAttribute)System.Attribute.GetCustomAttribute(
                    typeof(Game.Core.CharacterInfo).GetField(field), typeof(TooltipAttribute)))?.tooltip;
                Assert.That(Hint(nameof(enemy.baseDefense)), Does.Contain("弱点"));
                Assert.That(Hint(nameof(enemy.baseAttack)), Does.Contain("AttackInfo"));
                Assert.IsFalse(typeof(AttackInfo).GetField(nameof(AttackInfo.attackElement)).IsDefined(typeof(HideInInspector), false));
                Assert.IsFalse(typeof(TargetFilter).GetField(nameof(TargetFilter.weakPoint)).IsDefined(typeof(HideInInspector), false));
            }
            finally { Object.DestroyImmediate(enemy); }
        }

        [Test]
        public void CharacterElements_DefenseControlsAiWeaknessAndTheMoveControlsOutgoingDamage()
        {
            Game.Core.CharacterInfo enemy = ScriptableObject.CreateInstance<Game.Core.CharacterInfo>();
            AttackInfo move = ScriptableObject.CreateInstance<AttackInfo>();
            try
            {
                enemy.belong = CharacterBelong.Enemy;
                enemy.baseAttack = new ElementalStatus { fire = 20, thunder = 10 };
                enemy.weakPoint = Element.Dark;
                enemy.attackElement = Element.Pierce;
                move.attackElement = Element.Thunder;
                Check(0, true, Element.Thunder);
                enemy.baseDefense.fire = 4;
                move.baseDamage = new ElementalStatus { fire = 3 };
                Check(1, false, Element.Fire);
                enemy.baseDefense.fire = -1;
                move.baseDamage = new ElementalStatus { slash = 2, thunder = 1 };
                Check(2, true, Element.Slash | Element.Thunder);

                void Check(int tick, bool weak, Element expected)
                {
                    CombatStats combat = enemy.CreateRegistration().baseStats.combat;
                    AIActorObservation target = AIActorObservation.Capture(new ActorRef(2, 2),
                        new CharacterVitals { currentHp = 100, maxHp = 100 }, combat,
                        CharacterFlags.Pack(enemy.belong, 0, ActState.Neutral, AbilityFlag.None));
                    AIObservationContext observation = new();
                    observation.BeginSnapshot(tick, 0f);
                    observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
                    observation.AddActor(target);
                    Assert.AreEqual(weak, observation.Matches(new TargetFilter { weakPoint = Element.Fire }, 1, target));
                    AttackMotionData motion = CombatDataHelper.BuildMotionData(move);
                    Assert.AreEqual(expected, CombatDataHelper.BuildDamageData(2, 1, motion, combat.attack).attackElement);
                }
            }
            finally
            {
                Object.DestroyImmediate(move);
                Object.DestroyImmediate(enemy);
            }
        }

        [TestCase(1.01f, true)]
        [TestCase(1f, false)]
        [TestCase(0.99f, false)]
        [TestCase(float.NaN, false)]
        public void FirstStrike_RequiresImpactStrictlyBeforeRecovery(float stun, bool expected)
        {
            Assert.AreEqual(expected, AIFirstStrikeTiming.CanLandBefore(0.25f, 0.5f, 0.125f, 0.125f, stun, out float seconds));
            Assert.AreEqual(1f, seconds);
            Assert.IsFalse(AIFirstStrikeTiming.CanLandBefore(float.PositiveInfinity, 0f, 0f, 0f, stun, out _));
        }

        private static AIActorObservation Actor(int hash, uint generation, CharacterBelong belong,
            Vector2 position, bool vanished = false)
        {
            CharacterFlags flags = CharacterFlags.Pack(belong, 0, ActState.Neutral, AbilityFlag.None);
            flags.IsVanished = vanished;
            return AIActorObservation.Capture(new ActorRef(hash, generation),
                new CharacterVitals { currentHp = 100, maxHp = 100 }, default, flags, planarPosition: position);
        }

        [Test]
        public void AIObservation_LiveValuesChange_AllJudgmentsKeepTheCapturedVersion()
        {
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(7, 0.14f);
            AIActorObservation owner = Actor(1, 1, CharacterBelong.Ally, Vector2.zero);
            CharacterVitals targetVitals = new CharacterVitals { currentHp = 100, maxHp = 100 };
            AIActorObservation target = AIActorObservation.Capture(new ActorRef(2, 2), targetVitals, default,
                CharacterFlags.Pack(CharacterBelong.Enemy, 0, ActState.Neutral, AbilityFlag.None), planarPosition: new Vector2(3f, 4f));
            observation.AddActor(owner);
            observation.AddActor(target);
            targetVitals.currentHp = 5;

            AICondition condition = new AICondition { conditionType = AIConditionType.Distance, compareOp = CompareOp.Equal, operandA = 5 };
            Assert.IsTrue(ConditionEvaluator.Evaluate(condition, 1, 2, observation));
            Assert.IsTrue(observation.TryGetActor(2, out AIActorObservation captured));
            Assert.AreEqual(100, captured.currentHp);
            Assert.AreEqual(new Vector2(3f, 4f), captured.position);
            Assert.AreEqual(7, observation.Tick);
        }

        [Test]
        public void AIObservation_UnavailableSources_DoNotMatchZeroButAnObservedEmptyPopulationDoes()
        {
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
            AICondition missing = new AICondition { conditionType = AIConditionType.NearbyHostileProjectileCount, compareOp = CompareOp.Equal, operandA = 0 };
            Assert.IsFalse(ConditionEvaluator.Evaluate(missing, 1, 0, observation));
            missing.conditionType = AIConditionType.EventFired;
            Assert.IsFalse(ConditionEvaluator.Evaluate(missing, 1, 0, observation));
            missing.conditionType = AIConditionType.DamageScore;
            Assert.IsFalse(ConditionEvaluator.Evaluate(missing, 1, 1, observation));

            AICondition count = new AICondition
            {
                conditionType = AIConditionType.Count, compareOp = CompareOp.Equal, operandA = 0,
                filter = new TargetFilter { belong = CharacterBelong.Enemy },
            };
            Assert.IsTrue(ConditionEvaluator.Evaluate(count, 1, 0, observation));
        }

        [Test]
        public void AIObservation_DamageScoresAndTargetCounts_BecomeAvailableIndependentlyPerSnapshot()
        {
            var observation = new AIObservationContext();
            var owner = Actor(1, 1, CharacterBelong.Ally, Vector2.zero);
            var enemy = Actor(2, 2, CharacterBelong.Enemy, Vector2.right);
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(owner);
            observation.AddActor(enemy);
            observation.SetDamageScoresAvailable();
            Assert.IsTrue(observation.TryGetDamageScore(1, 2, out float score));
            Assert.AreEqual(0f, score);
            Assert.IsFalse(observation.TryGetTargetingCount(2, out _));
            observation.SetTargetRelationsAvailable();

            observation.BeginSnapshot(2, 1f);
            observation.AddActor(owner);
            observation.AddActor(enemy);
            Assert.IsFalse(observation.TryGetTargetingCount(2, out _));
            observation.SetTargetRelationsAvailable();
            Assert.IsTrue(observation.TryGetTargetingCount(2, out int count));
            Assert.AreEqual(0, count);
            Assert.IsFalse(observation.TryGetDamageScore(1, 2, out _));
        }

        [Test]
        public void AIObservation_DamageScores_AreOwnedByObserverAndFrozenForTheTick()
        {
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 1f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
            observation.AddActor(Actor(2, 2, CharacterBelong.Enemy, Vector2.right));
            observation.AddActor(Actor(3, 3, CharacterBelong.Enemy, Vector2.left));
            observation.SetDamageScoresAvailable();
            observation.RecordDamageScore(new ActorRef(1, 1), new ActorRef(2, 2), 20f);
            observation.RecordDamageScore(new ActorRef(1, 1), new ActorRef(3, 3), 5f);
            AITargetSelect select = new AITargetSelect { sortKey = TargetSortKey.DamageScore, isDescending = true, filter = new TargetFilter { belong = CharacterBelong.Enemy } };
            Assert.AreEqual(2, TargetSelector.SelectTarget(select, 1, observation));
            Assert.IsTrue(observation.TryGetDamageScore(2, 1, out float unrecorded));
            Assert.AreEqual(0f, unrecorded);
            Assert.IsTrue(observation.TryGetDamageScore(1, 2, out float recorded));
            Assert.AreEqual(20f, recorded);
        }

        [Test]
        public void AIObservation_TargetingCount_UsesActualRelationsAndKeepsItsSnapshot()
        {
            AITargetRelations targets = new AITargetRelations();
            ActorRef first = new ActorRef(1, 1);
            ActorRef second = new ActorRef(2, 2);
            ActorRef target = new ActorRef(3, 3);
            targets.Register(first); targets.Register(second); targets.Register(target);
            targets.SetTarget(first, target); targets.SetTarget(second, target);
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Enemy, Vector2.zero));
            observation.AddActor(Actor(2, 2, CharacterBelong.Enemy, Vector2.right));
            observation.AddActor(Actor(3, 3, CharacterBelong.Ally, Vector2.left));
            observation.AddActor(Actor(4, 4, CharacterBelong.Ally, Vector2.up));
            targets.CopyTo(observation);
            AITargetSelect select = new AITargetSelect
            {
                sortKey = TargetSortKey.TargetingCount, isDescending = true,
                filter = new TargetFilter { belong = CharacterBelong.Ally },
            };
            Assert.AreEqual(3, TargetSelector.SelectTarget(select, 1, observation));
            targets.SetTarget(first, default);
            Assert.IsTrue(observation.TryGetTargetingCount(3, out int count));
            Assert.AreEqual(2, count);
        }

        [Test]
        public void AIObservation_TargetOfDistinguishesIdleMissingAndReusedActors()
        {
            var observation = new AIObservationContext();
            var relations = new AITargetRelations();
            var attacker = Actor(1, 1, CharacterBelong.Enemy, Vector2.zero);
            var player = Actor(2, 2, CharacterBelong.Ally, Vector2.right);
            var unregistered = Actor(3, 3, CharacterBelong.Ally, Vector2.left);
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(attacker);
            observation.AddActor(player);
            observation.AddActor(unregistered);
            relations.Register(attacker.actor);
            relations.Register(player.actor);
            Assert.IsFalse(observation.TryGetTargetOf(attacker.actor, out _));
            Assert.IsTrue(relations.SetTarget(attacker.actor, player.actor));
            relations.CopyTo(observation);
            Assert.IsTrue(observation.TryGetTargetOf(attacker.actor, out ActorRef target));
            Assert.AreEqual(player.actor, target);
            Assert.IsTrue(observation.TryGetTargetOf(player.actor, out ActorRef idleTarget));
            Assert.IsFalse(idleTarget.IsValid);
            Assert.IsFalse(observation.TryGetTargetOf(unregistered.actor, out _));

            var replacement = Actor(player.actor.Hash, 99, CharacterBelong.Ally, Vector2.right);
            relations.Register(replacement.actor);
            Assert.IsTrue(observation.TryGetTargetOf(attacker.actor, out target));
            Assert.AreEqual(player.actor, target);
            observation.BeginSnapshot(2, 1f);
            observation.AddActor(attacker);
            observation.AddActor(replacement);
            relations.CopyTo(observation);
            var allyFilter = new TargetFilter { belong = CharacterBelong.Ally };
            Assert.IsFalse(observation.Matches(allyFilter, attacker.actor.Hash, player));
            Assert.IsTrue(observation.Matches(allyFilter, attacker.actor.Hash, replacement));
            Assert.IsFalse(observation.TryGetTargetOf(player.actor, out _));
            Assert.IsTrue(observation.TryGetTargetOf(attacker.actor, out idleTarget));
            Assert.IsFalse(idleTarget.IsValid);
            observation.SetProtectedPlayer(player.actor);
            Assert.IsFalse(observation.ProtectedPlayer.IsValid);
        }

        [Test]
        public void AIObservation_ActorGround_KeepsFeetSceneAndSurfaceOnlyForTheSampledTick()
        {
            var observation = new AIObservationContext();
            var target = Actor(1, 1, CharacterBelong.Enemy, new Vector2(3f, -2f));
            var feet = new Vector3(3f, 4.5f, -2f);
            var motion = new ActorMotion3D(default, 2,
                ActorMotionFlags.Sampled | ActorMotionFlags.BodyEnabled | ActorMotionFlags.Grounded, 513);
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(target);
            observation.SetActorGround(target.actor, new ActorPose3D(feet, 0f), motion);

            Assert.IsTrue(observation.TryGetActorGround(target.actor, out AIObservedGround3D ground));
            Assert.AreEqual(feet, ground.Feet);
            Assert.AreEqual(2, ground.SceneSlot);
            Assert.AreEqual(513, ground.GroundSurfaceId);
            Assert.IsTrue(ground.IsGrounded);

            observation.BeginSnapshot(2, 0.02f);
            observation.AddActor(target);
            Assert.IsFalse(observation.TryGetActorGround(target.actor, out _));
        }

        [Test]
        public void AIObservation_ActorGround_DistinguishesAirborneFromUnsampled()
        {
            var observation = new AIObservationContext();
            var target = Actor(1, 1, CharacterBelong.Ally, Vector2.right);
            var pose = new ActorPose3D(new Vector3(1f, 8f, 0f), 0f);
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(target);
            observation.SetActorGround(target.actor, pose, new ActorMotion3D(default, 3, ActorMotionFlags.BodyEnabled, 0));
            Assert.IsFalse(observation.TryGetActorGround(target.actor, out _));

            observation.SetActorGround(target.actor, pose,
                new ActorMotion3D(default, 3, ActorMotionFlags.Sampled | ActorMotionFlags.BodyEnabled, 0));
            Assert.IsTrue(observation.TryGetActorGround(target.actor, out AIObservedGround3D ground));
            Assert.IsFalse(ground.IsGrounded);
            Assert.AreEqual(0, ground.GroundSurfaceId);
            Assert.AreEqual(pose.feet, ground.Feet);
            Assert.AreEqual(3, ground.SceneSlot);
        }

        [Test]
        public void AIObservation_ActorGround_DefersSightUntilReadAndInvalidatesOnSharedRowReplacement()
        {
            using var core = new GameManagerCore();
            core.Initialize(8);
            var observation = core.CreateActorObservation();
            var observer = Actor(1, 1, CharacterBelong.Ally, Vector2.zero);
            var first = Actor(2, 1, CharacterBelong.Enemy, Vector2.right);
            var next = Actor(2, 2, CharacterBelong.Enemy, Vector2.right);
            var motion = new ActorMotion3D(default, 1, ActorMotionFlags.Sampled | ActorMotionFlags.BodyEnabled, 0);
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(observer);
            observation.AddActor(first);
            int checks = 0;
            observation.DeferCandidateSight(observer.actor, actor => { checks++; return actor == first.actor; });
            observation.SetActorGround(first.actor, default, motion);
            Assert.AreEqual(0, checks);
            Assert.IsTrue(observation.TryGetActorGround(first.actor, out _));
            Assert.IsTrue(observation.TryGetActorGround(first.actor, out _));
            Assert.AreEqual(1, checks);
            observation.AddActor(next);
            Assert.IsFalse(observation.TryGetActorGround(first.actor, out _));
            Assert.IsFalse(observation.TryGetActorGround(next.actor, out _));
            observation.SetActorGround(next.actor, default, motion);
            Assert.IsFalse(observation.TryGetActorGround(next.actor, out _));
            Assert.AreEqual(2, checks);
        }

        [Test]
        public void AIObservation_ActorGround_OnlyExposesVisibleActorsOfTheCurrentGeneration()
        {
            var observation = new AIObservationContext();
            var visible = Actor(1, 2, CharacterBelong.Enemy, Vector2.zero);
            var previous = new ActorRef(1, 1);
            var hidden = Actor(2, 1, CharacterBelong.Enemy, Vector2.zero, vanished: true);
            var missing = new ActorRef(3, 1);
            var pose = new ActorPose3D(Vector3.zero, 0f);
            var motion = new ActorMotion3D(default, 1,
                ActorMotionFlags.Sampled | ActorMotionFlags.BodyEnabled | ActorMotionFlags.Grounded, 7);
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(visible);
            observation.AddActor(hidden);
            observation.SetActorGround(previous, pose, motion);
            observation.SetActorGround(hidden.actor, pose, motion);
            observation.SetActorGround(missing, pose, motion);
            Assert.IsFalse(observation.TryGetActorGround(visible.actor, out _));
            Assert.IsFalse(observation.TryGetActorGround(hidden.actor, out _));
            Assert.IsFalse(observation.TryGetActorGround(missing, out _));

            observation.SetActorGround(visible.actor, pose, motion);
            Assert.IsTrue(observation.TryGetActorGround(visible.actor, out _));
            Assert.IsFalse(observation.TryGetActorGround(previous, out _));
        }

        [Test]
        public void AIObservation_StunSampleRejectsMissingSourceAndOldGeneration()
        {
            var observation = new AIObservationContext();
            var target = Actor(10, 1, CharacterBelong.Enemy, Vector2.zero);
            var replaced = Actor(10, 2, CharacterBelong.Enemy, Vector2.zero);
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(target);
            Assert.IsFalse(observation.TryGetStunRemaining(target.actor, out _));
            observation.SetStunRemaining(target.actor, 0f);
            Assert.IsTrue(observation.TryGetStunRemaining(target.actor, out float seconds));
            Assert.AreEqual(0f, seconds);
            observation.BeginSnapshot(2, 1f);
            observation.AddActor(replaced);
            observation.SetStunRemaining(target.actor, 5f);
            Assert.IsFalse(observation.TryGetStunRemaining(target.actor, out _));
            Assert.IsFalse(observation.TryGetStunRemaining(replaced.actor, out _));
        }

        [Test]
        public void AIObservation_LastAttacker_UsesRecordedEventOrderInsteadOfHighestDamageScore()
        {
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 1f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
            observation.AddActor(Actor(2, 2, CharacterBelong.Enemy, Vector2.right));
            observation.AddActor(Actor(3, 3, CharacterBelong.Enemy, Vector2.left));
            AITargetSelect select = new AITargetSelect
            {
                sortKey = TargetSortKey.LastAttacker, isDescending = true,
                filter = new TargetFilter { belong = CharacterBelong.Enemy },
            };
            Assert.AreEqual(0, TargetSelector.SelectTarget(select, 1, observation));
            observation.RecordLastAttacker(new ActorRef(1, 1), new ActorRef(2, 2));
            Assert.AreEqual(2, TargetSelector.SelectTarget(select, 1, observation));
            Assert.IsFalse(observation.TryGetDamageScore(1, 2, out _));
            observation.SetDamageScoresAvailable();
            observation.RecordDamageScore(new ActorRef(1, 1), new ActorRef(2, 2), 100f);
            observation.RecordDamageScore(new ActorRef(1, 1), new ActorRef(3, 3), 5f);
            observation.RecordLastAttacker(new ActorRef(1, 1), new ActorRef(2, 2));
            observation.RecordLastAttacker(new ActorRef(1, 1), new ActorRef(3, 3));
            Assert.AreEqual(3, TargetSelector.SelectTarget(select, 1, observation));
        }


        [Test]
        public void AIObservation_NearbyCount_UsesFilterDistanceSeparatelyFromTheCountThreshold()
        {
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
            observation.AddActor(Actor(2, 2, CharacterBelong.Ally, new Vector2(5f, 0f)));
            observation.AddActor(Actor(3, 3, CharacterBelong.Ally, new Vector2(20f, 0f)));
            observation.AddActor(Actor(4, 4, CharacterBelong.Enemy, Vector2.right));
            AICondition condition = new AICondition
            {
                conditionType = AIConditionType.NearbyFaction, compareOp = CompareOp.GreaterEqual, operandA = 1,
                filter = new TargetFilter { distanceRange = new Vector2(0f, 10f) },
            };
            Assert.IsTrue(ConditionEvaluator.Evaluate(condition, 1, 0, observation));
            Assert.IsTrue(observation.TryGetConditionValue(condition, 1, 0, out float count));
            Assert.AreEqual(1f, count);
        }

        [Test]
        public void AIObservation_VanishedTarget_IsExcludedWithoutTreatingItAsDead()
        {
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
            AIActorObservation target = Actor(2, 2, CharacterBelong.Enemy, Vector2.right, vanished: true);
            observation.AddActor(target);
            AITargetSelect select = new AITargetSelect
            {
                sortKey = TargetSortKey.Distance,
                filter = new TargetFilter { belong = CharacterBelong.Enemy },
            };
            Assert.AreEqual(0, TargetSelector.SelectTarget(select, 1, observation));
            Assert.AreEqual(100, target.currentHp);
            Assert.AreEqual(ActState.Neutral, target.flags.ActState);
        }

        [TestCase(AIConditionType.HpRatio)]
        [TestCase(AIConditionType.MpRatio)]
        [TestCase(AIConditionType.StaminaRatio)]
        [TestCase(AIConditionType.ArmorRatio)]
        public void AIObservation_ResourceRatio_CapturesTheUnroundedPercent(AIConditionType conditionType)
        {
            CharacterVitals vitals = new CharacterVitals
            {
                currentHp = 17, maxHp = 53, currentMp = 17f, maxMp = 53,
                currentStamina = 17f, maxStamina = 53f, currentArmor = 17f, maxArmor = 53f,
            };
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(AIActorObservation.Capture(new ActorRef(1, 1), vitals, default, default));
            vitals.currentHp = 0;
            vitals.currentMp = vitals.currentStamina = vitals.currentArmor = 0f;

            AICondition condition = new AICondition { conditionType = conditionType, filter = new TargetFilter { includeSelf = true } };
            Assert.IsTrue(observation.TryGetConditionValue(condition, 1, 0, out float value));
            Assert.AreEqual(100f * 17f / 53f, value);
        }

        [TestCase(AIConditionType.HpRatio, 0)]
        [TestCase(AIConditionType.MpRatio, 0)]
        [TestCase(AIConditionType.StaminaRatio, 0)]
        [TestCase(AIConditionType.ArmorRatio, 0)]
        [TestCase(AIConditionType.HpRatio, -1)]
        [TestCase(AIConditionType.MpRatio, -1)]
        [TestCase(AIConditionType.StaminaRatio, -1)]
        [TestCase(AIConditionType.ArmorRatio, -1)]
        public void AIObservation_NonpositiveMaximum_KeepsTheZeroRatioFallback(AIConditionType conditionType, int maximum)
        {
            CharacterVitals vitals = new CharacterVitals
            {
                currentHp = 17, maxHp = maximum, currentMp = 17f, maxMp = maximum,
                currentStamina = 17f, maxStamina = maximum, currentArmor = 17f, maxArmor = maximum,
            };
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(AIActorObservation.Capture(new ActorRef(1, 1), vitals, default, default));
            AICondition condition = new AICondition { conditionType = conditionType, filter = new TargetFilter { includeSelf = true } };
            Assert.IsTrue(observation.TryGetConditionValue(condition, 1, 0, out float value));
            Assert.AreEqual(0f, value);
        }

        [Test]
        public void AIObservation_HpSort_UsesTheCapturedFractionWithoutPercentRoundTrip()
        {
            CharacterVitals vitals = new CharacterVitals { currentHp = 17, maxHp = 53 };
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(AIActorObservation.Capture(new ActorRef(1, 1), vitals, default, default));
            Assert.IsTrue(observation.TryGetSortValue(TargetSortKey.HpRatio, 1, 1, out float value));
            Assert.AreEqual(17f / 53f, value);
        }

        [TestCase(TargetSortKey.AttackPower)]
        [TestCase(TargetSortKey.DefensePower)]
        public void AIObservation_PowerSort_UsesAllCapturedElementChannels(TargetSortKey sortKey)
        {
            CharacterVitals vitals = new CharacterVitals { currentHp = 100, maxHp = 100 };
            CharacterFlags flags = CharacterFlags.Pack(CharacterBelong.Enemy, 0, ActState.Neutral, AbilityFlag.None);
            CombatStats strongest = new CombatStats
            {
                attack = new ElementalStatus { slash = 1, strike = 2, pierce = 3, fire = 4, thunder = 5, light = 6, dark = 7 },
                defense = new ElementalStatus { slash = 7, strike = 6, pierce = 5, fire = 4, thunder = 3, light = 2, dark = 1 },
            };
            CombatStats other = new CombatStats
            {
                attack = new ElementalStatus { slash = 27 },
                defense = new ElementalStatus { slash = 27 },
            };
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
            observation.AddActor(AIActorObservation.Capture(new ActorRef(2, 2), vitals, strongest, flags, planarPosition: Vector2.right));
            observation.AddActor(AIActorObservation.Capture(new ActorRef(3, 3), vitals, other, flags, planarPosition: Vector2.right));
            strongest = default;
            flags.IsVanished = true;

            AITargetSelect select = new AITargetSelect
            {
                sortKey = sortKey, isDescending = true,
                filter = new TargetFilter { belong = CharacterBelong.Enemy, distanceRange = new Vector2(0f, 10f) },
            };
            Assert.AreEqual(2, TargetSelector.SelectTarget(select, 1, observation));
        }

        [TestCase(Element.Fire, true)]
        [TestCase(Element.Slash, false)]
        [TestCase(Element.Fire | Element.Slash, true)]
        [TestCase(Element.Thunder | Element.Dark, true)]
        public void AIObservation_WeakPointFilter_KeepsCapturedNonpositiveDefenseSemantics(Element requested, bool expected)
        {
            CharacterVitals vitals = new CharacterVitals { currentHp = 100, maxHp = 100 };
            CharacterFlags flags = CharacterFlags.Pack(CharacterBelong.Enemy, 0, ActState.Neutral, AbilityFlag.None);
            CombatStats combat = new CombatStats
            {
                defense = new ElementalStatus { slash = 1, strike = 1, pierce = 1, fire = 0, thunder = 1, light = 1, dark = -2 },
            };
            AIActorObservation target = AIActorObservation.Capture(new ActorRef(2, 2), vitals, combat, flags);
            combat.defense.fire = 1;
            combat.defense.dark = 1;
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
            observation.AddActor(target);
            Assert.AreEqual(expected, observation.Matches(new TargetFilter { weakPoint = requested }, 1, target));
        }

        [Test]
        public void AIObservation_NewTickWithReusedHash_ReplacesResourcesAndCombatProjectionTogether()
        {
            AIObservationContext observation = new AIObservationContext();
            observation.BeginSnapshot(1, 0f);
            observation.AddActor(Actor(1, 1, CharacterBelong.Ally, Vector2.zero));
            observation.BeginSnapshot(2, 0.02f);
            observation.AddActor(AIActorObservation.Capture(new ActorRef(1, 2),
                new CharacterVitals { currentHp = 25, maxHp = 50 },
                new CombatStats { attack = new ElementalStatus { fire = 11 } },
                CharacterFlags.Pack(CharacterBelong.Enemy, 0, ActState.Neutral, AbilityFlag.None),
                planarPosition: new Vector2(9f, 2f)));

            Assert.IsFalse(observation.Contains(new ActorRef(1, 1)));
            Assert.IsTrue(observation.Contains(new ActorRef(1, 2)));
            Assert.IsTrue(observation.TryGetActor(1, out AIActorObservation replacement));
            Assert.AreEqual(new Vector2(9f, 2f), replacement.position);
            Assert.IsTrue(observation.TryGetSortValue(TargetSortKey.AttackPower, 1, 1, out float power));
            Assert.AreEqual(11f, power);
            Assert.IsTrue(observation.TryGetSortValue(TargetSortKey.HpRatio, 1, 1, out float fraction));
            Assert.AreEqual(0.5f, fraction);
        }

        [Test]
        public void AITargetRelations_DeathOrHashReuse_ClearsIncomingAndOutgoingReferences()
        {
            AITargetRelations targets = new AITargetRelations();
            ActorRef owner = new ActorRef(1, 1);
            ActorRef target = new ActorRef(2, 2);
            targets.Register(owner); targets.Register(target);
            Assert.IsTrue(targets.SetTarget(owner, target));
            targets.Remove(target);
            Assert.IsFalse(targets.TryGetTarget(owner, out _));
            targets.Register(new ActorRef(2, 3));
            Assert.IsFalse(targets.SetTarget(owner, target));
            Assert.IsTrue(targets.SetTarget(owner, new ActorRef(2, 3)));
            targets.Register(new ActorRef(1, 4));
            Assert.IsFalse(targets.TryGetTarget(new ActorRef(1, 4), out _));
        }
    }
}
