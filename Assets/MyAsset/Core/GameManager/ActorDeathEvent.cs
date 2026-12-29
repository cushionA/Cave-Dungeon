namespace Game.Core
{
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
