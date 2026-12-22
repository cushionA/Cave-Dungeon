#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator ExpeditionStory_FromQuestMachine1267_ResumesSurveyAndReadsBackTheReport()
        {
            // 更新した製品で作り直すと、変更前の形式を読む試験にならない。
            const string fixture = "Assets/Tests/PlayMode/ExpeditionStory-QuestMachine-1.2.67.json";
            const int pending = 1;
            const int completed = 2;
            yield return LoadMock(makeActive: true);
            yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
            Type giver = ExpeditionQuest3DScenePlayTests.FindIntegrationType("Game.Runtime.ExpeditionQuestGiver");
            Component quest = _mock.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren(giver, true)).Single();
            Type lua = ExpeditionQuest3DScenePlayTests.FindIntegrationType("PixelCrushers.DialogueSystem.DialogueLua");
            SaveManager saves = GameManager.Saves;
            SaveDataStore disk = new SaveDataStore(_saveDirectory);
            string directory = Path.Combine(_saveDirectory, "saves");
            Directory.CreateDirectory(directory);
            File.Copy(fixture, Path.Combine(directory, $"slot_{pending}.json"));
            Assert.AreEqual(0, giver.GetProperty("Stage").GetValue(quest));
            Assert.IsFalse(GameManager.ExpeditionAid.IsUnlocked(k_SurveyEngineer));

            yield return Resume(pending, 2, "岩壁", false);
            Assert.IsTrue((bool)giver.GetMethod("TryReport").Invoke(quest, null));
            yield return null;
            Assert.AreEqual(3, giver.GetProperty("Stage").GetValue(quest));
            Assert.IsTrue(GameManager.ExpeditionAid.IsUnlocked(k_SurveyEngineer));
            lua.GetMethod("SetVariable", new[] { typeof(string), typeof(object) })
                .Invoke(null, new object[] { "SentinelCover", "石柱" });
            Assert.IsTrue(disk.TryWriteToDisk(saves.Save(completed)));

            // 報告直後のメモリが残ったままでも通ってしまわないよう、旧枠を間に挟む。
            yield return Resume(pending, 2, "岩壁", false);
            yield return Resume(completed, 3, "石柱", true);
            Assert.IsFalse((bool)giver.GetMethod("TryReport").Invoke(quest, null));

            IEnumerator Resume(int slot, int stage, string cover, bool unlocked)
            {
                SaveSlotData data = disk.ReadFromDisk(slot);
                Assert.NotNull(data);
                Assert.That(data.entries["PixelCrushers.Story"], Is.TypeOf<string>());
                saves.SetSlotData(slot, data);
                Assert.IsTrue(saves.Load(slot));
                yield return ExpeditionEvent3DScenePlayTests.WaitForJournalRestore();
                Assert.AreEqual(stage, giver.GetProperty("Stage").GetValue(quest));
                Assert.AreEqual(cover, lua.GetMethod("GetVariable", new[] { typeof(string), typeof(string) })
                    .Invoke(null, new object[] { "SentinelCover", string.Empty }));
                Assert.AreEqual(unlocked, GameManager.ExpeditionAid.IsUnlocked(k_SurveyEngineer));
            }
        }
    }
}
#endif
