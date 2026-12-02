using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class ExpeditionItemPresentationCatalogTests
    {
        private const string k_Catalog = "Assets/MyAsset/Data/ExpeditionItemPresentation3D.asset";
        private const string k_Scene = "Assets/Scenes/ExpeditionMock3DScene.unity";

        [Test]
        public void AuthoredExpedition_AllThreePanelsSharePresentationForEveryOfferedItem()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ExpeditionItemPresentationCatalog3D>(k_Catalog);
            Assert.NotNull(catalog);
            Scene scene = EditorSceneManager.OpenPreviewScene(k_Scene);
            try
            {
                T Find<T>() where T : Component =>
                    scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).Single();

                foreach (Component panel in new Component[] { Find<ExpeditionShopPanel3D>(), Find<ExpeditionLoadoutPanel3D>(), Find<ConsumableBeltPanel3D>() })
                {
                    Assert.AreEqual(catalog, new SerializedObject(panel).FindProperty("itemPresentation")?.objectReferenceValue, panel.name);
                }

                var loadout = Find<PlayerCombatLoadout3D>();
                foreach (var weapon in loadout.Weapons) { Check(ItemCategory.Weapon, weapon.ItemId, weapon.DisplayName); }
                foreach (var core in loadout.Cores) { Check(ItemCategory.Core, core.ItemId, core.DisplayName); }
                foreach (var shield in loadout.Shields) { Check(ItemCategory.Shield, shield.ItemId, shield.DisplayName); }
                foreach (var spell in loadout.Spells) { Check(ItemCategory.PlayerMagic, spell.ItemId, spell.DisplayName); }
                foreach (var coop in loadout.CooperationOptions) { Check(ItemCategory.CompanionMagic, coop.ItemId, coop.DisplayName); }
                foreach (var item in Find<PlayerItemUse3D>().Items) { Check(ItemCategory.Consumable, item.ItemId, item.DisplayName); }

                var shop = (ExpeditionShopCatalog3D)new SerializedObject(Find<ExpeditionShop3D>()).FindProperty("catalog").objectReferenceValue;
                for (int i = 0; i < shop.Count; i++)
                {
                    var listing = shop.GetListing(i);
                    Check(listing.Category, listing.ItemId);
                }
                Assert.IsFalse(catalog.TryGet(ItemCategory.KeyItem, loadout.Weapons[0].ItemId, out _));
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }

            void Check(ItemCategory category, int id, string expectedName = null)
            {
                Assert.IsTrue(catalog.TryGet(category, id, out var entry), $"{category}/{id}");
                Assert.IsFalse(string.IsNullOrWhiteSpace(entry.DisplayName));
                if (expectedName != null) { Assert.AreEqual(expectedName, entry.DisplayName); }
                Assert.IsFalse(string.IsNullOrWhiteSpace(entry.FlavorText), entry.DisplayName);
                Assert.NotNull(entry.Icon, entry.DisplayName);
                Assert.AreEqual(new Vector2(64, 64), entry.Icon.rect.size, entry.DisplayName);
            }
        }
    }
}
