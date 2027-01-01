using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class Integration_GuardPresentationTests
    {
        private const string k_Data = "Assets/MyAsset/Data/";

        [Test]
        public void Knight_UsesSeparateSoundsAndCanFallBackToUnarmedContact()
        {
            Game.Core.CharacterInfo knight = AssetDatabase.LoadAssetAtPath<Game.Core.CharacterInfo>(k_Data + "PlayerInfo.asset");
            JustGuardPresentation unarmed = default;
            AttackPresentationCue contact = unarmed.Resolve(knight.justGuard);
            Assert.IsNotNull(knight.damageSound);
            Assert.IsNotNull(knight.guardSound);
            Assert.IsNotNull(contact.Sound);
            CollectionAssert.AllItemsAreUnique(new[] { knight.damageSound, knight.guardSound, contact.Sound });
            Assert.IsNotEmpty(contact.EffectPrefabGuid);
            JustGuardPresentation soundOnly = new() { sound = knight.guardSound };
            AttackPresentationCue changed = soundOnly.Resolve(knight.justGuard);
            Assert.AreSame(knight.guardSound, changed.Sound);
            Assert.AreEqual(contact.EffectPrefabGuid, changed.EffectPrefabGuid);
        }

        [Test]
        public void ExpeditionGuardEquipment_UsesDistinctSoundAndFlashPairs()
        {
            HashSet<(AudioClip, string)> cues = new();
            foreach (string name in new[] { "PracticeShield3D", "IronShield3D", "SwordEquipment", "BowEquipment",
                "HeavyCrossbow", "LightwaveSword", "Grimoire" })
            {
                EquipmentDefinition equipment = AssetDatabase.LoadAssetAtPath<EquipmentDefinition>(
                    k_Data + "PLACEHOLDER_Expedition" + name + ".asset");
                Assert.IsNotNull(equipment, name);
                AttackPresentationCue cue = equipment.JustGuard.Resolve(default);
                Assert.IsNotNull(cue.Sound, name);
                Assert.Greater(cue.Sound.samples, 0, name);
                Assert.IsTrue(cues.Add((cue.Sound, cue.EffectPrefabGuid)), name);
                string path = AssetDatabase.GUIDToAssetPath(cue.EffectPrefabGuid);
                ParticleSystem spark = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<ParticleSystem>();
                Assert.IsFalse(spark.main.loop, name);
                Assert.IsTrue(spark.main.playOnAwake, name);
                Assert.Greater(spark.emission.burstCount, 0, name);
                Assert.IsNotNull(spark.GetComponent<ParticleSystemRenderer>().sharedMaterial, name);
            }
        }
    }
}
