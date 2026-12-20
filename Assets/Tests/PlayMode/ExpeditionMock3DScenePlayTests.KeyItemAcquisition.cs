#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private const float k_KeyTestPickupOffsetMeters = 0.45f;
        private const float k_KeyTestFarOffsetMeters = 12f;
        private const int k_AlertPollFrames = 15;

        [UnityTest]
        public IEnumerator KeyItemPlacements_WhenRegularInventoryIsFull_CollectSaveAndRestoreFromFloorAndChest()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            yield return new WaitForFixedUpdate();

            const int floorKeyId = 4311;
            const int chestKeyId = 4312;
            const int potionId = 4101;
            const int potionGrantCount = 2;
            const int potionStackLimit = 99;
            const int fillerId = 8910;
            const string floorPlacementId = "expedition.mock.floor-key";
            const string chestPlacementId = "expedition.mock.chest-key-and-supply";
            const string fullMessage = "所持品に空きがありません。";

            ItemEntry floorKey = new ItemEntry { itemId = floorKeyId, category = ItemCategory.KeyItem, count = 1, maxStack = 1 };
            ItemEntry chestKey = new ItemEntry { itemId = chestKeyId, category = ItemCategory.KeyItem, count = 1, maxStack = 1 };
            ItemEntry potion = new ItemEntry
            {
                itemId = potionId,
                category = ItemCategory.Consumable,
                count = potionGrantCount,
                maxStack = potionStackLimit,
            };

            InventoryManager inventory = GameManager.Inventory;
            int neededPotions = potionStackLimit - inventory.GetConsumableCount(potionId);
            if (neededPotions > 0)
            {
                Assert.That(
                    inventory.Add(potionId, ItemCategory.Consumable, neededPotions, potionStackLimit),
                    Is.EqualTo(neededPotions));
            }

            int emptyRegularSlots = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount;
            Assert.That(
                inventory.Add(fillerId, ItemCategory.Material, emptyRegularSlots, 1),
                Is.EqualTo(emptyRegularSlots));
            Assert.That(inventory.RegularSlotCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));

            Vector3 floorPosition = knight.Motor.FeetPosition + Vector3.right * k_KeyTestPickupOffsetMeters;
            Vector3 chestPosition = knight.Motor.FeetPosition + Vector3.left * k_KeyTestFarOffsetMeters;
            NpcInteraction3D floorPickup = CreateKeyPickupWithVisual(
                floorPosition,
                floorPlacementId,
                isChest: false,
                useDefaultZeroKeyMaxStack: true,
                out GameObject floorVisual,
                out UnityEvent floorCompleted,
                floorKey);
            NpcInteraction3D chestPickup = CreateKeyPickupWithVisual(
                chestPosition,
                chestPlacementId,
                isChest: true,
                useDefaultZeroKeyMaxStack: false,
                out GameObject chestVisual,
                out UnityEvent chestCompleted,
                chestKey,
                potion);

            int floorCompletions = 0;
            int chestCompletions = 0;
            floorCompleted.AddListener(() => floorCompletions++);
            chestCompleted.AddListener(() => chestCompletions++);

            Assert.That(floorPickup.InteractionType, Is.EqualTo(InteractionType.ItemPickup));
            Assert.That(floorPickup.CanInteract(knight.Actor.Hash), Is.True);
            Assert.That(floorVisual.activeInHierarchy, Is.True);

            yield return HoldPickupKey(keyboard);
            Assert.That(inventory.GetCount(floorKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
            Assert.That(inventory.RegularSlotCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));
            Assert.That(GameManager.WorldItems.GetRemaining(floorPlacementId, floorKey), Is.Zero);
            Assert.That(floorVisual.activeInHierarchy, Is.False);
            Assert.That(floorPickup.CanInteract(knight.Actor.Hash), Is.False);
            Assert.That(floorCompletions, Is.EqualTo(1));
            Assert.That(HasPickupAlert(fullMessage), Is.False);

            chestPickup.transform.position = knight.Motor.FeetPosition + Vector3.forward * k_KeyTestPickupOffsetMeters;
            Assert.That(chestPickup.InteractionType, Is.EqualTo(InteractionType.Chest));
            Assert.That(chestPickup.CanInteract(knight.Actor.Hash), Is.True);
            Assert.That(chestVisual.activeInHierarchy, Is.True);

            yield return HoldPickupKey(keyboard);
            Assert.That(inventory.GetCount(chestKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
            Assert.That(inventory.GetConsumableCount(potionId), Is.EqualTo(potionStackLimit));
            Assert.That(GameManager.WorldItems.GetRemaining(chestPlacementId, chestKey), Is.Zero);
            Assert.That(GameManager.WorldItems.GetRemaining(chestPlacementId, potion), Is.EqualTo(potionGrantCount));
            Assert.That(chestVisual.activeInHierarchy, Is.True);
            Assert.That(chestPickup.CanInteract(knight.Actor.Hash), Is.True);
            Assert.That(chestCompletions, Is.Zero);
            Assert.That(HasPickupAlert(fullMessage), Is.False);

            yield return HoldPickupKey(keyboard);
            for (int frame = 0; frame < k_AlertPollFrames && !HasPickupAlert(fullMessage); frame++)
            {
                yield return null;
            }
            Assert.That(HasPickupAlert(fullMessage), Is.True);

            SaveDataStore store = new SaveDataStore(_saveDirectory);
            Assert.That(store.TryWriteToDisk(GameManager.Saves.Save(0)), Is.True);

            GameManager.Saves.SetSlotData(1, new SaveSlotData(1));
            Assert.That(GameManager.Saves.Load(1), Is.True);
            yield return null;
            Assert.That(inventory.GetCount(floorKeyId, ItemCategory.KeyItem), Is.Zero);
            Assert.That(inventory.GetCount(chestKeyId, ItemCategory.KeyItem), Is.Zero);
            Assert.That(floorVisual.activeInHierarchy, Is.True);
            Assert.That(chestVisual.activeInHierarchy, Is.True);
            Assert.That(floorPickup.CanInteract(knight.Actor.Hash), Is.True);

            GameManager.Saves.SetSlotData(0, store.ReadFromDisk(0));
            Assert.That(GameManager.Saves.Load(0), Is.True);
            yield return null;
            Assert.That(inventory.RegularSlotCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));
            Assert.That(inventory.GetCount(floorKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
            Assert.That(inventory.GetCount(chestKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
            Assert.That(floorVisual.activeInHierarchy, Is.False);
            Assert.That(floorPickup.CanInteract(knight.Actor.Hash), Is.False);
            Assert.That(chestVisual.activeInHierarchy, Is.True);
            Assert.That(chestPickup.CanInteract(knight.Actor.Hash), Is.True);

            Assert.That(inventory.Remove(fillerId, 1), Is.EqualTo(1));
            yield return HoldPickupKey(keyboard);
            Assert.That(inventory.GetConsumableCount(potionId), Is.EqualTo(potionStackLimit + potionGrantCount));
            Assert.That(inventory.GetCount(chestKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
            Assert.That(GameManager.WorldItems.GetRemaining(chestPlacementId, potion), Is.Zero);
            Assert.That(chestVisual.activeInHierarchy, Is.False);
            Assert.That(chestPickup.CanInteract(knight.Actor.Hash), Is.False);
            Assert.That(chestCompletions, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator KeyItemPlacements_WhenKeyIsAlreadyOwnedAndInventoryIsFull_ShowsOwnedAlertOnFloorAndCompletesChest()
        {
            _pickupDevices = new ProjectWideInputTestFixture();
            _pickupDevices.Setup();
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            yield return LoadMock();

            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            ConfigurePickupKeyboard(knight, keyboard, mouse);
            yield return new WaitForFixedUpdate();

            const int ownedKeyId = 4319;
            const int fillerId = 8920;
            const string floorPlacementId = "expedition.mock.owned-floor-key";
            const string chestPlacementId = "expedition.mock.owned-chest-key";
            const string ownedMessage = "すでに所持しています。";
            const string fullMessage = "所持品に空きがありません。";
            ItemEntry keyItem = new ItemEntry { itemId = ownedKeyId, category = ItemCategory.KeyItem, count = 1, maxStack = 1 };

            InventoryManager inventory = GameManager.Inventory;
            Assert.That(inventory.Add(ownedKeyId, ItemCategory.KeyItem, 1, 1), Is.EqualTo(1));
            int emptyRegularSlots = InventoryManager.k_MaxSlotCount - inventory.RegularSlotCount;
            Assert.That(
                inventory.Add(fillerId, ItemCategory.Material, emptyRegularSlots, 1),
                Is.EqualTo(emptyRegularSlots));
            Assert.That(inventory.RegularSlotCount, Is.EqualTo(InventoryManager.k_MaxSlotCount));

            NpcInteraction3D floorPickup = CreateKeyPickupWithVisual(
                knight.Motor.FeetPosition + Vector3.right * k_KeyTestPickupOffsetMeters,
                floorPlacementId,
                isChest: false,
                useDefaultZeroKeyMaxStack: false,
                out GameObject floorVisual,
                out UnityEvent _,
                keyItem);
            NpcInteraction3D chestPickup = CreateKeyPickupWithVisual(
                knight.Motor.FeetPosition + Vector3.left * k_KeyTestFarOffsetMeters,
                chestPlacementId,
                isChest: true,
                useDefaultZeroKeyMaxStack: false,
                out GameObject chestVisual,
                out UnityEvent chestCompleted,
                keyItem);
            int chestCompletions = 0;
            chestCompleted.AddListener(() => chestCompletions++);

            yield return HoldPickupKey(keyboard);
            for (int frame = 0; frame < k_AlertPollFrames && !HasPickupAlert(ownedMessage); frame++)
            {
                yield return null;
            }
            Assert.That(HasPickupAlert(ownedMessage), Is.True);
            Assert.That(HasPickupAlert(fullMessage), Is.False);
            Assert.That(inventory.GetCount(ownedKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
            Assert.That(GameManager.WorldItems.GetRemaining(floorPlacementId, keyItem), Is.EqualTo(1));
            Assert.That(floorVisual.activeInHierarchy, Is.True);
            Assert.That(floorPickup.CanInteract(knight.Actor.Hash), Is.True);

            floorPickup.gameObject.SetActive(false);
            chestPickup.transform.position = knight.Motor.FeetPosition + Vector3.forward * k_KeyTestPickupOffsetMeters;
            Assert.That(chestPickup.CanInteract(knight.Actor.Hash), Is.True);

            yield return HoldPickupKey(keyboard);
            Assert.That(inventory.GetCount(ownedKeyId, ItemCategory.KeyItem), Is.EqualTo(1));
            Assert.That(GameManager.WorldItems.GetRemaining(chestPlacementId, keyItem), Is.Zero);
            Assert.That(chestVisual.activeInHierarchy, Is.False);
            Assert.That(chestPickup.CanInteract(knight.Actor.Hash), Is.False);
            Assert.That(chestCompletions, Is.EqualTo(1));
        }

        private NpcInteraction3D CreateKeyPickupWithVisual(
            Vector3 position,
            string placementId,
            bool isChest,
            bool useDefaultZeroKeyMaxStack,
            out GameObject visual,
            out UnityEvent onInteracted,
            params ItemEntry[] entries)
        {
            GameObject root = new GameObject(placementId);
            root.SetActive(false);
            SceneManager.MoveGameObjectToScene(root, _mock);
            root.transform.position = position;

            visual = new GameObject("Available loot");
            visual.transform.SetParent(root.transform, worldPositionStays: false);

            WorldItemPickup3D pickup = root.AddComponent<WorldItemPickup3D>();
            SerializedObject serialized = new SerializedObject(pickup);
            serialized.FindProperty("placementId").stringValue = placementId;
            serialized.FindProperty("chest").boolValue = isChest;
            serialized.FindProperty("respawnOnAreaReload").boolValue = false;
            serialized.FindProperty("availableVisual").objectReferenceValue = visual;
            SerializedProperty grants = serialized.FindProperty("items");
            grants.arraySize = entries.Length;
            for (int index = 0; index < entries.Length; index++)
            {
                SerializedProperty row = grants.GetArrayElementAtIndex(index);
                row.FindPropertyRelative("itemId").intValue = entries[index].itemId;
                row.FindPropertyRelative("category").enumValueIndex = (int)entries[index].category;
                row.FindPropertyRelative("count").intValue = entries[index].count;
                int serializedMaxStack = useDefaultZeroKeyMaxStack && entries[index].category == ItemCategory.KeyItem
                    ? 0
                    : entries[index].maxStack;
                row.FindPropertyRelative("maxStack").intValue = serializedMaxStack;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            root.SetActive(true);

            NpcInteraction3D interaction = root.GetComponent<NpcInteraction3D>();
            FieldInfo eventField = typeof(NpcInteraction3D).GetField(
                "onInteracted",
                BindingFlags.Instance | BindingFlags.NonPublic);
            onInteracted = (UnityEvent)eventField.GetValue(interaction);
            return interaction;
        }
    }
}
#endif
