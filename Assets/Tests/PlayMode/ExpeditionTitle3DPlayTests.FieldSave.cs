#if UNITY_EDITOR
using System.Collections;
using System.IO;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionTitle3DPlayTests
    {
        [UnityTest]
        public IEnumerator FieldSave_ContinueLoadsSavedReachBeforeMovingKnightAndKeepsSlot()
        {
            yield return LaunchJourney();
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Assert.IsTrue(GameManager.LevelStreaming.RequestAreaLoad(k_FirstReach));
            yield return WaitFor(() => GameManager.LevelStreaming.Orchestrator.IsAvailableArea(k_FirstReach), "第一区画の床");
            Scene camp = SceneManager.GetActiveScene();
            yield return Find<ExpeditionAutosave3D>(camp, k_CampSavePoint).WaitForPendingSave();
            CharacterActor3D knight = Find<CharacterActor3D>(camp, k_CampKnight);
            Quaternion facing = Quaternion.Euler(0f, 113f, 0f);
            ExpeditionSavePoint3D.PlaceKnight(knight, new Vector3(0f, .04f, 35f), facing);
            yield return WaitFor(() => knight.Motor.IsGrounded, "第一区画への着地");
            Assert.AreEqual(k_FirstReach, knight.Motor.Ground.Surface.gameObject.scene.path);
            Vector3 saved = knight.transform.position;
            Assert.IsTrue(Find<ExpeditionSavePoint3D>(camp, k_CampSavePoint).TrySaveAtCurrentPosition());
            string contents = File.ReadAllText(SlotFile(0));
            yield return UnloadJourney();

            yield return LaunchJourney();
            camp = SceneManager.GetActiveScene();
            knight = Find<CharacterActor3D>(camp, k_CampKnight);
            yield return WaitFor(() => GameManager.LevelStreaming.Orchestrator.IsAvailableArea(k_FirstReach)
                && knight.Motor.IsGrounded && knight.transform.position.z > 30f, "保存した第一区画への復帰");
            Assert.AreEqual(k_FirstReach, GameManager.LevelStreaming.GetSceneKey(GameManager.LevelStreaming.Orchestrator.ActiveScene));
            Assert.That(Vector3.Distance(saved, knight.transform.position), Is.LessThan(0.1f));
            Assert.That(Quaternion.Angle(facing, knight.transform.rotation), Is.LessThan(0.1f));
            yield return Find<ExpeditionAutosave3D>(camp, k_CampSavePoint).WaitForPendingSave();
            Assert.AreEqual(contents, File.ReadAllText(SlotFile(0)), "復元の読み込みで到着時の自動保存を発生させない");
        }
    }
}
#endif
