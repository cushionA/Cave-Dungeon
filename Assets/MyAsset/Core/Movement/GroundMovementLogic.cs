using UnityEngine;

namespace Game.Core
{
    /// <summary>
    /// 地上移動のピュアロジック。MonoBehaviour非依存。
    /// MoveParamsとMovementInfoから移動結果を計算する。
    /// スタミナコストはMoveParams（CharacterInfo由来）から取得する。
    /// </summary>
    public class GroundMovementLogic
    {
        public const float k_MinJumpHoldTime = 0.05f;
        public const float k_MaxJumpHoldTime = 0.3f;

        // デフォルト値（MoveParams に値が設定されていない場合のフォールバック）。
        // データ駆動化: キャラ別調整値は MoveParams.dodgeDuration / dodgeSpeedMultiplier /
        // sprintSpeedMultiplier を使用する (GameManager.RegisterCharacter で CharacterInfo から転記)。
        public const float k_DodgeDuration = 0.25f;
        public const float k_DodgeSpeedMultiplier = 2.5f;
        public const float k_SprintSpeedMultiplier = 1.6f;

        /// <summary>
        /// Coyote Time: 接地から離れた後でもこの秒数以内はジャンプ入力を許容する猶予時間。
        /// プラットフォーマ系の定番ゲームフィール補正。
        /// データ駆動化: キャラ別値は MoveParams.coyoteTime を使用
        /// (GameManager.RegisterCharacter で CharacterInfo.coyoteTime から転記)。未設定時は本定数にフォールバック。
        /// </summary>
        public const float k_CoyoteTimeSeconds = 0.1f;

        // テスト互換用デフォルト値
        public const float k_DodgeStaminaCost = 15f;

        private bool _isJumping;
        private float _jumpHoldTimer;
        private bool _isDodging;
        private float _dodgeTimer;
        private bool _isSprinting;

        // Coyote Time: 直近接地からの経過秒数（常時累積。接地中は 0 に保たれる）。
        // 初期値 float.MaxValue は「未だ一度も接地していない」状態（空中スポーン等）で
        // Coyote ジャンプが誤発動しないようにするためのガード。
        private float _timeSinceLeftGround = float.MaxValue;

        public bool IsJumping => _isJumping;
        public bool IsDodging => _isDodging;
        public bool IsSprinting => _isSprinting;
        public bool IsDashing => _isDodging || _isSprinting;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>全内部状態をリセットする。テストハーネスの周回リセット用。リリースビルドでは除去。</summary>
        public void Reset()
        {
            _isJumping = false;
            _jumpHoldTimer = 0f;
            _isDodging = false;
            _dodgeTimer = 0f;
            _isSprinting = false;
            _timeSinceLeftGround = float.MaxValue;
        }
#endif

        /// <summary>
        /// 接地状態を毎フレーム通知する。接地中は _timeSinceLeftGround を 0 に保ち、
        /// 離れた後は deltaTime ごとに加算することで Coyote Time 判定用の経過時間を維持する。
        /// 呼び出し側は FixedUpdate 等で TryStartJump の前に必ず呼ぶこと。
        /// </summary>
        public void UpdateGroundedState(bool isGrounded, float deltaTime)
        {
            if (isGrounded)
            {
                _timeSinceLeftGround = 0f;
                return;
            }

            if (_timeSinceLeftGround == float.MaxValue)
            {
                return;
            }

            _timeSinceLeftGround += deltaTime;
        }

        /// <summary>
        /// 現在 Coyote Time 窓内か (定数フォールバック版)。既存テスト互換用に残置。
        /// 本体 (TryStartJump) はデータ駆動版 <see cref="IsInCoyoteWindowFor(in MoveParams)"/> を使用しており、
        /// 本プロパティはプロダクションコードから呼ばれていない。
        /// 既存テスト (CoyoteTimeTests) が全て IsInCoyoteWindowFor 側へ移行した段階で削除予定。
        /// </summary>
        public bool IsInCoyoteWindow => _timeSinceLeftGround < k_CoyoteTimeSeconds;

        /// <summary>
        /// 指定の MoveParams で Coyote Time 窓内か判定する (データ駆動版)。
        /// moveParams.coyoteTime &gt; 0 ならその値、それ以外は定数 <see cref="k_CoyoteTimeSeconds"/> にフォールバック。
        /// </summary>
        public bool IsInCoyoteWindowFor(in MoveParams moveParams)
        {
            return _timeSinceLeftGround < GetEffectiveCoyoteTime(moveParams);
        }

        /// <summary>
        /// MoveParams.coyoteTime の有効値を返す。
        /// 0 以下 (未設定) の場合は定数 <see cref="k_CoyoteTimeSeconds"/> にフォールバックし、
        /// 既存 CharacterInfo アセットで coyoteTime が未設定でも従来通りの挙動を保つ。
        /// </summary>
        private static float GetEffectiveCoyoteTime(in MoveParams p)
        {
            return p.coyoteTime > 0f ? p.coyoteTime : k_CoyoteTimeSeconds;
        }

        /// <summary>水平移動速度を計算する。facingDir は回避時の方向（1=右, -1=左）。</summary>
        public float CalculateHorizontalSpeed(float inputX, in MoveParams moveParams, float facingDir = 1f)
        {
            if (_isDodging)
            {
                // 入力方向が無い場合は向いている方向に回避
                float dodgeDir = Mathf.Abs(inputX) > 0.1f ? Mathf.Sign(inputX) : facingDir;

                // dashSpeed が設定されていればそれを使い、それが 0 の場合は
                // moveSpeed * dodgeSpeedMultiplier (キャラ別データ駆動、未設定なら定数フォールバック) を使う。
                if (moveParams.dashSpeed > 0f)
                {
                    return dodgeDir * moveParams.dashSpeed;
                }
                return dodgeDir * moveParams.moveSpeed * GetEffectiveDodgeSpeedMultiplier(moveParams);
            }

            float speed = _isSprinting
                ? moveParams.moveSpeed * GetEffectiveSprintSpeedMultiplier(moveParams)
                : moveParams.moveSpeed;
            return inputX * speed;
        }

        /// <summary>MoveParams.dodgeDuration の有効値 (0 以下なら定数フォールバック)。</summary>
        private static float GetEffectiveDodgeDuration(in MoveParams p)
        {
            return p.dodgeDuration > 0f ? p.dodgeDuration : k_DodgeDuration;
        }

        /// <summary>MoveParams.dodgeSpeedMultiplier の有効値 (0 以下なら定数フォールバック)。</summary>
        private static float GetEffectiveDodgeSpeedMultiplier(in MoveParams p)
        {
            return p.dodgeSpeedMultiplier > 0f ? p.dodgeSpeedMultiplier : k_DodgeSpeedMultiplier;
        }

        /// <summary>MoveParams.sprintSpeedMultiplier の有効値 (0 以下なら定数フォールバック)。</summary>
        private static float GetEffectiveSprintSpeedMultiplier(in MoveParams p)
        {
            return p.sprintSpeedMultiplier > 0f ? p.sprintSpeedMultiplier : k_SprintSpeedMultiplier;
        }

        /// <summary>
        /// ジャンプ開始判定。スタミナ消費あり。
        /// 接地中、または接地を離れてから k_CoyoteTimeSeconds 秒以内なら許容する (Coyote Time)。
        /// ジャンプ成立時に Coyote 窓を消費する (空中で 2 回目のジャンプは不可)。
        /// </summary>
        public float TryStartJump(bool jumpPressed, bool isGrounded, in MoveParams moveParams,
            ref float currentStamina)
        {
            if (!jumpPressed)
            {
                return 0f;
            }

            bool allowed = isGrounded || IsInCoyoteWindowFor(moveParams);
            if (!allowed)
            {
                return 0f;
            }

            if (moveParams.jumpStaminaCost > 0f && currentStamina < moveParams.jumpStaminaCost)
            {
                return 0f;
            }

            // ref引数がMoveParams内のフィールドを指していても、更新前の跳躍力を返す。
            float jumpForce = moveParams.jumpForce;
            currentStamina -= moveParams.jumpStaminaCost;
            _isJumping = true;
            _jumpHoldTimer = 0f;
            // Coyote 窓を消費して空中連打を防ぐ
            _timeSinceLeftGround = float.MaxValue;
            return jumpForce;
        }

        /// <summary>旧API互換（スタミナ消費なし版）。テスト用。</summary>
        public float TryStartJump(bool jumpPressed, bool isGrounded, in MoveParams moveParams)
        {
            float dummy = float.MaxValue;
            return TryStartJump(jumpPressed, isGrounded, moveParams, ref dummy);
        }

        /// <summary>可変高度ジャンプの更新。</summary>
        public float UpdateJumpHold(bool jumpHeld, float deltaTime)
        {
            if (!_isJumping)
            {
                return 0f;
            }

            _jumpHoldTimer += deltaTime;

            if (_jumpHoldTimer >= k_MaxJumpHoldTime)
            {
                _isJumping = false;
                return 0f;
            }

            if (!jumpHeld && _jumpHoldTimer >= k_MinJumpHoldTime)
            {
                _isJumping = false;
                return 0f;
            }

            return 1f;
        }

        /// <summary>回避開始（単押し）。スタミナコストはMoveParamsから取得。</summary>
        public bool TryStartDodge(bool dodgePressed, ref float currentStamina, in MoveParams moveParams)
        {
            float cost = moveParams.dodgeStaminaCost > 0f
                ? moveParams.dodgeStaminaCost
                : k_DodgeStaminaCost;

            if (!dodgePressed || _isDodging || currentStamina < cost)
            {
                return false;
            }

            currentStamina -= cost;
            _isDodging = true;
            _dodgeTimer = 0f;
            return true;
        }

        /// <summary>回避の時間経過処理。</summary>
        public bool UpdateDodge(float deltaTime, in MoveParams moveParams)
        {
            if (!_isDodging)
            {
                return false;
            }

            _dodgeTimer += deltaTime;

            if (_dodgeTimer >= GetEffectiveDodgeDuration(moveParams))
            {
                _isDodging = false;
                return false;
            }

            return true;
        }

        /// <summary>スプリント更新（長押し）。スタミナコストはMoveParamsから取得。</summary>
        public void UpdateSprint(bool sprintHeld, ref float currentStamina,
            float deltaTime, in MoveParams moveParams)
        {
            _isSprinting = !_isDodging && sprintHeld && TrySprintStep(ref currentStamina, deltaTime, moveParams, out _);
        }

        /// <summary>実際に移動する1ステップ分だけ消費し、速度に掛ける倍率を返す。</summary>
        public static bool TrySprintStep(ref float currentStamina, float deltaTime, in MoveParams moveParams,
            out float speedMultiplier)
        {
            speedMultiplier = 1f;
            if (!(currentStamina > 0f) || !float.IsFinite(currentStamina) || !(deltaTime > 0f)
                || !float.IsFinite(deltaTime) || !float.IsFinite(moveParams.sprintStaminaPerSecond)
                || !float.IsFinite(moveParams.sprintSpeedMultiplier)) { return false; }
            float costPerSecond = moveParams.sprintStaminaPerSecond > 0f
                ? moveParams.sprintStaminaPerSecond
                : 10f;
            float cost = costPerSecond * deltaTime;
            bool enough = currentStamina >= cost;
            currentStamina = Mathf.Max(0f, currentStamina - cost);
            if (enough) { speedMultiplier = GetEffectiveSprintSpeedMultiplier(moveParams); }
            return enough;
        }

        /// <summary>旧API互換。</summary>
        public void UpdateSprint(bool sprintHeld, ref float currentStamina, float deltaTime)
        {
            MoveParams defaultParams = default;
            UpdateSprint(sprintHeld, ref currentStamina, deltaTime, defaultParams);
        }

        // --- 旧API互換 ---
        public bool TryStartDash(bool dashPressed, ref float currentStamina, in MoveParams moveParams)
        {
            return TryStartDodge(dashPressed, ref currentStamina, moveParams);
        }

        public bool UpdateDash(float deltaTime, in MoveParams moveParams)
        {
            return UpdateDodge(deltaTime, moveParams);
        }

        public static bool CheckGrounded(float positionY, float groundLevel, float threshold)
        {
            return positionY <= groundLevel + threshold;
        }

        /// <summary>
        /// 斜面法線に沿って水平 velocity を射影する。
        /// maxSlopeAngleDegrees を超える急勾配では Vector2.zero を返す（登坂不可）。
        /// </summary>
        /// <param name="velocity">現在の水平速度ベクトル（Y 成分は無視される）。</param>
        /// <param name="groundNormal">BoxCast で取得した地面法線。正規化済みを想定。</param>
        /// <param name="maxSlopeAngleDegrees">許容する最大登坂角度（デフォルト 45°）。</param>
        public static Vector2 ProjectVelocityOnSlope(Vector2 velocity, Vector2 groundNormal,
            float maxSlopeAngleDegrees = 45f)
        {
            if (velocity.sqrMagnitude < 0.0001f)
            {
                return Vector2.zero;
            }

            float slopeAngle = Vector2.Angle(Vector2.up, groundNormal);
            if (slopeAngle > maxSlopeAngleDegrees)
            {
                return Vector2.zero;
            }

            // 平坦に近い場合はそのまま返す（射影誤差を避ける）
            if (slopeAngle < 0.5f)
            {
                return velocity;
            }

            // 法線から斜面タンジェント（rightward 方向）を導出し、移動方向に合わせる
            Vector2 slopeTangent = new Vector2(groundNormal.y, -groundNormal.x);
            if (velocity.x < 0f)
            {
                slopeTangent = -slopeTangent;
            }

            return slopeTangent * Mathf.Abs(velocity.x);
        }
    }
}
