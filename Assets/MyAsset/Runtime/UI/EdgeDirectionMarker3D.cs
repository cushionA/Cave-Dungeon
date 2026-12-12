using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>
    /// 救援の登場位置などが画面外にあるとき、その方向を画面端の矢印で一定時間示す。カメラは奪わない。
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class EdgeDirectionMarker3D : MonoBehaviour
    {
        private const float k_Margin = 48f;
        private const float k_ArrowSize = 28f;
        private static readonly Color s_ArrowColor = new Color(1f, 0.84f, 0.4f);

        private static EdgeDirectionMarker3D s_Active;

        [SerializeField] private Camera gameplayCamera;

        private UIDocument _document;
        private VisualElement _root;
        private VisualElement _arrow;
        private Transform _target;
        private float _remaining;

        public static EdgeDirectionMarker3D Active => s_Active;
        public bool IsPointing => _target != null && _remaining > 0f;
        /// <summary>矢印を画面に出しているか（対象が画面内なら出さない）。</summary>
        public bool IsArrowVisible => _arrow != null && _arrow.style.display.value == DisplayStyle.Flex;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_Active = null;

        private void Awake() => _document = GetComponent<UIDocument>();

        private void OnEnable() => s_Active = this;

        private void OnDisable()
        {
            if (s_Active == this) { s_Active = null; }
            Hide();
            if (_arrow != null) { _arrow.RemoveFromHierarchy(); }
            _arrow = null;
            _root = null;
        }

        /// <summary>target の方向を seconds 秒示す。続けて呼ぶと新しい対象に替える。</summary>
        public void Point(Transform target, float seconds)
        {
            _target = target;
            _remaining = seconds;
        }

        /// <summary>いま target を指しているときだけ消す。ほかの機能が指した矢印は残す。</summary>
        public void Hide(Transform target)
        {
            if (target != null && _target == target) { Hide(); }
        }

        public void Hide()
        {
            _target = null;
            _remaining = 0f;
            SetArrowVisible(false);
        }

        private void LateUpdate()
        {
            if (!IsPointing)
            {
                // 対象が破棄されたときも、出ている矢印を消す。
                if (IsArrowVisible) { Hide(); }
                return;
            }
            VisualElement root = _document.rootVisualElement;
            if (root == null || root.panel == null || gameplayCamera == null) { return; }
            // 描ける状態になってから秒数を数える。
            _remaining -= Time.deltaTime;
            if (!ReferenceEquals(_root, root))
            {
                _root = root;
                if (_arrow != null) { _arrow.RemoveFromHierarchy(); }
                _arrow = CreateArrow();
                _root.Add(_arrow);
            }

            if (gameplayCamera.targetTexture != null)
            {
                // 画面上の位置へ変換できないので出さない。
                SetArrowVisible(false);
                return;
            }
            Vector3 projected = gameplayCamera.WorldToScreenPoint(_target.position);
            Rect pixels = gameplayCamera.pixelRect;
            Vector2 local = new Vector2(projected.x - pixels.x, projected.y - pixels.y);
            if (!EdgeDirection.TryPlace(local, projected.z < 0f, pixels.size, k_Margin, out Vector2 edge, out float angle))
            {
                SetArrowVisible(false);
                return;
            }
            Vector2 screen = new Vector2(edge.x + pixels.x, Screen.height - (edge.y + pixels.y));
            Vector2 position = _root.WorldToLocal(RuntimePanelUtils.ScreenToPanel(_root.panel, screen));
            _arrow.style.translate = new Translate(position.x - k_ArrowSize * 0.5f, position.y - k_ArrowSize * 0.5f, 0f);
            // パネルは y が下向きなので、画面の角度を反転する。
            _arrow.style.rotate = new Rotate(new Angle(-angle));
            SetArrowVisible(true);
        }

        private void SetArrowVisible(bool isVisible)
        {
            if (_arrow == null) { return; }
            DisplayStyle display = isVisible ? DisplayStyle.Flex : DisplayStyle.None;
            if (_arrow.style.display.value != display) { _arrow.style.display = display; }
        }

        private static VisualElement CreateArrow()
        {
            // 右向きの三角形（上下の透明な枠と左の色付きの枠で作る）。回転で向きを変える。
            VisualElement arrow = new VisualElement
            {
                name = "edge-direction-marker",
                pickingMode = PickingMode.Ignore,
                usageHints = UsageHints.DynamicTransform,
            };
            arrow.style.position = Position.Absolute;
            arrow.style.left = 0f;
            arrow.style.top = 0f;
            arrow.style.width = 0f;
            arrow.style.height = 0f;
            arrow.style.borderTopWidth = k_ArrowSize * 0.5f;
            arrow.style.borderBottomWidth = k_ArrowSize * 0.5f;
            arrow.style.borderLeftWidth = k_ArrowSize;
            arrow.style.borderTopColor = Color.clear;
            arrow.style.borderBottomColor = Color.clear;
            arrow.style.borderLeftColor = s_ArrowColor;
            arrow.style.display = DisplayStyle.None;
            return arrow;
        }

#if UNITY_INCLUDE_TESTS
        internal void ConfigureForTest(Camera camera) => gameplayCamera = camera;
#endif
    }
}
