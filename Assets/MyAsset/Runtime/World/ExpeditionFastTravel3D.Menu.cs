using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    public sealed partial class ExpeditionFastTravel3D
    {
        private VisualElement _overlay;
        private VisualElement _contents;
        private Label _discoveryProgress;
        private Label _status;
        private Button _close;

        private void OpenMenu(VisualElement root)
        {
            _overlay = new VisualElement { name = "fast-travel-panel" };
            _overlay.style.position = Position.Absolute;
            _overlay.style.left = _overlay.style.right = _overlay.style.top = _overlay.style.bottom = 0;
            _overlay.style.alignItems = Align.Center;
            _overlay.style.justifyContent = Justify.Center;
            _overlay.style.backgroundColor = new Color(0.01f, 0.02f, 0.03f, 0.58f);
            _overlay.RegisterCallback<NavigationCancelEvent>(evt =>
            {
                BackFromAltar();
                evt.StopPropagation();
            });
            _overlay.RegisterCallback<NavigationMoveEvent>(MoveSelection, TrickleDown.TrickleDown);
            root.Add(_overlay);

            VisualElement panel = new VisualElement();
            panel.AddToClassList("expedition-menu-panel");
            panel.style.width = Length.Percent(90f);
            panel.style.maxWidth = 520;
            panel.style.maxHeight = Length.Percent(85f);
            panel.style.paddingLeft = panel.style.paddingRight = 20;
            panel.style.paddingTop = panel.style.paddingBottom = 16;
            panel.style.backgroundColor = new Color(0.065f, 0.09f, 0.135f, 0.98f);
            panel.style.color = new Color(0.94f, 0.96f, 0.98f);
            _overlay.Add(panel);

            var heading = new Label("祭壇");
            heading.style.fontSize = 24;
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            heading.style.marginBottom = 8;
            panel.Add(heading);

            if (TryFindDestination(_source.PointId, out Destination current))
            {
                var currentPoint = new Label($"現在地：{DisplayName(current)}")
                {
                    name = "fast-travel-current-point",
                    pickingMode = PickingMode.Ignore,
                };
                currentPoint.style.whiteSpace = WhiteSpace.Normal;
                currentPoint.style.marginBottom = 8;
                panel.Add(currentPoint);
            }

            _discoveryProgress = new Label
            {
                name = "fast-travel-discovery-progress",
                pickingMode = PickingMode.Ignore,
            };
            _discoveryProgress.style.marginBottom = 8;
            panel.Add(_discoveryProgress);

            var list = new ScrollView();
            list.style.flexShrink = 1f;
            _contents = list.contentContainer;
            panel.Add(list);
            _status = new Label { name = "fast-travel-status" };
            _status.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(_status);
            _close = new Button(BackFromAltar) { name = "fast-travel-close", text = "閉じる" };
            _close.AddToClassList("expedition-menu-button");
            panel.Add(_close);
            RenderMenu(string.Empty);
        }

        private void MoveSelection(NavigationMoveEvent evt)
        {
            if (evt.direction is not (NavigationMoveEvent.Direction.Up or NavigationMoveEvent.Direction.Down)
                || evt.target is not Button row || (row != _close && row.parent != _contents)) { return; }

            // 画面外の行も表示順にたどり、最終行から「閉じる」へ移れるようにする。
            int step = evt.direction == NavigationMoveEvent.Direction.Down ? 1 : -1;
            int index = row == _close ? _contents.childCount : _contents.IndexOf(row);
            row.focusController.IgnoreEvent(evt);
            evt.StopPropagation();
            for (index += step; index >= 0 && index <= _contents.childCount; index += step)
            {
                VisualElement next = index == _contents.childCount ? _close : _contents[index];
                if (next is not Button || !next.enabledInHierarchy) { continue; }
                next.Focus();
                if (next != _close) { _contents.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(next); }
                return;
            }
        }

        private static string DisplayName(Destination point) =>
            string.IsNullOrWhiteSpace(point.displayName) ? point.pointId : point.displayName;

        private void BackFromAltar()
        {
            if (!TryBackFromStorage()) { Close(); }
        }

        private void ReceiveForgiveness()
        {
            if (!IsOpen || IsTraveling || !HasOpenSession()) { return; }
            SisterProgression growth = GameManager.SisterProgression;
            int previous = growth.Level;
            if (growth.PendingLevel <= previous) { return; }
            growth.AdvanceAtAltar();
            string learned = previous < SisterProgressionTable.k_PrayerLevel && growth.CanPray
                ? "　「何もしない」が「祈る」に変化" : "";
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>()?.Squad;
            string capacity = squad?.UsesSisterSummoning == true
                ? $"　召喚コスト上限 {squad.CostAtLevel(previous)} → {squad.MaxCost}" : "";
            RenderMenu($"加護 Lv.{previous} → Lv.{growth.Level}{capacity}{learned}");
        }

        private void RenderMenu(string message)
        {
            _contents.Clear();
            _close.text = "閉じる";
            SisterProgression growth = GameManager.SisterProgression;
            bool canAdvance = growth.PendingLevel > growth.Level;
            string progress = ExpeditionItemDisplay.ShardProgress(growth);
            _contents.Add(new Label($"加護 Lv.{growth.Level}　{ExpeditionItemDisplay.k_BlessingShardName} {progress}")
            {
                name = "altar-shards", pickingMode = PickingMode.Ignore,
            });
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>()?.Squad;
            if (squad?.UsesSisterSummoning == true)
            {
                string capacity = canAdvance ? $"{squad.MaxCost} → {squad.CostAtLevel(growth.PendingLevel)}" : $"{squad.MaxCost}";
                _contents.Add(new Label($"シスターの召喚コスト上限　{capacity}") { name = "altar-summon-cost", pickingMode = PickingMode.Ignore });
            }
            var pray = new Button(ReceiveForgiveness)
            {
                name = "altar-forgiveness", text = ExpeditionItemDisplay.Forgiveness(growth),
            };
            pray.AddToClassList("expedition-menu-button");
            pray.SetEnabled(!IsTraveling && canAdvance);
            _contents.Add(pray);
            var storage = new Button(OpenStorage) { name = "altar-storage", text = "倉庫" };
            storage.AddToClassList("expedition-menu-button");
            storage.SetEnabled(!IsTraveling);
            _contents.Add(storage);
            var label = new Label("ファストトラベル") { pickingMode = PickingMode.Ignore };
            label.style.marginTop = 8;
            _contents.Add(label);
            Button first = null;
            int total = 0;
            int visited = 0;
            foreach (Destination destination in destinations)
            {
                if (!TryFindDestination(destination.pointId, out _)) { continue; }
                total++;
                if (!IsVisited(destination)) { continue; }
                visited++;
                if (destination.pointId == _source.PointId) { continue; }
                var button = new Button(() => TryTravel(destination.pointId))
                {
                    name = $"fast-travel-{destination.pointId}",
                    text = DisplayName(destination),
                };
                button.AddToClassList("expedition-menu-button");
                button.style.minHeight = 32;
                button.style.flexShrink = 0;
                button.SetEnabled(!IsTraveling);
                _contents.Add(button);
                if (first == null) { first = button; }
            }

            _discoveryProgress.text = $"発見した転移地点 {visited}/{total}";
            _status.text = first == null && string.IsNullOrEmpty(message) ? "訪問済みの移動先はありません。" : message;
            Button focus = IsTraveling ? _close : canAdvance ? pray : first ?? storage;
            focus.schedule.Execute(focus.Focus);
        }
    }
}
