namespace Game.Core
{
    /// <summary>買い戻しの結果。失敗したときは何も変えない。</summary>
    public enum BuybackResult : byte
    {
        Bought,
        /// <summary>指定した記録がない（ロードなどで消えた）。</summary>
        NoEntry,
        NotEnoughFunds,
        /// <summary>所持品に空きがない。</summary>
        NoSpace,
    }
}
