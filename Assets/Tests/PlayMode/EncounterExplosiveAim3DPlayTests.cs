using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class EncounterExplosiveAim3DPlayTests
    {
        private readonly List<ScriptableObject> _assets = new();
        private Scene _room;
        private CharacterActor3D _caster;
        private CharacterActor3D _knight;
        private ExplosiveProp3D _prop;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            GameObject world = new GameObject("Explosive aim world");
            world.SetActive(false);
            world.AddComponent<ProjectileManager3D>();
            world.AddComponent<GameManager>();
            world.SetActive(true);
            _room = SceneManager.CreateScene(nameof(EncounterExplosiveAim3DPlayTests),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            CreateBox("Floor", new Vector3(0f, -0.25f, 3f), new Vector3(12f, 0.5f, 14f), "Ground");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator EnemyTactics_CaptainSwitchesAtCloseRangeAndRevertsWhenKnightLeaves()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/MyAsset/Data/LongExpedition/PLACEHOLDER_LongCaptain.prefab");
            var config = prefab.GetComponent<ProximityAttack3D>().CustomTactics;
            _caster = CreateActor("Captain", Vector3.up * .04f, CharacterBelong.Enemy);
            _knight = CreateActor("Knight", new Vector3(0f, .04f, .9f), CharacterBelong.Ally);
            _caster.gameObject.SetActive(false);
            var sentry = _caster.gameObject.AddComponent<ProximityAttack3D>();
            Set(sentry, "tactics", config);
            Set(sentry, "attack", CreateProjectileAttack());
            Set(sentry, "activationDistance", 8f);
            Set(sentry, "cooldown", .5f);
            sentry.BindOrdinaryEnemyTarget(_knight);
            _caster.gameObject.SetActive(true);
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            for (int i = 0; i < 30 && !GameManager.Actions.IsPrimaryExecuting(_caster.ObjectHash); i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Actions.IsPrimaryExecuting(_caster.ObjectHash));
            Assert.AreEqual(AttackShape3D.GroundArea, GameManager.AI.AttackOf(_caster.Actor).attack.attack3D.shape);
            ExpeditionSavePoint3D.PlaceKnight(_knight, new Vector3(0f, .04f, 5f), Quaternion.identity);
            Physics.SyncTransforms();
            for (int i = 0; i < 200 && GameManager.Projectiles3D.ActiveCount == 0; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsNull(GameManager.AI.AttackOf(_caster.Actor).attack);
            Assert.Greater(GameManager.Projectiles3D.ActiveCount, 0);
        }
#endif

        [UnityTest]
        public IEnumerator EnemyTactics_SentrySelectsCloseAttackInsteadOfDefaultShot()
        {
            _caster = CreateActor("Sentry", Vector3.up * 0.04f, CharacterBelong.Enemy);
            _knight = CreateActor("Knight", new Vector3(0f, 0.04f, 1.5f), CharacterBelong.Ally);
            var sentry = _caster.gameObject.AddComponent<ProximityAttack3D>();
            Set(sentry, "attack", CreateProjectileAttack());
            Set(sentry, "activationDistance", 8f);
            sentry.BindOrdinaryEnemyTarget(_knight);
            var close = CreateProjectileAttack();
            close.SetPersistentIdForTest("close");
            var mode = new AIMode
            {
                actionRules = new[] { new AIRule { actionIndex = 1, probability = 100,
                    conditions = new[] { new AICondition { conditionType = AIConditionType.Distance,
                        compareOp = CompareOp.LessEqual, operandA = 2 } } } },
                actions = new[] { new ActionSlot(), new ActionSlot { actionDefinitionId = "close" } },
            };
            GameManager.AI.SetPhase(_caster.Actor, new[] { mode },
                new[] { new TacticalAttack3D { attack = close, range = 2f } });
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            for (int step = 0; step < 20 && !GameManager.Actions.IsPrimaryExecuting(_caster.ObjectHash); step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Actions.IsPrimaryExecuting(_caster.ObjectHash));
            Assert.AreSame(close, GameManager.AI.AttackOf(_caster.Actor).attack);

            CreateBox("Wall", new Vector3(0f, 1f, .75f), new Vector3(2f, 2f, .2f), "Ground");
            Physics.SyncTransforms();
            TacticalAttack3D hidden = GameManager.AI.ChooseSentry(_caster, _knight.Actor, 8f, LayerMask.GetMask("Ground"));
            Assert.IsNull(hidden.attack, "遮蔽で相手を見失った後に、前の判断の近距離技を使い回さない");
        }

        [UnityTest]
        public IEnumerator EnemyTactics_DirectShotLeavesBarrelForPlayer()
        {
            CreateEncounter();
            int fullHp = Hp(_knight);
            for (int i = 0; i < 85 && Hp(_knight) == fullHp; i++) { yield return new WaitForFixedUpdate(); }
            Assert.Less(Hp(_knight), fullHp);
            Assert.IsFalse(_prop.HasDetonated);
        }

        [UnityTest]
        public IEnumerator EnemyTactics_UnassignedBarrelBlocksShotWithoutDetonating()
        {
            var encounter = CreateEncounter(new Vector3(0f, 0.04f, 6f));
            Set(encounter, "explosiveProps", null);
            int fullHp = Hp(_knight);
            bool launched = false;
            for (int i = 0; i < 60; i++)
            {
                yield return new WaitForFixedUpdate();
                launched |= GameManager.Projectiles3D.ActiveCount > 0;
            }
            Assert.IsTrue(launched);
            Assert.IsFalse(_prop.HasDetonated);
            Assert.AreEqual(fullHp, Hp(_knight));
        }

        [UnityTest]
        public IEnumerator EncounterTactics_DamageEventSelectsVisibleAttackerOverNearerKnight()
        {
            var encounter = CreateEncounter(new Vector3(0f, 0.04f, 3f));
            _prop.gameObject.SetActive(false);
            var attacker = CreateActor("Attacker", new Vector3(2f, 0.04f, 5f), CharacterBelong.Ally);
            Assert.IsTrue(encounter.Register(attacker.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.ReportContact(_caster, attacker));
            var mode = new AIMode
            {
                targetRules = new[] { new AIRule
                {
                    probability = 100,
                    conditions = new[] { new AICondition
                    {
                        conditionType = AIConditionType.EventFired, compareOp = CompareOp.GreaterEqual, operandA = 1,
                        eventQuery = new AIEventQuery { kind = AIEventKind.DamageTaken, windowSeconds = 2f }
                    } }
                } },
                targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.LastAttacker, isDescending = true } },
            };
            GameManager.AI.SetPhase(_caster.Actor, new[] { mode }, null);
            var hit = new DamageResult { defenderRef = _caster.Actor, attackerRef = attacker.Actor, totalDamage = 10 };
            GameManager.Events.FireDamageDealt(hit, attacker.Actor.Hash, _caster.Actor.Hash);
            for (int step = 0; step < 20 && !GameManager.Actions.IsPrimaryExecuting(_caster.ObjectHash); step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Actions.Execution.GetPrimary(_caster.ObjectHash, out ActionExecution action));
            Assert.AreEqual(attacker.Actor, action.targetRef);
        }

        [UnityTest]
        public IEnumerator SentryPlacement_EnemyLeavesBarrelForPlayer()
        {
            _caster = CreateActor("Sentry", Vector3.up * 0.04f, CharacterBelong.Enemy);
            _knight = CreateActor("Knight", new Vector3(1.4f, 0.04f, 5f), CharacterBelong.Ally);
            _prop = CreateProp("Barrel", new Vector3(0f, 0.95f, 5f));
            var sentry = _caster.gameObject.AddComponent<ProximityAttack3D>();
            Set(sentry, "attack", CreateProjectileAttack());
            Set(sentry, "activationDistance", 8f);
            sentry.BindOrdinaryEnemyTarget(_knight);
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            int fullHp = Hp(_knight);
            bool launched = false;
            for (int i = 0; i < 85 && !_prop.HasDetonated; i++)
            {
                yield return new WaitForFixedUpdate();
                launched |= GameManager.Projectiles3D.ActiveCount > 0;
            }
            Assert.IsTrue(launched);
            Assert.IsFalse(_prop.HasDetonated);
            Assert.Less(Hp(_knight), fullHp);
        }

        [UnityTest]
        public IEnumerator CounterShooter_DamageInterruptsWaitWithoutReusingAnOldGeneration()
        {
            var shooter = CreateActor("Sentry", Vector3.up * 0.04f, CharacterBelong.Enemy);
            var knight = CreateActor("Knight", new Vector3(0f, 0.04f, 12f), CharacterBelong.Ally);
            var attacker = CreateActor("Attacker", new Vector3(1f, 0.04f, 4f), CharacterBelong.Ally);
            var sentry = shooter.gameObject.AddComponent<ProximityAttack3D>();
            Set(sentry, "attack", CreateProjectileAttack());
            Set(sentry, "activationDistance", 8f);
            Set(sentry, "role", SentryRole3D.CounterShooter);
            Set(sentry, "judgeInterval", new Vector2(60f, 60f));
            sentry.BindOrdinaryEnemyTarget(knight);
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            for (int i = 0; i < 8; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(GameManager.AI.ShouldObserve(shooter.Actor, Vector2.one));
            var hit = new DamageResult { attackerRef = attacker.Actor, defenderRef = shooter.Actor, totalDamage = 10 };
            GameManager.Events.FireDamageDealt(hit, attacker.Actor.Hash, shooter.Actor.Hash);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Actions.Execution.GetPrimary(shooter.Actor.Hash, out ActionExecution current));
            Assert.AreEqual(attacker.Actor, current.targetRef);
            shooter.gameObject.SetActive(false);
            shooter.gameObject.SetActive(true);
            Assert.AreNotEqual(hit.defenderRef, shooter.Actor);
            GameManager.Events.FireDamageDealt(hit, attacker.Actor.Hash, shooter.Actor.Hash);
            Assert.IsFalse(GameManager.AI.LastAttacker(shooter.Actor).IsValid);
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenObservedEnemyIsBesideSafeProp_FiresAtPropAndOneBlastHits()
        {
            CreateEncounter(alliedShooter: true);
            int fullHp = Hp(_knight);
            int detonations = 0;
            _prop.OnDetonated.AddListener(() => detonations++);

            for (int step = 0; step < 85 && !_prop.HasDetonated; step++) { yield return new WaitForFixedUpdate(); }

            Assert.That(_prop.HasDetonated, Is.True);
            Assert.That(detonations, Is.EqualTo(1));
            Assert.That(Hp(_knight), Is.LessThan(fullHp));
        }

        [UnityTest]
        public IEnumerator EncounterMultiLock_CoincidentTargetsSkipRearButKeepFlank()
        {
            AttackInfo attack = CreateProjectileAttack();
            attack.multiLockRange = 8f;
            EncounterCombat3D encounter = CreateEncounter(new Vector3(0f, 0.04f, 3.5f), attack);
            Set(_caster.GetComponent<EncounterCombatant3D>(), "avoidOverlappingShots", true);
            CharacterActor3D rear = CreateActor("Rear", new Vector3(.08f, .04f, 6f), CharacterBelong.Ally);
            CharacterActor3D flank = CreateActor("Flank", new Vector3(2f, .04f, 4f), CharacterBelong.Ally);
            foreach (var target in new[] { rear, flank })
            {
                Assert.IsTrue(encounter.Register(target.gameObject.AddComponent<EncounterCombatant3D>()));
                Assert.IsTrue(encounter.ReportContact(_caster, target));
            }
            for (int i = 0; i < 40 && GameManager.Projectiles3D.ActiveCount == 0; i++) { yield return new WaitForFixedUpdate(); }
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(_knight.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1), "Primary");
            GameManager.Projectiles3D.CollectLockWarnings(flank.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1), "Flank");
            GameManager.Projectiles3D.CollectLockWarnings(rear.Actor, warnings);
            Assert.That(warnings, Is.Empty, "The rear ray intersects the knight");
        }

        [UnityTest]
        public IEnumerator EncounterMultiLock_ConvergingDuringWindupUsesFullBodyAtLaunch()
        {
            AttackInfo attack = CreateProjectileAttack();
            attack.multiLockRange = 8f;
            EncounterCombat3D encounter = CreateEncounter(new Vector3(0f, .04f, 3.5f), attack);
            _prop.gameObject.SetActive(false);
            Set(_caster.GetComponent<EncounterCombatant3D>(), "avoidOverlappingShots", true);
            CharacterActor3D rear = CreateActor("Rear", new Vector3(2f, .04f, 6f), CharacterBelong.Ally);
            Assert.IsTrue(encounter.Register(rear.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.ReportContact(_caster, rear));
            for (int step = 0; step < 20 && !GameManager.Actions.IsPrimaryExecuting(_caster.ObjectHash); step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Actions.IsPrimaryExecuting(_caster.ObjectHash));
            Assert.Zero(GameManager.Projectiles3D.ActiveCount);
            // 後方への射線は手前の胴の中心から外れ、頭側のカプセルだけを通る。
            ExpeditionSavePoint3D.PlaceKnight(rear, new Vector3(0f, 1.24f, 6f), Quaternion.identity);
            Physics.SyncTransforms();
            for (int step = 0; step < 20 && GameManager.Projectiles3D.ActiveCount == 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(_knight.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator EncounterMultiLock_SeparateRaysHitSameUnreportedBystanderOnlyOnce()
        {
            AttackInfo attack = CreateProjectileAttack();
            attack.multiLockRange = 8f;
            EncounterCombat3D encounter = CreateEncounter(new Vector3(-.6f, .04f, 6f), attack);
            _prop.gameObject.SetActive(false);
            Set(_caster.GetComponent<EncounterCombatant3D>(), "avoidOverlappingShots", true);
            CharacterActor3D other = CreateActor("Other", new Vector3(.6f, .04f, 6f), CharacterBelong.Ally);
            Assert.IsTrue(encounter.Register(other.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.ReportContact(_caster, other));
            CharacterActor3D front = CreateActor("Bystander", new Vector3(0f, .04f, 3f), CharacterBelong.Ally);
            Physics.SyncTransforms();
            for (int step = 0; step < 40 && GameManager.Projectiles3D.ActiveCount == 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(front.Actor, warnings);
            Assert.That(warnings, Is.Empty);
        }

        [UnityTest]
        public IEnumerator KnightCover_VisibleKnightTakesPriority() => CheckKnightCover(false, 4.6f, true);

        [UnityTest]
        public IEnumerator KnightCover_HiddenKnightDoesNotDrawFire() => CheckKnightCover(true, 4.6f, false);

        [UnityTest]
        public IEnumerator KnightCover_DistantKnightDoesNotDrawFire() => CheckKnightCover(false, 6f, false);

        private IEnumerator CheckKnightCover(bool hidden, float depth, bool expectKnight)
        {
            EncounterCombat3D encounter = CreateEncounter(new Vector3(1f, .04f, depth), CreateProjectileAttack());
            _prop.gameObject.SetActive(false);
            Set(encounter, "knightCoverDistance", 1.5f);
            CharacterActor3D sister = CreateActor("Sister", new Vector3(-1f, .04f, 4f), CharacterBelong.Ally);
            Set(encounter, "alliedCommander", sister);
            Assert.IsTrue(encounter.Register(sister.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.ReportContact(_caster, sister));
            if (hidden)
            {
                CreateBox("Cover", new Vector3(.5f, 1f, depth * .5f), new Vector3(.4f, 2f, .25f), "Ground");
            }
            Physics.SyncTransforms();
            ActorRef target = default;
            using System.IDisposable starts = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                if (notice.kind == ActionSignalKind.Started && notice.execution.ownerRef == _caster.Actor)
                {
                    target = notice.execution.targetRef;
                }
            });
            for (int step = 0; step < 15 && !target.IsValid; step++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(expectKnight ? _knight.Actor : sister.Actor, target,
                $"選んだ標的 {target.Hash}、騎士 {_knight.Actor.Hash}、シスター {sister.Actor.Hash}");
        }

        [UnityTest]
        public IEnumerator EncounterMultiLock_OnlyLaunchesAtReportedTargets()
        {
            AttackInfo attack = CreateProjectileAttack();
            attack.multiLockRange = 8f;
            EncounterCombat3D encounter = CreateEncounter(new Vector3(0f, 0.04f, 3.5f), attack);
            CharacterActor3D known = CreateActor("Reported target", new Vector3(2f, 0.04f, 4f), CharacterBelong.Ally);
            CharacterActor3D unknown = CreateActor("Closer unreported target", new Vector3(-1f, 0.04f, 2f), CharacterBelong.Ally);
            CharacterActor3D moved = CreateActor("Left the reported position", new Vector3(3f, 0.04f, 5f), CharacterBelong.Ally);
            Assert.IsTrue(encounter.Register(known.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.Register(unknown.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.Register(moved.gameObject.AddComponent<EncounterCombatant3D>()));
            Assert.IsTrue(encounter.ReportContact(_caster, known));
            Assert.IsTrue(encounter.ReportContact(_caster, moved));
            ExpeditionSavePoint3D.PlaceKnight(moved, new Vector3(2f, 0.04f, 2f), moved.transform.rotation);

            for (int step = 0; step < 40 && GameManager.Projectiles3D.ActiveCount == 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(2));
            var warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(_knight.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));
            GameManager.Projectiles3D.CollectLockWarnings(known.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));
            GameManager.Projectiles3D.CollectLockWarnings(unknown.Actor, warnings);
            Assert.That(warnings, Is.Empty);
            GameManager.Projectiles3D.CollectLockWarnings(moved.Actor, warnings);
            Assert.That(warnings, Is.Empty);
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenCoverHidesEnemyButLeavesPropExposed_FiresAtProp()
        {
            CreateEncounter(alliedShooter: true);
            CreateBox("Cover between caster and knight", new Vector3(0.7f, 1f, 2.5f), new Vector3(0.2f, 2f, 0.2f), "Ground");
            int fullHp = Hp(_knight);

            for (int step = 0; step < 85 && !_prop.HasDetonated; step++) { yield return new WaitForFixedUpdate(); }

            Assert.That(_prop.HasDetonated, Is.True);
            Assert.That(Hp(_knight), Is.LessThan(fullHp));
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenProjectileRadiusClipsCover_FallsBackToActorAttack()
        {
            CreateEncounter(alliedShooter: true);
            CreateBox("Cover clips the swept radius", new Vector3(0.22f, 1f, 2.4f), new Vector3(0.10f, 2f, 0.2f), "Ground");
            int fullHp = Hp(_knight);

            for (int step = 0; step < 85 && Hp(_knight) == fullHp; step++) { yield return new WaitForFixedUpdate(); }

            Assert.That(Hp(_knight), Is.LessThan(fullHp));
            Assert.That(_prop.HasDetonated, Is.False);
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenUnregisteredAllyIsInBlast_FallsBackToActorAttack()
        {
            CreateEncounter(alliedShooter: true);
            CharacterActor3D ally = CreateActor("Outside encounter roster", new Vector3(-1.2f, 0.04f, 5f), CharacterBelong.Ally);
            int fullHp = Hp(_knight);

            for (int step = 0; step < 85 && Hp(_knight) == fullHp; step++) { yield return new WaitForFixedUpdate(); }

            Assert.That(Hp(_knight), Is.LessThan(fullHp));
            Assert.That(_prop.HasDetonated, Is.False);
            Assert.That(ally.Actor.IsValid, Is.True);
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenUnsafePropIsInFallbackLine_StopsWithoutDetonating()
        {
            CreateEncounter(new Vector3(0f, 0.04f, 5.9f), alliedShooter: true);
            CreateActor("Ally next to barrel", new Vector3(-1.2f, 0.04f, 5f), CharacterBelong.Ally);
            int fullHp = Hp(_knight);
            int detonations = 0;
            _prop.OnDetonated.AddListener(() => detonations++);

            for (int step = 0; step < 30 && GameManager.Projectiles3D.ActiveCount == 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            for (int step = 0; step < 30 && GameManager.Projectiles3D.ActiveCount != 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(_prop.HasDetonated, Is.False);
            Assert.That(detonations, Is.Zero);
            Assert.That(Hp(_knight), Is.EqualTo(fullHp));
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenDifferentPropMovesInAfterRelease_StopsWithoutDetonatingIt()
        {
            CreateEncounter(alliedShooter: true);
            ExplosiveProp3D blocker = CreateProp("Moving barrel", new Vector3(-4f, 0.95f, 3f));
            for (int step = 0; step < 30 && GameManager.Projectiles3D.ActiveCount == 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            blocker.transform.position = new Vector3(0f, 0.95f, 3f);
            for (int step = 0; step < 30 && GameManager.Projectiles3D.ActiveCount != 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(_prop.HasDetonated, Is.False);
            Assert.That(blocker.HasDetonated, Is.False);
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenSelectedPropIsReenabledInFlight_StopsWithoutDetonating()
        {
            CreateEncounter(alliedShooter: true);
            int fullHp = Hp(_knight);
            ulong initialGeneration = _prop.Generation;
            Collider selectedCollider = _prop.HitCollider;
            for (int step = 0; step < 30 && GameManager.Projectiles3D.ActiveCount == 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            Assert.That(_prop.HasDetonated, Is.False);

            _prop.gameObject.SetActive(false);
            _prop.gameObject.SetActive(true);
            Assert.That(_prop.Generation, Is.Not.EqualTo(initialGeneration));
            Assert.That(_prop.HitCollider, Is.SameAs(selectedCollider));
            Assert.That(_prop.TryGetBlast(out _, out _), Is.True);

            for (int step = 0; step < 30 && GameManager.Projectiles3D.ActiveCount != 0; step++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(_prop.HasDetonated, Is.False);
            Assert.That(Hp(_knight), Is.EqualTo(fullHp));
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenAllyEntersBlastDuringWindup_DoesNotReleaseCommittedShot()
        {
            CreateEncounter(alliedShooter: true);
            CharacterActor3D ally = CreateActor("Entering ally", new Vector3(-3f, 0.04f, 5f), CharacterBelong.Ally);
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            ActionExecution shot = default;
            for (int step = 0; step < 30; step++)
            {
                yield return new WaitForFixedUpdate();
                if (execution.GetPrimary(_caster.Actor.Hash, out shot) && shot.phase == AnimationPhase.Anticipation) { break; }
            }
            Assert.That(shot.instanceId, Is.Not.Zero);
            Assert.That(shot.phase, Is.EqualTo(AnimationPhase.Anticipation));
            Assert.That(shot.targetRef, Is.EqualTo(_knight.Actor));
            ally.transform.position = new Vector3(-1.2f, 0.04f, 5f);

            ActionExecution current = default;
            for (int step = 0; step < 30; step++)
            {
                yield return new WaitForFixedUpdate();
                if (!execution.TryGetInstance(shot.instanceId, out current) || current.phase == AnimationPhase.Active) { break; }
            }

            Assert.That(current.phase, Is.EqualTo(AnimationPhase.Active));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(_prop.HasDetonated, Is.False);
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenOnlyLinkedPropReachesEnemy_FiresAtTheAuthoredTrigger()
        {
            CreateEncounter(alliedShooter: true);
            ExplosiveProp3D downstream = CreateProp("Linked barrel", new Vector3(2.4f, 0.95f, 5f));
            Set(_prop, "blastRadius", 0.5f);
            Set(_prop, "linkedProps", new[] { downstream });
            int fullHp = Hp(_knight);

            for (int step = 0; step < 85 && !downstream.HasDetonated; step++) { yield return new WaitForFixedUpdate(); }

            Assert.That(_prop.HasDetonated, Is.True);
            Assert.That(downstream.HasDetonated, Is.True);
            Assert.That(Hp(_knight), Is.LessThan(fullHp));
        }

        [UnityTest]
        public IEnumerator ExplosiveAim_WhenAllyEntersLinkedBlastDuringWindup_DoesNotReleaseCommittedShot()
        {
            CreateEncounter(alliedShooter: true);
            ExplosiveProp3D downstream = CreateProp("Linked barrel", new Vector3(-3.5f, 0.95f, 5f));
            Set(_prop, "linkedProps", new[] { downstream });
            CharacterActor3D ally = CreateActor("Entering ally", new Vector3(-5.8f, 0.04f, 5f), CharacterBelong.Ally);
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            ActionExecution shot = default;
            for (int step = 0; step < 30; step++)
            {
                yield return new WaitForFixedUpdate();
                if (execution.GetPrimary(_caster.Actor.Hash, out shot) && shot.phase == AnimationPhase.Anticipation) { break; }
            }
            Assert.That(shot.instanceId, Is.Not.Zero);
            Assert.That(shot.phase, Is.EqualTo(AnimationPhase.Anticipation));
            ally.transform.position = new Vector3(-3.5f, 0.04f, 4f);

            ActionExecution current = default;
            for (int step = 0; step < 30; step++)
            {
                yield return new WaitForFixedUpdate();
                if (!execution.TryGetInstance(shot.instanceId, out current) || current.phase == AnimationPhase.Active) { break; }
            }

            Assert.That(current.phase, Is.EqualTo(AnimationPhase.Active));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(_prop.HasDetonated, Is.False);
            Assert.That(downstream.HasDetonated, Is.False);
        }

        private EncounterCombat3D CreateEncounter(Vector3? knightPosition = null, AttackInfo attack = null, bool alliedShooter = false)
        {
            _caster = CreateActor("Caster", Vector3.up * 0.04f, alliedShooter ? CharacterBelong.Ally : CharacterBelong.Enemy);
            _knight = CreateActor("Knight", knightPosition ?? new Vector3(1.4f, 0.04f, 5f),
                alliedShooter ? CharacterBelong.Enemy : CharacterBelong.Ally);
            _prop = CreateProp("Barrel", new Vector3(0f, 0.95f, 5f));

            EncounterCombat3D encounter = CreateObject("Encounter", Vector3.zero).AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", _knight);
            Set(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            Set(encounter, "explosiveProps", new[] { _prop });
            EncounterCombatant3D combatant = _caster.gameObject.AddComponent<EncounterCombatant3D>();
            attack ??= CreateProjectileAttack();
            if (alliedShooter) { attack.attack3D.targetLayers = LayerMask.GetMask("Enemy", "Default"); }
            Set(combatant, "attack", attack);
            Set(combatant, "attackRange", 8f);
            Assert.That(encounter.Register(combatant), Is.True);
            encounter.ReportContact(_caster, _knight);
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            return encounter;
        }

        private ExplosiveProp3D CreateProp(string name, Vector3 position)
        {
            BoxCollider hit = CreateBox(name, position, new Vector3(0.45f, 1.1f, 0.5f), "Default");
            ExplosiveProp3D prop = hit.gameObject.AddComponent<ExplosiveProp3D>();
            Set(prop, "hitCollider", hit);
            Set(prop, "blastRadius", 1.8f);
            Set(prop, "blastDamage", 60);
            return prop;
        }

        private AttackInfo CreateProjectileAttack()
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { preMotionDuration = 0.2f, activeMotionDuration = 0.15f, recoveryDuration = 0.2f };
            _assets.Add(motion);
            AttackInfo attack = ScriptableObject.CreateInstance<AttackInfo>();
            attack.motion = motion;
            attack.damageMultiplier = 1f;
            attack.attackElement = Element.Slash;
            attack.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Straight, speed = 18f, lifetime = 1f, projectileCount = 1,
            };
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile, localCenter = new Vector3(0f, 0.95f, 0.1f), projectileRadius = 0.25f,
                targetLayers = LayerMask.GetMask("Player", "Default"), obstructionLayers = LayerMask.GetMask("Ground"),
            };
            _assets.Add(attack);
            return attack;
        }

        private CharacterActor3D CreateActor(string name, Vector3 position, CharacterBelong belong)
        {
            bool player = belong == CharacterBelong.Ally;
            GameObject body = CreateObject(name, position);
            body.SetActive(false);
            body.layer = LayerMask.NameToLayer(player ? "Player" : "Enemy");
            CharacterController controller = body.AddComponent<CharacterController>();
            controller.center = Vector3.up * 0.8f;
            controller.height = 1.6f;
            controller.radius = 0.3f;
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(belong, player ? CharacterFeature.Player : CharacterFeature.Minion);
            _assets.Add(info);
            actor.SetCharacterInfoForTest(info);
            body.SetActive(true);
            return actor;
        }

        private GameObject CreateObject(string name, Vector3 position)
        {
            GameObject obj = new GameObject(name);
            SceneManager.MoveGameObjectToScene(obj, _room);
            obj.transform.position = position;
            return obj;
        }

        private BoxCollider CreateBox(string name, Vector3 position, Vector3 size, string layer)
        {
            GameObject obj = CreateObject(name, position);
            obj.layer = LayerMask.NameToLayer(layer);
            BoxCollider hit = obj.AddComponent<BoxCollider>();
            hit.size = size;
            return hit;
        }

        private static int Hp(CharacterActor3D actor) => GameManager.Data.GetVitals(actor.Actor.Hash).currentHp;

        private static void Set(Object instance, string field, object value)
        {
            FieldInfo info = instance.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(info, Is.Not.Null);
            info.SetValue(instance, value);
        }
    }
}
