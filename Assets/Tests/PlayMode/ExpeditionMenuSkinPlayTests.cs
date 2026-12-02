#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionMenuSkinPlayTests
    {
        [UnityTest]
        public IEnumerator GamePanelTheme_LoadsTabArtworkAndDistinguishesTheSelectedButton()
        {
            GameObject host = new GameObject(nameof(ExpeditionMenuSkinPlayTests));
            try
            {
                host.SetActive(false);
                UIDocument document = host.AddComponent<UIDocument>();
                document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/MyAsset/UI/GamePanelSettings.asset");
                host.SetActive(true);
                VisualElement root = document.rootVisualElement;
                const string folder = "Assets/MyAsset/UI/";
                AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(folder + "ExpeditionPreparationTabs.uxml").CloneTree(root);
                AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(folder + "ExpeditionConfigPanel.uxml").CloneTree(root);
                string[] tabs = { "loadout", "items", "settings" };
                var icons = new VisualElement[tabs.Length];
                for (int i = 0; i < tabs.Length; i++)
                {
                    Button tab = root.Q<Button>("prep-tab-" + tabs[i]);
                    Assert.IsTrue(tab.ClassListContains("expedition-menu-button"), tabs[i]);
                    icons[i] = tab.Q(className: "expedition-menu-tab-icon");
                    Assert.IsNotNull(icons[i], tabs[i]);
                }
                Button normal = root.Q<Button>("config-bindings");
                Button selected = root.Q<Button>("prep-tab-loadout");
                selected.AddToClassList("expedition-menu-tab--selected");
                yield return null;
                yield return null;

                Assert.AreNotEqual(normal.resolvedStyle.borderBottomColor, selected.resolvedStyle.borderBottomColor);
                Assert.AreEqual(root.Q("prep-card").resolvedStyle.backgroundColor, root.Q("config-card").resolvedStyle.backgroundColor);
                for (int i = 0; i < icons.Length; i++)
                {
                    Assert.AreNotEqual(default(Background), icons[i].resolvedStyle.backgroundImage, tabs[i]);
                    Assert.Greater(icons[i].resolvedStyle.width, 0f, tabs[i]);
                }
                Assert.AreNotEqual(icons[0].resolvedStyle.backgroundImage, icons[1].resolvedStyle.backgroundImage);
                Assert.AreNotEqual(icons[1].resolvedStyle.backgroundImage, icons[2].resolvedStyle.backgroundImage);
                Assert.AreNotEqual(icons[2].resolvedStyle.backgroundImage, icons[0].resolvedStyle.backgroundImage);
            }
            finally
            {
                Object.Destroy(host);
            }
        }
    }
}
#endif
