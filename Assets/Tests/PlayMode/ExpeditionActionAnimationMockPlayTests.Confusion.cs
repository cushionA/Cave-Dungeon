#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionActionAnimationMockPlayTests
    {
        [UnityTest]
        public IEnumerator Confusion3D_ExpeditionOptionalCoreAppliesOnHitAndWearsOffAfterUnequipping()
        {
            const int core = 4214;
            Assert.AreNotEqual(core, _loadout.CurrentCoreId);
            Assert.IsTrue(_loadout.OwnsCore(core));
            Assert.IsTrue(_loadout.TryEquipCore(core));
            _knight.transform.rotation = Quaternion.identity;
            CharacterActor3D target = CreateTarget(_knight.transform.position + Vector3.forward * 1.35f, 1000);
            int owner = target.Actor.Hash;
            AttackInfo sword = _loadout.ResolveWeaponAttack();
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, sword, out _));
            _execution.Tick(sword.GetMotion().preMotionDuration + k_ActiveSampleOffset);
            Assert.Less(Hp(target), 1000);
            Assert.IsTrue(GameManager.StatusEffects.Store.IsActive(owner, StatusEffectId.Confusion));
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(owner).Belong);
            Assert.IsTrue(_loadout.TryEquipCore(4211));
            GameManager.StatusEffects.Tick(3f);
            Assert.AreEqual(CharacterBelong.Ally, GameManager.Data.GetFlags(owner).Belong);
            GameManager.StatusEffects.Tick(3.1f);
            Assert.AreEqual(CharacterBelong.Enemy, GameManager.Data.GetFlags(owner).Belong);
            _execution.Tick(1f);
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, sword, out _));
            _execution.Tick(sword.GetMotion().preMotionDuration + k_ActiveSampleOffset);
            Assert.IsFalse(GameManager.StatusEffects.Store.IsActive(owner, StatusEffectId.Confusion));
            yield return null;
        }
    }
}
#endif
