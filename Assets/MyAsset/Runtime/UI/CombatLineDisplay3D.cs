using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>
    /// 戦闘の途中などに、操作・カメラ・時間を止めずに話者の名前と台詞を画面下の中央に出す。
    /// 台詞は順に出し、文字数から決めた時間が過ぎたら消える。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class CombatLineDisplay3D : MonoBehaviour
    {
        // 左下の消耗品ベルトと中央の照準警告を避ける、画面下の帯。
        private const float k_BottomOffset = 96f;
        private const float k_SideInsetPercent = 22f;

        private static CombatLineDisplay3D s_Active;
        private static ICombatLineSource s_Source;

        [SerializeField] private CombatLineTiming timing = CombatLineTiming.Default;

        private readonly CombatLineQueue _queue = new CombatLineQueue();
        private UIDocument _document;
        private VisualElement _panel;
        private Label _speaker;
        private Label _text;

        /// <summary>シーンで有効な表示。なければ null。</summary>
        public static CombatLineDisplay3D Active => s_Active;
        public bool IsShowing => _queue.HasCurrent;
        public string ShownSpeaker => _queue.HasCurrent ? _queue.Current.Speaker : string.Empty;
        public string ShownText => _queue.HasCurrent ? _queue.Current.Text : string.Empty;
        public int PendingCount => _queue.PendingCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_Active = null;
            s_Source = null;
        }

        /// <summary>台詞の文章を引く仕組みを登録し、それまでのものを返す。null で外す。</summary>
        public static ICombatLineSource SetSource(ICombatLineSource source)
        {
            ICombatLineSource previous = s_Source;
            s_Source = source;
            return previous;
        }

        private void Awake() => _document = GetComponent<UIDocument>();

        private void OnEnable()
        {
            if (s_Active != null && s_Active != this)
            {
                Debug.LogWarning("[CombatLine] 台詞の表示が複数あります。後から有効になったものを使います。", this);
            }
            s_Active = this;
            BuildPanel();
            Refresh();
        }

        private void OnDisable()
        {
            if (s_Active == this) { s_Active = null; }
            _queue.Clear();
            _panel?.RemoveFromHierarchy();
            _panel = null;
        }

        private void Update()
        {
            // 一時停止メニュー（timeScale 0）の間は台詞も進めない。ゲームの時間そのものは止めない。
            // UIDocument の木がまだ無い・作り直された場合も、表示する台詞があれば作り直す。
            if (_queue.Tick(Time.deltaTime) || (!IsPanelAttached() && _queue.HasCurrent)) { Refresh(); }
        }

        /// <summary>話者と文章を直接指定して出す。owner を渡すと Clear(owner) でその台詞だけを消せる。</summary>
        public void Show(string speaker, string text, object owner = null)
        {
            if (string.IsNullOrEmpty(text)) { return; }
            bool wasShowing = _queue.HasCurrent;
            _queue.Enqueue(new CombatLine(speaker, text, timing.DurationFor(text), owner));
            if (!wasShowing) { Refresh(); }
        }

        /// <summary>会話データベースの会話タイトルとエントリ ID で出す。見つからなければ警告して false。</summary>
        public bool TryShow(string conversation, int entryId, object owner = null)
        {
            if (s_Source == null)
            {
                Debug.LogWarning($"[CombatLine] 台詞の文章を引く仕組みが登録されていません: {conversation} #{entryId}", this);
                return false;
            }
            if (!s_Source.TryResolve(conversation, entryId, out string speaker, out string text) || string.IsNullOrEmpty(text))
            {
                Debug.LogWarning($"[CombatLine] 台詞が見つかりません: {conversation} #{entryId}", this);
                return false;
            }
            Show(speaker, text, owner);
            return true;
        }

        /// <summary>表示中と待ちの台詞をすべて消す。</summary>
        public void Clear()
        {
            if (_queue.Clear()) { Refresh(); }
        }

        /// <summary>owner が出した台詞だけを消す。</summary>
        public void Clear(object owner)
        {
            if (_queue.Clear(owner)) { Refresh(); }
        }

        private void BuildPanel()
        {
            VisualElement root = _document != null ? _document.rootVisualElement : null;
            if (root == null || (_panel != null && _panel.parent == root)) { return; }
            _panel?.RemoveFromHierarchy();

            _panel = new VisualElement { name = "combat-line", pickingMode = PickingMode.Ignore };
            _panel.style.position = Position.Absolute;
            _panel.style.left = new Length(k_SideInsetPercent, LengthUnit.Percent);
            _panel.style.right = new Length(k_SideInsetPercent, LengthUnit.Percent);
            _panel.style.bottom = k_BottomOffset;
            _panel.style.alignItems = Align.Center;
            _panel.style.paddingTop = 6f;
            _panel.style.paddingBottom = 8f;
            _panel.style.paddingLeft = 14f;
            _panel.style.paddingRight = 14f;
            _panel.style.backgroundColor = (Color)new Color32(22, 30, 36, 210);

            _speaker = new Label { name = "combat-line-speaker", pickingMode = PickingMode.Ignore };
            _speaker.style.color = (Color)new Color32(242, 207, 145, 255);
            _speaker.style.unityFontStyleAndWeight = FontStyle.Bold;
            _speaker.style.fontSize = 15;
            _text = new Label { name = "combat-line-text", pickingMode = PickingMode.Ignore };
            _text.style.color = (Color)new Color32(247, 244, 235, 255);
            _text.style.fontSize = 18;
            _text.style.whiteSpace = WhiteSpace.Normal;
            _text.style.unityTextAlign = TextAnchor.MiddleCenter;
            _panel.Add(_speaker);
            _panel.Add(_text);
            root.Add(_panel);
        }

        private bool IsPanelAttached() => _panel != null && _document != null && _panel.parent == _document.rootVisualElement;

        private void Refresh()
        {
            if (!IsPanelAttached()) { BuildPanel(); }
            if (_panel == null) { return; }
            bool isShowing = _queue.HasCurrent;
            _panel.style.display = isShowing ? DisplayStyle.Flex : DisplayStyle.None;
            if (!isShowing) { return; }
            CombatLine line = _queue.Current;
            _speaker.text = line.Speaker;
            _speaker.style.display = string.IsNullOrEmpty(line.Speaker) ? DisplayStyle.None : DisplayStyle.Flex;
            _text.text = line.Text;
        }
    }
}
