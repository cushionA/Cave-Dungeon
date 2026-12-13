using PixelCrushers.DialogueSystem;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>
    /// イベントの Timeline のシグナルから Dialogue System の会話を始め、会話の間は Timeline を止める（#352）。
    /// 再生オブジェクト（<see cref="ExpeditionEventPlayback3D"/>）に付け、SignalReceiver の反応で
    /// <see cref="StartConversation"/> を会話タイトル付きで呼ぶ。会話が終われば Timeline を続きから再開し、
    /// イベントが終わったとき（スキップを含む）に進行中の会話も終える。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ExpeditionEventPlayback3D))]
    public sealed class ExpeditionEventConversation3D : MonoBehaviour
    {
        [SerializeField, Tooltip("会話の話し手（Dialogue System の actor）にする役名。")]
        private string actorRole = ExpeditionEventPlayback3D.k_KnightRole;
        [SerializeField, Tooltip("会話の聞き手（Dialogue System の conversant）にする役名。空なら会話の設定に任せる。")]
        private string conversantRole;

        private static int s_ActiveCount;

        private ExpeditionEventPlayback3D _playback;
        private DialogueSystemController _controller;
        private Transform _actor;
        private bool _holding;

        /// <summary>イベントの Timeline から始めた会話が進行中か。</summary>
        public static bool IsConversationActive => s_ActiveCount > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_ActiveCount = 0;

        private void Awake() => _playback = GetComponent<ExpeditionEventPlayback3D>();

        private void OnEnable()
        {
            if (_playback != null) { _playback.PresentationEnded += OnPresentationEnded; }
        }

        private void OnDisable()
        {
            if (_playback != null) { _playback.PresentationEnded -= OnPresentationEnded; }
            StopHeldConversation();
        }

        /// <summary>SignalReceiver から呼ぶ。会話タイトルの会話を始め、終わるまで Timeline を止める。</summary>
        public void StartConversation(string conversationTitle)
        {
            if (_holding || _playback == null || !_playback.IsPlaying || string.IsNullOrWhiteSpace(conversationTitle)) { return; }
            DialogueSystemController controller = DialogueManager.instance;
            if (controller == null || DialogueManager.isConversationActive)
            {
                Debug.LogWarning($"[Event] 会話 '{conversationTitle}' を始められません（Dialogue Manager がないか、別の会話が進行中）。", this);
                return;
            }
            if (!_playback.TryGetCastTransform(actorRole, out Transform actor))
            {
                Debug.LogWarning($"[Event] 会話 '{conversationTitle}' の話し手の役 '{actorRole}' が配役されていません。", this);
                return;
            }
            Transform conversant = null;
            if (!string.IsNullOrWhiteSpace(conversantRole) && !_playback.TryGetCastTransform(conversantRole, out conversant))
            {
                Debug.LogWarning($"[Event] 会話 '{conversationTitle}' の聞き手の役 '{conversantRole}' が配役されていません。", this);
                return;
            }
            if (!_playback.TryHoldForConversation()) { return; }

            _holding = true;
            s_ActiveCount++;
            _actor = actor;
            _controller = controller;
            _controller.conversationEnded += OnConversationEnded;
            DialogueManager.StartConversation(conversationTitle, actor, conversant);
            // 会話が見つからない・開始時に止められた場合は、Timeline を止めたままにしない。
            if (_holding && !DialogueManager.isConversationActive)
            {
                Debug.LogWarning($"[Event] 会話 '{conversationTitle}' が始まりませんでした。", this);
                ReleaseHold();
            }
        }

        private void OnConversationEnded(Transform actor)
        {
            if (actor == _actor) { ReleaseHold(); }
        }

        private void OnPresentationEnded() => StopHeldConversation();

        private void StopHeldConversation()
        {
            if (!_holding) { return; }
            // 開始時に保持した Dialogue Manager で止める。破棄済みなら会話も残っていない。
            DialogueSystemController controller = _controller;
            ReleaseHold();
            if (controller != null && controller.isConversationActive) { controller.StopConversation(); }
        }

        private void ReleaseHold()
        {
            if (!_holding) { return; }
            _holding = false;
            s_ActiveCount--;
            _actor = null;
            if (_controller != null) { _controller.conversationEnded -= OnConversationEnded; }
            _controller = null;
            if (_playback != null) { _playback.ReleaseConversationHold(); }
        }
    }
}
