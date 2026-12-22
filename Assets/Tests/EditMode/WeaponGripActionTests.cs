using System;
using System.Collections.Generic;
using System.Reflection;
using Game.Core;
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
