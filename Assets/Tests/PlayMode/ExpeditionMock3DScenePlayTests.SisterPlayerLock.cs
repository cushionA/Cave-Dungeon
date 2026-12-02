#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        [UnityTest]
        public IEnumerator AuthoredTacticsPost_PlayerLockedEnemyFilterIsSavedAndReopenedIndependently()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            NpcInteraction3D post = Find<NpcInteraction3D>("Tactics post");
            UIDocument document = Find<UIDocument>("Expedition companion AI settings");
            PlaceKnight(knight, post.transform.position + new Vector3(0f, 0.05f, -1.2f));

            static void Confirm(VisualElement control)
            {
                Assert.IsNotNull(control);
                Assert.IsTrue(control.enabledInHierarchy);
                control.Focus();
                using NavigationSubmitEvent evt = NavigationSubmitEvent.GetPooled();
                evt.target = control;
                control.SendEvent(evt);
            }

            VisualElement Dialog()
            {
                VisualElement layer = document.rootVisualElement.Q("dialog-layer");
                return layer[layer.childCount - 1];
            }

            Button ByText(VisualElement container, string title) =>
                container.Query<Button>().ToList().Single(button => button.text == title);

            Foldout OpenTargetFilter(bool create)
            {
                Confirm(document.rootVisualElement.Q("mode-slots-container").Q<Button>());
                Confirm(ByText(Dialog(), "モード詳細を編集"));
                Button add = ByText(Dialog(), "＋ ターゲット選定を追加");
                if (create)
                {
                    Confirm(add);
                    Confirm(ByText(Dialog(), "＋ ターゲット切替ルールを追加"));
                }
                Confirm(ByText(add.parent, "編集"));
                Foldout foldout = Dialog().Q<Foldout>(className: "target-filter-foldout");
                Confirm(foldout.Q<Toggle>(className: Foldout.toggleUssClassName));
                Assert.IsTrue(foldout.value);
                return foldout;
            }

            Assert.IsTrue(post.TryInteract(knight));
            yield return null;
            Foldout filter = OpenTargetFilter(create: true);
            yield return null;
            Toggle locked = filter.Q<Toggle>("filter-locked-by-player");
            Assert.IsNotNull(locked, "The shipped tactics post must offer the player's outgoing lock filter.");
            Toggle targetingKnight = filter.Q<Toggle>("filter-targets-player");
            Assert.IsFalse(locked.value);
            Assert.IsFalse(targetingKnight.value);
            Assert.AreEqual("騎士がロックオン中の敵", locked.label);
            Assert.That(locked.tooltip, Does.Contain("複数"));
            using (PointerOverEvent hover = PointerOverEvent.GetPooled())
            {
                hover.target = locked;
                locked.SendEvent(hover);
            }
            Assert.AreEqual(locked.tooltip, document.rootVisualElement.Q<Label>("tooltip-text").text);
            Confirm(locked);
            Assert.IsTrue(locked.value);
            Assert.IsFalse(targetingKnight.value);
            Assert.That(filter.text, Does.Contain(locked.label));
            Confirm(ByText(Dialog(), "保存"));
            Confirm(ByText(Dialog(), "保存"));
            Submit(document.rootVisualElement, "save-button");
            Submit(document.rootVisualElement, "back-button");
            Assert.IsFalse(document.gameObject.activeSelf);

            Assert.IsTrue(GameManager.CompanionAISettings.TryGetConfirmed("expedition.sister", out CompanionAIConfig stored));
            Assert.AreEqual(0, stored.modes[0].targetRules.Single().actionIndex);
            Assert.IsTrue(post.TryInteract(knight));
            yield return null;
            filter = OpenTargetFilter(create: false);
            Assert.IsTrue(filter.Q<Toggle>("filter-locked-by-player").value);
            Assert.IsFalse(filter.Q<Toggle>("filter-targets-player").value);
            Assert.That(filter.text, Does.Contain("騎士がロックオン中の敵"));
        }
    }
}
#endif
