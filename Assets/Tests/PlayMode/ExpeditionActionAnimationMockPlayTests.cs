#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Assemblies;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        private const string k_Mock = "Assets/Scenes/ExpeditionMock3DScene.unity";
        private const int k_SwordId = 4201;
        private const int k_CrossbowId = 4202;
        private const int k_FlameCircleId = 4222;
        private const int k_DraughtId = 4101;
        private const float k_PoseTolerance = 1f;
        private const float k_ActiveSampleOffset = 0.003f;

        private readonly HashSet<GameObject> _existingVendorSaves = new HashSet<GameObject>();
        private Scene _mock;
        private Gamepad _pad;
        private ExpeditionMock3DScenePlayTests.ModalTestInput _routing;
        private CharacterActor3D _knight;
        private CharacterInfo _targetInfo;
        private PlayerCombatLoadout3D _loadout;
        private CharacterAnimationController _presentation;
        private ActionExecutionSystem _execution;
        private Transform _rightArm;
        private Transform _leftArm;

        [UnitySetUp]
        public IEnumerator LoadMock()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _existingVendorSaves.Clear();
            _existingVendorSaves.UnionWith(VendorSaveRoots());
            // バッチ実行でも全ケースで仮想パッドをゲーム画面に送る。
            _routing = new ExpeditionMock3DScenePlayTests.ModalTestInput();
            _pad = InputSystem.AddDevice<Gamepad>();

            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_Mock,
                new LoadSceneParameters(LoadSceneMode.Additive));
            _mock = SceneManager.GetSceneByPath(k_Mock);
            yield return new WaitForFixedUpdate();

            GameManager.Instance.enabled = false; // Input stays live while the test advances exact action times.
            _knight = FindRoot("[PLACEHOLDER] Knight").GetComponent<CharacterActor3D>();
            Assert.IsTrue(_knight.IsAlive);
            _loadout = _knight.GetComponent<PlayerCombatLoadout3D>();
            _presentation = _knight.AnimationController;
            _execution = GameManager.Actions.Execution;
            Assert.IsNotNull(_loadout);
            Assert.IsNotNull(_presentation);
            _rightArm = _knight.transform.Find("Knight pose/Right arm");
            _leftArm = _knight.transform.Find("Knight pose/Left arm");
            Assert.IsNotNull(_rightArm);
            Assert.IsNotNull(_leftArm);
            for (int step = 0; step < 12 && !_knight.Motor.IsGrounded; step++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            }

            PlayerInput input = _knight.GetComponent<PlayerInput>();
            input.neverAutoSwitchControlSchemes = true;
            input.SwitchCurrentControlScheme("Gamepad", _pad);
            Assert.AreEqual("Player", input.currentActionMap.name);
            Assert.AreEqual(1, input.devices.Count);
            Assert.AreSame(_pad, input.devices[0]);
            yield return new WaitForFixedUpdate();
        }

        [UnityTearDown]
        public IEnumerator UnloadMock()
        {
            _routing?.Dispose();
            _routing = null;
            if (_mock.isLoaded) { yield return SceneManager.UnloadSceneAsync(_mock); }
            foreach (GameObject root in VendorSaveRoots())
            {
                if (!_existingVendorSaves.Contains(root)) { Object.Destroy(root); }
            }
            _existingVendorSaves.Clear();
            Object.Destroy(_targetInfo);
            if (_testGear != null) { Object.Destroy(_testGear); }
            TestSceneHelper.Cleanup();
            yield return null;
            if (_pad != null && _pad.added) { InputSystem.RemoveDevice(_pad); }
            _pad = null;
        }

        [UnityTest]
        public IEnumerator ExpeditionMelee_ActualArenaWallStopsBothDirections()
        {
            BoxCollider[] boxes = _mock.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<BoxCollider>()).ToArray();
            BoxCollider wall = boxes.Single(collider => collider.name == "Arena wall" && collider.bounds.center.x > 0f);
            BoxCollider boundary = boxes.Single(collider => collider.name == "West boundary north");
            bool boundaryEnabled = boundary.enabled;
            Assert.AreEqual(LayerMask.NameToLayer("Ground"), wall.gameObject.layer);
            Assert.AreEqual(0.22f, wall.bounds.size.x, 0.001f);
            ExpeditionSavePoint3D.PlaceKnight(_knight, new Vector3(6f, 0f, 19.8f), Quaternion.LookRotation(Vector3.right));
            CharacterActor3D enemy = CreateTarget(new Vector3(7.6f, 0f, 19.8f), armor: 200f);
            enemy.transform.rotation = Quaternion.LookRotation(Vector3.left);
            AttackInfo enemyStrike = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
                "Assets/MyAsset/Data/PLACEHOLDER_ExpeditionBridgeMelee3D.asset");
            AttackInfo knightStrike = _loadout.ResolveWeaponAttack();
            CharacterActor3D sister = _mock.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<CompanionController3D>(true)).Single().GetComponent<CharacterActor3D>();
            AttackInfo sisterStrike = UnityEditor.AssetDatabase.LoadAssetAtPath<AttackInfo>(
                "Assets/MyAsset/Data/PLACEHOLDER_KnightSword3D.asset");
            int hits = 0;

            void CountContact(DamageResult result, int source, int target)
            {
                if (target == _knight.Actor.Hash || target == enemy.Actor.Hash) { hits++; }
            }

            GameManager.Events.OnDamageDealtEvent += CountContact;
            try
            {
                // 同じ射線上の隣室の境界壁（x=7.1）を両条件で外し、Arena wall だけを切り替える。
                boundary.enabled = false;
                foreach (bool blocked in new[] { true, false })
                {
                    wall.enabled = blocked;
                    Physics.SyncTransforms();
                    Check(_knight, enemy, knightStrike, blocked);
                    Check(enemy, _knight, enemyStrike, blocked);
                }
                ExpeditionSavePoint3D.PlaceKnight(_knight, new Vector3(3f, 0f, 19.8f), Quaternion.identity);
                ExpeditionSavePoint3D.PlaceKnight(sister, new Vector3(6f, 0f, 19.8f), Quaternion.LookRotation(Vector3.right));
                foreach (bool blocked in new[] { true, false })
                {
                    wall.enabled = blocked;
                    Physics.SyncTransforms();
                    Check(sister, enemy, sisterStrike, blocked);
                }
            }
            finally
            {
                wall.enabled = true;
                boundary.enabled = boundaryEnabled;
                GameManager.Events.OnDamageDealtEvent -= CountContact;
            }
            yield break;

            void Check(CharacterActor3D source, CharacterActor3D target, AttackInfo move, bool blocked)
            {
                int hash = target.Actor.Hash;
                int hp = Hp(target);
                float armor = GameManager.Data.GetVitals(hash).currentArmor;
                int before = hits;
                Assert.IsTrue(GameManager.Actions.Execute3D(source, move, out _));
                _execution.Tick(2f);
                Assert.AreEqual(blocked ? 0 : 1, hits - before);
                Assert.AreEqual(blocked, Hp(target) == hp);
                if (blocked)
                {
                    Assert.AreEqual(armor, GameManager.Data.GetVitals(hash).currentArmor);
                    Assert.AreEqual(0, GameManager.Data.GetStatusEffects(hash).ActiveCount);
                }
            }
        }

        [UnityTest]
        public IEnumerator LightCombo_EachStepUsesItsRegisteredWindowAfterSourceEdit()
        {
            PlayerCombatLoadout3D.WeaponOption option = _loadout.FindWeapon(k_CatalystSword);
            FieldInfo gear = typeof(PlayerCombatLoadout3D.WeaponOption).GetField("equipment",
                BindingFlags.Instance | BindingFlags.NonPublic);
            EquipmentDefinition source = option.Equipment;
            EquipmentDefinition weapon = Object.Instantiate(source);
            AttackInfo[] chain = weapon.ResolveWeaponActions(null).lightCombo;
            chain[0] = Object.Instantiate(chain[0]);
            chain[1] = Object.Instantiate(chain[1]);
            gear.SetValue(option, weapon);
            try
            {
                Assert.IsTrue(_loadout.TryEquipWeapon(k_CatalystSword));
                Assert.AreSame(chain, _loadout.ResolveWeaponActions().lightCombo);
                CharacterActor3D other = CreateTarget(_knight.transform.position + Vector3.forward * 5f);
                for (int i = 0; i < 2; i++)
                {
                    chain[i].inputWindow = 0.6f;
                    Assert.IsTrue(GameManager.Actions.Execute3D(other, chain[i], out _));
                    _execution.Tick(1f);
                    chain[i].inputWindow = 0.05f;
                }
                for (int i = 0; i < 3; i++)
                {
                    yield return Press(GamepadButton.RightShoulder);
                    Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution swing));
                    Assert.AreEqual(chain[i].staminaCost, swing.definition.staminaCost);
                    _execution.Tick(1f);
                    for (int step = 0; step < 10; step++) { yield return new WaitForFixedUpdate(); }
                }
            }
            finally
            {
                gear.SetValue(option, source);
                Object.Destroy(chain[0]);
                Object.Destroy(chain[1]);
                Object.Destroy(weapon);
            }
        }

        [UnityTest]
        public IEnumerator WeaponAnimation_WhenSwappedDuringSwordStrike_FinishesSwordThenFiresAnimatedCrossbow()
        {
            Assert.AreEqual(k_SwordId, _loadout.CurrentWeaponId);
            MotionInfo sword = _loadout.Weapons.Single(option => option.ItemId == k_SwordId).Attack.GetMotion();
            MotionInfo crossbow = _loadout.Weapons.Single(option => option.ItemId == k_CrossbowId).Attack.GetMotion();
            GameObject swordProp = _rightArm.Find("Sword").gameObject;
            GameObject crossbowProp = _rightArm.Find("Crossbow").gameObject;
            Assert.IsTrue(swordProp.activeInHierarchy);
            Assert.IsFalse(crossbowProp.activeInHierarchy);
            Quaternion restRight = _rightArm.localRotation;
            Quaternion restLeft = _leftArm.localRotation;

            _knight.transform.rotation = Quaternion.identity;
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 1.35f);
            int initialHp = Hp(target);
            Assert.That(sword.activeClip, Is.Not.SameAs(crossbow.activeClip));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);

            int mixersBeforeStrike = _presentation.MixerCreationCount;
            yield return Press(GamepadButton.RightShoulder);
            long strike = AnticipatingInstance();
            yield return PresentAt(strike, sword.preMotionDuration - k_ActiveSampleOffset, AnimationPhase.Anticipation);
            Assert.AreEqual(mixersBeforeStrike + 1, _presentation.MixerCreationCount,
                "The first anticipation clip should create only its final layer mixer.");
            Assert.AreEqual(initialHp, Hp(target));
            yield return PresentAt(strike, sword.preMotionDuration + k_ActiveSampleOffset, AnimationPhase.Active);
            Assert.That(Hp(target), Is.LessThan(initialHp));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            Quaternion swordStrike = _rightArm.localRotation;
            Assert.That(Quaternion.Angle(restRight, swordStrike), Is.GreaterThan(30f));

            Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
            Assert.AreEqual(k_CrossbowId, _loadout.CurrentWeaponId);
            GameManager.Actions.Present();
            yield return null;
            Assert.IsTrue(_presentation.HasMotion(strike));
            Assert.That(Quaternion.Angle(swordStrike, _rightArm.localRotation), Is.LessThan(k_PoseTolerance));
            Assert.IsTrue(swordProp.activeInHierarchy);
            Assert.IsFalse(crossbowProp.activeInHierarchy);

            yield return Finish(strike, sword);
            Assert.IsFalse(swordProp.activeInHierarchy);
            Assert.IsTrue(crossbowProp.activeInHierarchy);
            Quaternion crossbowReady = Quaternion.Euler(-33f, 0f, -11f);
            Assert.That(Quaternion.Angle(crossbowReady, _rightArm.localRotation), Is.LessThan(k_PoseTolerance));

            yield return Press(GamepadButton.RightShoulder);
            long shot = AnticipatingInstance();
            Assert.AreNotEqual(strike, shot);
            yield return PresentAt(shot, crossbow.preMotionDuration - k_ActiveSampleOffset, AnimationPhase.Anticipation);
            Assert.That(Quaternion.Angle(restLeft, _leftArm.localRotation), Is.GreaterThan(25f));
            Quaternion aim = _rightArm.localRotation;
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            yield return PresentAt(shot, crossbow.preMotionDuration + k_ActiveSampleOffset, AnimationPhase.Active);
            Assert.That(Quaternion.Angle(restLeft, _leftArm.localRotation), Is.GreaterThan(25f));
            Assert.That(Quaternion.Angle(aim, _rightArm.localRotation), Is.GreaterThan(10f));
            Assert.That(Quaternion.Angle(swordStrike, _rightArm.localRotation), Is.GreaterThan(30f));
            Assert.AreEqual(1, GameManager.Projectiles3D.ActiveCount);
            yield return Finish(shot, crossbow);
        }

        [UnityTest]
        public IEnumerator WeaponAnimation_WhenCrossbowCancelsSword_ShowsCrossbowDuringTheReplacement()
        {
            Assert.AreEqual(k_SwordId, _loadout.CurrentWeaponId);
            AttackInfo sword = Object.Instantiate(_loadout.ResolveWeaponAttack());
            MotionInfo motion = sword.GetMotion();
            GameObject swordProp = _rightArm.Find("Sword").gameObject;
            GameObject crossbowProp = _rightArm.Find("Crossbow").gameObject;
            try
            {
                sword.cancelAfter = motion.preMotionDuration * 0.5f;
                GameActionRuntime actions = GameManager.Actions;
                Assert.IsTrue(actions.Execute3D(_knight, sword, out long strike));
                yield return PresentAt(strike, motion.preMotionDuration * 0.75f, AnimationPhase.Anticipation);
                Assert.IsTrue(_execution.TryGetInstance(strike, out ActionExecution cancellable));
                Assert.IsTrue(cancellable.canCancel);

                Assert.IsTrue(_loadout.TryEquipWeapon(k_CrossbowId));
                Assert.IsTrue(swordProp.activeInHierarchy);
                Assert.IsFalse(crossbowProp.activeInHierarchy);

                AttackInfo crossbow = _loadout.ResolveWeaponAttack();
                Assert.IsTrue(actions.Execute3D(_knight, crossbow, out long shot));
                Assert.AreEqual(shot, AnticipatingInstance());
                Assert.AreNotEqual(strike, shot);
                Assert.IsFalse(_execution.TryGetInstance(strike, out _));
                Assert.IsFalse(_presentation.HasMotion(strike));
                yield return null;
                Assert.IsTrue(_execution.TryGetInstance(shot, out _));
                Assert.IsTrue(crossbowProp.activeInHierarchy);
                Assert.IsFalse(swordProp.activeInHierarchy);
            }
            finally
            {
                Object.Destroy(sword);
            }
        }

        [UnityTest]
        public IEnumerator GroundSpellAnimation_ExplicitCastAnimatesUntilTheGroundHitAndRecovers()
        {
            AttackInfo spell = _loadout.Spells.Single(option => option.ItemId == k_FlameCircleId).Attack;
            MotionInfo motion = spell.GetMotion();
            Quaternion restLeft = _leftArm.localRotation;
            int knightHash = _knight.Actor.Hash;
            float manaBefore = GameManager.Data.GetVitals(knightHash).currentMp;
            Assert.That(manaBefore, Is.GreaterThanOrEqualTo(spell.mpCost));
            Assert.IsNull(_loadout.ResolveSpellAttack());
            Assert.IsTrue(_knight.Motor.IsGrounded);
            CharacterActor3D target = CreateTarget(_knight.Motor.Ground.Point + Vector3.right * 1.3f + Vector3.up * 0.04f);
            for (int step = 0; step < 12; step++) { target.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime); }
            Assert.AreSame(_knight.Motor.Ground.Surface, target.Motor.Ground.Surface);
            int initialHp = Hp(target);

            yield return new WaitForFixedUpdate();
            Physics.SyncTransforms();
            _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
            Assert.AreSame(target.Motor.Ground.Surface, _knight.Motor.Ground.Surface);
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, spell, out long cast));
            Assert.IsFalse(_mock.GetRootGameObjects().Any(root =>
                root.TryGetComponent(out GroundAttackWarning3D warning) && warning.isActiveAndEnabled),
                "The knight's equipped flame circle must not show a danger warning.");
            yield return PresentAt(cast, motion.preMotionDuration - k_ActiveSampleOffset, AnimationPhase.Anticipation);
            Assert.That(Quaternion.Angle(restLeft, _leftArm.localRotation), Is.GreaterThan(20f));
            Quaternion gathered = _leftArm.localRotation;
            Assert.AreEqual(manaBefore - spell.mpCost, GameManager.Data.GetVitals(knightHash).currentMp);
            Assert.AreEqual(initialHp, Hp(target));
            yield return PresentAt(cast, motion.preMotionDuration + k_ActiveSampleOffset, AnimationPhase.Active);
            float releaseToRest = Quaternion.Angle(restLeft, _leftArm.localRotation);
            Assert.That(releaseToRest, Is.GreaterThan(20f));
            Assert.That(Quaternion.Angle(gathered, _leftArm.localRotation), Is.GreaterThan(10f));
            int hpAfterHit = Hp(target);
            Assert.That(hpAfterHit, Is.LessThan(initialHp));
            Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
            yield return PresentAt(cast, motion.preMotionDuration + motion.activeMotionDuration + motion.recoveryDuration * 0.5f,
                AnimationPhase.Recovery);
            Assert.That(Quaternion.Angle(restLeft, _leftArm.localRotation), Is.InRange(5f, releaseToRest - 5f));
            Assert.AreEqual(hpAfterHit, Hp(target));
            yield return Finish(cast, motion);
            Assert.That(Quaternion.Angle(restLeft, _leftArm.localRotation), Is.LessThan(k_PoseTolerance));
        }

        [UnityTest]
        public IEnumerator ItemAnimation_WhenDraughtIsUsedOrInterrupted_AnimatesAndCommitsOnceOnActive()
        {
            PlayerItemUse3D use = _knight.GetComponent<PlayerItemUse3D>();
            ConsumableDefinition draught = use.Items.Single(item => item.ItemId == k_DraughtId);
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            GameObject draughtEffect = GameManager.ResolveCombatPrefab3D(draught.EffectPrefabGuid, null);
            Assert.IsNotNull(draughtEffect);
            NpcInteraction3D supply = FindRoot("Healing draught supplies").GetComponent<NpcInteraction3D>();
            _knight.Body.enabled = false;
            _knight.transform.position = supply.transform.position + Vector3.back * 0.7f + Vector3.up * 0.04f;
            _knight.Body.enabled = true;
            Physics.SyncTransforms();
            Assert.IsTrue(supply.CanInteract(_knight.Actor.Hash));
            supply.Interact(_knight.Actor.Hash);
            Assert.IsTrue(GameManager.ConsumableBelt.TryAssign(0, k_DraughtId));
            Assert.IsTrue(GameManager.ConsumableBelt.TrySelect(0));
            int initialStock = GameManager.Inventory.GetConsumableCount(k_DraughtId);
            Assert.That(initialStock, Is.GreaterThanOrEqualTo(2));

            MotionInfo motion = draught.UseAction.GetMotion();
            Transform prop = _knight.transform.Find("Item-use prop");
            Assert.IsNotNull(prop);
            Vector3 restProp = prop.localPosition;
            Quaternion restRight = _rightArm.localRotation;
            int knightHash = _knight.Actor.Hash;
            int heal = ConsumableDefinition.CalculatePower(draught.BasePower, draught.ScalingStat, draught.StatScale,
                GameManager.Data.GetAttributes(knightHash));
            int injuredHp = GameManager.Data.GetVitals(knightHash).maxHp - heal - 5;
            Assert.That(injuredHp, Is.Positive);
            GameManager.Data.GetResources(knightHash).currentHp = injuredHp;
            GameManager.Data.GetResources(knightHash).currentArmor = 0f;
            CharacterActor3D enemy = CreateTarget(_knight.transform.position + Vector3.right * 1.3f);

            yield return Press(GamepadButton.West);
            long interrupted = AnticipatingInstance();
            yield return PresentAt(interrupted, motion.preMotionDuration * 0.5f, AnimationPhase.Anticipation);
            Assert.That(prop.localPosition.y, Is.GreaterThan(restProp.y + 0.04f));
            AssertDraught(injuredHp, initialStock);
            Assert.IsFalse(HasEffect(draughtEffect));
            DamageResult hit = HitKnight(enemy);
            Assert.AreEqual(enemy.Actor, hit.attackerRef);
            Assert.AreEqual(_knight.Actor, hit.defenderRef);
            Assert.That(hit.totalDamage, Is.Positive);
            Assert.AreEqual(HitReaction.Flinch, hit.hitReaction);
            Assert.AreEqual(ActState.Flinch, GameManager.Data.GetFlags(knightHash).ActState);
            Assert.IsTrue(_knight.IsAlive);
            Assert.IsFalse(_execution.TryGetInstance(interrupted, out _));
            Assert.IsFalse(_presentation.HasMotion(interrupted));
            int hpAfterHit = injuredHp - hit.totalDamage;
            AssertDraught(hpAfterHit, initialStock);

            float timePastEffectAndFlinch = Mathf.Max(HitReactionLogic.k_FlinchDuration, motion.preMotionDuration)
                + k_ActiveSampleOffset;
            _execution.Tick(timePastEffectAndFlinch);
            GameManager.Actions.Present();
            yield return null;
            AssertPresentationEnded(interrupted);
            Assert.That(Quaternion.Angle(restRight, _rightArm.localRotation), Is.LessThan(k_PoseTolerance));
            Assert.That(Vector3.Distance(restProp, prop.localPosition), Is.LessThan(0.01f));
            AssertDraught(hpAfterHit, initialStock);
            Assert.IsFalse(HasEffect(draughtEffect));

            yield return Press(GamepadButton.West);
            long taken = AnticipatingInstance();
            yield return PresentAt(taken, motion.preMotionDuration - k_ActiveSampleOffset, AnimationPhase.Anticipation);
            AssertDraught(hpAfterHit, initialStock);
            Quaternion raised = _rightArm.localRotation;
            yield return PresentAt(taken, motion.preMotionDuration + k_ActiveSampleOffset, AnimationPhase.Active);
            Assert.That(Quaternion.Angle(restRight, _rightArm.localRotation), Is.GreaterThan(30f));
            Quaternion activePose = _rightArm.localRotation;
            Assert.That(Quaternion.Angle(raised, activePose), Is.GreaterThan(10f));
            AssertDraught(hpAfterHit + heal, initialStock - 1);
            Assert.IsTrue(HasEffect(draughtEffect));
            yield return PresentAt(taken, motion.preMotionDuration + motion.activeMotionDuration + motion.recoveryDuration * 0.5f,
                AnimationPhase.Recovery);
            Assert.That(Quaternion.Angle(activePose, _rightArm.localRotation), Is.GreaterThan(5f));
            AssertDraught(hpAfterHit + heal, initialStock - 1);
            yield return Finish(taken, motion);
            Assert.That(Quaternion.Angle(restRight, _rightArm.localRotation), Is.LessThan(k_PoseTolerance));
            Assert.That(Vector3.Distance(restProp, prop.localPosition), Is.LessThan(0.01f));
            AssertDraught(hpAfterHit + heal, initialStock - 1);
        }

        [UnityTest]
        public IEnumerator SwordLight_InterruptDropsBufferedStageAndDoesNotChargeStaminaTwice()
        {
            int owner = _knight.Actor.Hash;
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            yield return Press(GamepadButton.RightShoulder);
            long first = AnticipatingInstance();
            _execution.Tick(0.2f);
            yield return Press(GamepadButton.RightShoulder);
            Assert.IsTrue(_execution.Cancel(first, force: true));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(stamina - 5, GameManager.Data.GetVitals(owner).currentStamina);
            yield return Press(GamepadButton.RightShoulder);
            Assert.IsTrue(_execution.TryGetInstance(AnticipatingInstance(), out ActionExecution restart));
            Assert.AreEqual(5f, restart.definition.staminaCost);
        }

        [UnityTest]
        public IEnumerator SwordLight_ReleasingForwardWithAttackExtendsOnlyThatOpeningStep()
        {
            InputSystem.QueueStateEvent(_pad, new GamepadState { leftStick = Vector2.up });
            for (int frame = 0; frame < 12 && _knight.Motor.Velocity.sqrMagnitude < 16f; frame++)
            {
                yield return null;
                yield return new WaitForFixedUpdate();
            }
            Vector3 facing = _knight.Motor.Facing;
            Assert.Greater(Vector3.Dot(facing, _knight.Motor.Velocity), 4f);
            yield return CheckLightStep(facing, 1.25f, targetDistance: 3.43f);
            yield return CheckLightStep(facing, 1f);
        }

        [UnityTest]
        public IEnumerator SwordLight_ReleasingSprintWithAttackReachesDuringTheExtraStep()
        {
            GamepadState sprint = new GamepadState().WithButton(GamepadButton.South);
            InputSystem.QueueStateEvent(_pad, sprint);
            yield return null;
            yield return new WaitForSecondsRealtime(0.3f);
            sprint.leftStick = Vector2.up;
            InputSystem.QueueStateEvent(_pad, sprint);
            for (int tick = 0; tick < 30 && _pad.leftStick.ReadValue().y < 0.9f; tick++)
            {
                yield return new WaitForFixedUpdate();
            }
            Vector3 facing = _knight.Motor.Facing;
            Assert.Greater(Vector3.Dot(facing, _knight.Motor.Velocity), _knight.Motor.MoveSpeed * 1.4f);
            float speed = Vector3.Dot(facing, _knight.Motor.Velocity);
            yield return CheckLightStep(facing, speed * .30f, targetDistance: 3.65f, sprintSpeed: speed);
        }

        private IEnumerator CheckLightStep(Vector3 facing, float expected, float targetDistance = 0f, float sprintSpeed = 0f)
        {
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.RightShoulder));
            Vector3 start = default;
            for (int i = 0; i < 30 && !_execution.GetPrimary(_knight.Actor.Hash, out _); i++)
            {
                start = _knight.transform.position;
                yield return new WaitForFixedUpdate();
            }
            long first = AnticipatingInstance();
            InputSystem.QueueStateEvent(_pad, new GamepadState());
            CharacterActor3D target = targetDistance > 0f ? CreateTarget(start + facing * targetDistance) : null;
            int hits = 0;
            for (int i = 0; i < 16; i++)
            {
                if (sprintSpeed > 0f && i < 14)
                {
                    Assert.AreEqual(sprintSpeed, Vector3.Dot(facing, _knight.Motor.Velocity), .04f);
                }
                int before = target != null ? Hp(target) : 0;
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
                if (target != null && Hp(target) < before) { hits++; }
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(expected, Vector3.Dot(facing, _knight.transform.position - start), 0.03f);
            if (target != null) { Assert.AreEqual(1, hits); }
            Assert.IsTrue(_execution.Cancel(first, force: true));
            yield return new WaitForFixedUpdate();
        }

        [UnityTest]
        public IEnumerator FallenEnemy_AllowsPassageAndBlocksAgainAfterRevival()
        {
            Vector3 start = _knight.transform.position;
            CharacterActor3D enemy = CreateTarget(start + Vector3.forward * 1.4f, maxHp: 1);
            AttackMotionData motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(_knight.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData damage = CombatDataHelper.BuildDamageData(_knight.ObjectHash, enemy.ObjectHash, motion, context.AttackStats);
            context.ApplyTo(ref damage, enemy.Actor);
            enemy.GetComponent<DamageReceiver>().ReceiveDamage3D(damage, start);
            Assert.IsFalse(enemy.IsAlive);
            Assert.IsTrue(enemy.gameObject.activeSelf);
            Assert.IsFalse(enemy.Body.enabled);
            for (int i = 0; i < 28; i++) { _knight.Body.Move(Vector3.forward * 0.1f); }
            Assert.Greater(_knight.transform.position.z, start.z + 2.5f);
            GameManager.Data.GetResources(enemy.Actor.Hash).currentHp = 1;
            GameManager.Data.GetFlags(enemy.Actor.Hash).ActState = ActState.Neutral;
            GameManager.Instance.enabled = true;
            yield return new WaitForFixedUpdate();
            GameManager.Instance.enabled = false;
            Assert.IsTrue(enemy.Body.enabled);
            for (int i = 0; i < 28; i++) { _knight.Body.Move(Vector3.back * 0.1f); }
            Assert.Greater(_knight.transform.position.z, start.z + 1.8f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SwordHeavy_ChargedStepHitsOnceWhenEnteringReachDuringActiveFrames()
        {
            _knight.transform.rotation = Quaternion.identity;
            Vector3 start = _knight.transform.position;
            CharacterActor3D target = CreateTarget(start + Vector3.forward * 2.7f);
            int hp = Hp(target);
            yield return SetTrigger(true);
            long hold = AnticipatingInstance();
            _execution.Tick(1.28f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.TryGetInstance(hold, out ActionExecution charging));
            Assert.AreEqual(AnimationPhase.Charging, charging.phase);
            Assert.AreEqual(start.z, _knight.transform.position.z, 0.01f);
            _execution.Tick(.02f);
            Assert.IsTrue(_execution.TryGetInstance(hold, out ActionExecution strike));
            Assert.AreEqual(AnimationPhase.Active, strike.phase);
            Assert.AreEqual(2.5f, strike.chargeMultiplier);
            Assert.AreEqual(hp, Hp(target));
            int hits = 0;
            for (int i = 0; i < 14; i++)
            {
                int before = Hp(target);
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
                if (Hp(target) < before) { hits++; }
                yield return new WaitForFixedUpdate();
            }
            Assert.Greater(_knight.transform.position.z - start.z, 0.4f);
            Assert.AreEqual(1, hits);
        }

        [UnityTest]
        public IEnumerator SwordHeavy_FullChargeAfterOnePointThreeSecondsStopsAtAWall()
        {
            _knight.transform.rotation = Quaternion.identity;
            Vector3 start = _knight.transform.position;
            var wall = new GameObject("Wall in front of sword");
            SceneManager.MoveGameObjectToScene(wall, _mock);
            wall.transform.position = start + new Vector3(0f, 1f, 0.85f);
            wall.AddComponent<BoxCollider>().size = new Vector3(4f, 2f, 0.1f);
            Physics.SyncTransforms();
            yield return SetTrigger(true);
            long id = AnticipatingInstance();
            for (int i = 0; i < 65; i++) { _execution.Tick(0.02f); }
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution released));
            Assert.AreEqual(AnimationPhase.Active, released.phase);
            Assert.AreEqual(2.5f, released.chargeMultiplier);
            yield return SetTrigger(false);
            for (int i = 0; i < 12; i++)
            {
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
                yield return new WaitForFixedUpdate();
            }
            float advance = _knight.transform.position.z - start.z;
            Assert.Greater(advance, 0.05f);
            Assert.LessOrEqual(advance, 0.8f - _knight.Body.radius + _knight.Body.skinWidth + 0.02f);
        }

        [UnityTest]
        public IEnumerator SwordHeavy_FlinchDuringChargeDropsReleaseAndResumesFromLightOne()
        {
            int owner = _knight.Actor.Hash;
            _knight.transform.rotation = Quaternion.identity;
            var attacker = CreateTarget(_knight.transform.position + Vector3.forward * 1.35f);
            int hp = Hp(attacker);
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            yield return SetTrigger(true);
            long id = AnticipatingInstance();
            _execution.Tick(1.2f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution charged));
            Assert.AreEqual(AnimationPhase.Charging, charged.phase);
            GameManager.Data.GetResources(owner).currentArmor = 0f;
            Assert.AreEqual(HitReaction.Flinch, HitKnight(attacker).hitReaction);
            Assert.IsFalse(_execution.TryGetInstance(id, out _));
            yield return SetTrigger(false);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(hp, Hp(attacker));
            Assert.AreEqual(stamina - 25f, GameManager.Data.GetVitals(owner).currentStamina);
            yield return Press(GamepadButton.RightShoulder);
            Assert.IsTrue(_execution.TryGetInstance(AnticipatingInstance(), out ActionExecution first));
            Assert.AreEqual(5f, first.definition.staminaCost);
            Assert.AreEqual(stamina - 30f, GameManager.Data.GetVitals(owner).currentStamina);
        }

        [UnityTest]
        public IEnumerator SwordHeavy_ChargeThenTap_StopsAfterTwo() => HeavyPair(true, false);

        [UnityTest]
        public IEnumerator SwordHeavy_TapThenCharge_StopsAfterTwo() => HeavyPair(false, true);

        [UnityTest]
        public IEnumerator SwordHeavy_TwoTaps_StopsAfterTwo() => HeavyPair(false, false);

        [UnityTest]
        public IEnumerator SwordHeavy_TwoCharges_StopsAfterTwo() => HeavyPair(true, true);

        [UnityTest]
        public IEnumerator SwordHeavy_DoubleTapDuringWindupPreservesSecondRelease()
        {
            yield return SetTrigger(true);
            long opener = AnticipatingInstance();
            yield return SetTrigger(false);
            yield return SetTrigger(true);
            yield return SetTrigger(false);
            Assert.AreEqual(opener, AnticipatingInstance());
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            long follow = AnticipatingInstance();
            Assert.AreNotEqual(opener, follow);
            _execution.Tick(.31f);
            Assert.IsTrue(_execution.TryGetInstance(follow, out ActionExecution second));
            Assert.AreEqual(AnimationPhase.Active, second.phase);
            Assert.AreEqual(1f, second.chargeMultiplier);
        }

        private IEnumerator HeavyPair(bool chargeFirst, bool chargeSecond)
        {
            int owner = _knight.Actor.Hash;
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            yield return SetTrigger(true);
            long first = AnticipatingInstance();
            if (chargeFirst) { _execution.Tick(1.5f); }
            yield return SetTrigger(false);
            if (!chargeFirst) { _execution.Tick(.31f); }
            Assert.IsTrue(_execution.TryGetInstance(first, out ActionExecution opener));
            Assert.AreEqual(chargeFirst ? 2.5f : 1f, opener.chargeMultiplier);

            yield return SetTrigger(true);
            if (!chargeSecond) { yield return SetTrigger(false); }
            Assert.IsTrue(_execution.TryGetInstance(first, out _));
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            long second = AnticipatingInstance();
            Assert.AreNotEqual(first, second);
            if (chargeSecond)
            {
                _execution.Tick(1.5f);
                yield return SetTrigger(false);
            }
            else { _execution.Tick(.31f); }
            Assert.IsTrue(_execution.TryGetInstance(second, out ActionExecution follow));
            Assert.AreEqual(AnimationPhase.Active, follow.phase);
            Assert.AreEqual(chargeSecond ? 2.5f : 1f, follow.chargeMultiplier);
            yield return SetTrigger(true);
            yield return SetTrigger(false);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(stamina - 50, GameManager.Data.GetVitals(owner).currentStamina);
        }

        [UnityTest]
        public IEnumerator SwordHeavy_TapAndHoldUseDifferentPowerAndSpendStaminaOnce()
        {
            int owner = _knight.Actor.Hash;
            float initial = GameManager.Data.GetVitals(owner).currentStamina;
            _knight.transform.rotation = Quaternion.identity;
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 1.35f);
            int hp = Hp(target);
            yield return SetTrigger(true);
            long tap = AnticipatingInstance();
            yield return SetTrigger(false);
            _execution.Tick(0.31f);
            Assert.IsTrue(_execution.TryGetInstance(tap, out ActionExecution normal));
            Assert.AreEqual(AnimationPhase.Active, normal.phase);
            Assert.AreEqual(1f, normal.chargeMultiplier);
            int normalDamage = hp - Hp(target);
            Assert.Greater(normalDamage, 0);
            int afterTap = Hp(target);
            Assert.AreEqual(initial - 25, GameManager.Data.GetVitals(owner).currentStamina);
            _execution.Tick(1f);

            yield return SetTrigger(true);
            long hold = AnticipatingInstance();
            _execution.Tick(1.85f);
            Assert.IsTrue(_execution.TryGetInstance(hold, out ActionExecution charged));
            Assert.AreEqual(AnimationPhase.Active, charged.phase);
            Assert.AreEqual(2.5f, charged.chargeMultiplier);
            Assert.Greater(afterTap - Hp(target), normalDamage);
            int afterCharge = Hp(target);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            yield return SetTrigger(false);
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            Assert.AreEqual(afterCharge, Hp(target));
            Assert.AreEqual(initial - 50, GameManager.Data.GetVitals(owner).currentStamina);
        }

        [UnityTest]
        public IEnumerator SwordLight_BufferDuringRecoveryAdvancesTwoStagesThenResets()
        {
            int owner = _knight.Actor.Hash;
            float initial = GameManager.Data.GetVitals(owner).currentStamina;
            yield return Press(GamepadButton.RightShoulder);
            foreach (float cost in new[] { 5f, 7f, 12f })
            {
                Assert.IsTrue(_execution.GetPrimary(owner, out ActionExecution current));
                Assert.AreEqual(cost, current.definition.staminaCost);
                Assert.Greater(current.definition.moveSpeed, 0f);
                _execution.Tick(current.definition.anticipationDuration + current.definition.activeDuration + 0.01f);
                if (cost < 12f) { yield return Press(GamepadButton.RightShoulder); }
                Assert.IsTrue(_execution.TryGetInstance(current.instanceId, out ActionExecution recovery));
                Assert.AreEqual(AnimationPhase.Recovery, recovery.phase);
                _execution.Tick(recovery.definition.recoveryDuration);
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(initial - 24, GameManager.Data.GetVitals(owner).currentStamina);
            Assert.IsFalse(_execution.GetPrimary(owner, out _));
            yield return Press(GamepadButton.RightShoulder);
            Assert.IsTrue(_execution.GetPrimary(owner, out ActionExecution restart));
            Assert.AreEqual(5f, restart.definition.staminaCost);
        }

        [UnityTest]
        public IEnumerator SwordLight_RejectedHeavyDoesNotDiscardBufferedLight()
        {
            int owner = _knight.Actor.Hash;
            yield return Press(GamepadButton.RightShoulder);
            long first = AnticipatingInstance();
            _execution.Tick(0.2f);
            yield return Press(GamepadButton.RightShoulder);
            yield return SetTrigger(true);
            yield return SetTrigger(false);
            Assert.IsTrue(_execution.TryGetInstance(first, out _));
            _execution.Tick(0.5f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.GetPrimary(owner, out ActionExecution second));
            Assert.AreEqual(7f, second.definition.staminaCost);
        }

        [UnityTest]
        public IEnumerator SwordLight_ChangingCoreBetweenStagesDropsReservation()
        {
            GameManager.Inventory.Add(4212, ItemCategory.Core, 1, 1);
            Assert.AreNotEqual(4212, GameManager.CombatLoadout.CoreId);
            yield return Press(GamepadButton.RightShoulder);
            _execution.Tick(0.2f);
            yield return Press(GamepadButton.RightShoulder);
            _execution.Tick(0.5f);
            Assert.IsTrue(GameManager.CombatLoadout.TryEquipCore(4212));
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(_execution.GetPrimary(_knight.Actor.Hash, out _));
            yield return Press(GamepadButton.RightShoulder);
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution restart));
            Assert.AreEqual(5f, restart.definition.staminaCost);
        }

        [UnityTest]
        public IEnumerator SwordLight_TwoHandedHeldGuardResumesAfterBufferedStage()
        {
            Assert.IsTrue(_loadout.TrySwitchGrip(_knight.Actor));
            int owner = _knight.Actor.Hash;
            float stamina = GameManager.Data.GetVitals(owner).currentStamina;
            yield return SetTrigger(false, guard: true);
            for (int i = 0; i < 2; i++)
            {
                InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.LeftShoulder).WithButton(GamepadButton.RightShoulder));
                yield return null;
                yield return new WaitForFixedUpdate();
                yield return SetTrigger(false, guard: true);
                _execution.Tick(i == 0 ? 0.2f : 0.5f);
            }
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(_execution.GetPrimary(owner, out ActionExecution second));
            Assert.AreEqual(7f, second.definition.staminaCost);
            Assert.AreEqual(stamina - 12f, GameManager.Data.GetVitals(owner).currentStamina);
            _execution.Tick(1f);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
        }

        [UnityTest]
        public IEnumerator GuardLight_WithShieldUsesTimedProtectionAndClearsItDuringRecovery()
        {
            GameManager.Inventory.Add(4231, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(4231));
            int owner = _knight.Actor.Hash;
            yield return SetTrigger(false, guard: true);
            Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);
            InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.LeftShoulder).WithButton(GamepadButton.RightShoulder));
            yield return null;
            yield return new WaitForFixedUpdate();
            long id = AnticipatingInstance();
            _execution.Tick(0.15f);
            var protection = _execution.EvaluateEffects(owner);
            Assert.IsTrue(protection.hasGuardPoint);
            Assert.IsTrue(protection.hasGuardAttackEffect);
            Assert.IsTrue(protection.hasSuperArmor);
            Assert.IsFalse(protection.isInvincible);
            CharacterActor3D front = CreateTarget(_knight.transform.position + _knight.transform.forward * 1.4f);
            Assert.AreEqual(GuardResult.Guarded, HitKnight(front).guardResult);
            _execution.Tick(0.2f);
            Assert.IsTrue(_execution.TryGetInstance(id, out ActionExecution recovery));
            Assert.AreEqual(AnimationPhase.Recovery, recovery.phase);
            var ended = _execution.EvaluateEffects(owner);
            Assert.IsFalse(ended.hasGuardPoint || ended.hasGuardAttackEffect || ended.hasSuperArmor);
            Assert.AreEqual(GuardResult.NoGuard, HitKnight(front).guardResult);
        }

        [UnityTest]
        public IEnumerator SwordTechnique_TwoHandsUseWeaponEvenWithAStoredShield() => CheckGripTechniques(false);

        [UnityTest]
        public IEnumerator SwordTechnique_KeyboardAndMouseSwitchFromShieldToWeaponAndBack() => CheckGripTechniques(true);

        [UnityTest]
        public IEnumerator SwordTechnique_IronShieldKeepsGuardWhileUsingSwordOnGamepad() => CheckGripTechniques(false, true);

        [UnityTest]
        public IEnumerator SwordTechnique_IronShieldKeepsGuardWhileUsingSwordOnKeyboardAndMouse() => CheckGripTechniques(true, true);

        private IEnumerator CheckGripTechniques(bool useKeyboard, bool isIronShield = false)
        {
            int shieldId = isIronShield ? k_StanceIronShield : k_StancePracticeShield;
            GameManager.Inventory.Add(shieldId, ItemCategory.Shield, 1, 1);
            Assert.IsTrue(_loadout.TryEquipShield(shieldId));
            PlayerCombatLoadout3D.WeaponOption sword = _loadout.FindWeapon(k_SwordId);
            EquipmentDefinition original = sword.Equipment;
            EquipmentDefinition guardedSword = Object.Instantiate(original);
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo gear = typeof(PlayerCombatLoadout3D.WeaponOption).GetField("equipment", fields);
            EquipmentStatModifiers stats = original.StatModifiers;
            stats.overridesGuard = true;
            stats.guardStats = new GuardStats { guardStrength = 4, slashCut = 0.25f };
            typeof(EquipmentDefinition).GetField("_statModifiers", fields).SetValue(guardedSword, stats);
            gear.SetValue(sword, guardedSword);
            int owner = _knight.Actor.Hash;
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 1.35f, 1000, s_DrillDefense, 500f);
            target.transform.rotation = Quaternion.LookRotation(Vector3.back);
            _knight.transform.rotation = Quaternion.identity;
            Physics.SyncTransforms();
            Keyboard keyboard = null;
            Mouse mouse = null;
            PlayerInput player = _knight.GetComponent<PlayerInput>();
            InputAction gripAction = player.actions["Player/GripSwitch"];
            int gripPresses = 0;
            InputControl gripControl = null;
            gripAction.performed += RecordGrip;
            try
            {
                if (useKeyboard)
                {
                    keyboard = InputSystem.AddDevice<Keyboard>();
                    mouse = InputSystem.AddDevice<Mouse>();
                    player.SwitchCurrentControlScheme("Keyboard&Mouse", keyboard, mouse);
                    yield return null;
                    Assert.AreEqual("Keyboard&Mouse", player.currentControlScheme);
                }
                Assert.AreSame(guardedSword, _loadout.ActiveWeapon);
                AttackMotionData motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Slash, guardDamage = 6 };
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(target.ObjectHash, motion, new ElementalStatus { slash = 20 },
                    GameManager.Data, GameManager.Actors, out AttackContext source));
                DamageData hit = CombatDataHelper.BuildDamageData(target.ObjectHash, owner, motion, source.AttackStats);
                source.ApplyTo(ref hit, _knight.Actor);
                DamageReceiver receiver = _knight.GetComponent<DamageReceiver>();
                for (int i = 0; i < 3; i++)
                {
                    bool twoHanded = i == 1;
                    if (i > 0)
                    {
                        // 実行時計だけを進めても入力フレームは変わらない。前の技の解放と次の押下を分ける。
                        yield return null;
                        Assert.IsFalse(player.actions["Player/Guard"].IsPressed());
                        Assert.IsFalse(player.actions["Player/HeavyAttack"].IsPressed());
                        Assert.IsFalse(_execution.IsResourceOccupied(owner, ActionResources.Hands));
                        Assert.AreSame(player.currentActionMap, gripAction.actionMap);
                        Send(grip: true);
                        Assert.AreEqual(i - 1, gripPresses, "押した時点では短押しと長押しを判定しない");
                        Send();
                        Assert.AreEqual(i, gripPresses, "離した時点で一度だけ判定");
                        Assert.AreSame(useKeyboard ? keyboard.gKey : _pad.buttonNorth, gripControl);
                        yield return new WaitForFixedUpdate();
                        Assert.AreEqual(twoHanded ? GripMode.TwoHanded : GripMode.OneHanded,
                            GameManager.Data.GetEquipmentStatus(owner).gripMode, "持ち替えの受付後に切り替える");
                        Assert.AreEqual(i, gripPresses);
                    }
                    Assert.AreEqual(twoHanded ? GripMode.TwoHanded : GripMode.OneHanded,
                        GameManager.Data.GetEquipmentStatus(owner).gripMode);
                    bool isSwordArt = twoHanded || isIronShield;
                    AttackInfo technique = _loadout.ResolveTechnique(_knight.Actor);
                    Assert.AreSame(isSwordArt ? _loadout.ResolveWeaponActions().technique : _loadout.FindShield(shieldId).Technique, technique);
                    Assert.AreEqual(!twoHanded, _leftArm.Find("Practice shield").gameObject.activeSelf);
                    Assert.AreEqual(twoHanded ? 0 : isIronShield ? 4 : 0, GameManager.Data.GetEquipmentStatus(owner).totalWeight);
                    CharacterVitals before = GameManager.Data.GetVitals(owner);
                    int hp = Hp(target);
                    Send(guard: true);
                    yield return new WaitForFixedUpdate();
                    Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding, $"持ち替え {i} 回後");
                    Assert.IsFalse(_loadout.TrySwitchGrip(_knight.Actor));
                    _execution.Tick(0.25f);
                    GameManager.Actions.Tick();
                    DamageResult blocked = receiver.ReceiveDamage3D(hit, target.Body.bounds.center);
                    Assert.AreEqual(GuardResult.Guarded, blocked.guardResult);
                    Assert.AreEqual(twoHanded ? 2 : isIronShield ? 4 : 6, blocked.guardDamage);
                    Assert.AreEqual(twoHanded ? 12 : isIronShield ? 6 : 16, blocked.totalDamage);
                    Assert.AreEqual(before.currentHp - blocked.totalDamage, Hp(_knight));
                    Assert.AreEqual(before.currentStamina - blocked.guardDamage, GameManager.Data.GetVitals(owner).currentStamina);
                    Send(guard: true, skill: true);
                    yield return new WaitForFixedUpdate();
                    Assert.IsTrue(_execution.TryGetInstance(AnticipatingInstance(), out ActionExecution art));
                    Assert.AreEqual(isSwordArt ? 5 : 0, art.definition.mpCost);
                    Assert.AreEqual(isSwordArt ? 12 : 5, art.definition.staminaCost);
                    Assert.IsFalse(_loadout.TrySwitchGrip(_knight.Actor));
                    Send();
                    _execution.Tick(art.definition.anticipationDuration + 0.01f);
                    int damage = hp - Hp(target);
                    Assert.AreEqual(isSwordArt ? 20 : 2, damage);
                    CharacterVitals after = GameManager.Data.GetVitals(owner);
                    Assert.AreEqual(before.currentMp - art.definition.mpCost, after.currentMp);
                    Assert.AreEqual(before.currentStamina - blocked.guardDamage - art.definition.staminaCost, after.currentStamina);
                    Debug.Log($"[ExpeditionGuard] {player.currentControlScheme} shield={shieldId} grip={_loadout.CurrentGrip} " +
                        $"guard={GameManager.Data.GetCombatValues(owner).guardStats.guardStrength} art={technique.attackName} dealt={damage} " +
                        $"HP={before.currentHp}->{after.currentHp} MP={before.currentMp}->{after.currentMp} ST={before.currentStamina}->{after.currentStamina}");
                    _execution.Tick(1f);
                    Assert.IsFalse(_execution.TryGetInstance(art.instanceId, out _));
                }
            }
            finally
            {
                gear.SetValue(sword, original);
                Object.Destroy(guardedSword);
                gripAction.performed -= RecordGrip;
                if (keyboard != null && keyboard.added) { InputSystem.RemoveDevice(keyboard); }
                if (mouse != null && mouse.added) { InputSystem.RemoveDevice(mouse); }
            }

            void RecordGrip(InputAction.CallbackContext context)
            {
                gripPresses++;
                gripControl = context.control;
            }

            void Send(bool grip = false, bool guard = false, bool skill = false)
            {
                if (useKeyboard)
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right, guard));
                    InputSystem.QueueStateEvent(keyboard, grip ? new KeyboardState(Key.G)
                        : skill ? new KeyboardState(Key.LeftCtrl) : new KeyboardState());
                }
                else
                {
                    var state = new GamepadState().WithButton(GamepadButton.LeftShoulder, guard).WithButton(GamepadButton.North, grip);
                    state.leftTrigger = skill ? 1f : 0f;
                    InputSystem.QueueStateEvent(_pad, state);
                }
                InputSystem.Update();
            }
        }

        private IEnumerator SetTrigger(bool pressed, bool guard = false)
        {
            GamepadState state = guard ? new GamepadState().WithButton(GamepadButton.LeftShoulder) : new GamepadState();
            state.rightTrigger = pressed ? 1f : 0f;
            InputSystem.QueueStateEvent(_pad, state);
            yield return null;
            yield return new WaitForFixedUpdate();
        }

        [UnityTest]
        public IEnumerator PracticeShieldBash_WhenGuarding_HitsTheAuthoredNearbyEnemy()
        {
            const int shieldId = 4231;
            PlayerCombatLoadout3D.ShieldOption shield = _loadout.Shields.Single(option => option.ItemId == shieldId);
            AttackInfo bash = shield.Technique;
            Assert.IsNotNull(bash, "Only the trial shield needs the authored bash.");
            Assert.AreEqual(AttackEquipmentSource.Shield, bash.equipmentSource);
            Assert.That(typeof(AttackInfo).GetField("useEquipmentDamageSource")?.GetValue(bash), Is.EqualTo(true));
            Assert.AreEqual(AttackShape3D.Melee, bash.attack3D.shape);
            Assert.IsFalse(bash.projectileInfo.hasProjectile);
            Assert.That(bash.statusEffects, Is.Empty);
            Assert.AreEqual(5, bash.baseDamage.strike);
            Assert.AreEqual(5, bash.baseDamage.Total);
            Assert.AreEqual(0.75f, bash.damageMultiplier);

            NpcInteraction3D chest = FindRoot("[PLACEHOLDER] Expedition supply chest").GetComponent<NpcInteraction3D>();
            ExpeditionSavePoint3D.PlaceKnight(_knight, chest.transform.position + Vector3.back * 0.7f + Vector3.up * 0.04f,
                Quaternion.identity);
            Assert.IsTrue(chest.TryInteract(_knight));
            Assert.IsTrue(_loadout.TryEquipShield(shieldId));
            Assert.IsTrue(shield.Visual.activeInHierarchy);
            Assert.AreSame(_leftArm, shield.Visual.transform.parent);

            CharacterActor3D target = FindRoot("[PLACEHOLDER] Reflection drill caster").GetComponent<CharacterActor3D>();
            ExpeditionSavePoint3D.PlaceKnight(target, _knight.transform.position + Vector3.forward * 1.25f,
                Quaternion.LookRotation(Vector3.back));
            Assert.AreEqual(0, GameManager.Data.GetCombatStats(target.Actor.Hash).defense.strike);
            int beforeHp = Hp(target);
            int owner = _knight.Actor.Hash;
            float beforeStamina = GameManager.Data.GetVitals(owner).currentStamina;
            Quaternion idleLeft = _leftArm.localRotation;

            var hits = new List<DamageResult>();
            void Observe(DamageResult result, int attacker, int defender)
            {
                if (result.attackerRef == _knight.Actor && result.defenderRef == target.Actor) { hits.Add(result); }
            }
            GameManager.Events.OnDamageDealtEvent += Observe;
            try
            {
                InputSystem.QueueStateEvent(_pad, new GamepadState().WithButton(GamepadButton.LeftShoulder));
                for (int frame = 0; frame < 6 && !GameManager.Data.GetDefenseState(owner).isGuarding; frame++)
                {
                    yield return null;
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsTrue(GameManager.Data.GetDefenseState(owner).isGuarding);

                var chord = new GamepadState().WithButton(GamepadButton.LeftShoulder);
                chord.leftTrigger = 1f;
                InputSystem.QueueStateEvent(_pad, chord);
                for (int frame = 0; frame < 6 && !IsAnticipating(); frame++)
                {
                    yield return null;
                    yield return new WaitForFixedUpdate();
                }
                long action = AnticipatingInstance();
                MotionInfo motion = bash.GetMotion();
                yield return PresentAt(action, motion.preMotionDuration - k_ActiveSampleOffset, AnimationPhase.Anticipation);
                Assert.AreEqual(beforeHp, Hp(target));
                Assert.That(Quaternion.Angle(idleLeft, _leftArm.localRotation), Is.GreaterThan(k_PoseTolerance));
                Quaternion guard = _leftArm.localRotation;
                yield return PresentAt(action, motion.preMotionDuration + k_ActiveSampleOffset, AnimationPhase.Active);
                Assert.That(Quaternion.Angle(guard, _leftArm.localRotation), Is.GreaterThan(15f),
                    "命中時に構えから盾を突き出す");
                Assert.That(hits, Has.Count.EqualTo(1));
                Assert.AreEqual(action, hits[0].actionInstanceId);
                Assert.AreEqual(3, hits[0].totalDamage);
                Assert.AreEqual(beforeHp - 3, Hp(target));
                Assert.That(GameManager.Data.GetVitals(owner).currentStamina, Is.EqualTo(beforeStamina - bash.staminaCost));
                Assert.AreEqual(0, GameManager.Projectiles3D.ActiveCount);
                Assert.AreEqual(k_SwordId, _loadout.CurrentWeaponId);
                Assert.IsTrue(shield.Visual.activeInHierarchy);
                yield return PresentAt(action, motion.preMotionDuration + motion.activeMotionDuration
                    + k_ActiveSampleOffset, AnimationPhase.Recovery);
                Assert.That(Quaternion.Angle(guard, _leftArm.localRotation), Is.LessThan(k_PoseTolerance));
                Assert.That(hits, Has.Count.EqualTo(1));
            }
            finally
            {
                InputSystem.QueueStateEvent(_pad, new GamepadState());
                GameManager.Events.OnDamageDealtEvent -= Observe;
            }

            bool IsAnticipating() => _execution.GetPrimary(owner, out ActionExecution primary)
                && primary.phase == AnimationPhase.Anticipation
                && (primary.definition.gameplay & ActionGameplayFlags.Attack) != 0;
        }

        [UnityTest]
        public IEnumerator AuthoredAllyAttacks_AnimateTheSisterAndDeployedEngineerThroughEveryPhase()
        {
            yield return GameManager.Instance.PreloadCombatAssetsAsync().ToCoroutine();
            Assert.IsFalse(_mock.GetRootGameObjects().Any(root => root.name == "[PLACEHOLDER] Drill engineer template"));
            CompanionController3D companion = _mock.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<CompanionController3D>(true)).Single();
            CharacterActor3D sister = companion.GetComponent<CharacterActor3D>();
            ExpeditionSummonDeployment3D deployment = sister.GetComponent<ExpeditionSummonDeployment3D>();
            const string species = "goblin-engineer";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete("test.mine-survey.report",
                new[] { new ExpeditionAidUnlocks.Completion("test.mine-survey.report", species) }));
            Assert.IsTrue(GameManager.GetSubManager<ExpeditionSquadManager>().Squad.TryConfirm(
                new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());
            var units = new List<ExpeditionSummonDeployment3D.DeployedSummon>();
            deployment.CopyActiveSummons(units);
            var engineer = (CharacterActor3D)GameManager.Data.GetManaged(units.Single().Actor.Hash);
            Assert.AreEqual(_mock, engineer.gameObject.scene);
            AttackInfo bolt = companion.AvailableAttacks.Single(attack => attack.attack3D.shape == AttackShape3D.Projectile);
            AttackInfo sword = companion.AvailableAttacks.Single(attack => attack.attack3D.shape != AttackShape3D.Projectile);
            AttackInfo engineerBolt = engineer.GetComponent<EncounterCombatant3D>().Attack;
            Assert.AreSame(sister.GetComponent<EncounterCombatant3D>().Attack, bolt);
            Assert.AreEqual(6, bolt.mpCost);
            Assert.AreEqual(AttackShape3D.Projectile, engineerBolt.attack3D.shape);
            Assert.AreEqual(0, engineerBolt.mpCost);
            yield return CheckAttack(sister, sword);
            yield return CheckAttack(sister, bolt);
            yield return CheckAttack(engineer, engineerBolt);

            IEnumerator CheckAttack(CharacterActor3D actor, AttackInfo attack)
            {
                GameManager.Actions.StopActor(actor.Actor.Hash);
                Transform body = actor.AnimationController.transform.Find("Body");
                Assert.IsNotNull(body.GetComponent<MeshRenderer>());
                Quaternion idle = body.localRotation;
                Assert.IsTrue(GameManager.Actions.Execute3D(actor, attack, out long instance));
                MotionInfo motion = attack.GetMotion();
                yield return PresentAt(instance, motion.preMotionDuration * 0.8f, AnimationPhase.Anticipation, actor.AnimationController);
                Quaternion windup = body.localRotation;
                Assert.That(Quaternion.Angle(idle, windup), Is.GreaterThan(5f));
                yield return PresentAt(instance, motion.preMotionDuration + motion.activeMotionDuration * 0.9f,
                    AnimationPhase.Active, actor.AnimationController);
                Quaternion release = body.localRotation;
                Assert.That(Quaternion.Angle(windup, release), Is.GreaterThan(10f));
                yield return PresentAt(instance, motion.preMotionDuration + motion.activeMotionDuration + motion.recoveryDuration * 0.7f,
                    AnimationPhase.Recovery, actor.AnimationController);
                Assert.That(Quaternion.Angle(idle, body.localRotation), Is.LessThan(Quaternion.Angle(idle, release) - 2f));
                _execution.Tick(motion.recoveryDuration);
                GameManager.Actions.Present();
                yield return null;
                Assert.IsFalse(actor.AnimationController.HasMotion(instance));
                Assert.That(Quaternion.Angle(idle, body.localRotation), Is.LessThan(k_PoseTolerance));
            }
        }

        [UnityTest]
        public IEnumerator Cooperation_WestPassageWallBlocksWardButClearGroundAllowsIt()
            => CheckWard("West passage wall", 0f);

        [UnityTest]
        public IEnumerator Cooperation_LockedDoorBlocksWardButOpenDoorAllowsItAcrossStep()
            => CheckWard("Locked door", 0.35f);

        private IEnumerator CheckWard(string obstacle, float step)
        {
            CompanionController3D companion = _mock.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<CompanionController3D>(true)).Single();
            CharacterActor3D sister = companion.GetComponent<CharacterActor3D>();
            BoxCollider wall = _mock.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<BoxCollider>()).Single(item => item.name == obstacle);
            Bounds bounds = wall.bounds;
            Vector3 direction = bounds.size.x < bounds.size.z ? Vector3.right : Vector3.forward;
            Vector3 feet = bounds.center - Vector3.up * bounds.extents.y;
            ExpeditionSavePoint3D.PlaceKnight(sister, feet - direction, Quaternion.identity);
            ExpeditionSavePoint3D.PlaceKnight(_knight, feet + direction + Vector3.up * step, Quaternion.identity);
            Physics.SyncTransforms();
            Assert.IsTrue(wall.Raycast(new Ray(sister.Body.bounds.center,
                _knight.Body.bounds.center - sister.Body.bounds.center), out _, 2.1f));
            Assert.IsFalse(companion.TryCooperate(_knight));
            _execution.Tick(1f);
            Assert.AreEqual(1f, GameManager.Data.GetStatusEffects(_knight.Actor.Hash).DefenseMultiplier);
            wall.enabled = false;
            Physics.SyncTransforms();
            Assert.IsTrue(companion.TryCooperate(_knight));
            _execution.Tick(1f);
            Assert.Greater(GameManager.Data.GetStatusEffects(_knight.Actor.Hash).DefenseMultiplier, 1f);
            yield break;
        }

        [UnityTest]
        public IEnumerator Cooperation_FreeAndPaidCastsAnimateOnlyTheSisterAndCancelCleanly()
        {
            CompanionController3D companion = _mock.GetRootGameObjects().SelectMany(root =>
                root.GetComponentsInChildren<CompanionController3D>(true)).Single();
            CharacterActor3D sister = companion.GetComponent<CharacterActor3D>();
            ExpeditionSavePoint3D.PlaceKnight(_knight, sister.transform.position + Vector3.back, Quaternion.identity);
            Transform body = sister.AnimationController.transform.Find("Body");
            Quaternion rest = body.localRotation;
            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(companion.TryCooperate(_knight));
                Assert.IsTrue(_execution.GetPrimary(sister.Actor.Hash, out ActionExecution cast));
                Assert.That(cast.definition.mpCost, i == 0 ? Is.EqualTo(0f) : Is.GreaterThan(0f));
                _execution.Tick(cast.definition.duration * 0.7f);
                GameManager.Actions.Present();
                yield return null;
                Assert.IsTrue(sister.AnimationController.HasMotion(cast.instanceId));
                Assert.IsFalse(_presentation.HasMotion(cast.instanceId));
                Assert.That(Quaternion.Angle(rest, body.localRotation), Is.GreaterThan(8f));
                if (i == 0) { _execution.Tick(cast.definition.duration); }
                else { _execution.Cancel(cast.instanceId, force: true); }
                GameManager.Actions.Present();
                yield return null;
                Assert.IsFalse(sister.AnimationController.HasMotion(cast.instanceId));
                Assert.That(Quaternion.Angle(rest, body.localRotation), Is.LessThan(k_PoseTolerance));
            }
        }

        [UnityTest]
        public IEnumerator KnightReactions_ChangeTheVisibleBodyUntilInterruptedOrRecovered()
        {
            int hash = _knight.Actor.Hash;
            Transform body = _knight.transform.Find("Knight pose");
            Quaternion rest = body.localRotation;
            Quaternion previous = rest;
            long priorInstance = 0;
            foreach (HitReaction reaction in new[] { HitReaction.Flinch, HitReaction.GuardBreak, HitReaction.Knockback })
            {
                GameManager.Actions.React(hash, reaction);
                Assert.IsTrue(_execution.GetPrimary(hash, out ActionExecution current));
                _execution.Tick(0.02f);
                GameManager.Actions.Present();
                yield return null;
                Assert.IsTrue(_presentation.HasMotion(current.instanceId));
                Assert.IsFalse(_presentation.HasMotion(priorInstance));
                Assert.That(Quaternion.Angle(body.localRotation, previous), Is.GreaterThan(3f), reaction.ToString());
                previous = body.localRotation;
                priorInstance = current.instanceId;
            }
            for (int i = 0; i < 30 && GameManager.Data.GetFlags(hash).ActState != ActState.WakeUp; i++)
            {
                yield return new WaitForFixedUpdate();
                _execution.Tick(Time.fixedDeltaTime);
                GameManager.Actions.Tick();
            }
            Assert.IsTrue(_execution.GetPrimary(hash, out ActionExecution wake));
            Assert.AreEqual(ActState.WakeUp, wake.definition.actState);
            _execution.Tick(wake.definition.duration * 0.5f);
            GameManager.Actions.Present();
            yield return null;
            Assert.IsTrue(_presentation.HasMotion(wake.instanceId));
            Assert.IsFalse(_presentation.HasMotion(priorInstance));
            Assert.That(Quaternion.Angle(rest, body.localRotation), Is.InRange(15f, 55f));
            _execution.Tick(wake.definition.duration);
            GameManager.Actions.Present();
            yield return null;
            Assert.IsFalse(_presentation.HasMotion(wake.instanceId));
            Assert.That(Quaternion.Angle(rest, body.localRotation), Is.LessThan(k_PoseTolerance));
        }

        private IEnumerator Press(GamepadButton button)
        {
            string name = button switch
            {
                GamepadButton.RightShoulder => "Attack",
                GamepadButton.RightTrigger => "HeavyAttack",
                GamepadButton.West => "ItemUse",
                _ => throw new System.ArgumentOutOfRangeException(nameof(button)),
            };
            InputAction action = _knight.GetComponent<PlayerInput>().currentActionMap.FindAction(name, throwIfNotFound: true);
            var control = _pad[button];
            int performed = 0;
            void Observe(InputAction.CallbackContext context)
            {
                if (context.control == control) { performed++; }
            }

            action.performed += Observe;
            try
            {
                InputSystem.QueueStateEvent(_pad, button == GamepadButton.RightTrigger
                    ? new GamepadState { rightTrigger = 1f } : new GamepadState().WithButton(button));
                for (int frame = 0; frame < 6 && performed == 0; frame++)
                {
                    yield return null;
                    yield return new WaitForFixedUpdate();
                }
                Assert.AreEqual(1, performed, $"The paired gamepad must perform the authored {name} action.");
                yield return new WaitForFixedUpdate();
            }
            finally
            {
                action.performed -= Observe;
                InputSystem.QueueStateEvent(_pad, new GamepadState());
            }
            for (int frame = 0; frame < 6 && control.isPressed; frame++)
            {
                yield return null;
                yield return new WaitForFixedUpdate();
            }
            Assert.IsFalse(control.isPressed);
        }

        private long AnticipatingInstance()
        {
            Assert.IsTrue(_execution.GetPrimary(_knight.Actor.Hash, out ActionExecution action));
            Assert.AreEqual(_knight.Actor, action.ownerRef);
            Assert.AreEqual(AnimationPhase.Anticipation, action.phase);
            return action.instanceId;
        }

        private IEnumerator PresentAt(long instance, float elapsed, AnimationPhase phase,
            CharacterAnimationController presenter = null)
        {
            Assert.IsTrue(_execution.TryGetInstance(instance, out ActionExecution before));
            Assert.That(elapsed, Is.GreaterThan(before.elapsed));
            _execution.Tick(elapsed - before.elapsed);
            Assert.IsTrue(_execution.TryGetInstance(instance, out ActionExecution current));
            Assert.AreEqual(phase, current.phase);
            GameManager.Actions.Present();
            yield return null;
            Assert.IsTrue((presenter != null ? presenter : _presentation).HasMotion(instance));
        }

        private IEnumerator Finish(long instance, MotionInfo motion)
        {
            _execution.Tick(motion.preMotionDuration + motion.activeMotionDuration + motion.recoveryDuration);
            GameManager.Actions.Present();
            yield return null;
            AssertPresentationEnded(instance);
        }

        private void AssertPresentationEnded(long instance)
        {
            Assert.IsFalse(_execution.TryGetInstance(instance, out _));
            Assert.IsFalse(_presentation.HasMotion(instance));
            Assert.IsFalse(_presentation.HasActiveGraph);
        }

        private void AssertDraught(int expectedHp, int expectedStock)
        {
            Assert.AreEqual(expectedHp, Hp(_knight));
            Assert.AreEqual(expectedStock, GameManager.Inventory.GetConsumableCount(k_DraughtId));
        }

        private bool HasEffect(GameObject prefab) => _mock.GetRootGameObjects()
            .Any(root => root.name == prefab.name + "(Clone)");

        private DamageResult HitKnight(CharacterActor3D enemy)
        {
            AttackMotionData motion = new AttackMotionData { motionValue = 1f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(enemy.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData damage = CombatDataHelper.BuildDamageData(enemy.ObjectHash, _knight.ObjectHash, motion, context.AttackStats);
            context.ApplyTo(ref damage, _knight.Actor);
            return _knight.GetComponent<DamageReceiver>().ReceiveDamage3D(damage, enemy.transform.position);
        }

        private CharacterActor3D CreateTarget(Vector3 position, int maxHp = 100,
            ElementalStatus defense = default, float armor = 0f)
        {
            _targetInfo = TestSceneHelper.CreateTestCharacterInfo(CharacterBelong.Enemy, CharacterFeature.Minion, maxHp);
            _targetInfo.baseDefense = defense;
            _targetInfo.maxArmor = armor;
            GameObject root = new GameObject("Animation test target");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, _mock);
            root.layer = LayerMask.NameToLayer("Enemy");
            root.transform.position = position;
            CharacterController body = root.AddComponent<CharacterController>();
            body.center = Vector3.up * 0.8f;
            body.height = 1.6f;
            body.radius = 0.3f;
            CharacterActor3D actor = root.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(_targetInfo);
            root.SetActive(true);
            Physics.SyncTransforms();
            Assert.IsTrue(actor.IsAlive);
            return actor;
        }

        private static int Hp(CharacterActor3D actor) => GameManager.Data.GetVitals(actor.Actor.Hash).currentHp;

        private static IEnumerable<GameObject> VendorSaveRoots()
        {
            System.Type saveSystem = CurrentAssemblies.GetLoadedAssemblies()
                .Select(assembly => assembly.GetType("PixelCrushers.SaveSystem")).FirstOrDefault(type => type != null);
            if (saveSystem == null) { yield break; }
            foreach (Object save in Resources.FindObjectsOfTypeAll(saveSystem))
            {
                if (save is Component component && component.gameObject.scene.name == "DontDestroyOnLoad")
                {
                    yield return component.transform.root.gameObject;
                }
            }
        }

        private GameObject FindRoot(string name) => _mock.GetRootGameObjects().Single(root => root.name == name);
    }
}
#endif
