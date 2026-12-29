namespace Game.Core
{
    /// <summary>発射時の受取人と進行。直撃と、後で致死になる状態効果で同じ値を使う。</summary>
    public readonly struct ProjectileReward
    {
        private readonly ulong _load;
        private readonly ulong _selection;
        public ActorRef Owner { get; }

        public ProjectileReward(SaveManager saves, ActorRef owner)
        {
            _load = saves.LoadRevision;
            _selection = saves.ActiveSlotRevision;
            Owner = owner;
        }

        public bool IsCurrent(SaveManager saves) => saves != null
            && saves.LoadRevision == _load && saves.ActiveSlotRevision == _selection;

        public ActorRef RecipientFor(SaveManager saves) => IsCurrent(saves) ? Owner : default;
    }

    /// <summary>死亡時の個体を保持する通知。既に登録解除済みでも別個体へ解決し直さない。</summary>
    public readonly struct ActorDeathEvent
    {
        public ActorRef Dead { get; }
        public ActorRef Killer { get; }
        // 飛翔体以外なら null。飛翔体の帰属がない、または失効した場合は無効な ActorRef。
        public ActorRef? ProjectilePartyOwner { get; }
        public ActorDeathEvent(ActorRef dead, ActorRef killer, ActorRef? projectilePartyOwner = null)
        {
            Dead = dead;
            Killer = killer;
            ProjectilePartyOwner = projectilePartyOwner;
        }
    }
}
