using System.Collections;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed class CombatLineDisplay3DPlayTests
    {
        private sealed class FakeSource : ICombatLineSource
        {
            public bool TryResolve(string conversation, int entryId, out string speaker, out string text)
            {
                speaker = "シスター";
                text = conversation == "Barks/Test" && entryId == 3 ? "援軍が来ます！" : string.Empty;
                return text.Length > 0;
            }
        }

        private GameObject _hud;
        private PanelSettings _settings;
        private CombatLineDisplay3D _display;
        private float _timeScale;
        private ICombatLineSource _originalSource;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _timeScale = Time.timeScale;
            _originalSource = CombatLineDisplay3D.SetSource(null);
            CombatLineDisplay3D.SetSource(_originalSource);
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            _hud = new GameObject("Combat line test");
            _hud.SetActive(false);
            UIDocument document = _hud.AddComponent<UIDocument>();
            document.panelSettings = _settings;
            _display = _hud.AddComponent<CombatLineDisplay3D>();
            _hud.SetActive(true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            CombatLineDisplay3D.SetSource(_originalSource);
            Time.timeScale = _timeScale;
            Object.Destroy(_hud);
            Object.Destroy(_settings);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CombatLineDisplay_WhenLineIsShown_KeepsTimeAndConversationStateAndHidesAfterDuration()
        {
            _display.Show("騎士", "行くぞ");
            VisualElement panel = _hud.GetComponent<UIDocument>().rootVisualElement.Q("combat-line");

            Assert.AreSame(_display, CombatLineDisplay3D.Active);
            Assert.IsTrue(_display.IsShowing);
            Assert.AreEqual(DisplayStyle.Flex, panel.style.display.value);
            Assert.AreEqual("行くぞ", panel.Q<Label>("combat-line-text").text);
            Assert.AreEqual(1f, Time.timeScale, "時間を止めない");
            Assert.IsFalse(ConversationState.IsActive, "会話の扱いにしない（操作を止めない）");
            Assert.AreEqual(PickingMode.Ignore, panel.pickingMode, "クリックを奪わない");

            float deadline = Time.realtimeSinceStartup + CombatLineTiming.Default.maximumSeconds + 1f;
            while (_display.IsShowing && Time.realtimeSinceStartup < deadline) { yield return null; }
            Assert.IsFalse(_display.IsShowing, "表示時間が過ぎたら消える");
            Assert.AreEqual(DisplayStyle.None, panel.style.display.value);
        }

        [UnityTest]
        public IEnumerator CombatLineDisplay_TryShow_UsesRegisteredSourceAndWarnsWhenMissing()
        {
            CombatLineDisplay3D.SetSource(new FakeSource());

            Assert.IsTrue(_display.TryShow("Barks/Test", 3));
            Assert.AreEqual("シスター", _display.ShownSpeaker);
            Assert.AreEqual("援軍が来ます！", _display.ShownText);

            LogAssert.Expect(LogType.Warning, "[CombatLine] 台詞が見つかりません: Barks/Test #9");
            Assert.IsFalse(_display.TryShow("Barks/Test", 9));
            Assert.AreEqual(0, _display.PendingCount, "見つからない台詞は待ちに入れない");
            yield return null;
        }

        [UnityTest]
        public IEnumerator CombatLineDisplay_ClearAndDisable_DropAllLines()
        {
            _display.Show("騎士", "一");
            _display.Show("騎士", "二");
            Assert.AreEqual(1, _display.PendingCount);

            _display.Clear();
            Assert.IsFalse(_display.IsShowing);
            Assert.AreEqual(0, _display.PendingCount);

            _display.Show("騎士", "三");
            _hud.SetActive(false);
            yield return null;
            Assert.IsFalse(_display.IsShowing, "無効になったら残さない");
            Assert.IsNull(CombatLineDisplay3D.Active);
        }
    }
}
