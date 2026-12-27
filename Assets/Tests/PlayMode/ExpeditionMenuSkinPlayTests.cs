#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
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
        public IEnumerator ConfigCloseAndSelectedTab_KeepReadableContrastAcrossPointerAndFocusStates()
        {
            GameObject host = new GameObject(nameof(ExpeditionMenuSkinPlayTests));
            try
            {
                const string folder = "Assets/MyAsset/UI/";
                host.SetActive(false);
                UIDocument document = host.AddComponent<UIDocument>();
                document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(folder + "GamePanelSettings.asset");
                host.SetActive(true);
                VisualElement root = document.rootVisualElement;
                root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(folder + "ExpeditionConfigPanel.uss"));
                AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(folder + "ExpeditionConfigPanel.uxml").CloneTree(root);
                Button close = root.Q<Button>("config-close");
                Button selected = root.Q<Button>("config-keyboard");
                Button otherTab = root.Q<Button>("config-gamepad");
                selected.AddToClassList("expedition-menu-tab--selected");
                VisualElement card = root.Q("config-card");
                AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(folder + "ExpeditionInventoryRow.uxml").CloneTree(card);
                VisualElement itemRow = card.Q("inventory-row");
                Button unityButton = new Button();
                root.Add(unityButton);
                yield return null;
                yield return null;

                Color panel = card.resolvedStyle.backgroundColor;
                Color normalBorder = itemRow.resolvedStyle.borderLeftColor;
                Label itemName = itemRow.Q<Label>("inventory-name");
                Assert.Greater(itemRow.resolvedStyle.backgroundColor.a, 0f);
                Assert.Greater(itemRow.resolvedStyle.borderLeftWidth, 0f);
                Assert.Greater(normalBorder.a, 0f);
                AssertReadable(itemName.resolvedStyle.color, itemRow.resolvedStyle.backgroundColor, panel, "所持品行");
                itemRow.Focus();
                yield return null;
                yield return null;
                Assert.AreSame(itemRow, itemRow.focusController.focusedElement);
                Assert.AreNotEqual(normalBorder, itemRow.resolvedStyle.borderLeftColor, "所持品行のフォーカス枠");
                AssertReadable(itemName.resolvedStyle.color, itemRow.resolvedStyle.backgroundColor, panel, "所持品行のフォーカス");

                // パネルや実マウスの位置に依存せず、同じ擬似状態をスキンとUnity標準テーマに適用する。
                PropertyInfo pseudoStates = typeof(VisualElement).GetProperty("pseudoStates",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                Assert.IsNotNull(pseudoStates, "UI Toolkitの擬似状態を取得できません");
                int interactive = System.Convert.ToInt32(System.Enum.Parse(pseudoStates.PropertyType, "Hover, Focus, Active"));
                var controls = new[] { close, selected, otherTab, unityButton };
                var skinnedButtons = new[] { close, selected };
                foreach (string state in new[] { "0", "Hover", "Focus", "Active", "Hover, Focus", "Hover, Active", "Focus, Active", "Hover, Focus, Active" })
                {
                    int requested = System.Convert.ToInt32(System.Enum.Parse(pseudoStates.PropertyType, state));
                    foreach (Button button in controls)
                    {
                        int flags = System.Convert.ToInt32(pseudoStates.GetValue(button));
                        pseudoStates.SetValue(button, System.Enum.ToObject(pseudoStates.PropertyType, (flags & ~interactive) | requested));
                    }
                    yield return null;
                    yield return null;

                    foreach (Button button in skinnedButtons)
                    {
                        Assert.AreEqual(requested, System.Convert.ToInt32(pseudoStates.GetValue(button)) & interactive,
                            $"{button.name}: {state}");
                        var style = button.resolvedStyle;
                        AssertReadable(style.color, style.backgroundColor, panel, $"{button.name} {state}");
                        Background unityImage = unityButton.resolvedStyle.backgroundImage;
                        if (!unityImage.Equals(default(Background)))
                        {
                            Assert.AreNotEqual(unityImage, style.backgroundImage, $"{button.name} {state}: Unity標準のボタン背景");
                        }
                    }
                    Assert.IsTrue(selected.resolvedStyle.borderBottomColor != otherTab.resolvedStyle.borderBottomColor
                        || selected.resolvedStyle.borderBottomWidth != otherTab.resolvedStyle.borderBottomWidth,
                        $"{state}: 選択中のタブを識別する下線");
                }
            }
            finally
            {
                Object.Destroy(host);
            }
        }

        internal static void AssertReadableMenuButton(Button button, VisualElement panel)
        {
            IResolvedStyle style = button.resolvedStyle;
            AssertReadable(style.color, style.backgroundColor, panel.resolvedStyle.backgroundColor, button.name);
            Assert.IsTrue(button.ClassListContains("expedition-menu-button"), button.name);
        }

        private static void AssertReadable(Color foreground, Color surface, Color panel, string context)
        {
            Color background = Color.Lerp(panel, surface, surface.a);
            Color text = Color.Lerp(background, foreground, foreground.a);
            float textLuminance = RelativeLuminance(text);
            float backgroundLuminance = RelativeLuminance(background);
            float contrast = (Mathf.Max(textLuminance, backgroundLuminance) + 0.05f)
                / (Mathf.Min(textLuminance, backgroundLuminance) + 0.05f);
            Assert.GreaterOrEqual(contrast, 4.5f, $"{context}: 文字 {text}, 背景 {background}");
        }

        private static float RelativeLuminance(Color color)
        {
            Color linear = color.linear;
            return linear.r * 0.2126f + linear.g * 0.7152f + linear.b * 0.0722f;
        }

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

                Font font = normal.resolvedStyle.unityFontDefinition.font;
                Assert.IsNotNull(font);
                foreach (char glyph in "装備設定騎士") { Assert.IsTrue(font.HasCharacter(glyph), glyph.ToString()); }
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
