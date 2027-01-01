#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        private const int k_HazardDamage = 10;

        [UnityTest]
        public IEnumerator Hazard3D_WhenOnlyTheBridgeIsPoisoned_ChecksTheSupportColliderAndTargetRole()
        {
            BoxCollider bridge = CreateAttackFloor("Poison bridge", 4f);
            BoxCollider lower = CreateAttackFloor("Dry passage", 0f);
            CharacterActor3D knight = CreateActor(_room, "Knight", new Vector3(0f, 4.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D sister = CreateActor(_room, "Sister", new Vector3(1.5f, 4.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Companion);
            CharacterActor3D summon = CreateActor(_room, "Summon", new Vector3(-1.5f, 4.1f, 0f),
                CharacterBelong.Ally, CharacterFeature.Summon);
            CharacterActor3D downstairs = CreateActor(_room, "Below", new Vector3(0f, .1f, 0f));
            CharacterActor3D jumping = CreateActor(_room, "Jumping", new Vector3(0f, 4.1f, 2f));
            CharacterActor3D invincible = CreateActor(_room, "Invincible", new Vector3(0f, 4.1f, -2f));
            yield return null;
            Settle(knight, sister, summon, downstairs, jumping, invincible);
            Assert.AreSame(bridge, knight.Motor.Ground.Surface);
            Assert.AreSame(bridge, summon.Motor.Ground.Surface);
            Assert.AreSame(bridge, sister.Motor.Ground.Surface);
            Assert.AreSame(bridge, invincible.Motor.Ground.Surface);
            Assert.AreSame(lower, downstairs.Motor.Ground.Surface);
            jumping.Motor.Simulate(Vector3.zero, true, k_PhysicsStep);
            Assert.IsFalse(jumping.Motor.Ground.IsGrounded);
            GameManager.Actions.SetActionEffects(invincible.Actor.Hash, new[]
            {
                new ActionEffect { type = ActionEffectType.Invincible, duration = 5f }
            });
            RemoveHazardDefense(knight, summon);
            MakeHazard(MechanismTargets.Knight | MechanismTargets.Summon | MechanismTargets.Enemy, bridge);
            yield return new WaitForFixedUpdate();
            AssertHazardHits(knight, 1);
            AssertHazardHits(summon, 1);
            AssertHealthy(sister, downstairs, jumping, invincible);
            Assert.AreEqual(2, _hits.Count);
        }

        [UnityTest]
        public IEnumerator Hazard3D_WhenLeavingAndReturning_TheHitIntervalRunsSeparatelyForEachOccupant()
        {
            CharacterActor3D first = CreateActor(_room, "Staying", Vector3.left);
            CharacterActor3D second = CreateActor(_room, "Passing", Vector3.right * 4f);
            CharacterActor3D above = CreateActor(_room, "Above", Vector3.up * 4f);
            CharacterActor3D foreign = CreateActor(_otherRoom, "Other physics scene", Vector3.left);
            first.gameObject.AddComponent<BoxCollider>().isTrigger = true;
            yield return null;
            RemoveHazardDefense(first, second);
            MakeHazard(MechanismTargets.Enemy, intervalTicks: 10);
            yield return new WaitForFixedUpdate();
            AssertHazardHits(first, 1);
            AssertHealthy(second, above, foreign);
            for (int tick = 1; tick <= 16; tick++)
            {
                if (tick == 4 || tick == 6)
                {
                    ExpeditionSavePoint3D.PlaceKnight(second, Vector3.right, Quaternion.identity);
                }
                if (tick == 5)
                {
                    ExpeditionSavePoint3D.PlaceKnight(second, Vector3.right * 4f, Quaternion.identity);
                }
                yield return new WaitForFixedUpdate();
                if (tick != 10) { AssertHazardHits(first, tick < 10 ? 1 : 2); }
                if (tick != 14) { AssertHazardHits(second, tick < 4 ? 0 : tick < 14 ? 1 : 2); }
                AssertHealthy(above, foreign);
            }
            Assert.AreEqual(4, _hits.Count);
        }

        [UnityTest]
        public IEnumerator Hazard3D_WhenAPooledActorReappears_DoesNotInheritItsFormerHitInterval()
        {
            CharacterActor3D target = CreateActor(_room, "Reused", Vector3.zero);
            yield return null;
            RemoveHazardDefense(target);
            MakeHazard(MechanismTargets.Enemy, intervalTicks: 100);
            yield return new WaitForFixedUpdate();
            AssertHazardHits(target, 1);
            ActorRef former = target.Actor;
            target.gameObject.SetActive(false);
            target.gameObject.SetActive(true);
            Assert.AreEqual(former.Hash, target.Actor.Hash);
            Assert.AreNotEqual(former.Generation, target.Actor.Generation);
            RemoveHazardDefense(target);
            yield return new WaitForFixedUpdate();
            AssertHazardHits(target, 1);
            Assert.AreEqual(2, _hits.Count);
            Assert.AreEqual(former, _hits[0].result.defenderRef);
            Assert.AreEqual(target.Actor, _hits[1].result.defenderRef);
        }

        [UnityTest]
        public IEnumerator Hazard3D_WhenPausingAndReloading_TheFireOnlyHitsDuringTheVisibleActivePhase()
        {
            CharacterActor3D target = CreateActor(_room, "Waiting", Vector3.zero);
            yield return null;
            RemoveHazardDefense(target);
            Hazard3D fire = MakeHazard(MechanismTargets.Enemy, intervalTicks: 20, cycle: true);
            GameObject warning = fire.transform.Find("warning").gameObject;
            GameObject active = fire.transform.Find("active").gameObject;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(warning.activeInHierarchy && !active.activeInHierarchy);
            float previousScale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                for (int frame = 0; frame < 12; frame++) { yield return null; }
                Assert.IsTrue(warning.activeInHierarchy && !active.activeInHierarchy);
                AssertHealthy(target);
            }
            finally
            {
                Time.timeScale = previousScale;
            }

            for (int tick = 2; tick <= 42; tick++)
            {
                yield return new WaitForFixedUpdate();
                if (tick < 8 || tick > 30 && tick < 38)
                {
                    Assert.IsTrue(warning.activeInHierarchy && !active.activeInHierarchy, $"Warning at {tick}");
                }
                if (tick > 8 && tick < 20 || tick > 38)
                {
                    Assert.IsTrue(active.activeInHierarchy && !warning.activeInHierarchy, $"Fire at {tick}");
                }
                if (tick > 20 && tick < 30)
                {
                    Assert.IsFalse(active.activeInHierarchy || warning.activeInHierarchy, $"Rest at {tick}");
                }
                if (tick != 8 && tick != 38)
                {
                    AssertHazardHits(target, tick < 8 ? 0 : tick < 38 ? 1 : 2);
                }
            }
            string sceneName = _room.name;
            yield return SceneManager.UnloadSceneAsync(_room);
            Assert.IsTrue(fire == null);
            _room = SceneManager.CreateScene(sceneName, new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            target = CreateActor(_room, "After reload", Vector3.zero);
            fire = MakeHazard(MechanismTargets.Enemy, intervalTicks: 20, cycle: true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(fire.transform.Find("warning").gameObject.activeInHierarchy);
            Assert.IsFalse(fire.transform.Find("active").gameObject.activeInHierarchy);
            AssertHealthy(target);
            Assert.AreEqual(2, _hits.Count);
        }

        private Hazard3D MakeHazard(MechanismTargets targets, Collider floor = null,
            int intervalTicks = 10, bool cycle = false)
        {
            GameObject root = new GameObject(floor != null ? "Poison" : "Flame");
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, _room);
            Hazard3D hazard = root.AddComponent<Hazard3D>();
            SerializedObject settings = new SerializedObject(hazard);
            if (floor == null)
            {
                BoxCollider volume = root.AddComponent<BoxCollider>();
                volume.isTrigger = true;
                volume.size = new Vector3(4f, 2.5f, 4f);
                volume.center = Vector3.up * .75f;
                settings.FindProperty("volume").objectReferenceValue = volume;
            }
            else
            {
                settings.FindProperty("floor").objectReferenceValue = floor;
                settings.FindProperty("poison").boolValue = true;
            }
            settings.FindProperty("targets").intValue = (int)targets;
            settings.FindProperty("damage").intValue = k_HazardDamage;
            settings.FindProperty("interval").floatValue = intervalTicks * Time.fixedDeltaTime;
            settings.FindProperty("warningSeconds").floatValue = cycle ? 8f * Time.fixedDeltaTime : 0f;
            settings.FindProperty("activeSeconds").floatValue = cycle ? 12f * Time.fixedDeltaTime : 0f;
            settings.FindProperty("restSeconds").floatValue = cycle ? 10f * Time.fixedDeltaTime : 0f;
            foreach (string field in new[] { "warning", "active" })
            {
                GameObject view = new GameObject(field);
                view.transform.SetParent(root.transform, false);
                settings.FindProperty(field).objectReferenceValue = view;
            }
            settings.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);
            return hazard;
        }

        private static void RemoveHazardDefense(params CharacterActor3D[] actors)
        {
            foreach (CharacterActor3D actor in actors)
            {
                CombatStats stats = GameManager.Data.GetCombatStats(actor.Actor.Hash);
                stats.defense = default;
                GameManager.Data.SetCombatStats(actor.Actor.Hash, stats);
            }
        }

        private void AssertHazardHits(CharacterActor3D actor, int count)
        {
            int hits = 0;
            foreach ((DamageResult result, int _, int defender) in _hits)
            {
                if (!result.defenderRef.Equals(actor.Actor)) { continue; }
                Assert.AreEqual(actor.Actor.Hash, defender);
                Assert.AreEqual(k_HazardDamage, result.totalDamage);
                hits++;
            }
            Assert.AreEqual(count, hits, actor.name);
            Assert.AreEqual(k_InitialHp - count * k_HazardDamage, Hp(actor), actor.name);
        }
    }
}
#endif
