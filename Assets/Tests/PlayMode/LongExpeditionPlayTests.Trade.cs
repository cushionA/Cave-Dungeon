#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator Trade_RegionalMerchants_KeepSeparateStockOnReentry()
        {
            PlayerInput input = _knight.GetComponent<PlayerInput>();
            input.SwitchCurrentActionMap("Player");
            GameManager.Currency.Add(100);
            int previous = 0;
            foreach (var (index, item, category, price, stock) in new[]
            {
                (34, 4101, ItemCategory.Consumable, 15, 3),
                (46, 4102, ItemCategory.Consumable, 14, 3),
                (54, 4244, ItemCategory.CompanionMagic, 20, 1),
                (66, 4101, ItemCategory.Consumable, 6, 2),
                (34, 4101, ItemCategory.Consumable, 15, 2)
            })
            {
                yield return LoadReach(index);
                Scene scene = SceneManager.GetSceneByPath(Reach(index));
                PlaceAt((index - 1) * k_Length + 27, 5);
                if (previous != 0) { yield return UnloadReach(previous); }
                previous = index;
                float distance = float.PositiveInfinity;
                Assert.IsTrue(NpcInteraction3D.TryFindStreamedNpc(_knight, ref distance, out NpcInteraction3D npc), scene.name);
                Assert.AreEqual(InteractionType.Shop, npc.InteractionType);
                Assert.AreEqual(scene, npc.gameObject.scene);
                Assert.IsTrue(npc.TryInteract(_knight), scene.name);
                Assert.AreEqual("UI", input.currentActionMap.name);
                ExpeditionShopPanel3D panel = All<ExpeditionShopPanel3D>(scene).Single();
                VisualElement shop = panel.GetComponent<UIDocument>().rootVisualElement.Q("expedition-shop");
                Assert.IsNotNull(shop, scene.name);
                Label row = shop.Q<Label>("shop-owned-0");
                Assert.That(row.text, Does.EndWith($"在庫 {stock}"), scene.name);
                int balance = GameManager.Currency.Balance;
                int owned = GameManager.Inventory.GetCount(item, category);
                Button buy = shop.Q<Button>("shop-buy-0");
                using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
                submit.target = buy;
                buy.SendEvent(submit);
                Assert.AreEqual(balance - price, GameManager.Currency.Balance, scene.name);
                Assert.AreEqual(owned + 1, GameManager.Inventory.GetCount(item, category), scene.name);
                Assert.That(row.text, Does.EndWith($"在庫 {stock - 1}"), scene.name);
                Assert.AreEqual(stock > 1, buy.enabledSelf);
                panel.Close();
                Assert.AreEqual("Player", input.currentActionMap.name);
            }
        }
    }
}
#endif
