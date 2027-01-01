using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private static GameObject s_TradeStall;

        private static void PrepareTrade(Scene mock)
        {
            // 野営地を離れても開閉と入力復帰が同じ区画で完結するよう、店と画面を対で保存する。
            s_TradeStall = Module("LongExpeditionStall", root =>
            {
                GameObject merchant = Object.Instantiate(EventSource<ExpeditionShop3D>(mock,
                    "[PLACEHOLDER] Expedition mock merchant"), root.transform);
                merchant.name = "[PLACEHOLDER] Travelling merchant";
                merchant.transform.localPosition = Vector3.zero;
                SetWorldSign(merchant, "SHOP");
                GameObject panel = Object.Instantiate(EventSource<ExpeditionShopPanel3D>(mock,
                    "Expedition mock shop panel"), root.transform);
                panel.name = "Travelling merchant panel";
                ExpeditionShop3D shop = merchant.GetComponent<ExpeditionShop3D>();
                Set(shop, "panel", panel.GetComponent<ExpeditionShopPanel3D>());
                Set(shop, "catalog", null);
                Set(merchant.GetComponent<NpcInteraction3D>(), "interactionRadius", 2.5f);

                for (int side = -1; side <= 1; side += 2)
                {
                    Part(root, "Pole", new Vector3(side * 1.25f, 1.4f, .48f), new Vector3(.13f, 2.8f, .13f), Stone);
                    Part(root, "Lantern", new Vector3(side * 1.25f, 2f, -.43f), new Vector3(.34f, .65f, .34f), Gold);
                }
                for (int i = -2; i <= 2; i++)
                {
                    Part(root, "Awning", new Vector3(i * .65f, 2.75f, 0), new Vector3(.65f, .23f, 1.85f),
                        i % 2 == 0 ? Red : Gold);
                }
            });
        }

        private static void AddTrade(int index, Vector3 position)
        {
            string prompt = index switch
            {
                34 => "魚市場の薬売りと取引する",
                46 => "灯台の火薬商と取引する",
                54 => "水路の武具商と取引する",
                66 => "観測隊の特価品を見る",
                _ => null
            };
            if (prompt == null) { return; }

            GameObject stall = Place(s_TradeStall, position, Vector3.forward);
            ExpeditionShop3D shop = stall.GetComponentInChildren<ExpeditionShop3D>();
            Set(shop, "storeId", $"long-expedition.{index:00}.merchant");
            Set(shop, "catalog", TradeCatalog(index));
            Set(shop.GetComponent<NpcInteraction3D>(), "interactionPrompt", prompt);
        }

        private static ExpeditionShopCatalog3D TradeCatalog(int index)
        {
            // 再生成しても調整した価格や在庫数、セーブに使う listingId を維持する。
            string path = $"{k_Kit}Reach{index:00}Shop.asset";
            ExpeditionShopCatalog3D catalog = AssetDatabase.LoadAssetAtPath<ExpeditionShopCatalog3D>(path);
            if (catalog != null) { return catalog; }
            catalog = ScriptableObject.CreateInstance<ExpeditionShopCatalog3D>();
            using SerializedObject data = new(catalog);
            SerializedProperty rows = data.FindProperty("listings");
            void Offer(int price, int stock, ConsumableDefinition item)
                => Add(item.ItemId, ItemCategory.Consumable, item.DisplayName, price, stock, item);
            void Add(int id, ItemCategory category, string name, int price, int stock = 1, ConsumableDefinition item = null)
            {
                int slot = rows.arraySize;
                rows.arraySize = slot + 1;
                SerializedProperty row = rows.GetArrayElementAtIndex(slot);
                row.boxedValue = new ExpeditionShopCatalog3D.Listing(id, category, name, price, item != null ? item.MaxStack : 1);
                row.FindPropertyRelative("hasLimitedStock").boolValue = true;
                row.FindPropertyRelative("listingId").stringValue = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                row.FindPropertyRelative("stockLimit").intValue = stock;
                if (item == null) { return; }
                row.FindPropertyRelative("useConsumableDefinition").boolValue = true;
                row.FindPropertyRelative("consumable").objectReferenceValue = item;
                row.FindPropertyRelative("sellPriceLimit").intValue = 1;
            }

            ConsumableDefinition medicine = AssetDatabase.LoadAssetAtPath<ConsumableDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_HealingDraught3D.asset");
            ConsumableDefinition reserve = AssetDatabase.LoadAssetAtPath<ConsumableDefinition>(
                "Assets/MyAsset/Data/PLACEHOLDER_SisterMpDraught3D.asset");
            switch (index)
            {
                case 34:
                    Offer(15, 3, medicine);
                    Offer(16, 2, reserve);
                    break;
                case 46:
                    Offer(14, 3, s_Flask);
                    Offer(18, 1, reserve);
                    break;
                case 54:
                    Add(4244, ItemCategory.CompanionMagic, "連携ワープ", 20);
                    Add(4245, ItemCategory.CompanionMagic, "連携火球", 20);
                    Add(4232, ItemCategory.Shield, "坑道の鉄盾", 15);
                    Add(4213, ItemCategory.Core, "熾火のコア", 12);
                    break;
                case 66:
                    Offer(6, 2, medicine);
                    Offer(8, 2, s_Flask);
                    Offer(10, 2, reserve);
                    break;
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(catalog, path);
            return catalog;
        }
    }
}
