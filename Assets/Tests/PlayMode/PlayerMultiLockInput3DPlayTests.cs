using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class PlayerMultiLockInput3DPlayTests
    {
        private const int k_ActorLayer = 8;
        private readonly InputTestFixture _devices = new ProjectWideInputTestFixture();
        private readonly List<Object> _assets = new List<Object>();
        private InputActionAsset _actions;
        private Scene _previousScene;
        private Scene _scene;
        private Gamepad _pad;
        private PlayerInput _playerInput;
        private PlayerCharacterInput3D _adapter;
        private CharacterActor3D _knight;
        private Camera _camera;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
#if UNITY_EDITOR
            InputActionAsset source = UnityEditor.AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                "Assets/InputSystem_Actions.inputactions");
#else
            InputActionAsset source = InputSystem.actions;
#endif
            Assert.IsNotNull(source);
            string shippedActions = source.ToJson();
            _devices.Setup();
            _actions = InputActionAsset.FromJson(shippedActions);
            _pad = InputSystem.AddDevice<Gamepad>();

            _previousScene = SceneManager.GetActiveScene();
            _scene = SceneManager.CreateScene("PlayerMultiLock3D", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.SetActiveScene(_scene);
            GameObject world = new GameObject("Multi-lock game manager");
            world.SetActive(false);
            world.AddComponent<ProjectileManager3D>();
            world.AddComponent<GameManager>();
            world.SetActive(true);
            GameManager.Instance.enabled = false;

            _camera = new GameObject("Multi-lock camera").AddComponent<Camera>();
            _camera.transform.position = new Vector3(0f, 1.2f, -10f);
            _camera.orthographic = true;
            _camera.orthographicSize = 5f;
            // 小さいGameビューではpixelRectが切り詰められ、3体目の印が画面外になる。
            var target = new RenderTexture(640, 480, 24);
            _assets.Add(target);
            _camera.targetTexture = target;

            GameObject floor = new GameObject("Floor");
            floor.transform.position = Vector3.down * 0.5f;
            floor.AddComponent<BoxCollider>().size = new Vector3(20f, 1f, 20f);
            _knight = CreateActor("Knight", Vector3.zero, CharacterBelong.Ally);
            _playerInput = _knight.gameObject.AddComponent<PlayerInput>();
            _playerInput.actions = _actions;
            _playerInput.defaultActionMap = "Player";
            _playerInput.camera = _camera;
            _knight.gameObject.AddComponent<PlayerItemUse3D>();
            _adapter = _knight.gameObject.AddComponent<PlayerCharacterInput3D>();
            EquipmentDefinition catalyst = ScriptableObject.CreateInstance<EquipmentDefinition>();
            _assets.Add(catalyst);
            typeof(EquipmentDefinition).GetField("_isCatalyst", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(catalyst, true);
            typeof(PlayerCharacterInput3D).GetField("fixedWeapon3D", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_adapter, catalyst);
            typeof(PlayerCharacterInput3D).GetField("skill3D", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_adapter, CreateSkill());
            _knight.gameObject.SetActive(true);
            _playerInput.SwitchCurrentControlScheme("Gamepad", _pad);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_scene.isLoaded)
            {
                SceneManager.SetActiveScene(_previousScene);
                yield return SceneManager.UnloadSceneAsync(_scene);
            }
            TestSceneHelper.Cleanup();
            Object.Destroy(_actions);
            foreach (Object asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            yield return null;
            _devices.TearDown();
        }

        [UnityTest]
        public IEnumerator AimRing_CustomLimitProgressAndOcclusionUseTheSameRadiusAsTheOverlay()
        {
            var skill = (AttackInfo)typeof(PlayerCharacterInput3D).GetField("skill3D",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_adapter);
            skill.lockLimit = 1;
            skill.lockSeconds = .2f;
            skill.lockRadiusRatio = .1f;
            var center = AddEnemy("Center", new Vector3(0f, .4f, 5f));
            var edge = AddEnemy("Edge", new Vector3(.98f, .4f, 5f));
            var outside = AddEnemy("Outside", new Vector3(-1.05f, .4f, 5f));
            var wall = new GameObject("Cover").AddComponent<BoxCollider>();
            wall.transform.position = Vector3.forward * 3f + Vector3.up;
            wall.size = new Vector3(.3f, 3f, .1f);
            yield return null;
            Physics.SyncTransforms();
            SetButton(_pad.rightTrigger, true);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(48f, _adapter.RingRadius(_camera), .001f);
            Assert.IsTrue(_adapter.CaptureTimes.ContainsKey(edge.Actor));
            Assert.IsFalse(_adapter.CaptureTimes.ContainsKey(center.Actor));
            Assert.IsFalse(_adapter.CaptureTimes.ContainsKey(outside.Actor));
            yield return new WaitForSeconds(.23f);
            wall.enabled = false;
            yield return new WaitForSeconds(.25f);
            CollectionAssert.AreEqual(new[] { edge.Actor }, _adapter.MultiLockTargets);
            GameManager.Data.GetResources(edge.Actor.Hash).currentHp = 0;
            yield return new WaitForFixedUpdate();
            Assert.IsEmpty(_adapter.MultiLockTargets);
            yield return new WaitForSeconds(.23f);
            CollectionAssert.AreEqual(new[] { center.Actor }, _adapter.MultiLockTargets);
        }

        [UnityTest]
        public IEnumerator AimPoint_GroundOnlyRequiresAFloorBelowTheLockedBody()
        {
            var high = AddEnemy("High", new Vector3(0f, 2.4f, 3f));
            var shot = ConfigureAuthoredCharge();
            shot.chargeTimeMin = shot.chargeTimeMax = 0f;
            shot.projectileInfo.trajectory = BulletMoveType.Straight;
            shot.projectileInfo.groundImpactRange = 8f;
            shot.projectileInfo.aoeRadius = 1.5f;
            var platform = new GameObject("Platform").AddComponent<BoxCollider>();
            platform.gameObject.layer = LayerMask.NameToLayer("Ground");
            platform.transform.position = new Vector3(0f, .5f, 3f);
            yield return null;
            Physics.SyncTransforms();
            TapLockOn();
            Assert.AreEqual(high.Actor, _adapter.CameraLockTarget);
            SetButton(_pad.rightShoulder, true);
            Assert.IsTrue(_adapter.TryAimPoint(out Vector3 point, out float radius));
            Assert.AreEqual(1.5f, radius);
            Assert.Less(Vector3.Distance(point, new Vector3(0f, 1f, 3f)), .01f);
            platform.enabled = false;
            Physics.SyncTransforms();
            Assert.IsFalse(_adapter.TryAimPoint(out _, out _));
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(GameManager.Actions.Execution.GetPrimary(_knight.Actor.Hash, out _));
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator Throw3D_ItemButtonImmediatelyStartsAnUnaimedWindupAndHitsALockedAirborneEnemy()
        {
            var flask = UnityEditor.AssetDatabase.LoadAssetAtPath<ConsumableDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_EmberFlask3D.asset");
            Assert.IsNotNull(flask);
            var use = _knight.GetComponent<PlayerItemUse3D>();
            typeof(PlayerItemUse3D).GetField("items", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(use, new[] { flask });
            GameManager.Inventory.Add(flask.ItemId, ItemCategory.Consumable, 1, 99);
            Assert.IsTrue(GameManager.ConsumableBelt.TryAssign(0, flask.ItemId));
            var high = AddEnemy("Airborne", new Vector3(0f, 2.4f, 4f));
            yield return null;
            Physics.SyncTransforms();
            TapLockOn();
            Assert.AreEqual(high.Actor, _adapter.CameraLockTarget);
            int hp = GameManager.Data.GetVitals(high.Actor.Hash).currentHp;
            SetButton(_pad.buttonWest, true);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_adapter.IsAiming);
            Assert.IsTrue(GameManager.Actions.Execution.GetPrimary(_knight.Actor.Hash, out ActionExecution windup));
            Assert.AreEqual(AnimationPhase.Anticipation, windup.phase);
            Assert.AreEqual(1, GameManager.Inventory.GetConsumableCount(flask.ItemId));
            GameManager.Actions.Execution.Tick(flask.UseAction.GetMotion().preMotionDuration);
            Assert.AreEqual(0, GameManager.Inventory.GetConsumableCount(flask.ItemId));
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            GameManager.Projectiles3D.SimulationTick(1f);
            Assert.Less(GameManager.Data.GetVitals(high.Actor.Hash).currentHp, hp);
            Assert.IsFalse(_adapter.IsAiming);
            SetButton(_pad.buttonWest, false);
        }
#endif

        [UnityTest]
        public IEnumerator AimPoint_ManualCameraLeavesTheLockAndKeepsTheConfirmedRay()
        {
            var high = AddEnemy("High", new Vector3(0f, 2.4f, 3f));
            var shot = ConfigureAuthoredCharge();
            shot.chargeTimeMin = shot.chargeTimeMax = 0;
            shot.projectileInfo.trajectory = BulletMoveType.Straight;
            yield return null;
            Physics.SyncTransforms();
            TapLockOn();
            Assert.AreEqual(high.Actor, _adapter.CameraLockTarget);
            SetButton(_pad.rightShoulder, true);
            Assert.IsTrue(_adapter.TryAimPoint(out Vector3 point, out _));
            Assert.AreEqual(high.Body.bounds.center.y, point.y, .01f);
            SetStick(Vector2.right);
            _adapter.ReadCameraLook(out _, out ActorRef focus);
            Assert.IsFalse(focus.IsValid);
            _camera.transform.position += Vector3.right * 3f;
            var chosen = AddEnemy("Manual", new Vector3(3f, .4f, 3f));
            yield return null;
            Physics.SyncTransforms();
            Assert.IsTrue(_adapter.TryAimPoint(out Vector3 manual, out _));
            Assert.AreEqual(3f, manual.x, .01f);
            int hp = GameManager.Data.GetVitals(chosen.Actor.Hash).currentHp;
            SetStick(Vector2.zero);
            SetButton(_pad.rightShoulder, false);
            _camera.transform.position -= Vector3.right * 3f;
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(high.Actor, _adapter.CameraLockTarget);
            Assert.IsFalse(_adapter.IsAiming);
            GameManager.Actions.Execution.Tick(.22f);
            GameManager.Projectiles3D.SimulationTick(.9f);
            Assert.Less(GameManager.Data.GetVitals(chosen.Actor.Hash).currentHp, hp);
        }

        [UnityTest]
        public IEnumerator AimRing_RequiresContinuousDwellAndKeepsCompletedMarksOutside()
        {
            var target = AddEnemy("Center", Vector3.forward * 3f);
            yield return null;
            Physics.SyncTransforms();
            SetButton(_pad.rightTrigger, true);
            Assert.IsEmpty(_adapter.MultiLockTargets);
            yield return new WaitForSeconds(.28f);
            _camera.transform.position += Vector3.right * 5f;
            yield return new WaitForFixedUpdate();
            _camera.transform.position -= Vector3.right * 5f;
            yield return new WaitForSeconds(.28f);
            Assert.IsEmpty(_adapter.MultiLockTargets);
            yield return new WaitForSeconds(.28f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            _camera.transform.position += Vector3.right * 5f;
            yield return new WaitForFixedUpdate();
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            Assert.IsEmpty(_adapter.MultiLockTargets);
        }

        [UnityTest]
        public IEnumerator AimRing_DelayedLaunchDropsTheMarkIfTheEnemyLeavesRange()
        {
            var skill = (AttackInfo)typeof(PlayerCharacterInput3D).GetField("skill3D",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_adapter);
            skill.projectileInfo.moveStartDelay = .3f;
            var target = AddEnemy("Moving", Vector3.forward * 3f);
            yield return null;
            Physics.SyncTransforms();
            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            SetButton(_pad.rightTrigger, false);
            yield return new WaitForFixedUpdate();
            GameManager.Actions.Execution.Tick(.22f);
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            target.transform.position = Vector3.forward * 15f;
            Physics.SyncTransforms();
            GameManager.Instance.SimulationTick(.35f, Time.fixedTime);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator SkillHold_ModifiedEnterKeepsCatalystCostWhenReleased()
        {
            Keyboard keys = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            _playerInput.SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var catalyst = (EquipmentDefinition)typeof(PlayerCharacterInput3D).GetField("fixedWeapon3D", fields)
                .GetValue(_adapter);
            typeof(EquipmentDefinition).GetField("_catalystScaling", fields).SetValue(catalyst,
                new[] { new CatalystScaling { manaCost = AnimationCurve.Constant(0f, 100f, .5f) } });
            var spell = (AttackInfo)typeof(PlayerCharacterInput3D).GetField("skill3D", fields).GetValue(_adapter);
            spell.mpCost = 8;
            var target = AddEnemy("Mark", new Vector3(0f, 1.2f, 3f));
            yield return null;
            Physics.SyncTransforms();
            GameManager.Data.GetResources(_knight.Actor.Hash).currentMp = 10;
            SetButton(keys.leftShiftKey, true);
            SetButton(keys.enterKey, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            SetButton(keys.leftShiftKey, false);
            SetButton(keys.enterKey, false);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(6, GameManager.Data.GetVitals(_knight.Actor.Hash).currentMp);
        }

        [UnityTest]
        public IEnumerator SkillHold_RingSweepsAcrossGroundAndAir_ReleasesOneProjectileForEachSelectedActor()
        {
            CharacterActor3D first = AddEnemy("First", new Vector3(0f, 1.2f, 3f));
            CharacterActor3D diagonal = AddEnemy("Diagonal", new Vector3(2f, 3.2f, 3f));
            CharacterActor3D right = AddEnemy("Right", new Vector3(4f, 3.2f, 3f));
            CharacterActor3D fourth = AddEnemy("Above cap", new Vector3(6f, 3.2f, 3f));
            yield return null;
            Physics.SyncTransforms();

            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { first.Actor }, _adapter.MultiLockTargets);
            _camera.transform.position += new Vector3(2f, 2.8f, 0f);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { first.Actor, diagonal.Actor, right.Actor }, _adapter.MultiLockTargets);
            _camera.transform.position += Vector3.right * 4f;
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { first.Actor, diagonal.Actor, right.Actor }, _adapter.MultiLockTargets);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);

            SetButton(_pad.rightTrigger, false);
            Assert.That(_adapter.MultiLockTargets, Is.Empty);
            yield return new WaitForFixedUpdate();
            GameManager.Actions.Execution.Tick(0.22f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(3));

            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            foreach (CharacterActor3D selected in new[] { first, diagonal, right })
            {
                GameManager.Projectiles3D.CollectLockWarnings(selected.Actor, warnings);
                Assert.That(warnings.Count, Is.EqualTo(1), selected.name);
            }
            GameManager.Projectiles3D.CollectLockWarnings(fourth.Actor, warnings);
            Assert.That(warnings, Is.Empty);
        }

        [UnityTest]
        public IEnumerator SisterTactic_AttacksTheNearestMarkedEnemyThenUsesItsFallbackAfterRelease()
        {
            CharacterActor3D first = AddEnemy("First knight mark", new Vector3(0f, 1.2f, 3f));
            CharacterActor3D second = AddEnemy("Second knight mark", new Vector3(2f, 1.2f, 3f));
            CharacterActor3D unmarked = AddEnemy("Nearest to sister", new Vector3(5f, 1.2f, 1f));
            CharacterActor3D sister = CreateActor("Sister", new Vector3(5f, 1.2f, 2f), CharacterBelong.Ally);
            sister.Definition.feature = CharacterFeature.Companion;
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(_knight);
            AttackInfo shot = CreateSkill();
            shot.multiLockRange = 0f;
            typeof(CompanionController3D).GetField("attacks", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(companion, new[] { shot });
            yield return null;
            Physics.SyncTransforms();

            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { first.Actor, second.Actor }, _adapter.MultiLockTargets);
            sister.gameObject.SetActive(true);
            companion.SetAIConfig(new CompanionAIConfig
            {
                modes = new[] { new AIMode
                {
                    targetSelects = new[]
                    {
                        new AITargetSelect { filter = new TargetFilter { lockedByPlayer = true },
                            sortKey = TargetSortKey.Distance, continueIfEmpty = true },
                        new AITargetSelect { filter = new TargetFilter { belong = CharacterBelong.Enemy },
                            sortKey = TargetSortKey.Distance },
                    },
                    targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 },
                        new AIRule { actionIndex = 1, probability = 100 } },
                    actions = new[] { new ActionSlot { execType = ActionExecType.Attack, paramId = 0 } },
                    actionRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                    defaultActionIndex = -1,
                } },
            });
            var attacks = new List<ActionExecution>();
            using var listener = GameManager.Events.OnActionExecution.Subscribe(signal =>
            {
                if (signal.kind == ActionSignalKind.Started && signal.execution.ownerRef == sister.Actor)
                {
                    attacks.Add(signal.execution);
                }
            });
            for (int i = 0; i < 30 && attacks.Count == 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(attacks.Count, Is.EqualTo(1));
            Assert.That(attacks[0].targetRef, Is.EqualTo(second.Actor),
                "The closest enemy to the sister is unmarked, and the first mark is farther from her than the second.");

            SetButton(_pad.rightTrigger, false);
            Assert.That(_adapter.MultiLockTargets, Is.Empty);
            GameManager.Actions.Execution.Cancel(attacks[0].instanceId, force: true);
            for (int i = 0; i < 30 && attacks.Count < 2; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(attacks.Count, Is.EqualTo(2));
            Assert.That(attacks[1].targetRef, Is.EqualTo(unmarked.Actor),
                "The next attack must run the configured fallback with the current empty lock set.");
        }

        [UnityTest]
        public IEnumerator SisterTactic_RequiresSightAndHostilityAndRejectsDeadRecycledAndPreloadMarks()
        {
            CharacterActor3D target = AddEnemy("Marked enemy", new Vector3(0f, 1.2f, 3f));
            CharacterActor3D sister = CreateActor("Sister", new Vector3(4f, 1.2f, 4f), CharacterBelong.Ally);
            sister.Definition.feature = CharacterFeature.Companion;
            sister.gameObject.SetActive(true);
            BoxCollider wall = new GameObject("Screen on the sister's ray").AddComponent<BoxCollider>();
            wall.transform.position = new Vector3(2f, 2f, 3.5f);
            wall.size = new Vector3(0.5f, 3f, 0.5f);
            wall.enabled = false;
            yield return null;
            Physics.SyncTransforms();
            using var tactics = new CompanionTactics3D(sister, _knight, GameManager.Actions, null, 15f, 1, 1f);
            var select = new AITargetSelect { filter = new TargetFilter { lockedByPlayer = true }, sortKey = TargetSortKey.Distance };
            int Select() => TargetSelector.SelectTarget(select, sister.Actor.Hash, tactics.Capture());

            TapLockOn();
            Assert.AreEqual(target.Actor.Hash, Select());
            wall.enabled = true;
            Assert.AreEqual(0, Select(), "カメラロック中もシスター自身の射線が必要");
            wall.enabled = false;
            TapLockOn();
            Assert.AreEqual(0, Select());
            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            ActorRef original = target.Actor;
            CollectionAssert.AreEqual(new[] { original }, _adapter.MultiLockTargets);
            Assert.AreEqual(original.Hash, Select());
            wall.enabled = true;
            Assert.AreEqual(0, Select(), "The knight's mark must not reveal an enemy behind the sister's cover.");
            CollectionAssert.AreEqual(new[] { original }, _adapter.MultiLockTargets);
            wall.enabled = false;
            GameManager.Data.GetFlags(original.Hash).Belong = CharacterBelong.Ally;
            Assert.AreEqual(0, Select(), "A marked enemy that joined the party is no longer hostile.");
            GameManager.Data.GetFlags(original.Hash).Belong = CharacterBelong.Enemy;
            Assert.AreEqual(original.Hash, Select());
            GameManager.Data.GetResources(original.Hash).currentHp = 0;
            Assert.AreEqual(0, Select());

            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            Assert.That(target.Actor.Hash, Is.EqualTo(original.Hash));
            Assert.That(target.Actor, Is.Not.EqualTo(original));
            Assert.AreEqual(0, Select(), "The live replacement has the same hash but was never marked.");
            SetButton(_pad.rightTrigger, false);
            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            Assert.AreEqual(target.Actor.Hash, Select());

            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.That(_pad.rightTrigger.isPressed, Is.True);
            Assert.That(_adapter.MultiLockTargets, Is.Empty);
            Assert.AreEqual(0, Select(), "Holding the button across a load cannot retain the previous selection.");
            SetButton(_pad.rightTrigger, false);
            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            Assert.AreEqual(target.Actor.Hash, Select());
        }

        private static readonly bool[] ChargedDamageSourceModes = { false, true };

        [UnityTest]
        public IEnumerator AuthoredCharge_ReleasingDuringTheLoopUsesNormalProjectileDamage(
            [ValueSource(nameof(ChargedDamageSourceModes))] bool useAuthoredDamageSource)
        {
            CharacterActor3D target = AddEnemy("Target", Vector3.forward * 3f);
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            CombatStats targetCombat = GameManager.Data.GetCombatStats(target.Actor.Hash);
            targetCombat.defense = default;
            GameManager.Data.SetCombatStats(target.Actor.Hash, targetCombat);
            int fullHp = GameManager.Data.GetVitals(target.Actor.Hash).currentHp;
            AttackInfo spell = ConfigureAuthoredCharge();
            if (useAuthoredDamageSource)
            {
                spell.useEquipmentDamageSource = true;
                spell.equipmentSource = AttackEquipmentSource.None;
                spell.baseDamage = new ElementalStatus { fire = 7 };
                EquipmentDefinition core = ScriptableObject.CreateInstance<EquipmentDefinition>();
                _assets.Add(core);
                const BindingFlags serialized = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(EquipmentDefinition).GetField("_slot", serialized).SetValue(core, EquipSlot.Core);
                typeof(EquipmentDefinition).GetField("_statModifiers", serialized).SetValue(core,
                    new EquipmentStatModifiers { attackBonus = new ElementalStatus { fire = 6 } });
                GameManager.Equipment.Equip(_knight.Actor.Hash, core);
            }
            AnimationClip loop = new AnimationClip();
            _assets.Add(loop);
            MotionInfo motion = spell.motion.info;
            motion.chargeLoopClip = loop;
            spell.motion.info = motion;
            CharacterAnimationController presentation = _knight.gameObject.AddComponent<CharacterAnimationController>();
            typeof(CharacterActor3D).GetField("animationController", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_knight, presentation);
            presentation.Initialize3D(_knight, _knight.Actor);
            yield return null;
            Physics.SyncTransforms();

            SetButton(_pad.rightShoulder, true);
            yield return new WaitForFixedUpdate();
            GameActionRuntime runtime = GameManager.Actions;
            Assert.IsTrue(runtime.Execution.GetPrimary(_knight.Actor.Hash, out ActionExecution windup));
            Assert.AreEqual(AnimationPhase.Anticipation, windup.phase);
            runtime.Execution.Tick(0.2f);
            runtime.Execution.Tick(0.5f);
            runtime.Present();
            Assert.IsTrue(runtime.Execution.TryGetInstance(windup.instanceId, out ActionExecution holding));
            Assert.AreEqual(AnimationPhase.Charging, holding.phase);
            Assert.IsTrue(presentation.HasMotion(windup.instanceId));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);

            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            runtime.Present();
            Assert.IsTrue(runtime.Execution.TryGetInstance(windup.instanceId, out ActionExecution released));
            Assert.AreEqual(AnimationPhase.Active, released.phase);
            Assert.AreEqual(1f, released.chargeMultiplier);
            Assert.IsFalse(presentation.HasMotion(windup.instanceId));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));

            GameManager.Instance.SimulationTick(0.6f, Time.fixedTime);
            int expectedDamage = useAuthoredDamageSource ? 13 : 10;
            Assert.AreEqual(fullHp - expectedDamage, GameManager.Data.GetVitals(target.Actor.Hash).currentHp);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator AuthoredCharge_WithoutLoop_HoldsFinalAnticipationPoseUntilRelease()
        {
            AttackInfo spell = ConfigureAuthoredCharge();
            Transform marker = new GameObject("Pose marker").transform;
            marker.SetParent(_knight.transform, false);
            AnimationClip anticipation = new AnimationClip();
            _assets.Add(anticipation);
            UnityEditor.AnimationUtility.SetEditorCurve(anticipation,
                UnityEditor.EditorCurveBinding.FloatCurve(marker.name, typeof(Transform), "m_LocalPosition.y"),
                AnimationCurve.Linear(0f, 0f, 0.2f, 1f));
            MotionInfo motion = spell.motion.info;
            motion.preMotionClip = anticipation;
            spell.motion.info = motion;
            CharacterAnimationController presentation = _knight.gameObject.AddComponent<CharacterAnimationController>();
            typeof(CharacterActor3D).GetField("animationController", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_knight, presentation);
            presentation.Initialize3D(_knight, _knight.Actor);
            yield return null;

            SetButton(_pad.rightShoulder, true);
            yield return new WaitForFixedUpdate();
            GameActionRuntime runtime = GameManager.Actions;
            Assert.IsTrue(runtime.Execution.GetPrimary(_knight.Actor.Hash, out ActionExecution windup));
            Assert.AreEqual(AnimationPhase.Anticipation, windup.phase);

            runtime.Execution.Tick(0.2f);
            runtime.Execution.Tick(0.4f);
            runtime.Present();
            yield return null;
            Assert.IsTrue(runtime.Execution.TryGetInstance(windup.instanceId, out ActionExecution holding));
            Assert.AreEqual(AnimationPhase.Charging, holding.phase);
            Assert.IsTrue(presentation.HasMotion(windup.instanceId));
            Assert.That(marker.localPosition.y, Is.EqualTo(1f).Within(0.01f));

            runtime.Execution.Tick(0.34f);
            runtime.Present();
            yield return null;
            Assert.That(marker.localPosition.y, Is.EqualTo(1f).Within(0.01f));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);

            runtime.Execution.Tick(0.01f);
            runtime.Present();
            Assert.IsTrue(runtime.Execution.TryGetInstance(windup.instanceId, out ActionExecution released));
            Assert.AreEqual(AnimationPhase.Active, released.phase);
            Assert.AreEqual(3f, released.chargeMultiplier);
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(presentation.HasMotion(windup.instanceId));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
        }
#endif

        [UnityTest]
        public IEnumerator AuthoredCharge_TapStillAttacksAndMapOrGenerationChangeCancelsTheHold()
        {
            ConfigureAuthoredCharge();
            yield return null;

            SetButton(_pad.rightShoulder, true);
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution tap));
            execution.Tick(0.21f);
            Assert.IsTrue(execution.TryGetInstance(tap.instanceId, out ActionExecution active));
            Assert.AreEqual(AnimationPhase.Active, active.phase);
            Assert.AreEqual(1f, active.chargeMultiplier);
            execution.Tick(0.5f);
            GameManager.Projectiles3D.ClearAll();

            SetButton(_pad.rightShoulder, true);
            yield return new WaitForFixedUpdate();
            execution.Tick(0.5f);
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution beforeSwitch));
            Assert.AreEqual(AnimationPhase.Charging, beforeSwitch.phase);
            _playerInput.SwitchCurrentActionMap("UI");
            _playerInput.SwitchCurrentActionMap("Player");
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(execution.TryGetInstance(beforeSwitch.instanceId, out _));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);

            SetButton(_pad.rightShoulder, true);
            yield return new WaitForFixedUpdate();
            execution.Tick(0.5f);
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution beforeReuse));
            ActorRef former = _knight.Actor;
            _knight.enabled = false;
            _knight.enabled = true;
            Assert.AreNotEqual(former, _knight.Actor);
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(execution.TryGetInstance(beforeReuse.instanceId, out _));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
        }

        [UnityTest]
        public IEnumerator AuthoredCharge_PlaysCapturedStartAndMaximumSoundsOnceWhileHeld()
        {
            AttackInfo spell = ConfigureAuthoredCharge();
            AudioClip start = AudioClip.Create("Charge start", 80_000, 1, 8_000, false);
            AudioClip ready = AudioClip.Create("Charge ready", 80_000, 1, 8_000, false);
            _assets.Add(start);
            _assets.Add(ready);
            spell.effectSoundInfo = new EffectSoundInfo { chargeSound = start, chargeCompleteSound = ready };
            yield return null;

            SetButton(_pad.rightShoulder, true);
            yield return new WaitForFixedUpdate();
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            spell.effectSoundInfo = default;
            Assert.That(CountSounds(start), Is.Zero);
            execution.Tick(0.3f);
            Assert.That(CountSounds(start), Is.EqualTo(1));
            Assert.That(CountSounds(ready), Is.Zero);
            execution.Tick(0.7f);
            execution.Tick(2f);
            Assert.That(CountSounds(ready), Is.EqualTo(1));
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            Assert.That(CountSounds(start), Is.EqualTo(1));
            Assert.That(CountSounds(ready), Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AuthoredCharge_ReleasingEarlyOrRetiringTheActorSkipsTheMaximumSound()
        {
            AttackInfo spell = ConfigureAuthoredCharge();
            AudioClip ready = AudioClip.Create("Unreached charge", 80_000, 1, 8_000, false);
            _assets.Add(ready);
            spell.effectSoundInfo = new EffectSoundInfo { chargeCompleteSound = ready };
            yield return null;
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            SetButton(_pad.rightShoulder, true);
            yield return new WaitForFixedUpdate();
            execution.Tick(0.3f);
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            execution.Tick(2f);
            Assert.That(CountSounds(ready), Is.Zero);

            SetButton(_pad.rightShoulder, true);
            yield return new WaitForFixedUpdate();
            execution.Tick(0.3f);
            Assert.That(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution holding), Is.True);
            Assert.That(holding.phase, Is.EqualTo(AnimationPhase.Charging));
            ActorRef previous = _knight.Actor;
            _knight.enabled = false;
            _knight.enabled = true;
            Assert.That(_knight.Actor, Is.Not.EqualTo(previous));
            execution.Tick(2f);
            Assert.That(CountSounds(ready), Is.Zero);
        }

        private int CountSounds(AudioClip clip)
        {
            int count = 0;
            foreach (GameObject root in _scene.GetRootGameObjects())
            {
                foreach (AudioSource source in root.GetComponentsInChildren<AudioSource>(true))
                {
                    if (source.clip == clip) { count++; }
                }
            }
            return count;
        }

        private AttackInfo ConfigureAuthoredCharge()
        {
            AttackInfo spell = CreateSkill();
            spell.multiLockRange = 0f;
            spell.chargeTimeMin = 0.25f;
            spell.chargeTimeMax = 0.75f;
            spell.chargeDamageMultiplier = 3f;
            typeof(PlayerCharacterInput3D).GetField("attack3D", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_adapter, spell);
            return spell;
        }

        [UnityTest]
        public IEnumerator SkillHold_DisablingMapOrActor_CancelsTheSelectedAttack()
        {
            CharacterActor3D target = AddEnemy("Target", new Vector3(0f, 1f, 3f));
            yield return null;
            Physics.SyncTransforms();
            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            _playerInput.SwitchCurrentActionMap("UI");
            _playerInput.SwitchCurrentActionMap("Player");
            SetButton(_pad.rightTrigger, false);
            Assert.That(_adapter.MultiLockTargets, Is.Empty);
            yield return new WaitForFixedUpdate();
            GameManager.Actions.Execution.Tick(0.25f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);

            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            _knight.enabled = false;
            _knight.enabled = true;
            SetButton(_pad.rightTrigger, false);
            Assert.That(_adapter.MultiLockTargets, Is.Empty);
            yield return new WaitForFixedUpdate();
            GameManager.Actions.Execution.Tick(0.25f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);

            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            SetButton(_pad.rightTrigger, false);
            yield return new WaitForFixedUpdate();
            GameManager.Actions.Execution.Tick(0.25f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator SkillHold_WhenOrdinaryAttackIsAlreadyQueued_UsesOnlyTheSelectedSkill()
        {
            CharacterActor3D target = AddEnemy("Target", new Vector3(0f, 1f, 3f));
            AttackInfo normal = CreateSkill();
            normal.multiLockRange = 0f;
            typeof(PlayerCharacterInput3D).GetField("attack3D", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_adapter, normal);
            yield return null;
            Physics.SyncTransforms();

            SetButton(_pad.rightShoulder, true);
            SetButton(_pad.rightTrigger, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { target.Actor }, _adapter.MultiLockTargets);
            yield return new WaitForFixedUpdate();
            ActionExecutionSystem execution = GameManager.Actions.Execution;
            Assert.IsFalse(execution.GetPrimary(_knight.Actor.Hash, out _));

            SetButton(_pad.rightShoulder, false);
            SetButton(_pad.rightTrigger, false);
            yield return new WaitForFixedUpdate();
            execution.Tick(0.22f);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            List<ProjectileLockWarning> warnings = new List<ProjectileLockWarning>();
            GameManager.Projectiles3D.CollectLockWarnings(target.Actor, warnings);
            Assert.That(warnings, Has.Count.EqualTo(1));

            execution.Tick(0.4f);
            SetButton(_pad.rightShoulder, true);
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(execution.GetPrimary(_knight.Actor.Hash, out ActionExecution ordinary));
            Assert.AreEqual(GameManager.Actions.RegisterDefinition(normal), ordinary.definitionId);
        }

        [UnityTest]
        public IEnumerator AttackHold_WhenTheCameraRolls_RetainsMarksAndAcquiresInScreenSpace()
        {
            CharacterActor3D first = AddEnemy("First", new Vector3(0f, 1.2f, 3f));
            CharacterActor3D above = AddEnemy("World up", new Vector3(0f, 3.2f, 3f));
            CharacterActor3D beside = AddEnemy("World right", new Vector3(2f, 1.2f, 3f));
            typeof(PlayerCharacterInput3D).GetField("attack3D", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_adapter, CreateSkill());
            yield return null;
            Physics.SyncTransforms();

            SetButton(_pad.rightShoulder, true);
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { first.Actor, beside.Actor }, _adapter.MultiLockTargets);
            _camera.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            _camera.transform.position += Vector3.up * 3f;
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { first.Actor, beside.Actor, above.Actor }, _adapter.MultiLockTargets);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
        }

        private CharacterActor3D AddEnemy(string name, Vector3 position)
        {
            CharacterActor3D actor = CreateActor(name, position, CharacterBelong.Enemy);
            actor.gameObject.SetActive(true);
            return actor;
        }

        private CharacterActor3D CreateActor(string name, Vector3 position, CharacterBelong belong)
        {
            GameObject actor = new GameObject(name);
            actor.SetActive(false);
            actor.layer = k_ActorLayer;
            actor.transform.position = position;
            CharacterController body = actor.AddComponent<CharacterController>();
            body.center = Vector3.up * 0.8f;
            body.height = 1.6f;
            body.radius = 0.3f;
            CharacterActor3D registered = actor.AddComponent<CharacterActor3D>();
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(belong);
            _assets.Add(info);
            registered.SetCharacterInfoForTest(info);
            return registered;
        }

        private AttackInfo CreateSkill()
        {
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info = new MotionInfo { preMotionDuration = 0.2f, activeMotionDuration = 0.2f, recoveryDuration = 0.1f };
            _assets.Add(motion);
            AttackInfo definition = ScriptableObject.CreateInstance<AttackInfo>();
            definition.motion = motion;
            definition.damageMultiplier = 1f;
            definition.category = AttackCategory.Magic;
            definition.multiLockRange = 12f;
            definition.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile,
                projectileRadius = 0.15f,
                localCenter = new Vector3(0f, 0.8f, 0.5f),
                targetLayers = 1 << k_ActorLayer,
                obstructionLayers = 1,
            };
            definition.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true, trajectory = BulletMoveType.Homing,
                lifetime = 5f, speed = 6f, homingStrength = 8f,
            };
            _assets.Add(definition);
            return definition;
        }

        [UnityTest]
        public IEnumerator CameraLock_SingleStraightShotAimsAtAnElevatedTargetOnRelease()
        {
            CharacterActor3D enemy = AddEnemy("High ground", new Vector3(0f, 2.4f, 3f));
            CombatStats combat = GameManager.Data.GetCombatStats(enemy.Actor.Hash);
            combat.defense = default;
            GameManager.Data.SetCombatStats(enemy.Actor.Hash, combat);
            int hp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            AttackInfo shot = ConfigureAuthoredCharge();
            shot.projectileInfo.trajectory = BulletMoveType.Straight;
            yield return null;
            Physics.SyncTransforms();
            TapLockOn();
            Assert.AreEqual(enemy.Actor, _adapter.CameraLockTarget);
            SetButton(_pad.rightShoulder, true);
            yield return new WaitForFixedUpdate();
            GameManager.Actions.Execution.Tick(.2f);
            SetButton(_pad.rightShoulder, false);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            GameManager.Instance.SimulationTick(.85f, Time.fixedTime);
            Assert.Less(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, hp);
        }

        [UnityTest]
        public IEnumerator CameraLock_PadSwitchesOncePerFlickAndSpellKeepsItsOwnMarks()
        {
            CharacterActor3D front = AddEnemy("Middle", new Vector3(0f, 1.2f, 3f));
            CharacterActor3D right = AddEnemy("Right", new Vector3(2f, 1.2f, 3f));
            CharacterActor3D far = AddEnemy("Rightmost", new Vector3(4f, 1.2f, 3f));
            yield return null;
            Physics.SyncTransforms();

            TapLockOn();
            Assert.AreEqual(front.Actor, _adapter.CameraLockTarget);
            SetStick(Vector2.right);
            Assert.AreEqual(right.Actor, _adapter.CameraLockTarget);
            SetStick(new Vector2(.79f, .1f));
            Assert.AreEqual(right.Actor, _adapter.CameraLockTarget);
            SetStick(Vector2.zero);
            SetButton(_pad.rightTrigger, true);
            _adapter.ReadCameraLook(out _, out ActorRef aiming);
            Assert.AreEqual(right.Actor, aiming);
            _camera.transform.position += Vector3.right * 2f;
            _camera.orthographicSize = 3f;
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { right.Actor }, _adapter.MultiLockTargets);
            SetStick(Vector2.right);
            Assert.Greater(_adapter.ReadCameraLook(out _, out aiming).x, 0f);
            Assert.IsFalse(aiming.IsValid);
            _camera.transform.position += Vector3.right * 2f;
            yield return new WaitForSeconds(.55f);
            CollectionAssert.AreEqual(new[] { right.Actor, far.Actor }, _adapter.MultiLockTargets);
            Assert.AreEqual(right.Actor, _adapter.CameraLockTarget);
            SetButton(_pad.rightTrigger, false);
            _camera.transform.position -= Vector3.right * 4f;
            _camera.orthographicSize = 5f;
            SetStick(Vector2.zero);
            SetStick(Vector2.left);
            Assert.AreEqual(front.Actor, _adapter.CameraLockTarget);
            _adapter.ReadCameraLook(out _, out ActorRef tracking);
            Assert.AreEqual(front.Actor, tracking);
            _playerInput.SwitchCurrentActionMap("UI");
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
            _playerInput.SwitchCurrentActionMap("Player");
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
        }

        [UnityTest]
        public IEnumerator CameraLock_RespectsPointerOverOverlayAndAltWhenReboundToLeftClick()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            _playerInput.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            InputAction toggle = _playerInput.actions["Player/LockOn"];
            toggle.ApplyBindingOverride(toggle.GetBindingIndex(group: "Keyboard&Mouse"), "<Mouse>/leftButton");
            CharacterActor3D target = AddEnemy("Enemy", Vector3.forward * 3f);
            yield return null;
            bool blocked = true;
            _adapter.RegisterGameplayClickBlocker(_ => blocked);
            SetButton(mouse.leftButton, true);
            SetButton(mouse.leftButton, false);
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
            blocked = false;
            SetButton(mouse.leftButton, true);
            SetButton(mouse.leftButton, false);
            Assert.AreEqual(target.Actor, _adapter.CameraLockTarget);
            SetButton(keyboard.leftAltKey, true);
            _adapter.ReadCameraLook(out bool capture, out ActorRef focus);
            Assert.IsFalse(capture);
            Assert.IsFalse(focus.IsValid);
            Assert.AreEqual(target.Actor, _adapter.CameraLockTarget);
        }

        [UnityTest]
        public IEnumerator CameraLock_MouseWheelUsesScreenOrderAndRejectsHiddenAlliesAndDistantEnemies()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            _playerInput.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
            CharacterActor3D ally = CreateActor("Ally", new Vector3(0f, 1.2f, 2f), CharacterBelong.Ally);
            ally.gameObject.SetActive(true);
            AddEnemy("Outside range", new Vector3(0f, 1.2f, 20f));
            AddEnemy("Off screen", new Vector3(9f, 1.2f, 2f));
            CharacterActor3D first = AddEnemy("Middle", new Vector3(.8f, 1.2f, 3f));
            CharacterActor3D second = AddEnemy("Right", new Vector3(4f, 1.2f, 3f));
            yield return null;
            Physics.SyncTransforms();
            SetButton(mouse.middleButton, true);
            SetButton(mouse.middleButton, false);
            Assert.AreEqual(first.Actor, _adapter.CameraLockTarget);
            _devices.Set(mouse.scroll, Vector2.up * 120f, queueEventOnly: true);
            InputSystem.Update();
            Assert.AreEqual(second.Actor, _adapter.CameraLockTarget);
            _devices.Set(mouse.scroll, Vector2.down * 120f, queueEventOnly: true);
            InputSystem.Update();
            Assert.AreEqual(first.Actor, _adapter.CameraLockTarget);
            GameManager.Data.GetFlags(first.Actor.Hash).Belong = CharacterBelong.Ally;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
            SetButton(mouse.middleButton, true);
            SetButton(mouse.middleButton, false);
            Assert.AreEqual(second.Actor, _adapter.CameraLockTarget);
            GameManager.Data.GetResources(second.Actor.Hash).currentHp = 0;
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
            SetButton(mouse.middleButton, true);
            SetButton(mouse.middleButton, false);
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
        }

        [UnityTest]
        public IEnumerator CameraLock_WallBlocksAcquisitionAndOnlySustainedOcclusionDropsALock()
        {
            CharacterActor3D target = AddEnemy("Target", new Vector3(0f, 1.2f, 4f));
            BoxCollider wall = new GameObject("Ground wall").AddComponent<BoxCollider>();
            wall.gameObject.layer = LayerMask.NameToLayer("Ground");
            wall.transform.position = new Vector3(0f, 1.2f, 2f);
            wall.size = new Vector3(2f, 5f, .4f);
            yield return null;
            Physics.SyncTransforms();
            TapLockOn();
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
            wall.enabled = false;
            TapLockOn();
            Assert.AreEqual(target.Actor, _adapter.CameraLockTarget);
            wall.enabled = true;
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(target.Actor, _adapter.CameraLockTarget);
            wall.enabled = false;
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(target.Actor, _adapter.CameraLockTarget);
            wall.enabled = true;
            for (float time = 0f; time < .4f; time += Time.fixedDeltaTime) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
        }

        [UnityTest]
        public IEnumerator CameraLock_DoesNotTransferToAReusedActorAndReleasesOnRangeOrSaveLoad()
        {
            CharacterActor3D enemy = AddEnemy("Target", Vector3.forward * 4f);
            yield return null;
            Physics.SyncTransforms();
            TapLockOn();
            ActorRef original = enemy.Actor;
            Assert.AreEqual(original, _adapter.CameraLockTarget);
            enemy.gameObject.SetActive(false);
            enemy.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            Assert.AreNotEqual(original, enemy.Actor);
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
            TapLockOn();
            Assert.AreEqual(enemy.Actor, _adapter.CameraLockTarget);
            ExpeditionSavePoint3D.PlaceKnight(enemy, Vector3.forward * 20f, Quaternion.identity);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
            ExpeditionSavePoint3D.PlaceKnight(enemy, Vector3.forward * 4f, Quaternion.identity);
            yield return new WaitForFixedUpdate();
            TapLockOn();
            Assert.AreEqual(enemy.Actor, _adapter.CameraLockTarget);
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(GameManager.Saves.Load(0));
            Assert.IsFalse(_adapter.CameraLockTarget.IsValid);
        }

        private void TapLockOn()
        {
            SetButton(_pad.rightStickButton, true);
            SetButton(_pad.rightStickButton, false);
        }

        private void SetButton(ButtonControl control, bool pressed)
        {
            if (pressed) { _devices.Press(control, queueEventOnly: true); }
            else { _devices.Release(control, queueEventOnly: true); }
            InputSystem.Update();
        }

        private void SetStick(Vector2 stick)
        {
            _devices.Set(_pad.rightStick, stick, queueEventOnly: true);
            InputSystem.Update();
        }
    }
}
