namespace Game.Core
{
    /// <summary>自陣営の参加者数と、報告された敵の数。</summary>
    public readonly struct FactionInfluenceCell
    {
        public ushort Presence { get; }
        public ushort Threat { get; }

        internal FactionInfluenceCell(ushort presence, ushort threat)
        {
            Presence = presence;
            Threat = threat;
        }
    }
}
