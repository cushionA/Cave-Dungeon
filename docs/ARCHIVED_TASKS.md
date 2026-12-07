# アーカイブ済みタスク

> 2026-12-07 に後回しタスクの管理を [GitHub Issues](https://github.com/cushionA/Cave-Dungeon/issues) へ移行した（[イシュー運用](../.claude/rules/issue-workflow.md)）。本ファイルは過去の記録として残し、新しい項目は追加しない。完了したイシューは GitHub 上で閉じたまま残す。

`docs/FUTURE_TASKS.md` で完了（✅）となってから **6 ヶ月以上**経過したタスクを、
本ファイルに移動して保管する。

- 目的: 本体 FUTURE_TASKS.md のスキャン負荷を下げる（consume-future-tasks 実行時のトークン消費削減）
- 運用: 手動・不定期。PR レビュー後や月末などに定期的に実施
- 記録事項: 元の節と内容をそのまま移す（履歴として残すため、要約しない）

---

## 2026-12-06 旧2D試作の撤去に伴うアーカイブ

実行経路の撤去で対象を失った項目を移す。チェック欄と検証結果は当時の状態を記録する。 [撤去記録](reports/migrations/2026-12-06_remove-2d-runtime.md)

### 設計改善

- [x] 🟡✓ **Integration_WallKickTests の壁蹴り回帰失敗** (2026-04-26 検出)
  - **背景**: main 上の PlayMode テスト 3 本が失敗。PR #69 の `TryWallKickWithAlternation` 導入で TryStartJump を先に呼ぶ経路に変わり、テスト fixture の壁配置がもたらす副作用が顕在化
  - **症状**:
    - facingRight=true 壁蹴り X 速度: Expected `+8.0` → Actual `0.0`
    - WallKick 非所持時: Expected `Y速度 <= 0` → Actual `+14.35` (通常ジャンプが成立)
  - **真因 (Unity の物理エンジン挙動)**:
    1. テスト fixture の壁を `transform.position` を `AddComponent<BoxCollider2D>` 後に変更していたため、`Physics2D.autoSyncTransforms = false` (Unity デフォルト) と相まって物理エンジンの bounds キャッシュが原点 (0, 0, 0) のまま残り、Player の足元 BoxCast (Y range [1.425, 1.575]) が壁を地面と誤検出 → 通常ジャンプが成立 (Y=14.35)
    2. 壁を Player の足元 Y 範囲外に持ち上げて bounds キャッシュも修正した後も、壁蹴り仕様 (「壁に向かって蹴り進む」 = facingDir と同符号) で Player が壁と物理衝突して velocity.x が 0 にリセットされる
  - **修正内容**: PR TBD (feature/wallkick-integration-fix) で対応
    - `CreateWallRight` / `CreateWallLeft`: 壁の下端を Player スポーン Y (= 2) と揃え、`transform.position` を `AddComponent` より先に設定、`Physics2D.SyncTransforms()` を明示呼び出し
    - `SpawnPlayer`: 同じく `Physics2D.SyncTransforms()` を呼んで Player collider の bounds 同期
    - 各テストで `Physics2D.IgnoreCollision(playerCol, wallCol, true)` を呼んで、壁蹴り後の物理衝突 (壁にめり込んで velocity.x が 0 にリセット) を回避。OverlapBox / BoxCast は layer mask 経由なので壁検出には影響しない
  - **検証**: 4/4 PlayMode Pass、全 PlayMode 106/106 Pass、全 EditMode 1537/1537 Pass
  - **関連PR**: PR #69 (壁蹴り共通モジュール化 + 左右交互制約) で発生、修正は TBD

- [x] **壁蹴り経路の PlayMode 結合テスト欠落** — `AdvancedMovementLogic.TryWallKick` の純ロジック単体テストは 5 本あるが (PR #35)、PlayerCharacter の `IsTouchingWall` + `TryWallKick` 呼び出し経路を GameObject 配置で再現する結合テストがない
  - 修正案: 壁 GameObject + Player + AbilityFlag.WallKick 付与 → 空中ジャンプ入力で Rigidbody2D.linearVelocity が壁から離れる方向にキックされることを検証
  - 優先度: 🟢 Minor
  - ✅ PR TBD (batch-movement-data-driven) で `Assets/Tests/PlayMode/Integration_WallKickTests.cs` 追加 (3 ケース): (1) 壁接触 + WallKick + 空中ジャンプで -X, +Y にキック、(2) WallKick 非所持時は不成立、(3) 壁未接触時は不成立。`_jumpBufferTimer` をリフレクションで直接セットして空中ジャンプ入力を再現

- [x] **CameraShakeController と Cinemachine 併用時の設計** → **仕様外として確定** (2026-04-26)
  - **方針**: Cinemachine は導入しない。ProCamera2D 採用方針 (L447 参照) に統一。Camera シェイクは ProCamera2D 導入後に同アセットの Shake 機能へ置換予定 (L454)
  - 対象: `Assets/MyAsset/Runtime/Camera/CameraShakeController.cs`
  - 優先度: 🟢 Minor

### Movement 拡張機能（包括レビュー 2026-04-18）

- [ ] 🟡✓ **カメラシェイクAPI — ProCamera2DShake への置換** (2026-04-26 ProCamera2D 導入済み、着手可能)
  - **背景**: PR #35 で第一段階 (自前 Perlin 駆動 MonoBehaviour) を実装済み。2026-04-26 に ProCamera2D アセットを `Assets/ProCamera2D/` に導入完了 (`ProCamera2DShake.cs` 確認)
  - **撤去対象**:
    - `Assets/MyAsset/Runtime/Camera/CameraShakeController.cs` — Perlin ノイズ駆動 MonoBehaviour
    - `Assets/MyAsset/Core/Camera/CameraShakeParams.cs` — 置換時に ProCamera2DShake のシェイクプリセット引数に変換
    - `GameEvents.OnCameraShakeRequested` / `FireCameraShakeRequested` — ProCamera2DShake.Shake() 直呼びに置換するか、購読器を ProCamera2DShake へ置換
  - **残タスク**:
    - [ ] `CameraShakeController` を撤去し、`ProCamera2DShake.Shake(preset)` 呼出経路に置換
    - [ ] 呼び出し経路の配線 (`DamageReceiver` / `ProjectileManager.ProcessExplosion` / 着地強調)
    - [ ] シェイクプリセット (Hit / Explosion / Land 等) を ScriptableObject 化するか定数で登録

- [ ] 🟡✓ **動的カメラBounds切替** (2026-04-26 ProCamera2D 導入済み、着手可能)
  - **背景**: エリア遷移時のカメラ範囲切替
  - **仕様**: `ProCamera2DNumericBoundaries` または `ProCamera2DRooms` を利用し、`GameEvents.OnAreaTransition` の通知で bounds を切替
  - **対象**: `Assets/MyAsset/Runtime/Camera/ProCamera2DRoomsAdapter.cs`、`LevelStreamingOrchestrator`

- [ ] 🟡✓ **Look-Ahead — Inspector 設定のみで完了 (コード変更不要)** (2026-04-26 検証済み)
  - **背景**: プレイヤー移動方向に先行してカメラを動かす機能
  - **検証結果**: `ProCamera2DForwardFocus` は self-contained で、`ProCamera2D.TargetsMidPoint` の前後フレーム差分から target velocity を自動推定する。PlayerCharacter から velocity を渡すコードは**不要**。
  - **作業**:
    1. ProCamera2D 構成済みの Camera GameObject に `ProCamera2DForwardFocus` コンポーネントを Add
    2. Inspector で `LeftFocus` / `RightFocus` / `TopFocus` / `BottomFocus` を調整 (デフォルト 0.25、画面サイズに対する比率)
    3. `Progressive` (連続滑らか) / `MaintainInfluenceOnStop` (停止時保持) を仕様に応じて設定
  - **対象**: Camera Prefab のみ (人間 Inspector 操作)
  - **コード PR 不要**: 関連 PR で Adapter 検討も実施したが、ProCamera2DForwardFocus の実装が velocity 入力を外部から受けないため YAGNI 原則で Adapter は作らない

- [x] **一方通行プラットフォーム（drop-through）未実装** — 仕様確定 (2026-04-23 レビュー)
  - 下入力＋ジャンプで床を抜ける機能
  - 推奨: `PlatformEffector2D` + プレイヤーのレイヤー一時切替方式
  - ✅ `Core/Movement/DropThroughLogic.cs` (ピュアロジック) + `Runtime/Collision/DropThroughPlatform.cs` (マーカー MonoBehaviour) + `PlayerCharacter` に発動 API 追加で実装。レイヤーを `CharaInvincible` に一時切替 (`k_DropThroughDurationSeconds = 0.3f`)
