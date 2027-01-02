using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    internal enum MenuCue : byte { None, Move, Confirm, Back, Rejected }

    /// <summary>同じ操作から生じる Submit、Click、フォーカス移動は優先度の高い一音だけ鳴らす。</summary>
    internal sealed class ExpeditionMenuSounds
    {
        private readonly GameObject _owner;
        private VisualElement _hover;

        internal ExpeditionMenuSounds(VisualElement view, GameObject owner)
        {
            _owner = owner;
            view.RegisterCallback<NavigationMoveEvent>(_ => Move(), TrickleDown.TrickleDown);
            view.RegisterCallback<NavigationCancelEvent>(_ => Queue(MenuCue.Back), TrickleDown.TrickleDown);
            view.RegisterCallback<NavigationSubmitEvent>(evt => Decide(evt.target as VisualElement), TrickleDown.TrickleDown);
            view.RegisterCallback<ClickEvent>(evt => Decide(evt.target as VisualElement), TrickleDown.TrickleDown);
            view.RegisterCallback<PointerMoveEvent>(evt =>
            {
                VisualElement next = evt.target as VisualElement;
                if (next != _hover && (next is Button || next != null && next.ClassListContains("expedition-inventory-row"))) { Move(); }
                _hover = next;
            }, TrickleDown.TrickleDown);
        }

        internal void Move() => Queue(MenuCue.Move);
        internal void Reject() => Queue(MenuCue.Rejected);

        private void Decide(VisualElement target)
        {
            if (target == null) { return; }
            if (!target.enabledInHierarchy) { Reject(); return; }
            Button button = target as Button ?? target.GetFirstAncestorOfType<Button>();
            if (button == null && !target.ClassListContains("expedition-inventory-row")) { return; }
            string id = button?.name ?? "";
            Queue(id.EndsWith("-close") || id.EndsWith("-back") || id == "pause-resume" ? MenuCue.Back : MenuCue.Confirm);
        }

        private void Queue(MenuCue cue)
        {
            if (_owner == null) { return; }
            if (!_owner.TryGetComponent(out ExpeditionMenuAudio player))
            {
                if (ExpeditionAudioRouting.Clip(cue) == null) { return; }
                player = _owner.AddComponent<ExpeditionMenuAudio>();
            }
            player.Request(cue);
        }
    }
}
