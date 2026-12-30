#if UNITY_EDITOR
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
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator Tactics_LogbookLetsThePartyPassWithoutKillingTheCaptain()
        {
            yield return LoadReach(33);
            Scene scene = SceneManager.GetSceneByPath(Reach(33));
            Lever3D[] controls = All<Lever3D>(scene).ToArray();
            Pull(controls[0]);
            yield return null;
            Assert.IsFalse(IsClosed(scene, "Relay gate"));
            Assert.IsTrue(IsClosed(scene, "Warden seal"));
            Pull(controls[1]);
            yield return null;
            float page = scene.GetRootGameObjects().Single(item => item.name == "Hidden record").transform.position.z;
            PlaceAt(page - 5f);
            yield return WalkTo(page + 5f, Reach(33));
            Assert.IsFalse(IsClosed(scene, "Warden seal"));
            PlaceAt(32 * k_Length + 383f, -7);
            yield return WalkTo(32 * k_Length + 424f, Reach(33));
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(Reach(33), "expedition.enemy.defeated.captain"));
        }

        [UnityTest]
        public IEnumerator Tactics_KillCacheLookoutInsteadOfCaptain_ReopensOnReturn()
        {
            yield return LoadReach(26);
            Scene scene = SceneManager.GetSceneByPath(Reach(26));
            Vector3 cache = All<WorldItemPickup3D>(scene).Single().transform.position;
            Assert.IsTrue(IsClosed(scene, "Warden seal"));
            PlaceAt(cache.z - 2f, cache.x);
            OrdinaryEnemySpawner3D enemies = All<OrdinaryEnemySpawner3D>(scene).Single();
            yield return new WaitUntil(() => enemies.TryGetActiveActor("lookout", out _),
                System.TimeSpan.FromSeconds(3), () => Assert.Fail("宝箱の見張りが出現しませんでした。"));
            Assert.IsTrue(enemies.TryGetActiveActor("lookout", out CharacterActor3D scout));
            Defeat(scout);
            yield return null;
            Assert.IsFalse(IsClosed(scene, "Warden seal"));
            Assert.IsTrue(IsClosed(scene, "Relay gate"));
            yield return LoadReach(27);
            yield return UnloadReach(26);
            yield return LoadReach(26);
            Assert.IsFalse(IsClosed(SceneManager.GetSceneByPath(Reach(26)), "Warden seal"));
        }

        [UnityTest]
        public IEnumerator Tactics_FuseChainsBothChargesAndDefeatsCaptain()
        {
            All<CompanionController3D>(_entrance).Single().gameObject.SetActive(false);
            yield return LoadReach(38);
            Scene scene = SceneManager.GetSceneByPath(Reach(38));
            Lever3D fuse = All<Lever3D>(scene).Single(control => control.name == "Fuse");
            ExplosiveProp3D[] barrels = All<ExplosiveProp3D>(scene).ToArray();
            Assert.AreEqual(2, barrels.Length);
            OrdinaryEnemySpawner3D enemies = All<OrdinaryEnemySpawner3D>(scene).Single();
            PlaceAt(fuse.transform.position.z, fuse.transform.position.x);
            yield return new WaitUntil(() => enemies.TryGetActiveActor("captain", out _),
                System.TimeSpan.FromSeconds(3), () => Assert.Fail("隊長が起爆範囲に来ませんでした。"));
            Pull(fuse);
            yield return null;
            Assert.IsTrue(barrels.All(item => item.HasDetonated && !item.gameObject.activeInHierarchy));
            Assert.IsFalse(fuse.IsReady);
            Assert.IsTrue(IsClosed(scene, "Relay gate"));
            Assert.IsFalse(IsClosed(scene, "Warden seal"));
        }

        [UnityTest]
        public IEnumerator Tactics_ReadingPreviousLogbookUnlocksPowderAtNextBoss()
        {
            yield return LoadReach(28);
            Scene scene = SceneManager.GetSceneByPath(Reach(28));
            ExplosiveProp3D[] barrels = All<ExplosiveProp3D>(scene).ToArray();
            Assert.AreEqual(2, barrels.Length);
            Assert.IsFalse(barrels.Any(item => item.isActiveAndEnabled));
            yield return LoadReach(27);
            yield return UnloadReach(28);
            Scene approach = SceneManager.GetSceneByPath(Reach(27));
            foreach (Lever3D control in All<Lever3D>(approach).ToArray()) { Pull(control); }
            yield return null;
            float page = approach.GetRootGameObjects().Single(item => item.name == "Hidden record").transform.position.z;
            PlaceAt(page - 5f);
            yield return WalkTo(page + 5f, Reach(27));
            yield return LoadReach(28);
            Assert.AreEqual(2, All<ExplosiveProp3D>(SceneManager.GetSceneByPath(Reach(28))).Count(item => item.isActiveAndEnabled));
        }
    }
}
#endif
