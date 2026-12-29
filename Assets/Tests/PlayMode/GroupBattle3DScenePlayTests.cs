#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class GroupBattle3DScenePlayTests
    {
        private const string k_ScenePath = "Assets/Scenes/GroupBattle3DTestScene.unity";
        private const float k_Step = 0.02f;

        private Scene _scene;

        [UnityTearDown]
        public IEnumerator UnloadRoom()
        {
            if (_scene.isLoaded) { yield return SceneManager.UnloadSceneAsync(_scene); }
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator AuthoredRoom_ThirdShieldWaitsForAVacantReserveStation()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            Find("[PLACEHOLDER] Knight").GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D shieldA = Find("Shield ally A").GetComponent<CharacterActor3D>();
            CharacterActor3D shieldB = Find("Shield ally B").GetComponent<CharacterActor3D>();
            Transform front = Find("Allied front").transform;
            Transform reserve = Find("Allied reserve").transform;
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            encounter.enabled = false;
            GameObject clone = UnityEngine.Object.Instantiate(shieldA.gameObject, shieldA.transform.position + Vector3.right * 2f,
                shieldA.transform.rotation, shieldA.transform.parent);
            var candidates = new[] { shieldA, shieldB, clone.GetComponent<CharacterActor3D>() }
                .OrderBy(actor => actor.Actor.Hash).ToArray();
            foreach (CharacterActor3D actor in candidates) { encounter.Unregister(actor.GetComponent<EncounterCombatant3D>()); }
            CharacterActor3D joining = candidates[0];
            for (int i = 1; i < candidates.Length; i++)
            {
                Assert.IsTrue(encounter.Register(candidates[i].GetComponent<EncounterCombatant3D>()));
            }
            encounter.enabled = true;
            yield return new WaitForFixedUpdate();

            CharacterActor3D frontOwner = candidates.Skip(1).Single(actor => encounter.GetAssignedStation(actor) == front);
            CharacterActor3D reserveOwner = candidates.Skip(1).Single(actor => encounter.GetAssignedStation(actor) == reserve);
            Assert.IsTrue(encounter.Register(joining.GetComponent<EncounterCombatant3D>()));
            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(frontOwner));
            Assert.AreSame(reserve, encounter.GetAssignedStation(reserveOwner));
            Assert.IsNull(encounter.GetAssignedStation(joining));

            ActorRef priorReserve = reserveOwner.Actor;
            reserveOwner.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actors.IsCurrent(priorReserve));
            Assert.AreSame(front, encounter.GetAssignedStation(frontOwner));
            Assert.AreSame(reserve, encounter.GetAssignedStation(joining));
            reserveOwner.gameObject.SetActive(true);
            Assert.AreNotEqual(priorReserve, reserveOwner.Actor);
            yield return new WaitForFixedUpdate();
            Assert.AreSame(reserve, encounter.GetAssignedStation(joining));
            Assert.IsNull(encounter.GetAssignedStation(reserveOwner));
        }

        [UnityTest]
        public IEnumerator AuthoredRoom_EqualPriorityShieldWithShorterWalkTakesTheBridge()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);

            CharacterActor3D shieldA = Find("Shield ally A").GetComponent<CharacterActor3D>();
            CharacterActor3D shieldB = Find("Shield ally B").GetComponent<CharacterActor3D>();
            Transform front = Find("Allied front").transform;
            Transform reserve = Find("Allied reserve").transform;
            BoxCollider bridge = Find("Narrow bridge").GetComponent<BoxCollider>();
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            encounter.enabled = false;
            Find("[PLACEHOLDER] Knight").GetComponent<PlayerCharacterInput3D>().enabled = false;

            CharacterActor3D farther = shieldA.Actor.Hash.CompareTo(shieldB.Actor.Hash) < 0 ? shieldA : shieldB;
            CharacterActor3D nearer = farther == shieldA ? shieldB : shieldA;
            Vector3 nearerSpawn = shieldA.transform.position;
            Vector3 fartherSpawn = shieldB.transform.position;
            nearer.Body.enabled = false;
            farther.Body.enabled = false;
            nearer.transform.position = nearerSpawn;
            farther.transform.position = fartherSpawn;
            nearer.Body.enabled = true;
            farther.Body.enabled = true;
            Physics.SyncTransforms();
            Vector3 nearOffset = Vector3.ProjectOnPlane(front.position - nearer.Motor.FeetPosition, Vector3.up);
            Vector3 farOffset = Vector3.ProjectOnPlane(front.position - farther.Motor.FeetPosition, Vector3.up);
            Assert.That(nearOffset.sqrMagnitude, Is.LessThan(farOffset.sqrMagnitude));
            encounter.enabled = true;

            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(nearer));
            Assert.AreSame(reserve, encounter.GetAssignedStation(farther));
            var freeze = new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f };
            Assert.IsTrue(GameManager.StatusEffects.Apply(nearer.Actor.Hash, freeze));
            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(nearer));
            Assert.AreSame(reserve, encounter.GetAssignedStation(farther));
            Assert.IsTrue(GameManager.StatusEffects.Remove(nearer.Actor.Hash, StatusEffectId.Freeze));
            for (int i = 0; i < 150 && (nearer.Motor.Ground.Surface != bridge
                || Vector3.Distance(nearer.Motor.FeetPosition, front.position) > 0.55f); i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreSame(front, encounter.GetAssignedStation(nearer));
            Assert.AreSame(bridge, nearer.Motor.Ground.Surface);
            Assert.That(Vector3.Distance(nearer.Motor.FeetPosition, front.position), Is.LessThanOrEqualTo(0.55f));

            ActorRef oldOwner = nearer.Actor;
            nearer.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(farther));
            nearer.gameObject.SetActive(true);
            Assert.AreNotEqual(oldOwner, nearer.Actor);
            yield return new WaitForFixedUpdate();
            Assert.AreSame(front, encounter.GetAssignedStation(farther));
            Assert.AreSame(reserve, encounter.GetAssignedStation(nearer));
        }

        [UnityTest]
        public IEnumerator AuthoredRoom_ShieldsSplitStationsAndOnlyTheKnightCanReachTheObjective()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);

            CharacterActor3D knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D shieldA = Find("Shield ally A").GetComponent<CharacterActor3D>();
            CharacterActor3D shieldB = Find("Shield ally B").GetComponent<CharacterActor3D>();
            Transform front = Find("Allied front").transform;
            Transform reserve = Find("Allied reserve").transform;
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            EncounterGoal3D objective = encounter.GetComponent<EncounterGoal3D>();
            Assert.AreEqual(EncounterTraits.GroupBattle, objective.Traits);
            UIDocument hud = Find("[PLACEHOLDER] 3D warning HUD").GetComponent<UIDocument>();
            Label goalLabel = hud.rootVisualElement.Q<Label>("group-battle-goal");
            Assert.IsNotNull(goalLabel);

            for (int i = 0; i < 30 && encounter.GetAssignedStation(shieldA) == null; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(objective.IsRunning);
            Assert.That(new[] { encounter.GetAssignedStation(shieldA), encounter.GetAssignedStation(shieldB) },
                Is.EquivalentTo(new[] { front, reserve }));

            CharacterActor3D bridgeDefender = encounter.GetAssignedStation(shieldA) == front ? shieldA : shieldB;
            CharacterActor3D sideDefender = bridgeDefender == shieldA ? shieldB : shieldA;
            BoxCollider bridge = Find("Narrow bridge").GetComponent<BoxCollider>();
            for (int i = 0; i < 150 && (bridgeDefender.Motor.Ground.Surface != bridge
                || Vector3.Distance(bridgeDefender.Motor.FeetPosition, front.position) > 0.55f
                || Vector3.Distance(sideDefender.Motor.FeetPosition, reserve.position) > 0.55f); i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(Vector3.Distance(bridgeDefender.Motor.FeetPosition, front.position), Is.LessThanOrEqualTo(0.55f));
            Assert.That(Vector3.Distance(sideDefender.Motor.FeetPosition, reserve.position), Is.LessThanOrEqualTo(0.55f));
            Assert.AreSame(bridge, bridgeDefender.Motor.Ground.Surface);

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.DefendPoint,
                position: front.position, surface: bridge));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(BroadcastAction.DefendPoint, encounter.ActiveOrder);
            Assert.AreEqual(1, encounter.AssignedOrderCount);

            BoxCollider goal = Find("Knight goal bounds").GetComponent<BoxCollider>();
            CharacterActor3D sister = Find("[PLACEHOLDER] Sister").GetComponent<CharacterActor3D>();
            EncounterCombatant3D sisterCombatant = sister.GetComponent<EncounterCombatant3D>();
            sisterCombatant.enabled = false;
            Place(sister.Motor, goal.transform.position + Vector3.up * 0.08f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(objective.IsRunning);
            Place(sister.Motor, Find("Sister post").transform.position + Vector3.up * 0.08f);
            sisterCombatant.enabled = true;

            Place(knight.Motor, knight.transform.position);
            for (int i = 0; i < 50 && knight.Motor.FeetPosition.x < goal.transform.position.x; i++)
            {
                knight.Motor.Simulate(Vector3.right, false, k_Step);
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
            }
            Assert.That(knight.Motor.FeetPosition.x, Is.EqualTo(goal.transform.position.x).Within(0.15f));
            for (int i = 0; i < 210 && objective.IsRunning && knight.Motor.FeetPosition.z < goal.transform.position.z; i++)
            {
                knight.Motor.Simulate(Vector3.forward, false, k_Step);
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
            }
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(ChallengeState.Completed, objective.Result.state,
                $"Knight feet {knight.Motor.FeetPosition}, body {knight.Body.bounds}, goal {goal.bounds}.");
            Assert.AreEqual("test-bridge-goal", objective.Result.challengeId);
            Assert.AreEqual("Room floor", knight.Motor.Ground.Surface.name);
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.IsNull(encounter.ActiveOrder);
            Assert.IsNull(encounter.GetAssignedStation(shieldA));
            Assert.AreEqual("目標地点に到達", goalLabel.text);
        }

        private enum AssignedHitCase { Normal, Cancelled, PreparationExpired, ExecutionExpired, WithinDeadlines }

        [UnityTest]
        public IEnumerator AuthoredFocusFire_WaitsForAssignedSwordHitAndSlotReleaseBeforeSisterStarts()
            => RunAssignedFocusFire(AssignedHitCase.Normal);

        [UnityTest]
        public IEnumerator AuthoredFocusFire_InterruptedAssignedSwordDoesNotStartSister()
            => RunAssignedFocusFire(AssignedHitCase.Cancelled);

        [UnityTest]
        public IEnumerator AuthoredFocusFire_WhenPreparationExpires_DoesNotAcceptALateLeadingAttack()
            => RunAssignedFocusFire(AssignedHitCase.PreparationExpired);

        [UnityTest]
        public IEnumerator AuthoredFocusFire_WhenExecutionExpires_LeadingAttackFinishesWithoutSister()
            => RunAssignedFocusFire(AssignedHitCase.ExecutionExpired);

        [UnityTest]
        public IEnumerator AuthoredFocusFire_WithinBothDeadlines_SisterStillStartsAfterTheHit()
            => RunAssignedFocusFire(AssignedHitCase.WithinDeadlines);

        private enum AssignedExplosiveCase { Normal, ReenabledInFlight, ReenabledBeforeAdmission }

        [UnityTest]
        public IEnumerator AssignedExplosive_WaitsForDirectDetonationAndCompletedLeadGroup()
            => RunAssignedExplosive(AssignedExplosiveCase.Normal);

        [UnityTest]
        public IEnumerator AssignedExplosive_ReenabledPropCannotSatisfyAnEarlierShot()
            => RunAssignedExplosive(AssignedExplosiveCase.ReenabledInFlight);

        [UnityTest]
        public IEnumerator AssignedExplosive_ReenabledBeforeAdmission_ContinuesTheOriginalFocusOrder()
            => RunAssignedExplosive(AssignedExplosiveCase.ReenabledBeforeAdmission);

        private IEnumerator RunAssignedExplosive(AssignedExplosiveCase test)
        {
            const string donorScenePath = "Assets/Scenes/ExplosiveChain3DTestScene.unity";
            const string attackPath = "Assets/MyAsset/Data/PLACEHOLDER_ReflectionDrillBolt3D.asset";
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            var encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            var knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            var lead = Find("Shield ally A").GetComponent<CharacterActor3D>();
            var follower = Find("[PLACEHOLDER] Sister").GetComponent<CharacterActor3D>();
            var enemy = Find("Enemy vanguard A").GetComponent<CharacterActor3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            Find("Shield ally B").SetActive(false);
            Find("Enemy vanguard B").SetActive(false);
            Find("[PLACEHOLDER] Enemy caster").SetActive(false);
            for (int step = 0; step < 30 && !encounter.CanReceivePlayerOrders(knight); step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(encounter.CanReceivePlayerOrders(knight), Is.True);
            Assert.IsTrue(GameManager.StatusEffects.Apply(enemy.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f }));

            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(donorScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            Scene donorScene = SceneManager.GetSceneByPath(donorScenePath);
            ExplosiveProp3D prop = UnityEngine.Object.Instantiate(donorScene.GetRootGameObjects()
                .Single(item => item.name == "Linked explosive").GetComponent<ExplosiveProp3D>());
            SceneManager.MoveGameObjectToScene(prop.gameObject, _scene);
            yield return SceneManager.UnloadSceneAsync(donorScene);

            var leadSettings = new SerializedObject(lead.GetComponent<EncounterCombatant3D>());
            leadSettings.FindProperty("attack").objectReferenceValue = AssetDatabase.LoadAssetAtPath<AttackInfo>(attackPath);
            leadSettings.FindProperty("attackRange").floatValue = 6.5f;
            leadSettings.ApplyModifiedPropertiesWithoutUndo();
            var settings = new SerializedObject(encounter);
            settings.FindProperty("assignedDirectExplosive").objectReferenceValue = prop;
            settings.FindProperty("assignedHitExecutionSeconds").floatValue = 3f;
            settings.FindProperty("assignedHitPreparationSeconds").floatValue = 0f;
            settings.ApplyModifiedPropertiesWithoutUndo();

            Place(knight.Motor, new Vector3(2.8f, 0.08f, -5.8f));
            Place(lead.Motor, new Vector3(4f, 0.08f, -6f));
            // 待機中も敵へ接近する。詠唱中に味方が爆発範囲へ入らない位置から始める。
            Place(follower.Motor, new Vector3(7.3f, 0.08f, -6.3f));
            Place(enemy.Motor, new Vector3(4f, 0.08f, -2.5f));
            prop.transform.position = new Vector3(3.1f, 0.95f, -2.9f);
            Physics.SyncTransforms();

            ActorRef target = enemy.Actor;
            if (test == AssignedExplosiveCase.ReenabledBeforeAdmission)
            {
                var receipts = new List<FieldOrderReceipt>();
                ActorRef leadTarget = default;
                using IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
                using IDisposable startsBeforeCue = GameManager.Events.OnActionExecution.Subscribe(notice =>
                {
                    if (notice.kind == ActionSignalKind.Started && notice.execution.ownerRef == lead.Actor)
                    {
                        leadTarget = notice.execution.targetRef;
                    }
                });
                Assert.IsTrue(GameManager.StatusEffects.Apply(lead.Actor.Hash,
                    new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 0.3f }));
                Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target));
                for (int step = 0; step < 10 && !receipts.Any(IsLeadPending); step++)
                {
                    yield return new WaitForFixedUpdate();
                }

                long originalOrder = receipts.Single(IsLeadPending).OrderId;
                Assert.That(originalOrder, Is.Positive);
                Assert.That(leadTarget.IsValid, Is.False);
                Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
                prop.gameObject.SetActive(false);
                prop.gameObject.SetActive(true);
                Physics.SyncTransforms();

                for (int step = 0; step < 90 && !receipts.Any(IsOriginalLeadAccepted); step++)
                {
                    yield return new WaitForFixedUpdate();
                }

                Assert.That(receipts.Any(IsOriginalLeadAccepted), Is.True,
                    "The same FocusFire order must let its former lead attack the enemy without the stale cue.");
                Assert.That(leadTarget, Is.EqualTo(target));
                Assert.That(enemy.Actor, Is.EqualTo(target));
                Assert.That(enemy.IsAlive, Is.True);
                Assert.That(prop.HasDetonated, Is.False);
                yield break;

                bool IsLeadPending(FieldOrderReceipt receipt) => IsLeadReceipt(receipt)
                    && receipt.Status == FieldOrderReceiptStatus.Pending;

                bool IsOriginalLeadAccepted(FieldOrderReceipt receipt) => IsLeadReceipt(receipt)
                    && receipt.OrderId == originalOrder && receipt.Status == FieldOrderReceiptStatus.Accepted;

                bool IsLeadReceipt(FieldOrderReceipt receipt) => receipt.Action == BroadcastAction.FocusFire
                    && receipt.Source == knight.Actor && receipt.Recipient == lead.Actor;
            }

            ActionExecutionSystem execution = GameManager.Actions.Execution;
            int enemyHp = GameManager.Data.GetVitals(target.Hash).currentHp;
            long leadAction = 0;
            long leadGroup = 0;
            bool leadCompleted = false;
            bool launched = false;
            bool detonated = false;
            bool followerStarted = false;
            string activeGeometry = "The accepted lead never entered Active.";
            prop.OnDetonated.AddListener(() => detonated = true);
            using IDisposable starts = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                ActionExecution action = notice.execution;
                if (notice.kind == ActionSignalKind.PhaseChanged && action.instanceId == leadAction
                    && action.phase == AnimationPhase.Active)
                {
                    activeGeometry = $"At Active: prop {prop.transform.position}, lead {lead.Body.bounds.center}, "
                        + $"follower {follower.Body.bounds.center}, knight {knight.Body.bounds.center}, "
                        + $"target {enemy.Body.bounds.center}.";
                }
                if (notice.kind != ActionSignalKind.Started) { return; }
                if (action.ownerRef == lead.Actor && action.targetRef == target && leadAction == 0)
                {
                    leadAction = action.instanceId;
                    execution.TryGetGroupId(leadAction, out leadGroup);
                }
                if (action.ownerRef != follower.Actor || followerStarted) { return; }
                Assert.That(action.targetRef, Is.EqualTo(target));
                Assert.IsTrue(leadCompleted);
                Assert.IsTrue(detonated);
                followerStarted = true;
            });

            void ObserveGroup(ActionGroupEvent notice)
            {
                if (leadGroup != 0 && notice.ownerRef == lead.Actor && notice.groupId == leadGroup
                    && notice.kind == ActionGroupSignalKind.Completed) { leadCompleted = true; }
            }

            execution.GroupChanged += ObserveGroup;
            try
            {
                Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.FocusFire, target));
                for (int step = 0; step < 175 && !followerStarted; step++)
                {
                    yield return new WaitForFixedUpdate();
                    if (launched || leadAction == 0 || GameManager.Projectiles3D.ActiveCount == 0) { continue; }
                    Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
                    Assert.IsFalse(detonated);
                    Assert.IsFalse(followerStarted);
                    Place(enemy.Motor, new Vector3(5.6f, 0.08f, -2.5f));
                    if (test == AssignedExplosiveCase.ReenabledInFlight)
                    {
                        prop.gameObject.SetActive(false);
                        prop.gameObject.SetActive(true);
                        Physics.SyncTransforms();
                    }
                    launched = true;
                }
                Assert.That(leadAction, Is.Positive);
                Assert.That(leadGroup, Is.Positive);
                Assert.IsTrue(launched, $"The accepted lead must release a real projectile. {activeGeometry}");
                Assert.IsTrue(leadCompleted);
                Assert.That(enemy.Actor, Is.EqualTo(target));
                Assert.IsTrue(enemy.IsAlive);
                if (test == AssignedExplosiveCase.ReenabledInFlight)
                {
                    Assert.IsFalse(detonated);
                    Assert.IsFalse(followerStarted);
                    Assert.That(GameManager.Data.GetVitals(target.Hash).currentHp, Is.EqualTo(enemyHp));
                }
                else
                {
                    Assert.IsTrue(detonated, "The accepted lead projectile must detonate the configured prop.");
                    Assert.IsTrue(followerStarted);
                }
            }
            finally { execution.GroupChanged -= ObserveGroup; }
        }

        private IEnumerator RunAssignedFocusFire(AssignedHitCase test)
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            CharacterActor3D knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D shield = Find("Shield ally A").GetComponent<CharacterActor3D>();
            CharacterActor3D sister = Find("[PLACEHOLDER] Sister").GetComponent<CharacterActor3D>();
            CharacterActor3D enemy = Find("Enemy vanguard A").GetComponent<CharacterActor3D>();
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            ConfigureAssignedHitDeadlines(encounter, test);
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            long sword = 0;
            long swordGroup = 0;
            bool hitAssignedTarget = false;
            bool swordEnded = false;
            bool sisterStarted = false;
            bool sisterStartedEarly = false;
            ActorRef sisterTarget = default;
            GameManager.Events.OnDamageDealtEvent += RecordHit;
            execution.GroupChanged += RecordGroup;
            try
            {
                using IDisposable subscription = GameManager.Events.OnActionExecution.Subscribe(notification =>
                {
                    if (notification.kind != ActionSignalKind.Started) { return; }
                    ActionExecution action = notification.execution;
                    if (action.ownerRef == shield.Actor && action.targetRef == enemy.Actor && sword == 0)
                    {
                        sword = action.instanceId;
                        execution.TryGetGroupId(sword, out swordGroup);
                    }
                    if (action.ownerRef == sister.Actor && !sisterStarted)
                    {
                        sisterStarted = true;
                        sisterTarget = action.targetRef;
                        sisterStartedEarly = !hitAssignedTarget || !swordEnded;
                    }
                });
                for (int step = 0; step < 30 && !encounter.CanReceivePlayerOrders(knight); step++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(encounter.CanReceivePlayerOrders(knight), Is.True, "The authored encounter has started.");
                Place(knight.Motor, new Vector3(2.8f, 0.08f, -5.8f));
                Place(shield.Motor, new Vector3(4f, 0.08f, -6f));
                Place(sister.Motor, new Vector3(5.3f, 0.08f, -5.5f));
                Place(enemy.Motor, new Vector3(4f, 0.08f, -2.5f));
                Assert.That(sister.Motor.IsGrounded, Is.True);
                Physics.SyncTransforms();
                Assert.That(CompanionTactics3D.CanSee(knight, enemy, 18f, LayerMask.GetMask("Ground")),
                    Is.True, "The issuing knight must directly see the assigned target.");
                Assert.That(encounter.TryIssue(knight, BroadcastAction.FocusFire, enemy.Actor), Is.True);
                for (int step = 0; step < 3; step++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(sisterStarted, Is.False, "Sister must wait even when her authored shot is in range.");
                Place(shield.Motor, enemy.Motor.FeetPosition + new Vector3(0f, 0.08f, -1.25f));

                for (int step = 0; step < 60 && sword == 0; step++)
                {
                    yield return new WaitForFixedUpdate();
                }
                if (test == AssignedHitCase.PreparationExpired)
                {
                    Assert.That(sword, Is.Zero, "A late sword must not start under the expired preparation assignment.");
                    Assert.That(sisterStarted, Is.False);
                    Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.FocusFire));
                    yield break;
                }
                Assert.That(sword, Is.Not.Zero);
                if (test == AssignedHitCase.Cancelled)
                {
                    Assert.That(hitAssignedTarget, Is.False);
                    Assert.That(execution.CancelGroup(swordGroup), Is.True);
                    Assert.That(execution.IsGroupActive(swordGroup), Is.False);
                    for (int step = 0; step < 60 && !sisterStarted; step++)
                    {
                        yield return new WaitForFixedUpdate();
                    }
                    Assert.That(sisterStarted, Is.False);
                    Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.FocusFire));
                    yield break;
                }
                for (int step = 0; step < 180 && !sisterStarted; step++)
                {
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(hitAssignedTarget, Is.True);
                Assert.That(swordEnded, Is.True);
                if (test == AssignedHitCase.ExecutionExpired)
                {
                    Assert.That(sisterStarted, Is.False, "The real late hit must not authorize a chained attack.");
                    Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.FocusFire));
                    yield break;
                }
                Assert.That(sisterStarted, Is.True);
                Assert.That(sisterStartedEarly, Is.False);
                Assert.That(sisterTarget, Is.EqualTo(enemy.Actor));
            }
            finally
            {
                execution.GroupChanged -= RecordGroup;
                GameManager.Events.OnDamageDealtEvent -= RecordHit;
            }

            void RecordHit(DamageResult result, int attackerHash, int defenderHash)
            {
                if (sword != 0 && result.actionInstanceId == sword
                    && result.attackerRef == shield.Actor && result.defenderRef == enemy.Actor && result.totalDamage > 0)
                {
                    hitAssignedTarget = true;
                }
            }

            void RecordGroup(ActionGroupEvent notification)
            {
                if (swordGroup != 0 && notification.groupId == swordGroup && notification.ownerRef == shield.Actor
                    && notification.kind == ActionGroupSignalKind.Completed)
                {
                    swordEnded = true;
                }
            }
        }

        [UnityTest]
        public IEnumerator AuthoredCommander_OpensItsOwnRallyAndReleasesOnlyItsSide()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            CharacterActor3D knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D commander = Find("[PLACEHOLDER] Enemy caster").GetComponent<CharacterActor3D>();
            CharacterActor3D enemy = Find("Enemy vanguard A").GetComponent<CharacterActor3D>();
            CharacterActor3D ally = Find("Shield ally A").GetComponent<CharacterActor3D>();
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            EncounterGoal3D objective = encounter.GetComponent<EncounterGoal3D>();
            for (int i = 0; i < 30 && !objective.IsRunning; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(objective.IsRunning);
            objective.AbortEncounter();
            yield return new WaitForFixedUpdate();
            typeof(EncounterCombat3D).GetField("enemyOpeningRallyReporter", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(encounter, null);

            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            Assert.IsTrue(GameManager.StatusEffects.Apply(ally.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f }));
            Vector3 enemyStart = enemy.Motor.FeetPosition;
            Assert.IsTrue(objective.TryStartEncounter());
            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.Rally));
            for (int i = 0; i < 12 && !receipts.Any(r => r.Recipient == enemy.Actor
                && r.Status == FieldOrderReceiptStatus.Accepted); i++) { yield return new WaitForFixedUpdate(); }

            FieldOrderReceipt guarding = receipts.SingleOrDefault(r => r.Recipient == enemy.Actor
                && r.Status == FieldOrderReceiptStatus.Accepted);
            Assert.That(guarding.OrderId, Is.Positive, "The authored enemy commander should send Rally on encounter start.");
            Assert.That(guarding.Source, Is.EqualTo(commander.Actor));
            Assert.That(guarding.Issuer, Is.EqualTo(FieldOrderIssuer.EnemyCommander));
            Assert.That(guarding.Action, Is.EqualTo(BroadcastAction.Rally));
            Assert.IsFalse(receipts.Any(r => r.OrderId == guarding.OrderId && r.Recipient == commander.Actor));
            Assert.That(Vector3.Distance(enemy.Motor.FeetPosition, enemyStart), Is.GreaterThan(0.01f));
            FieldOrderReceipt pending = receipts.Single(r => r.Recipient == ally.Actor
                && r.Status == FieldOrderReceiptStatus.Pending);
            Assert.That(pending.Source, Is.EqualTo(knight.Actor));
            Assert.That(pending.Issuer, Is.EqualTo(FieldOrderIssuer.Player));
            Assert.That(pending.OrderId, Is.Not.EqualTo(guarding.OrderId));

            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.That(encounter.ActiveOrder, Is.EqualTo(BroadcastAction.Rally));
            Assert.That(receipts.Count(r => r.OrderId == guarding.OrderId && r.Recipient == enemy.Actor
                && r.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));
            Assert.IsFalse(receipts.Any(r => r.OrderId == pending.OrderId && r.Status == FieldOrderReceiptStatus.Cancelled));
            Assert.IsFalse(receipts.Any(r => r.Issuer == FieldOrderIssuer.EnemyCommander && r.OrderId != guarding.OrderId));

            Assert.IsTrue(encounter.TryIssue(knight, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.IsNull(encounter.ActiveOrder);
            Assert.That(receipts.Count(r => r.OrderId == pending.OrderId && r.Recipient == ally.Actor
                && r.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator CommandSummary_WhenAUnitHasAnotherCommander_SplitsItsFactionAndUsesCurrentGenerations()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            Find("[PLACEHOLDER] Knight").GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D caster = Find("[PLACEHOLDER] Enemy caster").GetComponent<CharacterActor3D>();
            CharacterActor3D follower = Find("Enemy vanguard A").GetComponent<CharacterActor3D>();
            CharacterActor3D vanguard = Find("Enemy vanguard B").GetComponent<CharacterActor3D>();
            CharacterActor3D sister = Find("[PLACEHOLDER] Sister").GetComponent<CharacterActor3D>();
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            EncounterGoal3D objective = encounter.GetComponent<EncounterGoal3D>();
            using SerializedObject formation = new(follower.GetComponent<EncounterCombatant3D>());
            SerializedProperty squadCommander = formation.FindProperty("squadCommander");
            Assert.IsNotNull(squadCommander);

            squadCommander.objectReferenceValue = vanguard;
            formation.ApplyModifiedPropertiesWithoutUndo();
            yield return WaitForSquads(vanguard.Actor, expectedDefault: 1, expectedVanguard: 2);
            Assert.IsTrue(objective.IsRunning);

            ActorRef oldVanguard = vanguard.Actor;
            vanguard.gameObject.SetActive(false);
            Assert.IsFalse(GameManager.Actors.IsCurrent(oldVanguard));
            yield return WaitForSquads(oldVanguard, expectedDefault: 2, expectedVanguard: 0);

            vanguard.gameObject.SetActive(true);
            Assert.That(vanguard.Actor, Is.Not.EqualTo(oldVanguard));
            yield return WaitForSquads(vanguard.Actor, expectedDefault: 1, expectedVanguard: 2);
            Assert.That(encounter.GetCommandSquad(CharacterBelong.Enemy, oldVanguard).Count, Is.Zero);

            using SerializedObject vanguardFormation = new(vanguard.GetComponent<EncounterCombatant3D>());
            SerializedProperty vanguardSquadCommander = vanguardFormation.FindProperty("squadCommander");
            Assert.IsNotNull(vanguardSquadCommander);
            vanguardSquadCommander.objectReferenceValue = vanguard;
            vanguardFormation.ApplyModifiedPropertiesWithoutUndo();

            squadCommander.objectReferenceValue = sister;
            formation.ApplyModifiedPropertiesWithoutUndo();
            yield return WaitForSquads(vanguard.Actor, expectedDefault: 2, expectedVanguard: 1);
            Assert.That(encounter.GetCommandSquad(CharacterBelong.Enemy, sister.Actor).Count, Is.Zero);

            vanguardSquadCommander.objectReferenceValue = null;
            vanguardFormation.ApplyModifiedPropertiesWithoutUndo();
            yield return WaitForSquads(vanguard.Actor, expectedDefault: 3, expectedVanguard: 0);

            IEnumerator WaitForSquads(ActorRef leader, int expectedDefault, int expectedVanguard)
            {
                const int maxRefreshSteps = 30;
                for (int step = 0; step < maxRefreshSteps; step++)
                {
                    yield return new WaitForFixedUpdate();
                    int defaultCount = encounter.GetCommandSquad(CharacterBelong.Enemy, caster.Actor).Count;
                    int vanguardCount = encounter.GetCommandSquad(CharacterBelong.Enemy, leader).Count;
                    if (defaultCount == expectedDefault && vanguardCount == expectedVanguard)
                    {
                        yield break;
                    }
                }
                Assert.That(encounter.GetCommandSquad(CharacterBelong.Enemy, caster.Actor).Count, Is.EqualTo(expectedDefault));
                Assert.That(encounter.GetCommandSquad(CharacterBelong.Enemy, leader).Count, Is.EqualTo(expectedVanguard));
            }
        }

        private static void ConfigureAssignedHitDeadlines(EncounterCombat3D encounter, AssignedHitCase test)
        {
            if (test == AssignedHitCase.Normal || test == AssignedHitCase.Cancelled) { return; }
            var settings = new SerializedObject(encounter);
            SerializedProperty preparation = settings.FindProperty("assignedHitPreparationSeconds");
            SerializedProperty execution = settings.FindProperty("assignedHitExecutionSeconds");
            // 変更前も同じフィクスチャを実行し、未実装の期限を無視した挙動で失敗させる。
            if (preparation == null || execution == null) { return; }
            preparation.floatValue = test == AssignedHitCase.PreparationExpired ? Time.fixedDeltaTime : 2f;
            execution.floatValue = test == AssignedHitCase.ExecutionExpired ? Time.fixedDeltaTime : 2f;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        [UnityTest]
        public IEnumerator AuthoredCommander_OnlyCurrentConfiguredVanguardReportCanStartRally()
            => CheckOpeningRallyReport(false);

        [UnityTest]
        public IEnumerator DecisionTable_OnlyCurrentConfiguredVanguardReportCanStartRally()
            => CheckOpeningRallyReport(true);

        [UnityTest]
        public IEnumerator DecisionTable_ExpiredFirstValidVanguardReportDoesNotIssueRally()
            => CheckOpeningRallyReport(true, expireReport: true);

        private IEnumerator CheckOpeningRallyReport(bool decisionTable, bool expireReport = false)
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            CharacterActor3D knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D commander = Find("[PLACEHOLDER] Enemy caster").GetComponent<CharacterActor3D>();
            CharacterActor3D reporter = Find("Enemy vanguard A").GetComponent<CharacterActor3D>();
            CharacterActor3D other = Find("Enemy vanguard B").GetComponent<CharacterActor3D>();
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            bool expired = false;
            long clock = 0;
            if (decisionTable)
            {
                SerializedObject settings = new SerializedObject(encounter);
                SerializedProperty engine = settings.FindProperty("useDecisionTable");
                Assert.IsNotNull(engine);
                engine.boolValue = true;
                settings.ApplyModifiedPropertiesWithoutUndo();
                encounter.SetCommandClockForTest(() => expired ? clock += System.Diagnostics.Stopwatch.Frequency : clock);
            }
            EncounterGoal3D objective = encounter.GetComponent<EncounterGoal3D>();
            for (int i = 0; i < 30 && !objective.IsRunning; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(objective.IsRunning);
            objective.AbortEncounter();
            yield return new WaitForFixedUpdate();
            Find("Shield ally A").SetActive(false);
            Find("Shield ally B").SetActive(false);
            Find("[PLACEHOLDER] Sister").SetActive(false);
            Place(knight.Motor, new Vector3(2f, 0.03f, -3f));
            Place(commander.Motor, new Vector3(2f, 0.03f, 3f));
            Place(reporter.Motor, new Vector3(4f, 0.03f, 3f));
            Place(other.Motor, new Vector3(0f, 0.03f, 3f));

            var observation = (EncounterObservation3D)typeof(EncounterCombat3D)
                .GetField("_observation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(encounter);
            ActorRef oldReporter = reporter.Actor;
            Assert.IsTrue(observation.ReportContact(reporter, knight));
            observation.Capture(new[] { knight.Actor, commander.Actor, oldReporter, other.Actor }, 18f,
                LayerMask.GetMask("Ground"), _scene);
            long previousTick = observation.Tick;
            Assert.IsTrue(observation.HasCurrentReport(commander.Actor, oldReporter));
            Assert.IsFalse(observation.CanSee(commander.Actor, knight.Actor));
            reporter.gameObject.SetActive(false);
            Assert.IsFalse(GameManager.Actors.IsCurrent(oldReporter));

            var receipts = new List<FieldOrderReceipt>();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            static string Id(ActorRef actor) => $"{actor.Hash}/{actor.Generation}";
            string Diagnostic()
            {
                CommandDecisionInput? input = encounter.LastCommandInput;
                string details = input is CommandDecisionInput value
                    ? $"tick={value.ObservationTick}, attempt={value.Attempt}, commander={Id(value.Commander)}, "
                        + $"reporter={Id(value.Reporter)}, pending={value.IsPending}, report={value.HasRequiredReport}, "
                        + $"members={value.MemberCount}/{value.MinimumMembers}" : "none";
                string all = string.Join("\n", receipts.Select(item =>
                    $"#{item.OrderId} tick={item.ObservationTick} {item.Issuer} {item.Action} {item.Status} "
                    + $"{Id(item.Source)} → {Id(item.Recipient)}"));
                return $"CommandDecisionTimedOut={encounter.CommandDecisionTimedOut}, LastCommandInput=({details})\n"
                    + $"commander={Id(commander.Actor)}, reporter={Id(reporter.Actor)}, oldReporter={Id(oldReporter)}, "
                    + $"recipient={Id(other.Actor)}, target={Id(knight.Actor)}\nreceipts ({receipts.Count})\n{all}";
            }
            Freeze(commander);
            Freeze(other);
            Assert.IsTrue(objective.TryStartEncounter());
            yield return new WaitForFixedUpdate();
            Assert.That(observation.Tick, Is.GreaterThan(previousTick));
            Assert.IsFalse(observation.KnowsTarget(commander.Actor, knight.Actor));
            Assert.IsFalse(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.FocusFire, knight.Actor));
            Assert.IsTrue(encounter.ReportContact(other, knight));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(observation.HasCurrentReport(commander.Actor, other.Actor));
            Assert.IsFalse(observation.CanSee(oldReporter, knight.Actor));
            Assert.IsFalse(receipts.Any(r => r.Issuer == FieldOrderIssuer.EnemyCommander),
                "A stale report or the wrong vanguard must not trigger the authored opening Rally.");

            reporter.gameObject.SetActive(true);
            Assert.That(reporter.Actor, Is.Not.EqualTo(oldReporter));
            Freeze(reporter);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(observation.CanSee(reporter.Actor, knight.Actor));
            Assert.IsFalse(receipts.Any(r => r.Issuer == FieldOrderIssuer.EnemyCommander));

            // A nonlethal hit uses the live damage receiver to identify its actual source.
            CombatStats knightCombat = GameManager.Data.GetCombatStats(knight.ObjectHash);
            knightCombat.attack = new ElementalStatus { slash = 12 };
            GameManager.Data.SetCombatStats(knight.ObjectHash, knightCombat);
            AttackMotionData motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(knight.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData hit = CombatDataHelper.BuildDamageData(knight.ObjectHash, reporter.ObjectHash, motion, context.AttackStats);
            context.ApplyTo(ref hit, reporter.Actor);
            DamageResult result = reporter.GetComponent<DamageReceiver>().ReceiveDamage3D(hit, knight.Body.bounds.center);
            Assert.That(result.totalDamage, Is.Positive);
            Assert.IsFalse(result.isKill);
            expired = expireReport;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(observation.HasCurrentReport(commander.Actor, reporter.Actor), Diagnostic());
            Assert.IsTrue(observation.KnowsTarget(commander.Actor, knight.Actor), Diagnostic());
            Assert.IsFalse(observation.CanSee(reporter.Actor, knight.Actor), Diagnostic());
            Assert.IsFalse(observation.CanSee(commander.Actor, knight.Actor), Diagnostic());
            Assert.AreEqual(expireReport, encounter.CommandDecisionTimedOut, Diagnostic());
            if (expireReport)
            {
                Assert.IsTrue(encounter.LastCommandInput.HasValue && encounter.LastCommandInput.Value.TryReplay(out _), Diagnostic());
                Assert.IsFalse(receipts.Any(r => r.Issuer == FieldOrderIssuer.EnemyCommander), Diagnostic());
                yield break;
            }
            FieldOrderReceipt[] pending = receipts.Where(r => r.Issuer == FieldOrderIssuer.EnemyCommander
                && r.Recipient == other.Actor && r.Status == FieldOrderReceiptStatus.Pending).ToArray();
            Assert.That(pending, Has.Length.EqualTo(1), Diagnostic());
            FieldOrderReceipt waiting = pending[0];
            Assert.That(waiting.Source, Is.EqualTo(commander.Actor));
            Assert.That(waiting.ObservationTick, Is.EqualTo(observation.Tick));
            if (decisionTable)
            {
                Assert.IsTrue(encounter.LastCommandInput.HasValue);
                CommandDecisionInput input = encounter.LastCommandInput.Value;
                Assert.AreEqual(reporter.Actor, input.Reporter);
                Assert.IsTrue(input.TryReplay(out CommandProposal replay));
                Assert.AreEqual(waiting.Source, replay.Source);
            }
            else { Assert.IsFalse(encounter.LastCommandInput.HasValue); }
            Assert.IsTrue(GameManager.StatusEffects.Remove(other.Actor.Hash, StatusEffectId.Freeze));
            Vector3 start = other.Motor.FeetPosition;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(receipts.Any(r => r.OrderId == waiting.OrderId && r.Recipient == other.Actor
                && r.Status == FieldOrderReceiptStatus.Accepted));
            Assert.That(Vector3.Distance(start, other.Motor.FeetPosition), Is.GreaterThan(0.01f));
            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.ReleaseOrder));
            yield return new WaitForFixedUpdate();
            Assert.That(receipts.Count(r => r.OrderId == waiting.OrderId && r.Recipient == other.Actor
                && r.Status == FieldOrderReceiptStatus.Cancelled), Is.EqualTo(1));

            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.FocusFire, knight.Actor));

            static void Freeze(CharacterActor3D actor) => Assert.IsTrue(GameManager.StatusEffects.Apply(actor.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 20f }));
        }

        [UnityTest]
        public IEnumerator AuthoredCommander_WhenGroupBattleIsInterrupted_DropsThePendingOpeningRally()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            CharacterActor3D knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D commander = Find("[PLACEHOLDER] Enemy caster").GetComponent<CharacterActor3D>();
            CharacterActor3D reporter = Find("Enemy vanguard A").GetComponent<CharacterActor3D>();
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            EncounterGoal3D objective = encounter.GetComponent<EncounterGoal3D>();
            for (int i = 0; i < 30 && !objective.IsRunning; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(objective.IsRunning);
            objective.AbortEncounter();
            yield return new WaitForFixedUpdate();

            Find("Shield ally A").SetActive(false);
            Find("Shield ally B").SetActive(false);
            Find("[PLACEHOLDER] Sister").SetActive(false);
            Place(knight.Motor, new Vector3(2f, 0.03f, -3f));
            Place(commander.Motor, new Vector3(2f, 0.03f, 3f));
            reporter.gameObject.SetActive(false);
            EncounterObservation3D observation = (EncounterObservation3D)typeof(EncounterCombat3D)
                .GetField("_observation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(encounter);
            List<FieldOrderReceipt> receipts = new();
            using IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);

            Assert.IsTrue(objective.TryStartEncounter());
            uint attempt = objective.AttemptVersion;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(HasOpeningRally());

            using SerializedObject settings = new(objective);
            SerializedProperty traits = settings.FindProperty("traits");
            Assert.IsNotNull(traits);
            EncounterTraits originalTraits = objective.Traits;
            traits.intValue = (int)(originalTraits & ~EncounterTraits.GroupBattle);
            settings.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsFalse(objective.IsGroupBattle);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(objective.IsRunning);
            Assert.That(objective.AttemptVersion, Is.EqualTo(attempt));

            traits.intValue = (int)originalTraits;
            settings.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsTrue(objective.IsGroupBattle);
            reporter.gameObject.SetActive(true);
            Place(reporter.Motor, new Vector3(4f, 0.03f, 3f));
            Assert.IsTrue(encounter.ReportContact(reporter, knight));
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(observation.HasCurrentReport(commander.Actor, reporter.Actor));
            Assert.That(objective.AttemptVersion, Is.EqualTo(attempt));
            Assert.IsFalse(HasOpeningRally(), "A valid report must not revive the previous pending opening Rally.");

            objective.AbortEncounter();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(objective.TryStartEncounter());
            Assert.That(objective.AttemptVersion, Is.Not.EqualTo(attempt));
            Assert.IsTrue(encounter.ReportContact(reporter, knight));
            for (int i = 0; i < 12 && !HasOpeningRally(); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(HasOpeningRally(), "A fresh attempt may issue its own opening Rally.");

            bool HasOpeningRally() => receipts.Any(receipt => receipt.Source == commander.Actor
                && receipt.Issuer == FieldOrderIssuer.EnemyCommander && receipt.Action == BroadcastAction.Rally);
        }

        [UnityTest]
        public IEnumerator AuthoredVanguard_SharedHpRuleSelectsGuardAgainstTheSameNativeBolt()
        {
            const string boltPath = "Assets/MyAsset/Data/PLACEHOLDER_ReflectionDrillBolt3D.asset";
            AttackInfo bolt = AssetDatabase.LoadAssetAtPath<AttackInfo>(boltPath);
            Assert.IsNotNull(bolt);

            TestSceneHelper.Cleanup();
            yield return null;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_ScenePath,
                new LoadSceneParameters(LoadSceneMode.Additive, LocalPhysicsMode.Physics3D));
            _scene = SceneManager.GetSceneByPath(k_ScenePath);
            CharacterActor3D knight = Find("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            CharacterActor3D defender = Find("Enemy vanguard B").GetComponent<CharacterActor3D>();
            EncounterCombatant3D member = defender.GetComponent<EncounterCombatant3D>();
            EncounterCombat3D encounter = Find("Group battle").GetComponent<EncounterCombat3D>();
            EncounterGoal3D objective = encounter.GetComponent<EncounterGoal3D>();
            for (int i = 0; i < 30 && !objective.IsRunning; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(objective.IsRunning);
            objective.AbortEncounter();
            Find("Shield ally A").SetActive(false);
            Find("Shield ally B").SetActive(false);
            Find("[PLACEHOLDER] Sister").SetActive(false);
            Find("Enemy vanguard A").SetActive(false);
            Find("[PLACEHOLDER] Enemy caster").SetActive(false);
            yield return new WaitForFixedUpdate();

            var guardPost = new GameObject("Projectile guard proof post");
            SceneManager.MoveGameObjectToScene(guardPost, _scene);
            guardPost.transform.position = new Vector3(2f, 0.03f, 3f);
            var memberSettings = new SerializedObject(member);
            memberSettings.FindProperty("projectileGuardDuration").floatValue = 0.45f;
            memberSettings.FindProperty("attack").objectReferenceValue = null;
            memberSettings.FindProperty("home").objectReferenceValue = guardPost.transform;
            memberSettings.FindProperty("prefersFrontStation").boolValue = false;
            memberSettings.ApplyModifiedPropertiesWithoutUndo();
            var policy = new AIMode
            {
                modeName = "Wounded projectile guard",
                defaultActionIndex = -1,
                actions = new[]
                {
                    new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard, paramValue = 0.45f },
                },
                actionRules = new[]
                {
                    new AIRule
                    {
                        actionIndex = 0,
                        probability = 100,
                        conditions = new[]
                        {
                            new AICondition
                            {
                                conditionType = AIConditionType.HpRatio,
                                compareOp = CompareOp.Less,
                                operandA = 50,
                                filter = new TargetFilter { includeSelf = true },
                            },
                        },
                    },
                },
            };
            // 実装前の同じ弾でも旧来の時間設定だけでガードし、満タンの期待に反する。
            typeof(EncounterCombatant3D).GetField("projectileGuardPolicy", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(member, policy);

            Place(knight.Motor, new Vector3(2f, 0.03f, -1f));
            Place(defender.Motor, guardPost.transform.position);
            knight.transform.rotation = Quaternion.LookRotation(Vector3.forward);
            defender.transform.rotation = Quaternion.LookRotation(Vector3.back);
            Physics.SyncTransforms();
            Assert.IsTrue(objective.TryStartEncounter());
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(defender.Motor.Ground.IsGrounded);
            ActorRef shooter = knight.Actor;
            ActorRef target = defender.Actor;
            CombatStats shooterCombat = GameManager.Data.GetCombatStats(shooter.Hash);
            shooterCombat.attack = new ElementalStatus { fire = 20 };
            GameManager.Data.SetCombatStats(shooter.Hash, shooterCombat);
            CombatStats targetCombat = GameManager.Data.GetCombatStats(target.Hash);
            targetCombat.guardStats = new GuardStats
            {
                guardDirection = GuardDirection.Front,
                fireCut = 0.5f,
            };
            GameManager.Data.SetCombatStats(target.Hash, targetCombat);
            var hits = new List<DamageResult>();
            void Observe(DamageResult hit, int attacker, int victim)
            {
                if (attacker == shooter.Hash && victim == target.Hash) { hits.Add(hit); }
            }
            GameManager.Events.OnDamageDealtEvent += Observe;
            try
            {
                yield return Shoot(100, false);
                yield return Shoot(40, true);
            }
            finally
            {
                GameManager.Events.OnDamageDealtEvent -= Observe;
            }

            IEnumerator Shoot(int hpPercent, bool expectGuard)
            {
                for (int i = 0; i < 100 && GameManager.Actions.IsPrimaryExecuting(shooter.Hash); i++)
                {
                    yield return new WaitForFixedUpdate();
                }
                int maxHp = GameManager.Data.GetVitals(target.Hash).maxHp;
                GameManager.Data.GetResources(target.Hash).currentHp = Mathf.Max(1, maxHp * hpPercent / 100);
                hits.Clear();
                Assert.IsTrue(GameManager.Actions.Execute3D(knight, bolt, target, out long attackId));
                bool guardedBeforeImpact = false;
                for (int i = 0; i < 140 && hits.Count == 0; i++)
                {
                    yield return new WaitForFixedUpdate();
                    guardedBeforeImpact |= hits.Count == 0 && GameManager.Data.GetDefenseState(target.Hash).isGuarding;
                }
                Assert.That(hits.Count, Is.EqualTo(1), "Both HP cases must receive the authored bolt.");
                DamageResult hit = hits[0];
                Assert.AreEqual(attackId, hit.actionInstanceId);
                Assert.AreEqual(shooter, hit.attackerRef);
                Assert.AreEqual(target, hit.defenderRef);
                Assert.AreEqual(expectGuard, guardedBeforeImpact,
                    $"The shared HP rule should determine whether the vanguard guards before impact at {hpPercent}% HP.");
                Assert.AreEqual(expectGuard, hit.guardResult == GuardResult.Guarded);
            }
        }

        private static void Place(CharacterMotor3D motor, Vector3 position)
        {
            motor.enabled = false;
            motor.transform.position = position;
            Physics.SyncTransforms();
            motor.enabled = true;
            for (int i = 0; i < 12; i++) { motor.Simulate(Vector3.zero, false, k_Step); }
        }

        private GameObject Find(string name) => _scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Single(item => item.name == name).gameObject;
    }
}
#endif
