#if UNITY_EDITOR
using System.Collections;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionFastTravel3DPlayTests
    {
        [UnityTest]
        public IEnumerator AltarStorage_CannotMoveThePotionInUseEvenAfterTheBeltChanges()
        {
            var use = _knight.gameObject.AddComponent<PlayerItemUse3D>();
            var item = AssetDatabase.LoadAssetAtPath<ConsumableDefinition>("Assets/MyAsset/Data/PLACEHOLDER_HealingDraught3D.asset");
            Assert.IsNotNull(item);
            SetField(use, "items", new[] { item });
            Assert.AreEqual(1, GameManager.Inventory.Add(item.ItemId, ItemCategory.Consumable, 1, item.MaxStack));
            Assert.IsTrue(GameManager.ConsumableBelt.TryAssign(0, item.ItemId));
            StandAt(s_Home);
            Assert.IsTrue(_travel.TryOpen(_home));
            yield return null;
            VisualElement root = _document.rootVisualElement;
            Submit(root.Q<Button>("altar-storage"));
            Button potion = root.Q<Button>("storage-deposit-Consumable-4101");
            Assert.That(potion.text, Does.Contain(item.DisplayName));
            Submit(potion);
            Assert.IsTrue(use.TryUseActive(out long action));
            Assert.IsTrue(GameManager.ConsumableBelt.TryClear(0));
            Submit(root.Q<Button>("storage-transfer"));
            Assert.AreEqual(1, GameManager.Inventory.GetConsumableCount(item.ItemId));
            Assert.AreEqual(0, GameManager.Storage.ItemCount);
            GameManager.Actions.Execution.Cancel(action, force: true);
        }

        [UnityTest]
        public IEnumerator AltarStorage_MovesSelectedQuantityAndReturnsToTheAltarWithoutSaving()
        {
            InventoryManager bag = GameManager.Inventory;
            Assert.AreEqual(5, bag.Add(4103, ItemCategory.Consumable, 5, 3));
            Assert.AreEqual(1, bag.Add(4103, ItemCategory.Weapon, 1, 1));
            StandAt(s_Home);
            Assert.IsTrue(_travel.TryOpen(_home));
            yield return null;
            ulong revision = GameManager.Saves.ActiveSlotContentRevision;
            VisualElement root = _document.rootVisualElement;
            Submit(root.Q<Button>("altar-storage"));
            yield return null;
            Assert.IsNull(root.Q<Button>("storage-deposit-Weapon-4103"));
            Submit(root.Q<Button>("storage-deposit-Consumable-4103"));
            yield return null;
            Button amount = root.Q<Button>("storage-transfer");
            Assert.AreSame(amount, root.focusController.focusedElement);
            using (NavigationMoveEvent right = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Right))
            {
                right.target = amount;
                amount.SendEvent(right);
            }
            Submit(amount);
            Assert.AreEqual(3, bag.GetConsumableCount(4103));
            Assert.AreEqual(1, bag.GetCount(4103, ItemCategory.Weapon));
            Submit(root.Q<Button>("storage-switch"));
            Submit(root.Q<Button>("storage-withdraw-Consumable-4103"));
            Submit(root.Q<Button>("storage-transfer-all"));
            Assert.AreEqual(5, bag.GetConsumableCount(4103));
            Assert.AreEqual(0, GameManager.Storage.ItemCount);
            Submit(root.Q<Button>("fast-travel-close"));
            yield return null;
            Assert.AreSame(root.Q<Button>("altar-storage"), root.focusController.focusedElement);
            Assert.AreEqual(revision, GameManager.Saves.ActiveSlotContentRevision);
            Assert.AreEqual("UI", _input.currentActionMap?.name);
            Submit(root.Q<Button>("fast-travel-close"));
            Assert.AreEqual("Player", _input.currentActionMap?.name);
        }

        [UnityTest]
        public IEnumerator AltarStorage_CancelDiscardsQuantityAndAStaleSlotCannotTransfer()
        {
            Assert.AreEqual(2, GameManager.Inventory.Add(52, ItemCategory.Material, 2, 9));
            StandAt(s_Home);
            Assert.IsTrue(_travel.TryOpen(_home));
            yield return null;
            VisualElement root = _document.rootVisualElement;
            Submit(root.Q<Button>("altar-storage"));
            Submit(root.Q<Button>("storage-deposit-Material-52"));
            Button transfer = root.Q<Button>("storage-transfer");
            using (NavigationCancelEvent cancel = NavigationCancelEvent.GetPooled())
            {
                cancel.target = transfer;
                transfer.SendEvent(cancel);
            }
            Assert.AreEqual(2, GameManager.Inventory.GetCount(52, ItemCategory.Material));
            Submit(root.Q<Button>("storage-deposit-Material-52"));
            GameManager.Saves.SetActiveSlot(2);
            Submit(root.Q<Button>("storage-transfer-all"));
            Assert.AreEqual(2, GameManager.Inventory.GetCount(52, ItemCategory.Material));
            Assert.AreEqual(0, GameManager.Storage.ItemCount);
        }
    }
}
#endif
