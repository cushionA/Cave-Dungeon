using UnityEngine.SceneManagement;
using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Game.Tests.PlayMode
{
    public class StatusDefensePipelinePlayTests
    {
        private readonly List<GameObject> _actors = new List<GameObject>();
        private readonly List<ScriptableObject> _assets = new List<ScriptableObject>();

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            TestSceneHelper.CreateGameManager();
            GameManager.Instance.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            for (int i = _actors.Count - 1; i >= 0; i--)
            {
                if (_actors[i] != null) { Object.Destroy(_actors[i]); }
            }
            _actors.Clear();
            yield return null;
            for (int i = _assets.Count - 1; i >= 0; i--)
            {
                if (_assets[i] != null) { Object.Destroy(_assets[i]); }
            }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        private CharacterActor3D Actor(CharacterBelong belong, StatusEffectDefenseProfile defense = default)
        {
            Game.Core.CharacterInfo info = TestSceneHelper.CreateTestCharacterInfo(belong, maxHp: 1000);
            info.baseAttack = new ElementalStatus { slash = 20 };
            info.statusDefense = defense;
            _assets.Add(info);
            CharacterActor3D actor = TestSceneHelper.CreateActor3D(info, new Vector3(_actors.Count * 10f, 5f, 0f));
            _actors.Add(actor.gameObject);
            return actor;
        }

        private static StatusEffectApplicationData Poison()
        {
            return new StatusEffectApplicationData
            {
                mode = StatusEffectApplicationMode.Accumulate,
                guardRule = StatusEffectGuardRule.Ignore,
                info = new StatusEffectInfo
                { effect = StatusEffectId.Poison, accumulateValue = 100f, duration = 5f },
            };
        }

        [UnityTest]
        public IEnumerator StatusDefense_DamageReceiver_UsesCharacterDefenseForTechniqueAndEquipmentEffects()
        {
            CharacterActor3D source = Actor(CharacterBelong.Ally);
            CharacterActor3D target = Actor(CharacterBelong.Enemy, new StatusEffectDefenseProfile
            {
                commonReduction = 0.5f,
                poison = new StatusEffectDefense { threshold = 75f },
                burn = new StatusEffectDefense { immune = true },
            });
            yield return null;
            Assert.IsTrue(GameManager.Actors.TryGet(source.ObjectHash, out ActorRef sourceRef));
            Assert.IsTrue(GameManager.Actors.TryGet(target.ObjectHash, out ActorRef targetRef));
            StatusEffectApplicationData[] technique =
            {
                Poison(),
                new StatusEffectApplicationData
                {
                    mode = StatusEffectApplicationMode.Immediate,
                    guardRule = StatusEffectGuardRule.Ignore,
                    info = new StatusEffectInfo { effect = StatusEffectId.Burn, duration = 5f },
                },
            };
            StatusEffectApplicationData[] equipment = { Poison() };
            AttackContext context = AttackContext.Capture(sourceRef,
                GameManager.Data.GetCombatStats(source.ObjectHash).attack, 1f, CharacterBelong.Ally,
                equipment, technique);
            DamageData attack = new DamageData { motionValue = 1f };
            context.ApplyTo(ref attack, targetRef);

            DamageResult result = target.Damageable.ReceiveDamage3D(attack, source.Motor.FeetPosition);

            Assert.Greater(result.totalDamage, 0);
            Assert.IsTrue(GameManager.StatusEffects.Store.TryGetEffect(target.ObjectHash,
                StatusEffectId.Poison, out ActiveEffect poison));
            Assert.AreEqual(sourceRef, poison.sourceRef);
            Assert.AreEqual(targetRef, poison.targetRef);
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(target.ObjectHash, StatusEffectId.Burn));
        }

        [UnityTest]
        public IEnumerator StatusDefense_ProjectileEffects_ReevaluateCurrentDefenseForEachApplication()
        {
            CharacterActor3D source = Actor(CharacterBelong.Ally);
            CharacterActor3D target = Actor(CharacterBelong.Enemy, new StatusEffectDefenseProfile
            { commonReduction = 0.5f, poison = new StatusEffectDefense { threshold = 75f } });
            yield return null;
            Assert.IsTrue(GameManager.Actors.TryGet(source.ObjectHash, out ActorRef sourceRef));
            Assert.IsTrue(GameManager.Actors.TryGet(target.ObjectHash, out ActorRef targetRef));
            StatusEffectApplicationData[] applications = { Poison() };
            DamageData attack = new DamageData { motionValue = 1f, isProjectile = true };
            AttackContext context = AttackContext.Capture(sourceRef,
                GameManager.Data.GetCombatStats(source.ObjectHash).attack, 1f, CharacterBelong.Ally,
                null, applications);
            context.ApplyTo(ref attack, targetRef);
            PhysicsScene world = source.gameObject.scene.GetPhysicsScene();

            Assert.That(target.Damageable.ReceiveProjectileDamage3D(attack, source.Motor.FeetPosition, world).totalDamage, Is.Positive);

            Assert.AreEqual(50f, GameManager.StatusEffects.Store.GetAccumulation(target.ObjectHash, StatusEffectId.Poison));
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(target.ObjectHash, StatusEffectId.Poison));
            CombatStats targetCombat = GameManager.Data.GetCombatStats(target.ObjectHash);
            targetCombat.statusDefense = new StatusEffectDefenseProfile
            { poison = new StatusEffectDefense { immune = true } };
            GameManager.Data.SetCombatStats(target.ObjectHash, targetCombat);
            Assert.That(target.Damageable.ReceiveProjectileDamage3D(attack, source.Motor.FeetPosition, world).totalDamage, Is.Positive);

            Assert.AreEqual(50f, GameManager.StatusEffects.Store.GetAccumulation(target.ObjectHash, StatusEffectId.Poison));
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(target.ObjectHash, StatusEffectId.Poison));
        }
    }
}
