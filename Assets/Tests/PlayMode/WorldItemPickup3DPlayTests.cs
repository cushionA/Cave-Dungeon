#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    [TestMustExpectAllLogs]
    public sealed class WorldItemPickup3DPlayTests
    {
        private GameObject _root;

        [UnityTearDown]
        public IEnumerator DestroyPickup()
        {
            Object.Destroy(_root);
            yield return null;
        }

        [Test]
        public void AuthoredPickup_WithoutItems_WarnsAndCannotBePickedUp()
        {
            SerializedObject pickup = CreatePickup("test-pickup", false, 0);
            AssertInvalidPickup(pickup, "items must contain at least one entry.");
        }

        [Test]
        public void AuthoredPickup_WithoutPersistentId_WarnsAndCannotBePickedUp()
        {
            SerializedObject pickup = CreatePickup(" ", false, 1);
            AssertInvalidPickup(pickup, "placementId is required when respawnOnAreaReload is disabled.");
        }

        [Test]
        public void AuthoredPickup_WithoutSelectedConsumableDefinition_WarnsWithRowAndCannotBePickedUp()
        {
            SerializedObject pickup = CreatePickup("test-pickup", false, 2);
            Row(pickup, 1).FindPropertyRelative("useConsumableDefinition").boolValue = true;
            AssertInvalidPickup(pickup, "items[1] requires a consumable definition.");
        }

        [Test]
        public void AuthoredPickup_WithInvalidItemCount_WarnsWithRowAndCannotBePickedUp()
        {
            SerializedObject pickup = CreatePickup("test-pickup", false, 1);
            Row(pickup, 0).FindPropertyRelative("count").intValue = 0;
            AssertInvalidPickup(pickup, "items[0] must use a valid category, a non-negative item ID, a positive count and a positive stack limit.");
        }

        [Test]
        public void AuthoredPickup_WithDuplicateItemKey_WarnsWithRowAndCannotBePickedUp()
        {
            SerializedObject pickup = CreatePickup("test-pickup", false, 2);
            Row(pickup, 1).FindPropertyRelative("itemId").intValue = 0;
            AssertInvalidPickup(pickup, "items[1] repeats category Consumable and item ID 0.");
        }

        [Test]
        public void AuthoredPickup_RespawningWithoutIdAndWithDirectItemFields_ActivatesWithoutWarning()
        {
            SerializedObject pickup = CreatePickup(string.Empty, true, 1);
            pickup.ApplyModifiedPropertiesWithoutUndo();
            _root.SetActive(true);
        }

        [Test]
        public void SpawnedDrop_WithoutAuthoredFields_ActivatesWithoutWarning()
        {
            WorldItemPickup3D pickup = WorldItemPickup3D.Spawn(SceneManager.GetActiveScene(), Vector3.zero,
                new ItemEntry { itemId = 0, category = ItemCategory.Consumable, count = 1, maxStack = 1 });
            Assert.That(pickup, Is.Not.Null);
            _root = pickup.gameObject;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AuthoredPickup_KeyItemWithDefaultZeroMaxStack_ActivatesWithoutWarning(bool isChest)
        {
            SerializedObject pickup = CreatePickup("test-key-pickup", false, 1);
            pickup.FindProperty("chest").boolValue = isChest;
            SerializedProperty row = Row(pickup, 0);
            row.FindPropertyRelative("itemId").intValue = 4301;
            row.FindPropertyRelative("category").enumValueIndex = (int)ItemCategory.KeyItem;
            row.FindPropertyRelative("count").intValue = 1;
            row.FindPropertyRelative("maxStack").intValue = 0;
            pickup.ApplyModifiedPropertiesWithoutUndo();
            _root.SetActive(true);
        }

        [Test]
        public void AuthoredPickup_KeyItemWithCountAboveOne_WarnsWithRowAndCannotBePickedUp()
        {
            SerializedObject pickup = CreatePickup("test-key-pickup", false, 1);
            SerializedProperty row = Row(pickup, 0);
            row.FindPropertyRelative("itemId").intValue = 4301;
            row.FindPropertyRelative("category").enumValueIndex = (int)ItemCategory.KeyItem;
            row.FindPropertyRelative("count").intValue = 2;
            row.FindPropertyRelative("maxStack").intValue = 1;
            AssertInvalidPickup(pickup, "items[0] cannot grant more than 1 of a single-acquisition item.");
        }

        private SerializedObject CreatePickup(string id, bool respawn, int itemCount)
        {
            _root = new GameObject("Authored pickup");
            _root.SetActive(false);
            SerializedObject pickup = new SerializedObject(_root.AddComponent<WorldItemPickup3D>());
            pickup.FindProperty("placementId").stringValue = id;
            pickup.FindProperty("respawnOnAreaReload").boolValue = respawn;
            pickup.FindProperty("items").arraySize = itemCount;
            for (int index = 0; index < itemCount; index++)
            {
                SerializedProperty row = Row(pickup, index);
                row.FindPropertyRelative("itemId").intValue = index;
                row.FindPropertyRelative("category").enumValueIndex = (int)ItemCategory.Consumable;
                row.FindPropertyRelative("count").intValue = 1;
                row.FindPropertyRelative("maxStack").intValue = 1;
            }
            return pickup;
        }

        private void AssertInvalidPickup(SerializedObject serialized, string expectedReason)
        {
            serialized.ApplyModifiedPropertiesWithoutUndo();
            LogAssert.Expect(LogType.Warning, $"WorldItemPickup3D on 'Authored pickup': {expectedReason}");
            _root.SetActive(true);
            Assert.That(((WorldItemPickup3D)serialized.targetObject).HasItems, Is.False);
            _root.SetActive(false);
            _root.SetActive(true);
        }

        private static SerializedProperty Row(SerializedObject pickup, int index) =>
            pickup.FindProperty("items").GetArrayElementAtIndex(index);
    }
}
#endif
