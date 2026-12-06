using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class SpatialCombat3DPlayTests
    {
        [UnityTest]
        public IEnumerator GroundWarning3D_WhenSupportSceneStartsUnloading_LeavesNoWarningInTheActiveScene()
        {
            CreateAttackFloor("Unloading floor", 0f);
            CharacterActor3D caster = CreateActor(_room, "Caster", new Vector3(0f, 0.04f, 0f), CharacterBelong.Enemy);
            yield return null;
            Settle(caster);
            Assert.IsTrue(GroundAttack3D.TryCreate(caster, 1f, out GroundAttack3D floor));

            Scene active = SceneManager.GetActiveScene();
            Assert.That(active, Is.Not.EqualTo(_room));
            int warnings = active.GetRootGameObjects().Count(item => item.name == k_GroundWarningName);
            AsyncOperation unload = SceneManager.UnloadSceneAsync(_room);
            Assert.IsNotNull(unload);
            _room = default;
            using var presentation = new AttackWarningPresentation();
            GameObject warning = presentation.ShowGroundImpact(floor).GameObject;
            yield return unload;

            Assert.IsNull(warning);
            Assert.That(active.GetRootGameObjects().Count(item => item.name == k_GroundWarningName),
                Is.EqualTo(warnings));
        }
    }
}
