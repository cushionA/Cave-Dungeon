#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class ExpeditionBattlefieldHud3DPlayTests
    {
        private GameObject _world;
        private GameObject _hudObject;
        private UIDocument _document;
        private ExpeditionHud3D _hud;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            TestSceneHelper.Cleanup();
            yield return null;
            _world = new GameObject("BattlefieldHudTestWorld");
            _world.AddComponent<GameManager>();
            GameManager.Instance.enabled = false;

            _hudObject = new GameObject("BattlefieldHudTestDocument");
            _hudObject.SetActive(false);
            _document = _hudObject.AddComponent<UIDocument>();
            _document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/MyAsset/UI/GamePanelSettings.asset");
            _document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/MyAsset/UI/HUD/ExpeditionHud.uxml");
            Assert.IsNotNull(_document.panelSettings);
            Assert.IsNotNull(_document.visualTreeAsset);
            _hud = _hudObject.AddComponent<ExpeditionHud3D>();
            _hudObject.SetActive(true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_hudObject != null) { Object.Destroy(_hudObject); }
            if (_world != null) { Object.Destroy(_world); }
            TestSceneHelper.Cleanup();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Hud_SwitchesFromIndividualToLockedTotalWarPromotesApexAndExpandsDetailsOnHold()
        {
            VisualElement root = _document.rootVisualElement;
            Assert.IsNotNull(root.Q("hud-squad-panel"));

            List<SquadUnitSample> small = new List<SquadUnitSample>
            {
                MakeUnit(1, "ゴブリン工兵", SummonRole.Exploration, 80, 100, SquadTaskGroup.SupportAndUtility),
                MakeUnit(2, "盾兵", SummonRole.Vanguard, 90, 100, SquadTaskGroup.Defend)
            };
            _hud.EvaluateBattlefieldForTest(small, 1.0, inBattle: true);

            Assert.That(root.Q("hud-squad-panel").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q("hud-apex-slot").style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(root.Q("hud-squad-unit-0").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q("hud-squad-unit-1").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q("hud-squad-details").style.display.value, Is.EqualTo(DisplayStyle.None));

            // 5体以上（切り札含む）で総力戦カードと切り札昇格へ切り替わる
            List<SquadUnitSample> totalWar = new List<SquadUnitSample>
            {
                MakeUnit(1, "盾兵A", SummonRole.Vanguard, 100, 100, SquadTaskGroup.Defend),
                MakeUnit(2, "盾兵B", SummonRole.Vanguard, 20, 100, SquadTaskGroup.Defend),
                MakeUnit(3, "射手", SummonRole.Marksman, 100, 100, SquadTaskGroup.Attack),
                MakeUnit(4, "工兵", SummonRole.Exploration, 100, 100, SquadTaskGroup.SupportAndUtility),
                MakeUnit(5, "坑道の番人", SummonRole.Apex, 180, 200, SquadTaskGroup.Attack)
            };
            _hud.EvaluateBattlefieldForTest(totalWar, 2.0, inBattle: true, showDetails: false);

            Assert.That(_hud.BattlefieldTracker.HudMode, Is.EqualTo(BattlefieldHudMode.TotalWar));
            Assert.That(root.Q("hud-apex-slot").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q<Label>("hud-apex-name").text, Is.EqualTo("坑道の番人"));
            Assert.That(root.Q("hud-squad-card-0").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q<Label>("hud-squad-card-state-0").text, Is.EqualTo("危機"));
            Assert.That(root.Q("hud-adjutant-report").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q<Label>("hud-adjutant-report").text, Does.Contain("シスター："));
            Assert.That(root.Q("hud-squad-details").style.display.value, Is.EqualTo(DisplayStyle.None));

            // 号令長押し中のみオンデマンド詳細が展開され、生存数が減っても総力戦レイアウトは維持される
            List<SquadUnitSample> survivors = new List<SquadUnitSample> { totalWar[0], totalWar[4] };
            _hud.EvaluateBattlefieldForTest(survivors, 3.0, inBattle: true, showDetails: true);
            Assert.That(_hud.BattlefieldTracker.HudMode, Is.EqualTo(BattlefieldHudMode.TotalWar));
            Assert.That(root.Q("hud-squad-details").style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(root.Q("hud-squad-details").childCount, Is.GreaterThanOrEqualTo(2));
            yield return null;
        }

        [UnityTest]
        public IEnumerator Hud_DisplaysPlayerOrderReceiptsAndIgnoresEnemyCommanderOrders()
        {
            VisualElement root = _document.rootVisualElement;
            ActorRef knight = new ActorRef(10, 1);
            ActorRef allyA = new ActorRef(20, 1);
            ActorRef allyB = new ActorRef(21, 1);
            ActorRef enemy = new ActorRef(30, 1);

            GameManager.Events.FireFieldOrderReceipt(new FieldOrderReceipt(
                1, 1, BroadcastAction.Rally, FieldOrderIssuer.EnemyCommander, enemy, enemy, FieldOrderReceiptStatus.Accepted));
            _hud.EvaluateBattlefieldForTest(new List<SquadUnitSample>(), Time.timeAsDouble, inBattle: true);
            Assert.That(root.Q("hud-order-receipt").style.display.value, Is.EqualTo(DisplayStyle.None));

            GameManager.Events.FireFieldOrderReceipt(new FieldOrderReceipt(
                2, 1, BroadcastAction.DefendPoint, FieldOrderIssuer.Player, knight, allyA, FieldOrderReceiptStatus.Accepted));
            GameManager.Events.FireFieldOrderReceipt(new FieldOrderReceipt(
                2, 1, BroadcastAction.DefendPoint, FieldOrderIssuer.Player, knight, allyB, FieldOrderReceiptStatus.Accepted));
            _hud.EvaluateBattlefieldForTest(new List<SquadUnitSample>(), Time.timeAsDouble, inBattle: true);

            Label receiptLabel = root.Q<Label>("hud-order-receipt");
            Assert.That(receiptLabel.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(receiptLabel.text, Is.EqualTo("ここを守れを受理 2体"));
            yield return null;
        }

        private static SquadUnitSample MakeUnit(int id, string name, SummonRole role, int hp, int maxHp, SquadTaskGroup group)
        {
            return new SquadUnitSample(
                new ActorRef(id, 1),
                name,
                name,
                role,
                false,
                hp,
                maxHp,
                hp > 0,
                group,
                new Vector3(id * 2f, 0f, 12f));
        }
    }
}
#endif
