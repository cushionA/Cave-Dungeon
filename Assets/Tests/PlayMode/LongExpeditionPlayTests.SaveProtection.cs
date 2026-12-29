#if UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
        public IEnumerator DirectCamp_FutureSaveSurvivesManualSaveAndTwoArrivals()
        {
            ExpeditionSavePoint3D point = All<ExpeditionSavePoint3D>(_entrance).Single();
            ExpeditionAutosave3D autosave = All<ExpeditionAutosave3D>(_entrance).Single();
            SaveManager saves = GameManager.Saves;
            int slot = saves.ActiveSlotIndex;
            string path = Path.Combine(_saveDirectory, "saves", $"slot_{slot}.json");
            string backup = path + SaveDataStore.k_BackupExtension;
            Assert.IsTrue(point.Store.TryWriteToDisk(new SaveSlotData(slot)));
            File.Move(path, backup);
            File.WriteAllText(path, "{\"version\":99}");
            byte[] original = File.ReadAllBytes(path);
            byte[] previous = File.ReadAllBytes(backup);
            Scene active = SceneManager.GetActiveScene();
            try
            {
                LogAssert.Expect(LogType.Error, new Regex("SaveDataStore.*新しい版"));
                Assert.IsTrue(SceneManager.SetActiveScene(_entrance));
                yield return null;
                Assert.IsNull(saves.LastLoadedSlot);
                Transform anchor = point.transform.Find("Resume anchor");
                ExpeditionSavePoint3D.PlaceKnight(_knight, anchor.position, anchor.rotation);
                Assert.IsTrue(point.GetComponent<NpcInteraction3D>().CanInteract(_knight.ObjectHash));
                Assert.IsFalse(point.TrySaveCurrentSlot());
                for (int reach = 1; reach <= 2; reach++)
                {
                    yield return LoadReach(reach);
                    yield return autosave.WaitForPendingSave();
                    CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
                    CollectionAssert.AreEqual(previous, File.ReadAllBytes(backup));
                    Assert.IsFalse(saves.HasSaveData(slot));
                }
            }
            finally { SceneManager.SetActiveScene(active); }
        }
    }
}
#endif
