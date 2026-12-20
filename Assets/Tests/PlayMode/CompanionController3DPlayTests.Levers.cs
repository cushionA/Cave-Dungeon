using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Is = NUnit.Framework.Is;

namespace Game.Tests.PlayMode
{
    /// <summary>シスターの戦術の行動「レバーを引く」（#327）。</summary>
    public sealed partial class CompanionController3DPlayTests
    {
        [UnityTest]
        public IEnumerator AppliedTactic_PullLever_WalksToOperationPointAndDetonatesBesideEnemy()
            => CheckLeverTactic(knightInBlast: false);

        [UnityTest]
        public IEnumerator AppliedTactic_PullLever_WithKnightInBlast_FallsBackToGuard()
            => CheckLeverTactic(knightInBlast: true);

        [Test]
        public void HasLeverTacticSetup_OnlyWhenLeversAreAssigned()
        {
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            Assert.IsFalse(companion.HasLeverTacticSetup);
            SetExplosiveField(companion, "levers", new[] { CreateLever(Vector3.right * 2f, Vector3.right * 2f) });
            Assert.IsTrue(companion.HasLeverTacticSetup);
            Assert.IsTrue(CompanionController3D.SupportsAIAction(new ActionSlot
            {
                execType = ActionExecType.Instant, paramId = (int)InstantAction.PullLever,
            }));
        }

        [UnityTest]
        public IEnumerator AppliedTactic_PullLever_JumpsToUpperPlatform()
            => CheckLeverTactic(knightInBlast: false, upper: true);

        private IEnumerator CheckLeverTactic(bool knightInBlast, bool upper = false)
        {
            CharacterActor3D knight = Actor("Knight", knightInBlast ? new Vector3(0.4f, 0f, 4.5f) : Vector3.left * 2f,
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D enemy = Actor("Observed enemy", new Vector3(1.4f, 0f, 5.5f), CharacterBelong.Enemy,
                CharacterFeature.Minion);
            GameObject barrel = new GameObject("Barrel beside enemy");
            barrel.transform.position = new Vector3(1.8f, 0.95f, 4.5f);
            BoxCollider hit = barrel.AddComponent<BoxCollider>();
            hit.size = new Vector3(0.45f, 1.1f, 0.5f);
            ExplosiveProp3D prop = barrel.AddComponent<ExplosiveProp3D>();
            SetExplosiveField(prop, "hitCollider", hit);
            SetExplosiveField(prop, "blastRadius", 1.8f);
            SetExplosiveField(prop, "blastDamage", 60);
            Vector3 point = upper ? new Vector3(4.5f, .625f, 0f) : Vector3.right * 3f;
            Lever3D lever = CreateLever(point + Vector3.right * .2f, point, prop);

            CompanionController3D companion = sister.gameObject.AddComponent<CompanionController3D>();
            companion.ConfigureForTest(knight);
            SetExplosiveField(companion, "levers", new[] { lever });
            BoxCollider platform = null;
            if (upper)
            {
                var floor = _room.GetRootGameObjects().Single(obj => obj.name == "Floor").GetComponent<BoxCollider>();
                floor.size = new Vector3(18f, 1f, 32f);
                floor.transform.position = new Vector3(-7.5f, -.5f, 0f);
                platform = new GameObject("Lever platform").AddComponent<BoxCollider>();
                platform.transform.position = new Vector3(5f, .375f, 0f);
                platform.size = new Vector3(4f, .5f, 4f);
                var start = new GameObject("Takeoff").transform;
                var end = new GameObject("Landing").transform;
                start.position = Vector3.right;
                end.position = new Vector3(3.5f, .625f, 0f);
                SetExplosiveField(companion, "leverWaypoints", new[] { start, end });
                SetExplosiveField(companion, "leverJumpLinks", new[] { new EncounterJumpLink3D(start, end, platform, maxAscent: .75f) });
                SetExplosiveField(sister.Motor, "moveSpeed", 6f);
            }
            Physics.SyncTransforms();
            Assert.IsTrue(CompanionTactics3D.CanSee(sister, enemy, 15f, LayerMask.GetMask("Default")),
                "レバーを選ぶ前に敵を視認できる");
            companion.SetAIConfig(LeverTactic());

            int enemyHp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            int knightHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            int owner = sister.Actor.Hash;
            float deadline = Time.fixedTime + 4f;
            while (Time.fixedTime < deadline && !lever.HasBeenPulled && !GameManager.Data.GetDefenseState(owner).isGuarding)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(lever.HasBeenPulled, Is.EqualTo(!knightInBlast));
            Assert.That(prop.HasDetonated, Is.EqualTo(!knightInBlast));
            if (upper) { Assert.AreSame(platform, sister.Motor.Ground.Surface); }
            Assert.That(GameManager.Data.GetDefenseState(owner).isGuarding, Is.EqualTo(knightInBlast), "引けないときは次の行動へ進む");
            Assert.AreEqual(knightHp, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp);
            if (knightInBlast)
            {
                Assert.AreEqual(enemyHp, GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp);
                yield break;
            }
            Assert.IsTrue(LeverUseLogic.IsWithinReach(sister.Motor.FeetPosition, lever.OperationPosition, lever.OperationReach),
                "操作地点まで歩いてから引く");
            Assert.That(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, Is.LessThan(enemyHp));
        }

        internal static CompanionAIConfig LeverTactic() => new CompanionAIConfig
        {
            modes = new[] { new AIMode
            {
                targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                targetSelects = new[] { new AITargetSelect
                {
                    sortKey = TargetSortKey.Distance,
                    filter = new TargetFilter { belong = CharacterBelong.Enemy },
                } },
                actions = new[]
                {
                    new ActionSlot { execType = ActionExecType.Instant, paramId = (int)InstantAction.PullLever },
                    new ActionSlot { execType = ActionExecType.Sustained, paramId = (int)SustainedAction.Guard, paramValue = 1f },
                },
                actionRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                defaultActionIndex = 1,
            } },
        };

        internal static Lever3D CreateLever(Vector3 position, Vector3 operationPoint, params ExplosiveProp3D[] explosives)
        {
            GameObject body = new GameObject("Lever");
            body.SetActive(false);
            body.transform.position = position;
            Lever3D lever = body.AddComponent<Lever3D>();
            SetExplosiveField(body.GetComponent<NpcInteraction3D>(), "interactionType", InteractionType.Switch);
            Transform point = new GameObject("Lever operation point").transform;
            point.SetParent(body.transform);
            point.position = operationPoint;
            SetExplosiveField(lever, "operationPoint", point);
            SetExplosiveField(lever, "linkedExplosives", explosives);
            body.SetActive(true);
            return lever;
        }
    }
}
