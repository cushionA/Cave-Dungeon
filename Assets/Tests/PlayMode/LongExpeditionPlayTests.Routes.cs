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
        public IEnumerator ExpeditionChoices_LeversOpenIndependentPassagesAndKeepThemOnReturn()
        {
            yield return LoadReach(1);
            Scene scene = SceneManager.GetSceneByPath(Reach(1));
            Lever3D[] levers = All<Lever3D>(scene).OrderBy(lever => lever.transform.position.z).ToArray();
            Assert.IsTrue(IsClosed(scene, "Sluice"));
            Assert.IsTrue(IsClosed(scene, "Drawgate"));
            PlaceAt(87, 60);
            for (int step = 0; step < 100; ++step) { _knight.Motor.Simulate(Vector3.forward, false, Time.fixedDeltaTime); }
            Assert.That(_knight.Motor.FeetPosition.z, Is.InRange(88f, 90f), "操作前は柵で止まる");
            Pull(levers[0]);
            yield return null;
            yield return null;
            Assert.IsFalse(IsClosed(scene, "Sluice"));
            Assert.IsTrue(IsClosed(scene, "Drawgate"));
            yield return WalkTo(95, Reach(1));
            PlaceAt(-12f);
            Assert.IsTrue(_streaming.RequestAreaLoad(_streaming.Orchestrator.PersistentScene));
            yield return UnloadReach(1);
            yield return LoadReach(1);
            scene = SceneManager.GetSceneByPath(Reach(1));
            Assert.IsFalse(IsClosed(scene, "Sluice"));
            Assert.IsTrue(IsClosed(scene, "Drawgate"));
            Pull(All<Lever3D>(scene).OrderBy(lever => lever.transform.position.z).Last());
            yield return null;
            yield return null;
            Assert.IsFalse(IsClosed(scene, "Drawgate"));
            PlaceAt(227);
            yield return WalkTo(254, Reach(1));
            Assert.That(_knight.Motor.FeetPosition.y, Is.EqualTo(4).Within(.15f));
            yield return WalkTo(280, Reach(1));
            Assert.That(_knight.Motor.FeetPosition.y, Is.EqualTo(0).Within(.15f));
            yield return WalkTo(254, Reach(1));
            yield return WalkTo(227, Reach(1));
        }

        [UnityTest]
        public IEnumerator ExpeditionChoices_ThirdReachCanOpenTheExitWithoutFightingTheCaptain()
        {
            yield return LoadReach(3);
            Scene scene = SceneManager.GetSceneByPath(Reach(3));
            Assert.IsFalse(IsClosed(scene, "Relay gate"));
            Assert.IsTrue(IsClosed(scene, "Warden seal"));
            Pull(All<Lever3D>(scene).OrderBy(lever => lever.transform.position.z).Last());
            yield return null;
            yield return null;
            Assert.IsFalse(IsClosed(scene, "Warden seal"));
            PlaceAt(2 * k_Length + 383, -7);
            yield return WalkTo(2 * k_Length + 424, Reach(3));
            Assert.IsFalse(GameManager.Flags.GetLocalFlag(Reach(3), "expedition.enemy.defeated.captain"));
        }

        [UnityTest]
        public IEnumerator ExpeditionChoices_CrossThePatrolRoadBesideCoverInEachChapter()
        {
            foreach (int index in new[] { 7, 31, 55 })
            {
                yield return LoadReach(index);
                float z = (index - 1) * k_Length + 100;
                PlaceAt(z);
                // 崩れ壁が以前は交差点の中央まで張り出していた。射線の横断だけを一定歩幅で試す。
                for (int step = 0; step < 600 && _knight.Motor.FeetPosition.x < 20f; ++step)
                {
                    _knight.Motor.Simulate(Vector3.right, false, Time.fixedDeltaTime);
                }
                Assert.That(_knight.Motor.FeetPosition.x, Is.EqualTo(20).Within(.2f), Reach(index));
                Assert.That(_knight.Motor.FeetPosition.z, Is.EqualTo(z).Within(.2f), Reach(index));
                Assert.IsTrue(_knight.Motor.IsGrounded);
                PlaceAt(-12f);
                Assert.IsTrue(_streaming.RequestAreaLoad(_streaming.Orchestrator.PersistentScene));
                yield return UnloadReach(index);
            }
        }
    }
}
#endif
