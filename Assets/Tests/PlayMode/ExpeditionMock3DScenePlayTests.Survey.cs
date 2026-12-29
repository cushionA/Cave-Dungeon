#if UNITY_EDITOR
using System.Collections;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private const string k_SurveyFlag = "expedition.experience.discovery.expedition-mock.survey";

        [UnityTest]
        public IEnumerator SurveyReward_UnmanagedAndPreloadedRooms_PreserveTheFirstDiscovery()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            PlayerProgression3D growth = knight.GetComponent<PlayerProgression3D>();
            ExplorationExperience3D survey = Find<ExplorationExperience3D>("Survey point");
            survey.transform.SetParent(null);
            LevelStreamingController streaming = GameManager.LevelStreaming;

            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(k_PassageB, new LoadSceneParameters(LoadSceneMode.Additive));
            Assert.IsFalse(streaming.Orchestrator.IsLoaded(k_PassageB));
            SceneManager.MoveGameObjectToScene(survey.gameObject, SceneManager.GetSceneByPath(k_PassageB));
            yield return Visit(false);

            Assert.IsNotNull(streaming.Orchestrator.RequestAreaPreload(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            Assert.IsFalse(streaming.Orchestrator.IsAvailableArea(k_PassageA));
            SceneManager.MoveGameObjectToScene(survey.gameObject, SceneManager.GetSceneByPath(k_PassageA));
            yield return Visit(false);

            Assert.IsTrue(streaming.Orchestrator.TryActivateLoadedArea(k_PassageA));
            yield return Visit(true);
            yield return Visit(true);
            yield return Find<ExpeditionAutosave3D>("[PLACEHOLDER] Expedition save point").WaitForPendingSave();

            IEnumerator Visit(bool discovered)
            {
                survey.transform.position = knight.Motor.FeetPosition;
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(discovered, GameManager.Flags.GetGlobalFlag(k_SurveyFlag));
                Assert.AreEqual(discovered ? 2 : 1, growth.Level);
                Assert.AreEqual(0, growth.CurrentExp);
                survey.transform.position += Vector3.up * 10f;
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator SurveyReward_WhileUnloading_IgnoresLateContact()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ExplorationExperience3D survey = Find<ExplorationExperience3D>("Survey point");
            LevelStreamingController streaming = GameManager.LevelStreaming;
            Assert.IsTrue(streaming.RequestAreaLoad(k_PassageA));
            yield return WaitForArea(streaming, k_PassageA);
            yield return Find<ExpeditionAutosave3D>("[PLACEHOLDER] Expedition save point").WaitForPendingSave();
            survey.transform.SetParent(null);
            SceneManager.MoveGameObjectToScene(survey.gameObject, SceneManager.GetSceneByPath(k_PassageA));
            Assert.IsTrue(streaming.RequestAreaLoad(streaming.Orchestrator.PersistentScene));
            Assert.IsTrue(streaming.RequestAreaUnload(k_PassageA));
            // Unity がオブジェクトを解放する前の、同じフレームに残った接触通知。
            survey.gameObject.SendMessage("OnTriggerEnter", knight.Body);
            Assert.AreEqual(1, knight.GetComponent<PlayerProgression3D>().Level);
            Assert.IsFalse(GameManager.Flags.GetGlobalFlag(k_SurveyFlag));
            yield return new WaitUntil(() => !streaming.Orchestrator.IsLoaded(k_PassageA),
                System.TimeSpan.FromSeconds(10), () => Assert.Fail("坑道の解放が終わりませんでした。"));
        }
    }
}
#endif
