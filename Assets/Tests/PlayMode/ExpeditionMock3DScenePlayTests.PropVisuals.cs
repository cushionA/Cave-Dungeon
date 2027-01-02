#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator PropVisuals_DuplicateChestsKeepSeparateRewardsAcrossSlots()
        {
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            const string prefabPath = "Assets/MyAsset/Data/LongExpedition/LongExpeditionCache.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var placements = new GameObject("Chest placements");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(placements, _mock);
            placements.SetActive(false);
            placements.transform.position = knight.Motor.FeetPosition;
            const string firstId = "mock.visual.left", secondId = "mock.visual.right";
            // 同じ品目を別の個数で置き、品目だけをキーにした残数の混同も検出する。
            var first = Place(firstId, Vector3.left, 2);
            var second = Place(secondId, Vector3.right, 3);
            placements.SetActive(true);
            yield return null;
            int initial = Count();
            Assert.IsNotNull(GameManager.Saves.Save(1));
            Assert.IsTrue(first.TryInteract(knight));
            Assert.AreEqual(initial + 2, Count());
            Assert.IsFalse(first.TryInteract(knight));
            Assert.IsNotNull(GameManager.Saves.Save(0));
            Assert.IsTrue(second.TryInteract(knight));
            Assert.AreEqual(initial + 5, Count());

            Assert.IsTrue(GameManager.Saves.Load(1));
            yield return null;
            Assert.AreEqual(initial, Count());
            Assert.IsTrue(second.TryInteract(knight));
            Assert.AreEqual(initial + 3, Count());
            Assert.IsTrue(first.TryInteract(knight));
            Assert.AreEqual(initial + 5, Count());

            Assert.IsTrue(GameManager.Saves.Load(0));
            yield return null;
            Assert.AreEqual(initial + 2, Count());
            Assert.IsFalse(first.TryInteract(knight));
            Assert.IsTrue(second.TryInteract(knight));
            Assert.IsFalse(second.TryInteract(knight));
            Assert.AreEqual(initial + 5, Count());

            int Count() => GameManager.Inventory.GetCount(993, ItemCategory.Material);

            NpcInteraction3D Place(string id, Vector3 offset, int count)
            {
                var instance = Object.Instantiate(prefab, placements.transform, false);
                instance.transform.localPosition = offset;
                using var data = new SerializedObject(instance.GetComponent<WorldItemPickup3D>());
                data.FindProperty("placementId").stringValue = id;
                var row = data.FindProperty("items").GetArrayElementAtIndex(0);
                row.FindPropertyRelative("useConsumableDefinition").boolValue = false;
                row.FindPropertyRelative("itemId").intValue = 993;
                row.FindPropertyRelative("category").enumValueIndex = (int)ItemCategory.Material;
                row.FindPropertyRelative("count").intValue = count;
                data.ApplyModifiedPropertiesWithoutUndo();
                return instance.GetComponent<NpcInteraction3D>();
            }
        }

        [UnityTest]
        public IEnumerator PropVisuals_PartialLootAndFlagFollowTheSaveSlot()
        {
            yield return LoadMock();
            string path = AssetDatabase.GenerateUniqueAssetPath("Assets/PropVisuals.controller");
            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            try
            {
                controller.AddParameter("IsOpen", AnimatorControllerParameterType.Bool);
                controller.AddParameter("IsOn", AnimatorControllerParameterType.Bool);
                controller.layers[0].stateMachine.AddState("Idle");
                var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
                ItemEntry item = new() { itemId = 993, category = ItemCategory.Material, count = 2, maxStack = 1 };
                var chest = AddLoot(knight.Motor.FeetPosition, "mock.visual.partial", true, item);
                var pickup = chest.GetComponent<WorldItemPickup3D>();
                var model = new GameObject("Normal");
                model.transform.SetParent(chest.transform, false);
                Animator lid = model.AddComponent<Animator>();
                lid.runtimeAnimatorController = controller;
                var loot = new GameObject("LootAnchor");
                loot.transform.SetParent(model.transform, false);
                var station = new GameObject("Control");
                station.transform.SetParent(knight.transform, false);
                station.SetActive(false);
                var lever = station.AddComponent<Lever3D>();
                var signal = station.AddComponent<Animator>();
                signal.runtimeAnimatorController = controller;
                var flags = station.AddComponent<ExpeditionFlagState3D>();
                const string key = "mock.visual.relay";
                using (var state = new SerializedObject(flags))
                {
                    state.FindProperty("conditions").boxedValue = new FlagConditionSet(FlagConditionMode.All,
                        new FlagCondition(FlagConditionScope.Global, key));
                    Assert.NotNull(state.FindProperty("signalAnimator"));
                    state.FindProperty("signalAnimator").objectReferenceValue = signal;
                    state.ApplyModifiedPropertiesWithoutUndo();
                }
                lever.OnPulled.AddListener(() => flags.MarkGlobalFlag(key));
                chest.gameObject.SetActive(false);
                using (var data = new SerializedObject(pickup))
                {
                    data.FindProperty("availableVisual").objectReferenceValue = loot;
                    data.FindProperty("lidAnimator").objectReferenceValue = lid;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                chest.gameObject.SetActive(true);
                station.SetActive(true);
                yield return null;
                Assert.IsNotNull(GameManager.Saves.Save(1));
                Assert.IsFalse(lid.GetBool("IsOpen"));
                Assert.IsFalse(signal.GetBool("IsOn"));
                Assert.IsTrue(lever.TryPull(knight, false));
                yield return null;
                Assert.IsTrue(signal.GetBool("IsOn"));
                var inventory = GameManager.Inventory;
                int fill = InventoryManager.k_MaxSlotCount - inventory.ItemCount;
                Assert.AreEqual(fill, inventory.Add(994, ItemCategory.Material, fill, 1));
                Assert.IsFalse(chest.TryInteract(knight));
                Assert.IsFalse(lid.GetBool("IsOpen"));
                inventory.Remove(994, 1);
                Assert.IsTrue(chest.TryInteract(knight));
                Assert.IsTrue(lid.GetBool("IsOpen"));
                Assert.IsTrue(loot.activeSelf);
                Assert.IsNotNull(GameManager.Saves.Save(0));
                inventory.Remove(994, 1);
                Assert.IsTrue(chest.TryInteract(knight));
                Assert.IsFalse(loot.activeSelf);
                Assert.IsTrue(lid.GetBool("IsOpen"));
                Assert.IsFalse(chest.TryInteract(knight));
                // 見た目だけを交換し、空の状態から残数を再計算する。ID と items は触らない。
                chest.gameObject.SetActive(false);
                var rare = Object.Instantiate(model, chest.transform, false);
                rare.name = "Rare";
                Object.Destroy(model);
                lid = rare.GetComponent<Animator>();
                loot = rare.transform.Find("LootAnchor").gameObject;
                using (var data = new SerializedObject(pickup))
                {
                    data.FindProperty("availableVisual").objectReferenceValue = loot;
                    data.FindProperty("lidAnimator").objectReferenceValue = lid;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                chest.gameObject.SetActive(true);
                yield return null;
                Assert.IsTrue(lid.GetBool("IsOpen"));
                Assert.IsFalse(loot.activeSelf);
                Assert.IsFalse(chest.TryInteract(knight));
                Assert.IsTrue(GameManager.Saves.Load(1));
                yield return null;
                Assert.IsTrue(loot.activeSelf);
                Assert.IsFalse(lid.GetBool("IsOpen"));
                Assert.IsFalse(signal.GetBool("IsOn"));
                Assert.IsTrue(GameManager.Saves.Load(0));
                yield return null;
                Assert.IsTrue(lid.GetBool("IsOpen"));
                Assert.IsTrue(signal.GetBool("IsOn"));
                Assert.IsTrue(loot.activeSelf);
                Assert.AreEqual(1, GameManager.Inventory.GetCount(item.itemId, item.category));
            }
            finally { AssetDatabase.DeleteAsset(path); }
        }
    }
}
#endif
