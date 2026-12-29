#if UNITY_EDITOR
using System.Collections;
using System.IO;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        private const string k_Journey = "Assets/Scenes/LongExpedition3D.unity";
        private const string k_JourneyTitle = "Assets/Scenes/LongExpeditionTitle.unity";
        private const string k_FirstReach = "Assets/Scenes/LongExpedition/Reach01.unity";

        [UnityTest]
        public IEnumerator LongExpeditionTitle_StartAndResume_RestoresDiscoveredWaystone()
        {
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(GameManager.LevelStreaming.RequestAreaLoad(k_FirstReach));
            yield return WaitFor(() => GameManager.LevelStreaming.Orchestrator.IsAvailableArea(k_FirstReach), "最初の床の開通");
            Scene camp = SceneManager.GetActiveScene();
            yield return Find<ExpeditionAutosave3D>(camp, "[PLACEHOLDER] Expedition save point").WaitForPendingSave();
            Assert.IsTrue(File.Exists(SlotFile(0)));
            yield return UnloadJourney();
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            camp = SceneManager.GetActiveScene();
            ExpeditionFastTravel3D travel = Find<ExpeditionFastTravel3D>(camp, "[PLACEHOLDER] Knight");
            Assert.IsTrue(travel.TryOpen(Find<ExpeditionFastTravelPoint3D>(camp, "[PLACEHOLDER] Expedition save point")));
            Assert.IsTrue(travel.TryTravel("reach-01"));
            yield return WaitFor(() => !travel.IsTraveling, "復元後の転移");
            Assert.IsFalse(travel.IsOpen);
            Assert.That(travel.transform.position.z, Is.EqualTo(30f).Within(.2f));
        }

        private IEnumerator LaunchJourney()
        {
            yield return LoadTitle(titlePath: k_JourneyTitle);
            Submit(Slot(0));
            yield return WaitFor(() => SceneManager.GetActiveScene().path == k_Journey && !_title.isLoaded, "野営地の起動");
        }

        private IEnumerator UnloadJourney()
        {
            Scene camp = SceneManager.GetSceneByPath(k_Journey);
            if (!camp.isLoaded) { yield break; }
            yield return Find<ExpeditionAutosave3D>(camp, "[PLACEHOLDER] Expedition save point").WaitForPendingSave();
            SceneManager.SetActiveScene(_testScene);
            Scene reach = SceneManager.GetSceneByPath(k_FirstReach);
            if (reach.isLoaded) { yield return SceneManager.UnloadSceneAsync(reach); }
            yield return SceneManager.UnloadSceneAsync(camp);
            TestSceneHelper.Cleanup();
            yield return null;
        }
    }
}
#endif
