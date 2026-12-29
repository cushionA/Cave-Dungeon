using System.Collections.Generic;
using Game.Core;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class ExpeditionShopPanel3D : MonoBehaviour
    {
        [SerializeField] private ExpeditionItemPresentationCatalog3D itemPresentation;

        private enum MenuInputState { Active, Disabled, Released }

        private readonly List<(ExpeditionShopCatalog3D.Listing listing, VisualElement row, Label owned, Button buy, Button sell)> _rows = new();
        private UIDocument _document;
        private VisualElement _root;
        private VisualElement _overlay;
        private Label _balance;
        private Label _status;
        private VisualElement _buyback;
        private ExpeditionShop3D _shop;
        private ExpeditionShopCatalog3D _catalog;
        private CharacterActor3D _player;
        private ActorRef _owner;
        private PlayerInput _input;
        private InputActionMap _gameplayMap;
        private InputActionMap _menuMap;
        private MenuInputState _inputState;
        private SaveManager _saves;
        private FlagManager _flags;
        private System.IDisposable _currencyChanges;
        private bool _listingRefreshPending;
        private ulong _slotRevision;
        private ulong _loadRevision;

        private void Awake() => _document = GetComponent<UIDocument>();

        private void OnEnable() => InputSystem.onActionChange += ObserveInputMap;

        private void OnDisable()
        {
            InputSystem.onActionChange -= ObserveInputMap;
            Close();
        }

        private void LateUpdate()
        {
            if (_overlay == null) { return; }
            if (!CanTrade() || _overlay.parent != _root) { Close(); return; }
            if (_listingRefreshPending) { UpdateTotals(); }
        }

        internal bool TryOpen(ExpeditionShop3D shop, ExpeditionShopCatalog3D catalog, CharacterActor3D player)
        {
            if (_menuMap != null || !IsDocumentAvailable() || !player.TryGetComponent(out PlayerInput input)
                || !input.isActiveAndEnabled || !input.inputIsActive) { return false; }

            InputActionMap gameplay = input.actions?.FindActionMap("Player");
            InputActionMap menu = input.actions?.FindActionMap("UI");
            SaveManager saves = GameManager.Saves;
            if (gameplay == null || !gameplay.enabled || menu == null || !ReferenceEquals(gameplay, input.currentActionMap)
                || saves == null || saves.IsApplyingLoad || GameManager.Currency == null || GameManager.Inventory == null
                || GameManager.ShopBuyback == null || GameManager.InventoryFavorites == null
                || !HasValidListings(catalog)) { return false; }

            _shop = shop;
            _catalog = catalog;
            _player = player;
            _owner = player.Actor;
            _input = input;
            _gameplayMap = gameplay;
            _menuMap = menu;
            _inputState = MenuInputState.Active;
            _saves = saves;
            _flags = GameManager.Flags;
            _slotRevision = saves.ActiveSlotRevision;
            _loadRevision = saves.LoadRevision;
            GameManager.ShopBuyback.Synchronize(_slotRevision, _loadRevision);
            _root = _document.rootVisualElement;
            input.SwitchCurrentActionMap(menu.name);
            if (!CanTrade())
            {
                Close();
                return false;
            }

            BuildDocument();
            _currencyChanges = GameManager.Events.OnCurrencyChanged.Subscribe(change => UpdateBalance(change.newTotal));
            if (_flags != null) { _flags.Changed += ScheduleListingRefresh; }
            UpdateTotals();
            return true;
        }

        public void Close()
        {
            _currencyChanges?.Dispose();
            _currencyChanges = null;
            _overlay?.RemoveFromHierarchy();
            _root = _overlay = null;
            _balance = _status = null;
            _buyback = null;
            _rows.Clear();
            _shop = null;
            _catalog = null;
            _player = null;
            _owner = default;
            _saves = null;
            if (_flags != null) { _flags.Changed -= ScheduleListingRefresh; }
            _flags = null;
            _listingRefreshPending = false;

            PlayerInput input = _input;
            InputActionMap gameplay = _gameplayMap;
            InputActionMap menu = _menuMap;
            bool restoreInput = _inputState != MenuInputState.Released && menu != null && input != null
                && input.isActiveAndEnabled && ReferenceEquals(input.currentActionMap, menu);
            _input = null;
            _menuMap = _gameplayMap = null;
            _inputState = MenuInputState.Active;
            if (!restoreInput) { return; }
            if (input.inputIsActive && menu.enabled) { input.SwitchCurrentActionMap(gameplay.name); }
            else { input.currentActionMap = null; }
        }

        private bool IsDocumentAvailable() => isActiveAndEnabled && _document != null && _document.isActiveAndEnabled
            && _document.rootVisualElement?.panel != null;

        private bool CanTrade() => IsDocumentAvailable() && ReferenceEquals(_root, _document.rootVisualElement)
            && _inputState == MenuInputState.Active && _input != null && _input.isActiveAndEnabled
            && _input.inputIsActive && _menuMap.enabled
            && ReferenceEquals(_input.currentActionMap, _menuMap)
            && _saves != null && ReferenceEquals(_saves, GameManager.Saves) && !_saves.IsApplyingLoad
            && _slotRevision == _saves.ActiveSlotRevision && _loadRevision == _saves.LoadRevision
            && _shop != null && _player != null && _owner.IsValid && _owner == _player.Actor
            && _shop.IsAvailableTo(_player, _catalog);

        private void ObserveInputMap(object source, InputActionChange change)
        {
            if (_inputState == MenuInputState.Disabled && change == InputActionChange.ActionMapEnabled
                && _input != null && source is InputActionMap active && !ReferenceEquals(active, _menuMap)
                && ReferenceEquals(_input.currentActionMap, active))
            {
                _inputState = MenuInputState.Released;
                return;
            }
            if (change != InputActionChange.ActionMapDisabled || !ReferenceEquals(source, _menuMap)
                || _inputState == MenuInputState.Released) { return; }

            // マップ切替では、無効化通知より先に PlayerInput が現在のマップを外す。
            // 入力の一時停止は同じマップを保持するので、閉じるときに破棄できる。
            _inputState = _input != null && ReferenceEquals(_input.currentActionMap, _menuMap)
                ? MenuInputState.Disabled : MenuInputState.Released;
        }

        private static bool HasValidListings(ExpeditionShopCatalog3D catalog)
        {
            for (int i = 0; i < catalog.Count; i++)
            {
                if (catalog.GetListing(i).IsValid) { return true; }
            }
            return false;
        }

        private void BuildDocument()
        {
            VisualElement overlay = new VisualElement { name = "expedition-shop" };
            _overlay = overlay;
            overlay.style.position = Position.Absolute;
            overlay.style.left = overlay.style.right = overlay.style.top = overlay.style.bottom = 0f;
            overlay.style.alignItems = Align.Center;
            overlay.style.justifyContent = Justify.Center;
            overlay.style.backgroundColor = new Color(0.02f, 0.04f, 0.06f, 0.72f);
            overlay.RegisterCallback<NavigationCancelEvent>(evt =>
            {
                evt.StopPropagation();
                if (ReferenceEquals(_overlay, overlay)) { Close(); }
            });

            VisualElement frame = new VisualElement();
            frame.style.width = Length.Percent(88f);
            frame.style.maxWidth = 480f;
            frame.style.maxHeight = Length.Percent(84f);
            frame.style.paddingLeft = frame.style.paddingRight = frame.style.paddingTop = frame.style.paddingBottom = 12f;
            frame.style.backgroundColor = new Color(0.10f, 0.14f, 0.20f);
            frame.style.color = Color.white;

            VisualElement heading = new VisualElement();
            heading.style.flexDirection = FlexDirection.Row;
            heading.style.justifyContent = Justify.SpaceBetween;
            Label title = new Label("ショップ");
            title.style.fontSize = 18f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            heading.Add(title);
            Button close = new Button(() => { if (ReferenceEquals(_overlay, overlay)) { Close(); } })
                { name = "shop-close", text = "閉じる" };
            heading.Add(close);
            frame.Add(heading);
            _balance = new Label { name = "shop-balance" };
            frame.Add(_balance);
            _player.TryGetComponent(out PlayerCombatLoadout3D loadout);

            ScrollView listings = new ScrollView();
            listings.style.flexShrink = 1f;
            Button firstBuy = null;
            for (int i = 0; i < _catalog.Count; i++)
            {
                ExpeditionShopCatalog3D.Listing listing = _catalog.GetListing(i);
                if (!listing.IsValid) { continue; }

                VisualElement row = new VisualElement();
                row.style.marginTop = 8f;
                Label owned = new Label { name = $"shop-owned-{i}" };
                owned.style.whiteSpace = WhiteSpace.Normal;
                row.Add(owned);
                string details = listing.Consumable != null ? ExpeditionItemDisplay.DescribeConsumable(listing.Consumable)
                    : ExpeditionEquipmentDescription.FromLoadout(loadout, listing.Category, listing.ItemId);
                row.Add(new ExpeditionItemDisplay(itemPresentation, listing.Category, listing.ItemId, listing.DisplayName,
                    details ?? $"1枠の上限 {listing.MaxStack} 個"));
                VisualElement buttons = new VisualElement();
                buttons.style.flexDirection = FlexDirection.Row;
                Button buy = new Button(() => Trade(overlay, listing, sell: false))
                    { name = $"shop-buy-{i}", text = $"買う {listing.BuyPrice}" };
                buttons.Add(buy);
                if (CanPurchase(listing) && RemainingStock(listing) != 0) { firstBuy ??= buy; }
                Button sell = null;
                if (InventoryManager.CanSell(listing.Category))
                {
                    sell = new Button(() => Trade(overlay, listing, sell: true)) { name = $"shop-sell-{i}" };
                    buttons.Add(sell);
                }
                row.Add(buttons);
                _rows.Add((listing, row, owned, buy, sell));
                listings.Add(row);
            }
            _buyback = new VisualElement { name = "shop-buyback" };
            _buyback.style.marginTop = 8f;
            listings.Add(_buyback);
            frame.Add(listings);
            _status = new Label { name = "shop-status" };
            _status.style.whiteSpace = WhiteSpace.Normal;
            frame.Add(_status);
            overlay.Add(frame);
            _root.Add(overlay);
            Button focus = firstBuy ?? close;
            focus.schedule.Execute(() =>
            {
                if (ReferenceEquals(_overlay, overlay) && focus.panel != null) { focus.Focus(); }
            });
        }

        private void Trade(VisualElement overlay, in ExpeditionShopCatalog3D.Listing listing, bool sell)
        {
            if (!ReferenceEquals(_overlay, overlay)) { return; }
            if (!CanTrade() || overlay.parent != _root) { Close(); return; }
            if (!sell && !CanPurchase(listing))
            {
                _status.text = "購入条件を満たしていません";
                return;
            }

            CurrencyManager currency = GameManager.Currency;
            InventoryManager inventory = GameManager.Inventory;
            int before = currency.Balance;
            if (sell && GameManager.InventoryFavorites.IsFavorite(listing.Category, listing.ItemId))
            {
                _status.text = "お気に入りの品は売れません";
            }
            else if (sell)
            {
                _status.text = ShopLogic.TrySell(currency, inventory, GameManager.InventoryFavorites, GameManager.ShopBuyback, _shop.BuybackKey,
                    listing.ItemId, listing.Category, listing.BuyPrice, listing.SellPriceLimit) ? "売却しました" : "売却できる品がありません";
            }
            else if (ShopLogic.IsAlreadyOwnedUniqueItem(inventory, listing.ItemId, listing.Category))
            {
                _status.text = "すでに所持しています";
            }
            else if (RemainingStock(listing) == 0)
            {
                _status.text = "売り切れです";
            }
            else if (before < listing.BuyPrice)
            {
                _status.text = "所持金が足りません";
            }
            else
            {
                _status.text = ShopLogic.TryBuy(currency, inventory, GameManager.ShopStock, _shop.GetStockKey(listing),
                    listing.StockLimit, listing.ItemId, listing.Category, listing.BuyPrice, listing.MaxStack) ? "購入しました" : "所持品に空きがありません";
            }

            UpdateTotals();
            if (currency.Balance != before) { GameManager.Events.FireCurrencyChanged(currency.Balance - before, currency.Balance); }
        }

        private void BuyBack(VisualElement overlay, ShopBuyback.Entry entry)
        {
            if (!ReferenceEquals(_overlay, overlay)) { return; }
            if (!CanTrade() || overlay.parent != _root) { Close(); return; }

            CurrencyManager currency = GameManager.Currency;
            ShopBuyback buyback = GameManager.ShopBuyback;
            string key = _shop.BuybackKey;
            int index = buyback.IndexOf(key, entry);
            if (index < 0) { UpdateTotals(); return; }
            int row = buyback.Count(key) - 1 - index;
            int before = currency.Balance;
            BuybackResult result = ShopLogic.BuyBack(currency, GameManager.Inventory, buyback, key, index, MaxStackOf(entry));
            _status.text = result switch
            {
                BuybackResult.Bought => "買い戻しました",
                BuybackResult.NotEnoughFunds => "所持金が足りません",
                BuybackResult.NoSpace => "所持品に空きがありません",
                _ => string.Empty,
            };
            if (result != BuybackResult.Bought) { return; }
            UpdateTotals(row);
            if (currency.Balance != before) { GameManager.Events.FireCurrencyChanged(currency.Balance - before, currency.Balance); }
        }

        /// <summary>売った品の出品。名前と1枠の上限に使う。</summary>
        private bool TryFindListing(ShopBuyback.Entry entry, out ExpeditionShopCatalog3D.Listing found)
        {
            foreach ((ExpeditionShopCatalog3D.Listing listing, VisualElement _, Label _, Button _, Button _) in _rows)
            {
                if (listing.ItemId == entry.ItemId && listing.Category == entry.Category)
                {
                    found = listing;
                    return true;
                }
            }
            found = default;
            return false;
        }

        private int MaxStackOf(ShopBuyback.Entry entry)
            => TryFindListing(entry, out ExpeditionShopCatalog3D.Listing listing) ? listing.MaxStack : 1;

        private void RebuildBuyback(int removedRow)
        {
            ShopBuyback buyback = GameManager.ShopBuyback;
            string key = _shop.BuybackKey;
            int count = buyback.Count(key);
            Button focused = _buyback.focusController?.focusedElement as Button;
            ShopBuyback.Entry selected = focused != null && _buyback.Contains(focused)
                ? focused.userData as ShopBuyback.Entry : null;
            _buyback.Clear();
            _buyback.style.display = count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (count > 0)
            {
                Label heading = new Label("買い戻し");
                heading.style.unityFontStyleAndWeight = FontStyle.Bold;
                _buyback.Add(heading);
            }
            VisualElement overlay = _overlay;
            // 新しい順に並べる。買い戻したときだけ、同じ表示行か末尾へ移す。
            int nextRow = System.Math.Min(removedRow, count - 1);
            Button next = null;
            for (int i = 0; i < count; i++)
            {
                ShopBuyback.Entry entry = buyback.Get(key, count - 1 - i);
                string name = TryFindListing(entry, out ExpeditionShopCatalog3D.Listing listing) ? listing.DisplayName : "売った品";
                VisualElement row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.justifyContent = Justify.SpaceBetween;
                row.Add(new Label(name));
                Button buy = new Button(() => BuyBack(overlay, entry))
                    { name = $"shop-buyback-{i}", text = $"買い戻す {entry.Price}", userData = entry };
                if (removedRow >= 0 ? i == nextRow : ReferenceEquals(entry, selected)) { next = buy; }
                row.Add(buy);
                _buyback.Add(row);
            }
            if (removedRow >= 0 || selected != null) { (next ?? _overlay.Q<Button>("shop-close")).Focus(); }
        }

        private void ScheduleListingRefresh() => _listingRefreshPending = true;

        private bool CanPurchase(in ExpeditionShopCatalog3D.Listing listing)
            => listing.CanPurchase(_flags, _shop.gameObject.scene);

        private int RemainingStock(in ExpeditionShopCatalog3D.Listing listing)
            => GameManager.ShopStock.Remaining(_shop.GetStockKey(listing), listing.StockLimit);

        private void UpdateBalance(int balance)
        {
            _balance.text = $"所持金 {balance}";
            int room = int.MaxValue - balance;
            foreach ((ExpeditionShopCatalog3D.Listing listing, VisualElement _, Label _, Button _, Button sell) in _rows)
            {
                if (sell == null) { continue; }
                int price = ShopLogic.CalculateSellPrice(listing.BuyPrice, listing.SellPriceLimit);
                sell.text = price > room ? $"売る {room}（所持金上限）" : $"売る {price}";
            }
        }

        private void UpdateTotals(int removedBuybackRow = -1)
        {
            _listingRefreshPending = false;
            UpdateBalance(GameManager.Currency.Balance);
            InventoryManager inventory = GameManager.Inventory;
            RebuildBuyback(removedBuybackRow);
            foreach ((ExpeditionShopCatalog3D.Listing listing, VisualElement row, Label owned, Button buy, Button _) in _rows)
            {
                int count = inventory.GetCount(listing.ItemId, listing.Category);
                bool canPurchase = CanPurchase(listing);
                bool canSellOwned = count > 0 && InventoryManager.CanSell(listing.Category);
                int stock = RemainingStock(listing);
                owned.text = stock < 0 ? $"{listing.DisplayName}　所持 {count}"
                    : $"{listing.DisplayName}　所持 {count}　在庫 {stock}";
                buy.SetEnabled(stock != 0);
                buy.style.display = canPurchase ? DisplayStyle.Flex : DisplayStyle.None;
                row.style.display = canPurchase || canSellOwned ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }
    }
}
