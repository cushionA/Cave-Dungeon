using System;
using System.Collections.Generic;
using Game.Core;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionFastTravel3D
    {
        private bool _withdrawing;
        private ItemEntry _storageChoice;

        private void OpenStorage()
        {
            if (!IsOpen || IsTraveling || !HasOpenSession()) { return; }
            _withdrawing = false;
            _close.text = "戻る";
            ShowStorageItems();
        }

        private bool TryBackFromStorage()
        {
            if (_contents?.Q<Button>("storage-transfer") != null)
            {
                ShowStorageItems(StorageRowName(_storageChoice));
                return true;
            }
            if (_contents?.Q<Button>("storage-switch") == null) { return false; }
            RenderMenu(string.Empty);
            FocusStorageRow(_contents.Q<Button>("altar-storage"));
            return true;
        }

        private string StorageRowName(ItemEntry item) =>
            $"storage-{(_withdrawing ? "withdraw" : "deposit")}-{item.category}-{item.itemId}";

        private Button StorageButton(string id, string text, Action clicked)
        {
            var button = new Button(clicked) { name = id, text = text };
            button.AddToClassList("expedition-menu-button");
            button.style.minHeight = 32;
            button.style.flexShrink = 0;
            button.style.whiteSpace = WhiteSpace.Normal;
            _contents.Add(button);
            return button;
        }

        private static void FocusStorageRow(Button button)
        {
            button.schedule.Execute(() =>
            {
                button.Focus();
                button.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(button);
            });
        }

        private string StorageItemName(ItemEntry item)
        {
            if (item.category == ItemCategory.Consumable && _knight.TryGetComponent(out PlayerItemUse3D use))
            {
                foreach (ConsumableDefinition definition in use.Items)
                {
                    if (definition != null && definition.ItemId == item.itemId
                        && !string.IsNullOrWhiteSpace(definition.DisplayName)) { return definition.DisplayName; }
                }
            }
            return $"{ExpeditionItemDisplay.CategoryName(item.category)} #{item.itemId}";
        }

        private void ShowStorageItems(string focusName = null, string message = null)
        {
            _contents.Clear();
            InventoryManager bag = GameManager.Inventory;
            ExpeditionStorage storage = GameManager.Storage;
            string action = _withdrawing ? "引き出す" : "預ける";
            _discoveryProgress.text = $"倉庫　{action}　所持枠 {bag.RegularSlotCount}/{InventoryManager.k_MaxSlotCount}";
            Button switchList = StorageButton("storage-switch", _withdrawing ? "預け入れに切り替える" : "引き出しに切り替える", () =>
            {
                _withdrawing = !_withdrawing;
                ShowStorageItems();
            });

            // 同じ番号でも素材と消耗品は別の品。スタックは品ごとにまとめて表示する。
            var seen = new HashSet<(ItemCategory, int)>();
            int rows = _withdrawing ? storage.ItemCount : bag.ItemCount;
            Button first = null;
            for (int i = 0; i < rows; i++)
            {
                ItemEntry item = _withdrawing ? storage.GetEntry(i) : bag.GetEntry(i);
                if (item.count <= 0 || item.itemId < 0 || !ExpeditionStorage.Accepts(item.category)
                    || !seen.Add((item.category, item.itemId))) { continue; }

                int held = bag.GetCount(item.itemId, item.category);
                int stored = storage.GetCount(item.itemId, item.category);
                string text = $"{StorageItemName(item)}　所持 {held}　倉庫 {stored}";
                Button row = StorageButton(StorageRowName(item), text, () => ChooseStorageQuantity(item));
                first ??= row;
            }
            _status.text = message ?? (first != null ? "消耗品と素材を移せます。"
                : _withdrawing ? "倉庫は空です。" : "預けられる消耗品や素材がありません。");
            Button focus = focusName != null ? _contents.Q<Button>(focusName) : null;
            FocusStorageRow(focus ?? first ?? switchList);
        }

        private void ChooseStorageQuantity(ItemEntry item)
        {
            if (!IsOpen || IsTraveling || !HasOpenSession()) { return; }
            int available = _withdrawing ? GameManager.Storage.GetCount(item.itemId, item.category)
                : GameManager.Inventory.GetCount(item.itemId, item.category);
            if (available == 0) { ShowStorageItems(); return; }
            _storageChoice = item;
            _contents.Clear();
            string action = _withdrawing ? "引き出す" : "預ける";
            _discoveryProgress.text = $"{StorageItemName(item)}　×{available}";
            int amount = 1;
            Button confirm = StorageButton("storage-transfer", $"1個{action}", () => MoveStorageItems(item, amount));
            if (available > 1)
            {
                void Adjust(int change)
                {
                    if (change < 0 ? amount <= 1 : amount >= available) { return; }
                    amount += change;
                    confirm.text = $"{amount}個{action}";
                }
                confirm.RegisterCallback<NavigationMoveEvent>(evt =>
                {
                    if (evt.direction is not (NavigationMoveEvent.Direction.Left or NavigationMoveEvent.Direction.Right)) { return; }
                    Adjust(evt.direction == NavigationMoveEvent.Direction.Left ? -1 : 1);
                    confirm.focusController.IgnoreEvent(evt);
                    evt.StopPropagation();
                });
                StorageButton("storage-decrease", "数量を減らす　−1", () => Adjust(-1));
                StorageButton("storage-increase", "数量を増やす　＋1", () => Adjust(1));
                StorageButton("storage-transfer-all", $"すべて{action}（{available}個）", () => MoveStorageItems(item, available));
            }
            _status.text = available > 1 ? "左右で個数を選び、決定で移します。" : "決定で移します。";
            FocusStorageRow(confirm);
        }

        private void MoveStorageItems(ItemEntry item, int count)
        {
            if (!IsOpen || IsTraveling || !HasOpenSession()) { return; }
            string focus = StorageRowName(item);
            if (!_withdrawing && item.category == ItemCategory.Consumable
                && GameManager.Actions?.IsConsumablePending(item.itemId) == true)
            {
                ShowStorageItems(focus, "使用中の消耗品は預けられません。");
                return;
            }

            int moved = _withdrawing ? GameManager.Storage.Withdraw(item.itemId, item.category, count)
                : GameManager.Storage.Deposit(item.itemId, item.category, count);
            string message = moved > 0
                ? $"{StorageItemName(item)}を{moved}個{(_withdrawing ? "引き出しました" : "預けました")}。"
                : "移動できませんでした。";
            if (_withdrawing && moved < count && GameManager.Storage.GetCount(item.itemId, item.category) > 0)
            {
                message += "所持枠がいっぱいです。残りは倉庫にあります。";
            }
            ShowStorageItems(focus, message);
        }
    }
}
