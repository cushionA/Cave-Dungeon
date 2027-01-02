using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class WeaponGripActionTests
    {
        private readonly List<ScriptableObject> _objects = new List<ScriptableObject>();

        private T Make<T>() where T : ScriptableObject
        {
            T asset = ScriptableObject.CreateInstance<T>();
            _objects.Add(asset);
            return asset;
        }

        private static void Set(EquipmentDefinition gear, string field, object value)
            => typeof(EquipmentDefinition).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(gear, value);

        [TearDown]
        public void TearDown()
        {
            foreach (ScriptableObject asset in _objects) { UnityEngine.Object.DestroyImmediate(asset); }
            _objects.Clear();
        }

        [Test]
        public void WeaponGrip_PartialOverrides_KeepUnspecifiedMovesAndDoNotMutateTheWeapon()
        {
            EquipmentDefinition sword = Make<EquipmentDefinition>();
            EquipmentDefinition core = Make<EquipmentDefinition>();
            Set(core, "_slot", EquipSlot.Core);
            AttackInfo[] normal = { Make<AttackInfo>() };
            AttackInfo[] gripping = { Make<AttackInfo>(), Make<AttackInfo>() };
            AttackInfo[] paired = { Make<AttackInfo>() };
            AttackInfo heavy = Make<AttackInfo>();
            AttackInfo special = Make<AttackInfo>();
            AttackInfo art = Make<AttackInfo>();
            AttackInfo guard = Make<AttackInfo>();
            Set(sword, "_weaponActions", new WeaponActions { lightCombo = normal, heavy = heavy, guardAttack = guard });
            Set(sword, "_twoHandedActions", new WeaponActions { lightCombo = gripping });
            Set(sword, "_coreActions", new[]
            {
                new CoreWeaponActions
                {
                    core = core,
                    actions = new WeaponActions { technique = art, lightCombo = paired },
                    twoHandedActions = new WeaponActions { lightCombo = Array.Empty<AttackInfo>(), heavy = special }
                }
            });

            WeaponActions both = sword.ResolveWeaponActions(core, GripMode.TwoHanded);
            Assert.AreSame(paired, both.lightCombo);
            Assert.AreSame(special, both.heavy);
            Assert.AreSame(art, both.technique);
            Assert.AreSame(guard, both.guardAttack);
            Assert.AreSame(heavy, sword.ResolveWeaponActions(core).heavy);
            Assert.AreSame(gripping, sword.ResolveWeaponActions(null, GripMode.TwoHanded).lightCombo);
            Assert.AreSame(normal, sword.ResolveWeaponActions(null).lightCombo);
            Assert.IsNull(sword.ResolveWeaponActions(null).technique);
        }

        [Test]
        public void TechniqueHand_PreferenceOnlyChangesTheArtAndItsDamageSource()
        {
            EquipmentDefinition sword = Make<EquipmentDefinition>();
            EquipmentDefinition shield = Make<EquipmentDefinition>();
            Set(shield, "_slot", EquipSlot.Shield);
            AttackInfo bash = Make<AttackInfo>();
            AttackInfo slash = Make<AttackInfo>();
            bash.attack3D = slash.attack3D = new AttackProfile3D { shape = AttackShape3D.Melee };
            bash.equipmentSource = AttackEquipmentSource.Shield;
            Set(sword, "_weaponActions", new WeaponActions { technique = slash });
            EquipmentStatModifiers left = new EquipmentStatModifiers
            {
                overridesGuard = true, guardStats = new GuardStats { guardStrength = 0.12f, slashCut = 0.75f },
                attackBonus = new ElementalStatus { slash = 7 },
            };
            EquipmentStatModifiers right = new EquipmentStatModifiers
            {
                overridesGuard = true, guardStats = new GuardStats { guardStrength = 0.05f, slashCut = 0.25f },
                attackBonus = new ElementalStatus { slash = 30 },
            };
            Set(shield, "_statModifiers", left);
            Set(sword, "_statModifiers", right);
            using GameManagerCore game = new GameManagerCore();
            game.Initialize(1);
            const int owner = 53;
            game.RegisterCharacter(owner, new CharacterRegistration
            {
                baseStats = new CharacterBaseStats
                {
                    maxHp = 100,
                    combat = new CombatStats { guardStats = new GuardStats { guardStrength = 0.02f, slashCut = 0.1f } },
                },
            });
            game.Equipment.Equip(owner, sword);
            game.Equipment.Equip(owner, shield);
            foreach (bool prefer in new[] { false, true })
            {
                Set(shield, "_preferWeaponTechnique", prefer);
                Check(GripMode.OneHanded, prefer ? slash : bash, left.guardStats, prefer ? 40 : 17);
                Check(GripMode.TwoHanded, slash, right.guardStats, 40);
                Check(GripMode.OneHanded, prefer ? slash : bash, left.guardStats, prefer ? 40 : 17);
            }
            Set(shield, "_preferWeaponTechnique", false);
            Assert.IsNull(PlayerCombatLoadout3D.SelectTechnique(sword, null, GripMode.OneHanded, shield, null));
            Assert.AreSame(slash, PlayerCombatLoadout3D.SelectTechnique(sword, null, GripMode.OneHanded, null, null));

            void Check(GripMode grip, AttackInfo expected, GuardStats guard, int damage)
            {
                Assert.IsTrue(game.Equipment.Stats.SetGripMode(owner, grip));
                AttackInfo selected = PlayerCombatLoadout3D.SelectTechnique(sword, null, grip, shield, bash);
                Assert.AreSame(expected, selected);
                Assert.AreEqual(guard, game.Data.GetCombatValues(owner).guardStats);
                Assert.IsTrue(CombatDataHelper.TryCaptureAttack(owner, default, new ElementalStatus { slash = 10 },
                    game.Data, game.Actors, out AttackContext attack, game.Equipment, techniqueHand: selected.equipmentSource));
                Assert.AreEqual(damage, attack.AttackStats.slash);
            }
        }

        [Test]
        public void WeaponGrip_FirstMatchingCore_OverridesTheGripWithoutUsingLaterDuplicates()
        {
            EquipmentDefinition sword = Make<EquipmentDefinition>();
            EquipmentDefinition core = Make<EquipmentDefinition>();
            Set(core, "_slot", EquipSlot.Core);
            AttackInfo[] chain = { Make<AttackInfo>() };
            AttackInfo fallback = Make<AttackInfo>();
            AttackInfo art = Make<AttackInfo>();
            Set(sword, "_twoHandedActions", new WeaponActions { technique = fallback });
            Set(sword, "_coreActions", new[]
            {
                new CoreWeaponActions
                {
                    core = core,
                    twoHandedActions = new WeaponActions { lightCombo = chain, technique = art }
                },
                new CoreWeaponActions { core = core, actions = new WeaponActions { heavy = Make<AttackInfo>() } }
            });

            WeaponActions selected = sword.ResolveWeaponActions(core, GripMode.TwoHanded);
            Assert.AreSame(chain, selected.lightCombo);
            Assert.AreSame(art, selected.technique);
            Assert.IsNull(selected.heavy);
            Assert.IsNull(sword.ResolveWeaponActions(core).lightCombo);
            Assert.IsNull(sword.ResolveWeaponActions(core).technique);
            Set(core, "_slot", EquipSlot.Shield);
            Assert.AreSame(fallback, sword.ResolveWeaponActions(core, GripMode.TwoHanded).technique);
            Assert.IsNull(core.ResolveWeaponActions(null, GripMode.TwoHanded).lightCombo);
        }
    }
}
