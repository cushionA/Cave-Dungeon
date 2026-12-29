using UnityEngine;

namespace Game.Core
{
    /// <summary>6能力の上限が未設定の場合に使う互換設定。</summary>
    [CreateAssetMenu(fileName = "LevelUpConfig", menuName = "Game/LevelUpConfig")]
    public class LevelUpConfig : ScriptableObject
    {
        /// <summary>6能力の上限がない場合の最大レベル。能力上限が揃っている場合はその合計を使う。</summary>
        [Tooltip("6能力の上限がない場合の最大レベル。能力上限が揃っている場合はその合計を使う。")]
        [Min(1)]
        public int maxLevel = 99;
    }
}
