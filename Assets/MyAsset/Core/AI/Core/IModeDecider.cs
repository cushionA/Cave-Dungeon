namespace Game.Core
{
    /// <summary>取得済みの観測から自律的なモード変更を提案する。</summary>
    public interface IModeDecider
    {
        bool TryPropose(in ModeDecisionView view, out ModeProposal proposal);
    }
}
