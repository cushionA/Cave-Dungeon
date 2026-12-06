using System.Collections.Generic;

namespace Game.Core
{
    /// <summary>遭遇の読み取り専用データから、号令の提案を出力へ追加する。</summary>
    public interface ICommandDecider
    {
        void Decide(in SquadDecisionView view, List<CommandProposal> output);
    }
}
