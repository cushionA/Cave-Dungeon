namespace Game.Core
{
    /// <summary>
    /// 片手⇔両手持ち切替とスキルソース判定を管理するピュアロジック。
    /// 両手持ちの攻撃力は CharacterStatCalculator.ApplyGripToWeaponAttributes が扱う。攻撃速度は持ち方で変えない。
    /// </summary>
    public class GripManager
    {
        private GripMode _currentGrip;

        public GripMode CurrentGrip => _currentGrip;

        public GripManager(GripMode initialGrip = GripMode.OneHanded)
        {
            _currentGrip = initialGrip;
        }

        /// <summary>片手⇔両手切替。戻り値:切替後のGripMode。</summary>
        public GripMode ToggleGrip()
        {
            _currentGrip = _currentGrip == GripMode.OneHanded
                ? GripMode.TwoHanded
                : GripMode.OneHanded;

            return _currentGrip;
        }

        /// <summary>
        /// スキル使用時のソース判定。
        /// 両手持ち→常にWeapon。片手持ち+盾あり→Shield。片手持ち+盾なし→Weapon。
        /// </summary>
        public static SkillSource DetermineSkillSource(GripMode grip, bool hasShield)
        {
            if (grip == GripMode.TwoHanded)
            {
                return SkillSource.Weapon;
            }

            return hasShield ? SkillSource.Shield : SkillSource.Weapon;
        }
    }
}
