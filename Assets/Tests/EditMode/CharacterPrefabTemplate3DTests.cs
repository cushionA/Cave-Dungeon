using System;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class CharacterPrefabTemplate3DTests
    {
        [TestCase("GoblinEngineer", CharacterFeature.Summon, "Companion", null)]
        [TestCase("DrillEngineer", CharacterFeature.Summon, "Companion", typeof(EncounterCombatant3D))]
        [TestCase("Enemy", CharacterFeature.Minion, "Enemy", typeof(EncounterCombatant3D))]
        [TestCase("Sister", CharacterFeature.Companion, "Companion", typeof(CompanionController3D))]
        [TestCase("Knight", CharacterFeature.Player, "Player", typeof(PlayerCharacterInput3D))]
        public void CharacterPrefab_WhenVisualIsSwapped_KeepsMovementCollisionAndRole(
            string role, CharacterFeature feature, string layer, Type behaviour)
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/MyAsset/Data/PLACEHOLDER_{role}3D.prefab");
            Assert.IsNotNull(source);
            GameObject body = UnityEngine.Object.Instantiate(source);
            try
            {
                CharacterActor3D actor = body.GetComponent<CharacterActor3D>();
                Assert.IsNotNull(actor);
                Assert.AreEqual(feature, actor.Definition.feature);
                Assert.AreEqual(LayerMask.NameToLayer(layer), body.layer);
                CharacterController collider = body.GetComponent<CharacterController>();
                CharacterMotor3D motor = body.GetComponent<CharacterMotor3D>();
                DamageReceiver receiver = body.GetComponent<DamageReceiver>();
                Assert.IsNotNull(collider);
                Assert.IsNotNull(motor);
                Assert.IsNotNull(receiver);
                Assert.IsNull(body.GetComponent<Animator>());
                Assert.IsNotNull(actor.VisualRoot);
                Assert.AreSame(body.transform, actor.VisualRoot.parent);
                Assert.IsNotNull(actor.VisualRoot.Find("ShotAnchor"));
                Assert.IsNotNull(actor.VisualRoot.GetComponent<Animator>());
                Assert.IsNotNull(actor.AnimationController);
                Assert.AreSame(actor.VisualRoot, actor.AnimationController.transform);
                Assert.IsNull(actor.VisualRoot.GetComponentInChildren<Collider>(true));
                if (feature != CharacterFeature.Summon)
                {
                    Assert.AreEqual(PrefabAssetType.Variant, PrefabUtility.GetPrefabAssetType(source));
                    Renderer old = actor.VisualRoot.GetComponentInChildren<Renderer>(true);
                    Assert.IsNotNull(old);
                    UnityEngine.Object.DestroyImmediate(old.gameObject);
                }
                Component roleComponent = behaviour != null ? body.GetComponent(behaviour) : actor;
                Assert.IsNotNull(roleComponent);
                if (feature == CharacterFeature.Companion) { Assert.IsNotNull(body.GetComponent<ExpeditionSummonDeployment3D>()); }
                if (body.TryGetComponent(out EncounterCombatant3D combatant)) { Assert.IsNotNull(combatant.Attack); }

                GameObject replacement = new GameObject("Body", typeof(SkinnedMeshRenderer));
                replacement.transform.SetParent(actor.VisualRoot, false);
                Assert.AreSame(replacement.transform, actor.AnimationController.transform.Find("Body"));
                Assert.IsNotNull(actor.VisualRoot.Find("ShotAnchor"));
                Assert.AreSame(collider, body.GetComponent<CharacterController>());
                Assert.AreSame(motor, body.GetComponent<CharacterMotor3D>());
                Assert.AreSame(receiver, body.GetComponent<DamageReceiver>());
                Assert.AreSame(roleComponent, body.GetComponent(roleComponent.GetType()));
                Assert.AreEqual(feature, actor.Definition.feature);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(body);
            }
        }
    }
}
