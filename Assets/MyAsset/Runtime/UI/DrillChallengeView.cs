using System;
using System.Globalization;
using Game.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Game.Runtime
{
    /// <summary>訓練の編成画面を閉じた後も同じドキュメント上に時計・結果を表示する。</summary>
    internal sealed class DrillChallengeView : IDisposable
    {
        private readonly ExpeditionReinforcementDrill3D _drill;
        private readonly PlayerCharacterInput3D _input;
        private readonly VisualElement _selection;
        private readonly Button _start;
        private readonly Label _rules;
        private readonly VisualElement _clock;
        private readonly Label _remaining;
        private readonly Label _objective;
        private readonly Button _exit;
        private readonly VisualElement _result;
        private readonly Button _dismiss;
        private Button _submit;
        private int _shownTenths = -1;

        internal DrillChallengeView(VisualElement root, ExpeditionReinforcementDrill3D drill, PlayerCharacterInput3D input)
        {
            _drill = drill;
            _input = input;
            _selection = root.Q("drill-selection");
            _start = _selection.Q<Button>("drill-time-attack");
            _rules = _selection.Q<Label>("drill-rules");
            _clock = root.Q("drill-clock");
            _remaining = _clock.Q<Label>("drill-remaining");
            _objective = _clock.Q<Label>("drill-objective");
            _exit = _clock.Q<Button>("drill-exit");
            _result = root.Q("drill-result");
            _dismiss = _result.Q<Button>("drill-dismiss");
            _start.clicked += _drill.StartTimeAttack;
            _exit.clicked += _drill.Withdraw;
            _dismiss.clicked += Hide;
        }

        private bool BlocksClick(Vector2 position) => ExpeditionPointerInput.BlocksGameplayClick(position, _clock)
            || ExpeditionPointerInput.BlocksGameplayClick(position, _result);

        internal void ShowSelection(ChallengeDefinition challenge, LeaderboardEntry best)
        {
            Show(_selection, _start);
            _start.text = $"タイムアタック開始  {challenge.TimeLimit:0.#}秒";
            _rules.text = $"{challenge.ChallengeName}　{challenge.Description}";
            _selection.Q<Label>("drill-best").text = BestSummary(best);
            _start.Focus();
        }

        private void Show(VisualElement screen, Button submit)
        {
            Hide();
            _submit = submit;
            screen.style.display = DisplayStyle.Flex;
            if (_input == null) { return; }
            _input.RegisterSubmitBlocker(HasSubmitFocus);
            if (screen != _selection) { _input.RegisterGameplayClickBlocker(BlocksClick); }
        }

        private bool HasSubmitFocus() => _submit != null && _submit.enabledInHierarchy
            && _submit.focusController?.focusedElement == _submit;

        internal void RequireStartPoint() => _rules.text = "訓練の受付に戻って開始してください。";

        internal void RequireAttackEnd() => _rules.text = "味方の攻撃が終わってから、もう一度開始してください。";

        internal void ShowClock()
        {
            Show(_clock, _exit);
            _shownTenths = -1;
        }

        internal void UpdateClock(float remaining, bool opponentAlive)
        {
            int tenths = Mathf.CeilToInt(Mathf.Max(0f, remaining) * 10f);
            if (tenths == _shownTenths) { return; }
            _shownTenths = tenths;
            Span<char> text = stackalloc char[16];
            (tenths * 0.1f).TryFormat(text, out int count, "F1", CultureInfo.InvariantCulture);
            text[count] = '秒';
            _remaining.SetText(text[..(count + 1)]);
            _objective.text = opponentAlive ? "訓練相手を倒せ" : "騎士をゴールへ";
        }

        internal void ShowResult(ChallengeResult result, LeaderboardEntry best, string outcome)
        {
            Show(_result, _dismiss);
            _result.Q<Label>("drill-outcome").text = result.isNewRecord ? $"{outcome}　自己ベスト更新" : outcome;
            _result.Q<Label>("drill-score").text =
                $"{result.clearTime:0.00}秒　スコア {result.score}　ランク {Rank(result.rank)}";
            _result.Q<Label>("drill-record").text = BestSummary(best);
            _dismiss.Focus();
        }

        private static string BestSummary(LeaderboardEntry best)
        {
            string record = best.clearCount == 0 ? "自己ベスト　未クリア"
                : $"自己ベスト　{best.bestTime:0.00}秒　{best.bestScore}点　{Rank(best.rank)}";
            return $"{record}\n挑戦 {best.attemptCount} 回　クリア {best.clearCount} 回";
        }

        private static string Rank(ChallengeRank rank) => rank switch
        {
            ChallengeRank.Bronze => "銅",
            ChallengeRank.Silver => "銀",
            ChallengeRank.Gold => "金",
            ChallengeRank.Platinum => "プラチナ",
            _ => "なし"
        };

        internal void Hide()
        {
            if (_input != null)
            {
                _input.UnregisterGameplayClickBlocker(BlocksClick);
                _input.UnregisterSubmitBlocker(HasSubmitFocus);
            }
            _submit = null;
            _selection.style.display = DisplayStyle.None;
            _clock.style.display = DisplayStyle.None;
            _result.style.display = DisplayStyle.None;
        }

        public void Dispose()
        {
            Hide();
            _start.clicked -= _drill.StartTimeAttack;
            _exit.clicked -= _drill.Withdraw;
            _dismiss.clicked -= Hide;
        }
    }
}
