using UnityEngine;
using Game.Core;

namespace Game.Runtime
{
    /// <summary>
    /// 2Dの仲間キャラクターMonoBehaviour。
    /// 共有MP（被弾時のバリア・消滅と復帰）とプレイヤーへの簡易追従だけを持つ。
    /// 2DのAI判断は撤去済み（#271）。3Dの仲間は CompanionController3D と CompanionTactics3D で動く。
    /// </summary>
    public class CompanionCharacter : BaseCharacter
    {
        [Header("MP設定")]
        [SerializeField] private CompanionMpSettings _mpSettings;

        [Header("追従設定")]
        [SerializeField] private float _followDistance = 2.0f;
        [SerializeField] private float _maxLeashDistance = 15.0f;
        [SerializeField] private Transform _playerTransform;
        private BaseCharacter _playerCharacter;

        private SpriteRenderer _spriteRenderer;
        private bool _vanishApplied;
        private float _alphaBeforeVanish;
        private CompanionMpManager _mpManager;

        /// <summary>被弾をMPで受けるバリア。SoA未登録の間は null。</summary>
        public CompanionMpManager MpManager => _mpManager;

        /// <summary>テスト/エディタ用: CompanionMpSettingsを設定する。</summary>
        public void SetMpSettings(CompanionMpSettings settings) { _mpSettings = settings; }

        protected override void Awake()
        {
            base.Awake();
            _spriteRenderer = GetComponent<SpriteRenderer>();
        }

        protected override void Start()
        {
            base.Start();
            CharacterRegistry.RegisterAlly(ObjectHash);

            // プレイヤーが指定されていなければハッシュ経由で取得 (GameManager 中央ハブ原則)。
            // CharacterRegistry.PlayerHash → GameManager.Data.GetManaged で O(1) アクセスし、
            // FindGameObjectWithTag (内部で全 GameObject 走査 O(n)) を回避する (Issue #75 HIGH-Hub-1)。
            if (_playerTransform == null)
            {
                int playerHash = CharacterRegistry.PlayerHash;
                if (playerHash != 0 && GameManager.Data != null)
                {
                    ManagedCharacter playerManaged = GameManager.Data.GetManaged(playerHash);
                    if (playerManaged != null)
                    {
                        _playerTransform = playerManaged.transform;
                    }
                }

                // PlayerCharacter.Start が未到達 (Unity の Start 実行順は不定) の場合のみ
                // Tag 検索を一度だけフォールバックとして使う
                if (_playerTransform == null)
                {
                    GameObject player = GameObject.FindGameObjectWithTag("Player");
                    if (player != null)
                    {
                        _playerTransform = player.transform;
                    }
                }
            }
            if (_playerTransform != null) { _playerCharacter = _playerTransform.GetComponent<BaseCharacter>(); }

            InitializeMp();
        }

        private void InitializeMp()
        {
            if (_mpManager != null || GameManager.Data == null)
            {
                return;
            }

            int initialReserveMp = _mpSettings.maxReserveMp > 0 ? _mpSettings.maxReserveMp : 100;
            _mpManager = new CompanionMpManager(new SoAExecutionWorld(GameManager.Data), ObjectHash,
                initialReserveMp, _mpSettings);
            _mpManager.OnVanish += OnCompanionVanish;
            _mpManager.OnReturn += OnCompanionReturn;
            OnCompanionReturn();
        }

        public override void PrepareObservationTick(float deltaTime)
        {
            base.PrepareObservationTick(deltaTime);
            // 消滅中も含めて、共有MPの回復を固定更新ごとに一度だけ進める。
            if (isActiveAndEnabled && _mpManager != null && GameManager.IsCharacterValid(ObjectHash))
            {
                _mpManager.Tick(deltaTime);
            }
            if (isActiveAndEnabled) { SyncAvailability(); }
        }

        public override void SimulateCharacterTick(float deltaTime, float currentTime)
        {
            if (!IsAlive || _playerTransform == null) { return; }
            SyncAvailability();
            if (_vanishApplied || (GameManager.Actions != null && GameManager.Actions.IsPhysicsControlled(ObjectHash))) { return; }
            ApplySimpleFollow();
        }

        private bool TryGetFollowPositions(out Vector2 myPosition, out Vector2 playerPosition)
        {
            int playerHash = CharacterRegistry.PlayerHash;
            bool registered = GameManager.IsCharacterValid(playerHash);
            ManagedCharacter livePlayer = _playerCharacter != null ? _playerCharacter : GameManager.Data?.GetManaged(playerHash);
            if ((_playerCharacter != null || registered) && GameManager.PhysicsSceneOf(this) != GameManager.PhysicsSceneOf(livePlayer))
            {
                myPosition = playerPosition = default;
                return false;
            }
            myPosition = PhysicsPosition;
            playerPosition = _playerCharacter != null ? _playerCharacter.PhysicsPosition
                : registered ? GameManager.Data.GetVitals(playerHash).position : myPosition;
            return true;
        }

        /// <summary>
        /// プレイヤーへの簡易追従。離れすぎたらプレイヤーの背後へ移す。
        /// </summary>
        private void ApplySimpleFollow()
        {
            if (!TryGetFollowPositions(out Vector2 myPos, out Vector2 playerPos))
            {
                SetPhysicsVelocity(new Vector2(0f, PhysicsVelocity.y));
                return;
            }
            float sqrDist = (myPos - playerPos).sqrMagnitude;

            if (sqrDist > _maxLeashDistance * _maxLeashDistance)
            {
                Vector2 teleportPos = playerPos + new Vector2(
                    _isFacingRight ? -_followDistance : _followDistance, 0f);
                SetPhysicsPosition(teleportPos);
                SetPhysicsVelocity(Vector2.zero);
            }
            else if (sqrDist > _followDistance * _followDistance)
            {
                // 追従
                MoveParams moveParams = GetEffectiveMoveParams(GameConstants.k_FallbackMoveSpeed);
                float dir = playerPos.x > myPos.x ? 1f : -1f;
                SetPhysicsVelocity(new Vector2(dir * moveParams.moveSpeed * 0.8f, PhysicsVelocity.y));
                SetFacing(dir > 0f);
            }
            else
            {
                SetPhysicsVelocity(new Vector2(0f, PhysicsVelocity.y));
            }
        }

        private void OnCompanionVanish()
        {
            GameManager.Actions?.ReleaseHeldInputs(ObjectHash);
            if (gameObject.activeInHierarchy) { SyncAvailability(); }
        }
        private void OnCompanionReturn()
        {
            if (gameObject.activeInHierarchy) { SyncAvailability(); }
            else { RestoreAvailability(); }
        }

        private void OnEnable() => SyncAvailability();
        private void OnDisable()
        {
            // 停止しても、存在状態は共有データの正本に従う。
            // GameObjectの終了・プール返却では保存した物理設定を戻す。
            if (gameObject.activeInHierarchy) { SyncAvailability(); }
            else { RestoreAvailability(); }
        }

        private void SyncAvailability()
        {
            bool vanished = GameManager.IsCharacterValid(ObjectHash) && GameManager.Data.GetFlags(ObjectHash).IsVanished;
            if (!vanished) { RestoreAvailability(); return; }
            if (_vanishApplied) { return; }
            _vanishApplied = true;
            _alphaBeforeVanish = _spriteRenderer != null ? _spriteRenderer.color.a : 1f;
            SetPhysicsBodySuspended(true);
            if (_spriteRenderer != null)
            {
                Color color = _spriteRenderer.color;
                color.a = _alphaBeforeVanish * 0.3f;
                _spriteRenderer.color = color;
            }
        }

        private void RestoreAvailability()
        {
            if (!_vanishApplied) { return; }
            _vanishApplied = false;
            SetPhysicsBodySuspended(false);
            if (_spriteRenderer != null)
            {
                Color color = _spriteRenderer.color;
                color.a = _alphaBeforeVanish;
                _spriteRenderer.color = color;
            }
        }

        private void DisposeMp()
        {
            if (_mpManager == null) { return; }
            _mpManager.OnVanish -= OnCompanionVanish;
            _mpManager.OnReturn -= OnCompanionReturn;
            _mpManager.Dispose();
            _mpManager = null;
        }

        protected override void OnDestroy()
        {
            RestoreAvailability();
            DisposeMp();
            CharacterRegistry.Unregister(ObjectHash, this);
            base.OnDestroy();
        }

        public override void OnPoolReturn()
        {
            RestoreAvailability();
            DisposeMp();
            CharacterRegistry.Unregister(ObjectHash, this);
            base.OnPoolReturn();
        }

        public override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            CharacterRegistry.RegisterAlly(ObjectHash);
            InitializeMp();
        }
    }
}
