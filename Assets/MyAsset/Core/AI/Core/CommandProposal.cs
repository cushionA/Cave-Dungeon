namespace Game.Core
{
    /// <summary>現在の指揮判断が返す号令の提案。発令者は登録世代付きで保持する。</summary>
    public readonly struct CommandProposal
    {
        public BroadcastAction Action { get; }
        public FieldOrderIssuer Issuer { get; }
        public ActorRef Source { get; }

        public CommandProposal(BroadcastAction action, FieldOrderIssuer issuer, ActorRef source)
        {
            Action = action;
            Issuer = issuer;
            Source = source;
        }
    }
}
