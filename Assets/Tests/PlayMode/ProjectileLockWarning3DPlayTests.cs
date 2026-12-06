using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class ProjectileLockWarning3DPlayTests
    {
        private readonly List<ScriptableObject> _assets = new List<ScriptableObject>();
        private readonly List<ProjectileLockWarning> _warnings = new List<ProjectileLockWarning>();
        private Scene _room;
        private Scene _otherRoom;
        private Camera _camera;
        private CharacterActor3D _knight;
        private CharacterActor3D _caster;
        private CharacterActor3D _otherCaster;
        private UIDocument _document;
        private float _time;

        private ProjectileWarningOverlay Overlay =>
            _document.rootVisualElement.Q<ProjectileWarningOverlay>("projectile-lock-warnings");

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;

            GameObject world = new GameObject("3D warning world");
            world.SetActive(false);
            world.AddComponent<ProjectileManager3D>();
            world.AddComponent<GameManager>();
            world.SetActive(true);
            GameManager.Instance.enabled = false;
            _room = SceneManager.CreateScene(nameof(ProjectileLockWarning3DPlayTests),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            _time = 0f;

            _camera = CreateObject("Knight camera").AddComponent<Camera>();
            _camera.transform.position = new Vector3(0f, 1f, -10f);
            _knight = CreateActor("Knight", Vector3.zero, CharacterBelong.Ally, asPlayer: true);
            _caster = CreateEnemy("Northern caster", new Vector3(0f, 0f, 7f));
            _otherCaster = CreateEnemy("Eastern caster", new Vector3(3f, 0f, 7f));

            GameObject hud = CreateObject("3D HUD");
            hud.SetActive(false);
            _document = hud.AddComponent<UIDocument>();
            _document.panelSettings = CreateAsset<PanelSettings>();
            ProjectileLockWarningHud3D presenter = hud.AddComponent<ProjectileLockWarningHud3D>();
            typeof(ProjectileLockWarningHud3D).GetField("character", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(presenter, _knight);
            hud.SetActive(true);
            yield return null;

            Assert.That(Overlay, Is.Not.Null);
            Assert.That(Overlay.panel, Is.Not.Null);
            Assert.That(CharacterRegistry.PlayerHash, Is.Zero);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            if (_otherRoom.isLoaded) { yield return SceneManager.UnloadSceneAsync(_otherRoom); }
            foreach (ScriptableObject asset in _assets) { Object.Destroy(asset); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator ProjectileIndex3D_CountsReleasedHostileShotsWithinExactRadiusAndPhysicsWorld()
        {
            _otherRoom = SceneManager.CreateScene("3D projectile index other world", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            CharacterActor3D otherWorld = CreateEnemy("Other world caster", Vector3.forward * 5f);
            SceneManager.MoveGameObjectToScene(otherWorld.gameObject, _otherRoom);
            CharacterActor3D friendly = CreateActor("Friendly caster", Vector3.left * 5f, CharacterBelong.Ally);
            Physics.SyncTransforms();
            Vector3 center = _knight.Body.bounds.center;

            SpawnAt(_caster, center + Vector3.right * 2f, Vector3.right);
            SpawnAt(_caster, center + Vector3.up * 3.5f, Vector3.right);
            SpawnAt(otherWorld, center + Vector3.forward * 0.5f, Vector3.forward);
            SpawnAt(friendly, center + Vector3.forward * 1f, Vector3.forward);
            SpawnAt(_otherCaster, center + Vector3.forward * 1f, Vector3.forward, delay: 0.2f);

            ProjectileManager3D manager = GameManager.Projectiles3D;
            Assert.That(manager.CountNearbyHostileProjectiles(_knight, 1.99f), Is.Zero);
            Assert.That(manager.CountNearbyHostileProjectiles(_knight, 2f), Is.EqualTo(1));
            Assert.That(manager.CountNearbyHostileProjectiles(_knight, 4f), Is.EqualTo(2));
            Step(0.1f);
            Assert.That(manager.CountNearbyHostileProjectiles(_knight, 2f), Is.Zero);
            Step(0.15f);
            Assert.That(manager.CountNearbyHostileProjectiles(_knight, 2f), Is.EqualTo(1));

            manager.ClearAll();
            Assert.That(manager.CountNearbyHostileProjectiles(_knight, 8f), Is.Zero);
            Assert.That(manager.ActiveCount, Is.Zero);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Warning3D_WhenTargetLeavesTheProjectileWorld_ClearsAndStaysClearAfterUnload()
        {
            ActorRef target = _knight.Actor;
            SpawnAt(_caster, _knight.Body.bounds.center + Vector3.forward * 3f, Vector3.back, target);
            Assert.That(GetWarningLease(target), Is.Positive);

            _otherRoom = SceneManager.CreateScene("Lock target destination", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            SceneManager.MoveGameObjectToScene(_knight.gameObject, _otherRoom);
            Step(0.02f);

            ProjectileManager3D manager = GameManager.Projectiles3D;
            manager.CollectLockWarnings(target, _warnings);
            Assert.That(_warnings, Is.Empty);
            Assert.That(manager.ActiveCount, Is.EqualTo(1));

            yield return SceneManager.UnloadSceneAsync(_otherRoom);

            Assert.That(GameManager.Spatial.TryGetSlot(target, out _), Is.False);
            manager.CollectLockWarnings(target, _warnings);
            Assert.That(_warnings, Is.Empty);
        }

        [UnityTest]
        public IEnumerator WarningHud3D_WhenMarkedHostileShotEntersRange_ShowsOnlyItsApproachingLease()
        {
            Vector3 center = _knight.Body.bounds.center;
            SpawnAt(_caster, center + Vector3.forward * 9f, Vector3.back, _knight.Actor);

            ProjectileManager3D manager = GameManager.Projectiles3D;
            manager.CollectLockWarnings(_knight.Actor, _warnings);
            Assert.That(_warnings, Is.Empty);
            manager.CollectLockWarnings(_knight.Actor, _warnings, 9.1f);
            Assert.That(_warnings, Has.Count.EqualTo(1));
            ulong lease = _warnings[0].LeaseId;
            yield return null;
            Assert.That(Overlay.Directions, Is.Empty);

            Step(0.15f);
            yield return null;
            Assert.That(Overlay.Directions, Has.Count.EqualTo(1));
            Assert.That(GetWarningLease(_knight.Actor), Is.EqualTo(lease));

            manager.ClearAll();
            yield return null;
            Assert.That(Overlay.Directions, Is.Empty);
        }

        [UnityTest]
        public IEnumerator WarningHud3D_OnlyExplicitKnightShot_DrawsOneArcUsingAssignedCamera()
        {
            CharacterActor3D sister = CreateActor("Sister", new Vector3(2f, 0f, 0f), CharacterBelong.Ally);
            CharacterActor3D ally = CreateActor("Other ally", new Vector3(-2f, 0f, 0f), CharacterBelong.Ally);
            ActorRef[] selected = { sister.Actor, _knight.Actor, ally.Actor };
            Assert.That(GameManager.Actions.Execute3D(_caster, Projectile(multilock: true), selected, out _), Is.True);
            Assert.That(GameManager.Actions.Execute3D(_otherCaster, Projectile(), out _), Is.True);
            Step(0.1f);
            yield return null;

            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(4));
            Assert.That(Overlay.Directions.Count, Is.EqualTo(1));
            Assert.That(Overlay.Directions[0].y, Is.LessThan(-0.95f));
            ulong knightLease = GetWarningLease(_knight.Actor);
            Assert.That(GetWarningLease(sister.Actor), Is.Not.EqualTo(knightLease));
            Assert.That(GetWarningLease(ally.Actor), Is.Not.EqualTo(knightLease));

            _camera.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            yield return null;
            Assert.That(Overlay.Directions.Count, Is.EqualTo(1));
            Assert.That(Overlay.Directions[0].x, Is.LessThan(-0.95f));

            Assert.That(GameManager.Projectiles3D.ReleaseExplicitLock(knightLease), Is.True);
            yield return null;
            Assert.That(Overlay.Directions, Is.Empty);
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(4));
            Assert.That(GetWarningLease(sister.Actor), Is.Not.EqualTo(knightLease));
        }

        [UnityTest]
        public IEnumerator WarningHud3D_GroundProjectileAimedAtSister_ShowsBridgeWarningWithoutKnightArc()
        {
            BoxCollider lower = CreateFloor("Lower floor", 0f, 8f);
            BoxCollider bridge = CreateFloor("Upper bridge", 2f, 2f);
            _caster.transform.position += Vector3.up * 2.1f;
            CharacterActor3D sister = CreateActor("Sister above the knight", Vector3.up * 2.1f, CharacterBelong.Ally);
            Physics.SyncTransforms();
            PhysicsScene physics = _room.GetPhysicsScene();
            for (int i = 0; i < 30; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, 0.02f);
                _caster.Motor.Simulate(Vector3.zero, false, 0.02f);
                sister.Motor.Simulate(Vector3.zero, false, 0.02f);
                physics.Simulate(0.02f);
            }
            Assert.That(_knight.Motor.Ground.Surface, Is.SameAs(lower));
            Assert.That(_caster.Motor.Ground.Surface, Is.SameAs(bridge));
            Assert.That(sister.Motor.Ground.Surface, Is.SameAs(bridge));
            int knightHp = GameManager.Data.GetVitals(_knight.Actor.Hash).currentHp;
            int sisterHp = GameManager.Data.GetVitals(sister.Actor.Hash).currentHp;

            AttackInfo bomb = Projectile();
            bomb.projectileInfo.groundImpactRange = 8f;
            bomb.projectileInfo.aoeRadius = 1.8f;
            bomb.attack3D.obstructionLayers = LayerMask.GetMask("Ground");
            Assert.That(GameManager.Actions.Execute3D(_caster, bomb, sister.Actor, out _), Is.True);
            yield return null;

            GroundAttackWarning3D floorWarning = FindFloorWarning();
            Assert.That(floorWarning, Is.Not.Null);
            Assert.That(floorWarning.transform.position.y, Is.EqualTo(2f).Within(0.04f));
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(Overlay.Directions, Is.Empty);

            Step(0.07f);
            yield return null;
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            Assert.That(FindFloorWarning(), Is.SameAs(floorWarning));
            GameManager.Projectiles3D.CollectLockWarnings(sister.Actor, _warnings);
            Assert.That(_warnings, Has.Count.EqualTo(1), "The projectile carries the Sister's mark while passing near the knight.");
            Assert.That(Overlay.Directions, Is.Empty);

            Step(0.8f);
            yield return null;
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(FindFloorWarning(), Is.Null);
            Assert.That(Overlay.Directions, Is.Empty);
            Assert.That(GameManager.Data.GetVitals(_knight.Actor.Hash).currentHp, Is.EqualTo(knightHp));
            Assert.That(GameManager.Data.GetVitals(sister.Actor.Hash).currentHp, Is.LessThan(sisterHp));
        }

        [UnityTest]
        public IEnumerator WarningHud3D_WhenReleasedAttackIsInterrupted_ClearsOnlyItsFlyingLocks()
        {
            GameActionRuntime runtime = GameManager.Actions;
            ProjectileManager3D projectiles = GameManager.Projectiles3D;
            ActorRef[] targets = { _knight.Actor };
            AttackInfo attack = Projectile(multilock: true);
            attack.projectileInfo.trajectory = BulletMoveType.Homing;
            attack.projectileInfo.homingStrength = 20f;

            Assert.That(runtime.Execute3D(_caster, attack, targets, out long interrupted), Is.True);
            Step(0.1f);
            yield return null;
            Assert.That(Overlay.Directions, Has.Count.EqualTo(1));
            ulong released = GetWarningLease(_knight.Actor);

            Assert.That(runtime.Execute3D(_otherCaster, attack, targets, out long uninterrupted), Is.True);
            Step(0.1f);
            yield return null;
            Assert.That(Overlay.Directions, Has.Count.EqualTo(2));
            Assert.That(projectiles.ActiveCount, Is.EqualTo(2));

            Assert.That(runtime.Execution.Cancel(interrupted, force: true), Is.True);
            yield return null;
            Assert.That(Overlay.Directions, Has.Count.EqualTo(1));
            Assert.That(projectiles.ActiveCount, Is.EqualTo(2));
            ulong remaining = GetWarningLease(_knight.Actor);
            Assert.That(remaining, Is.Not.EqualTo(released));

            Step(0.2f);
            yield return null;
            Assert.That(runtime.Execution.TryGetInstance(uninterrupted, out _), Is.False);
            Assert.That(GetWarningLease(_knight.Actor), Is.EqualTo(remaining));

            List<long> hits = new List<long>();
            void RecordHit(DamageResult result, int _, int target)
            {
                if (target == _knight.Actor.Hash && result.totalDamage > 0) { hits.Add(result.actionInstanceId); }
            }
            _knight.transform.position += Vector3.right * 2f;
            GameManager.Events.OnDamageDealtEvent += RecordHit;
            try
            {
                for (int i = 0; i < 80 && hits.Count < 2; i++) { Step(0.02f); }
            }
            finally { GameManager.Events.OnDamageDealtEvent -= RecordHit; }
            Assert.That(hits, Is.EquivalentTo(new[] { interrupted, uninterrupted }));
        }

        [UnityTest]
        public IEnumerator WarningHud3D_AnExplicitStraightShotPassesTheKnight_HidesItsArcBeforeItExpires()
        {
            Assert.That(GameManager.Actions.Execute3D(_caster, Projectile(multilock: true),
                new[] { _knight.Actor }, out _), Is.True);
            Step(0.1f);
            yield return null;
            Assert.That(Overlay.Directions.Count, Is.EqualTo(1));

            _knight.transform.position += Vector3.right * 2f;
            Step(0.7f);
            yield return null;
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            Assert.That(Overlay.Directions, Is.Empty);

            Step(3f);
            yield return null;
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.Zero);
            Assert.That(Overlay.Directions, Is.Empty);
        }

        [UnityTest]
        public IEnumerator WarningHud3D_KnightReregisters_OnlyTheNewLeaseCanWarnForTheNewGeneration()
        {
            ActorRef before = _knight.Actor;
            Assert.That(GameManager.Actions.Execute3D(_caster, Projectile(multilock: true), new[] { before }, out _), Is.True);
            Step(0.1f);
            yield return null;
            ulong priorLease = GetWarningLease(before);
            Assert.That(Overlay.Directions.Count, Is.EqualTo(1));

            _knight.enabled = false;
            _knight.enabled = true;
            ActorRef after = _knight.Actor;
            Assert.That(after.Hash, Is.EqualTo(before.Hash));
            Assert.That(after.Generation, Is.Not.EqualTo(before.Generation));
            yield return null;
            Assert.That(GameManager.Projectiles3D.ActiveCount, Is.EqualTo(1));
            Assert.That(Overlay.Directions, Is.Empty);

            Assert.That(GameManager.Actions.Execute3D(_otherCaster, Projectile(multilock: true, lifetime: 0.5f),
                new[] { after }, out _), Is.True);
            Step(0.1f);
            yield return null;
            Assert.That(Overlay.Directions.Count, Is.EqualTo(1));
            Assert.That(GetWarningLease(after), Is.Not.EqualTo(priorLease));

            Step(0.6f);
            yield return null;
            Assert.That(Overlay.Directions, Is.Empty);
        }

        private void Step(float deltaTime)
        {
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(0.02f);
            _time += deltaTime;
            GameManager.Instance.SimulationTick(deltaTime, _time);
        }

        private static void SpawnAt(CharacterActor3D owner, Vector3 position, Vector3 direction,
            ActorRef target = default, float delay = 0f)
        {
            AttackContext context = AttackContext.Capture(owner.Actor, default, 1f,
                GameManager.Data.GetFlags(owner.Actor.Hash).Belong, null, targetRelations: AttackTargetRelation.All);
            AttackProfile3D shape = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile,
                projectileRadius = 0.12f,
                targetLayers = LayerMask.GetMask("Player", "Enemy"),
            };
            MagicDefinition magic = new MagicDefinition
            {
                magicType = MagicType.Attack,
                bulletProfile = new BulletProfile { moveType = BulletMoveType.Straight, speed = 10f, lifeTime = 3f, spawnDelay = delay },
            };
            Assert.IsTrue(GameManager.Projectiles3D.Spawn(owner.gameObject.scene, position, direction, shape, magic, default, context, target));
        }

        private ulong GetWarningLease(ActorRef target)
        {
            GameManager.Projectiles3D.CollectLockWarnings(target, _warnings);
            Assert.That(_warnings.Count, Is.EqualTo(1));
            return _warnings[0].LeaseId;
        }

        private CharacterActor3D CreateEnemy(string name, Vector3 position)
        {
            CharacterActor3D character = CreateActor(name, position, CharacterBelong.Enemy);
            character.transform.rotation = Quaternion.LookRotation(-position, Vector3.up);
            return character;
        }

        private CharacterActor3D CreateActor(string name, Vector3 position, CharacterBelong side, bool asPlayer = false)
        {
            GameObject actor = CreateObject(name);
            actor.SetActive(false);
            actor.transform.position = position;
            actor.layer = LayerMask.NameToLayer(side == CharacterBelong.Ally ? "Player" : "Enemy");
            CharacterController body = actor.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.center = Vector3.up * 0.9f;
            body.radius = 0.3f;
            actor.AddComponent<CharacterMotor3D>();
            actor.AddComponent<DamageReceiver>();
            CharacterActor3D character = actor.AddComponent<CharacterActor3D>();
            CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(side,
                asPlayer ? CharacterFeature.Player : CharacterFeature.Minion);
            _assets.Add(info);
            character.SetCharacterInfoForTest(info);
            if (asPlayer)
            {
                actor.AddComponent<PlayerInput>().camera = _camera;
                actor.AddComponent<PlayerCharacterInput3D>().enabled = false;
            }
            actor.SetActive(true);
            Assert.That(character.Actor.IsValid, Is.True);
            return character;
        }

        private GameObject CreateObject(string name)
        {
            GameObject obj = new GameObject(name);
            SceneManager.MoveGameObjectToScene(obj, _room);
            return obj;
        }

        private BoxCollider CreateFloor(string name, float height, float width)
        {
            GameObject floor = CreateObject(name);
            floor.transform.position = new Vector3(0f, height - 0.25f, 3f);
            floor.layer = LayerMask.NameToLayer("Ground");
            BoxCollider collider = floor.AddComponent<BoxCollider>();
            collider.size = new Vector3(width, 0.5f, 18f);
            return collider;
        }

        private GroundAttackWarning3D FindFloorWarning()
        {
            foreach (GameObject root in _room.GetRootGameObjects())
            {
                GroundAttackWarning3D warning = root.GetComponent<GroundAttackWarning3D>();
                if (warning != null && warning.isActiveAndEnabled) { return warning; }
            }
            return null;
        }

        private AttackInfo Projectile(bool multilock = false, float lifetime = 3f)
        {
            MotionDefinition motion = CreateAsset<MotionDefinition>();
            motion.info = new MotionInfo { preMotionDuration = 0.05f, activeMotionDuration = 0.1f, recoveryDuration = 0.1f };
            AttackInfo attack = CreateAsset<AttackInfo>();
            attack.category = AttackCategory.Magic;
            attack.motion = motion;
            attack.multiLockRange = multilock ? 15f : 0f;
            attack.attackElement = Element.Slash;
            attack.damageMultiplier = 1f;
            attack.attack3D = new AttackProfile3D
            {
                shape = AttackShape3D.Projectile,
                localCenter = Vector3.up * 0.9f,
                projectileRadius = 0.12f,
                targetLayers = LayerMask.GetMask("Player"),
            };
            attack.projectileInfo = new ProjectileInfo
            {
                hasProjectile = true,
                trajectory = BulletMoveType.Straight,
                speed = 10f,
                lifetime = lifetime,
                projectileCount = 1,
            };
            return attack;
        }

        private T CreateAsset<T>() where T : ScriptableObject
        {
            T asset = ScriptableObject.CreateInstance<T>();
            _assets.Add(asset);
            return asset;
        }
    }
}
