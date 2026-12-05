using Game.Core;

namespace Game.Runtime
{
    /// <summary>
    /// 2Dの敵キャラクターMonoBehaviour。
    /// SoA登録・接地判定・位置同期と、敵としての登録だけを持つ。
    /// 2DのAI判断は撤去済み（#271）。3Dの敵は別系統の戦術で動く。
    /// </summary>
    public class EnemyCharacter : BaseCharacter
    {
        private DamageDealer _damageDealer;

        public DamageDealer DamageDealer => _damageDealer;

        protected override void Awake()
        {
            base.Awake();
            _damageDealer = GetComponentInChildren<DamageDealer>();
        }

        protected override void Start()
        {
            base.Start();
            CharacterRegistry.RegisterEnemy(ObjectHash);
        }

        protected override void OnDestroy()
        {
            CharacterRegistry.Unregister(ObjectHash, this);
            base.OnDestroy();
        }

        public override void OnPoolReturn()
        {
            CharacterRegistry.Unregister(ObjectHash, this);
            base.OnPoolReturn();
        }

        public override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            CharacterRegistry.RegisterEnemy(ObjectHash);
        }
    }
}
