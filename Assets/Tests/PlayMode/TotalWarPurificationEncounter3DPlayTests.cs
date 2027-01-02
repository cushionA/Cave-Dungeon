using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Tests.PlayMode
{
    public sealed class TotalWarPurificationEncounter3DPlayTests
    {
        private readonly List<ScriptableObject> _assets = new List<ScriptableObject>();
        private Scene _room;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _room = SceneManager.CreateScene(nameof(TotalWarPurificationEncounter3DPlayTests),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));

            GameObject world = new GameObject("TotalWarTestWorld");
            world.AddComponent<GameManager>();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_room.isLoaded) { yield return SceneManager.UnloadSceneAsync(_room); }
            for (int i = 0; i < _assets.Count; i++) { Object.Destroy(_assets[i]); }
            _assets.Clear();
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator SourceDestruction_CompletesEncounterImmediatelyAndRoutsRemainingEnemies()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, new Vector3(0f, 0f, -6f));
            CharacterActor3D sister = CreateActor("Sister", CharacterBelong.Ally, CharacterFeature.Companion, new Vector3(0f, 0f, 0f));
            CharacterActor3D source = CreateActor("MiasmaSource", CharacterBelong.Enemy, CharacterFeature.Minion, new Vector3(0f, 0f, 10f));
            GameObject enemiesRoot = At("RemainingEnemies", Vector3.zero);

            CharacterActor3D[] regulars =
            {
                CreateActor("Enemy1", CharacterBelong.Enemy, CharacterFeature.Minion, new Vector3(-6f, 0f, 4f), enemiesRoot.transform),
                CreateActor("Enemy2", CharacterBelong.Enemy, CharacterFeature.Minion, new Vector3(6f, 0f, 4f), enemiesRoot.transform),
                CreateActor("Enemy3", CharacterBelong.Enemy, CharacterFeature.Minion, new Vector3(-5f, 0f, 8f), enemiesRoot.transform),
                CreateActor("Enemy4", CharacterBelong.Enemy, CharacterFeature.Minion, new Vector3(5f, 0f, 8f), enemiesRoot.transform)
            };

            TotalWarPurificationEncounter3D encounter = CreateEncounter(
                knight,
                TotalWarPurificationConfig.Default,
                source: source,
                purifier: sister,
                anchor: At("PurificationAnchor", Vector3.zero).transform,
                extraEnemiesRoot: enemiesRoot.transform,
                retryFormationRoot: enemiesRoot.transform);
            yield return null;

            Assert.IsTrue(encounter.TryStartEncounter());
            Assert.That(encounter.CurrentPhase, Is.EqualTo(TotalWarPhase.Formation));

            // 奥の発生源を撃破すると、残党4体が生き残っていても即座に勝利＋残党全霧散（掃討時間0秒）
            Assert.IsTrue(Strike(knight, source).isKill);
            yield return new WaitForFixedUpdate();

            Assert.That(encounter.IsRunning, Is.False);
            Assert.That(encounter.Result.state, Is.EqualTo(ChallengeState.Completed));
            Assert.That(encounter.AchievedVictory, Is.EqualTo(TotalWarVictoryKind.SourceDestroyed));
            Assert.That(encounter.CurrentPhase, Is.EqualTo(TotalWarPhase.Routed));
            Assert.That(encounter.LastRoutedEnemyCount, Is.EqualTo(4));
            for (int i = 0; i < regulars.Length; i++)
            {
                Assert.IsFalse(regulars[i].gameObject.activeSelf, "統率崩壊で残党は即時霧散する");
            }
            Assert.IsTrue(knight.IsAlive);
            Assert.IsTrue(sister.IsAlive);
        }

        [UnityTest]
        public IEnumerator PurificationProgress_PausesWhenContestedAndRoutsEnemiesOnCompletion()
        {
            CharacterActor3D knight = CreateActor("Knight", CharacterBelong.Ally, CharacterFeature.Player, new Vector3(0f, 0f, -4f));
            CharacterActor3D sister = CreateActor("Sister", CharacterBelong.Ally, CharacterFeature.Companion, new Vector3(0f, 0f, 0f));
            Transform anchor = At("PurificationAnchor", Vector3.zero).transform;
            GameObject enemiesRoot = At("FormationEnemies", Vector3.zero);
            CharacterActor3D intruder = CreateActor("Intruder", CharacterBelong.Enemy, CharacterFeature.Minion, new Vector3(1f, 0f, 0f), enemiesRoot.transform);
            CharacterActor3D distant = CreateActor("DistantEnemy", CharacterBelong.Enemy, CharacterFeature.Minion, new Vector3(12f, 0f, 12f), enemiesRoot.transform);

            TotalWarPurificationConfig cfg = new TotalWarPurificationConfig
            {
                victoryKind = TotalWarVictoryKind.PurificationCompleted,
                requiredPurificationSeconds = 0.08f,
                pressurePhaseElapsedSeconds = 0.04f,
                pressurePhasePurificationRatio = 0.4f,
                breakthroughPurificationRatio = 0.7f,
                pausePurificationWhenContested = true
            };

            TotalWarPurificationEncounter3D encounter = CreateEncounter(
                knight,
                cfg,
                purifier: sister,
                anchor: anchor,
                extraEnemiesRoot: enemiesRoot.transform,
                retryFormationRoot: enemiesRoot.transform);
            yield return null;

            Assert.IsTrue(encounter.TryStartEncounter());
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(encounter.IsPurificationZoneContested, "浄化圏内に敵がいる間は妨害扱い");
            Assert.That(encounter.PurificationProgress, Is.Zero);

            // 侵入した敵を排除すると浄化が進み、完了と同時に遠方の残党も自動霧散する
            Assert.IsTrue(Strike(knight, intruder).isKill);
            float deadline = Time.realtimeSinceStartup + 2f;
            while (encounter.IsRunning && Time.realtimeSinceStartup < deadline)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(encounter.Result.state, Is.EqualTo(ChallengeState.Completed));
            Assert.That(encounter.AchievedVictory, Is.EqualTo(TotalWarVictoryKind.PurificationCompleted));
            Assert.That(encounter.LastRoutedEnemyCount, Is.EqualTo(1));
            Assert.IsFalse(distant.gameObject.activeSelf, "遠方の残党も掃討不要で即霧散する");
        }

        private TotalWarPurificationEncounter3D CreateEncounter(
            CharacterActor3D knight,
            TotalWarPurificationConfig cfg,
            CharacterActor3D source = null,
            CharacterActor3D commander = null,
            CharacterActor3D elite = null,
            CharacterActor3D purifier = null,
            Transform anchor = null,
            EncounterCombat3D combat = null,
            Transform extraEnemiesRoot = null,
            Transform retryFormationRoot = null)
        {
            ChallengeDefinition definition = ScriptableObject.CreateInstance<ChallengeDefinition>();
            _assets.Add(definition);
            GameObject host = At("TotalWarEncounter", Vector3.zero);
            TotalWarPurificationEncounter3D encounter = host.AddComponent<TotalWarPurificationEncounter3D>();
            encounter.ConfigureForTest(
                knight,
                definition,
                cfg,
                source,
                commander,
                elite,
                purifier,
                anchor,
                combat,
                extraEnemiesRoot,
                retryFormationRoot);
            return encounter;
        }

        private CharacterActor3D CreateActor(
            string name,
            CharacterBelong belong,
            CharacterFeature feature,
            Vector3 position,
            Transform parent = null)
        {
            GameObject body = At(name, position);
            if (parent != null) { body.transform.SetParent(parent, worldPositionStays: true); }
            body.SetActive(false);
            CharacterController collider = body.AddComponent<CharacterController>();
            collider.center = Vector3.up * 0.8f;
            collider.height = 1.6f;
            collider.radius = 0.3f;
            CharacterInfo character = TestSceneHelper.CreateTestCharacterInfo(belong, feature);
            _assets.Add(character);
            CharacterActor3D actor = body.AddComponent<CharacterActor3D>();
            actor.SetCharacterInfoForTest(character);
            body.SetActive(true);
            return actor;
        }

        private GameObject At(string name, Vector3 position)
        {
            GameObject instance = new GameObject(name);
            SceneManager.MoveGameObjectToScene(instance, _room);
            instance.transform.position = position;
            return instance;
        }

        private static DamageResult Strike(CharacterActor3D source, CharacterActor3D target, float motionValue = 100f)
        {
            AttackMotionData motion = new AttackMotionData { motionValue = motionValue, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(source.ObjectHash, motion,
                GameManager.Data, GameManager.Actors, out AttackContext context));
            DamageData damage = CombatDataHelper.BuildDamageData(
                source.ObjectHash, target.ObjectHash, motion, context.AttackStats);
            context.ApplyTo(ref damage, target.Actor);
            return target.GetComponent<DamageReceiver>().ReceiveDamage3D(damage, source.transform.position);
        }
    }
}
