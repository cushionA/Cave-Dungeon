namespace Game.Core
{
    /// <summary>AIの標的選択に使う素の攻防合計と属性別の弱点。</summary>
    public readonly struct ActorCombatSummary
    {
        public readonly int AttackPower;
        public readonly int DefensePower;
        public readonly Element WeakPoints;

        private ActorCombatSummary(int attackPower, int defensePower, Element weakPoints)
        {
            AttackPower = attackPower;
            DefensePower = defensePower;
            WeakPoints = weakPoints;
        }

        internal static ActorCombatSummary From(in CombatStats combat) =>
            new ActorCombatSummary(combat.attack.Total, combat.defense.Total, GetWeakPoints(combat.defense));

        private static Element GetWeakPoints(in ElementalStatus defense)
        {
            Element weak = default;
            if (defense.slash <= 0) { weak |= Element.Slash; }
            if (defense.strike <= 0) { weak |= Element.Strike; }
            if (defense.pierce <= 0) { weak |= Element.Pierce; }
            if (defense.fire <= 0) { weak |= Element.Fire; }
            if (defense.thunder <= 0) { weak |= Element.Thunder; }
            if (defense.light <= 0) { weak |= Element.Light; }
            if (defense.dark <= 0) { weak |= Element.Dark; }
            return weak;
        }
    }
}
