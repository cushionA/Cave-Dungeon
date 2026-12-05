---
date: 2026-12-05
session_topic: AIデータフロー改善（3D）フェーズ1完了と次の作業
status: paused
branch: feature/AIデータフロー整理
related_pr: null
last_commit: 41f238a
---

## 現在地

- **完了タスク**:
  - `c3ac379`〜`870f4ee` 3D AIデータの再設計書 [AIDataRefactor3D](../../../designs/systems/AIDataRefactor3D.md) と決定事項
  - `41f238a` フェーズ1: キャラクター空間データの共有表（`Core/Spatial/`）と、固定更新末尾での一括同期。`EncounterObservation3D` は表から読む
  - 担当外の作業は issue に分割済み: #270（位置・コンポーネント読み取りの置き換え）、#271（2D撤去）、#272（集団戦の指揮の層）、#273（判断エンジンの差し替え）、#274（SoAの熱冷分離）、#275（`ActorRef` の世代を uint に）
- **進行中（合意済み・未実装）**: 空間表への追加3点と、表に載せる判断基準の明文化（下記「次セッションでやること」1〜2）
- **未着手（本ブランチの担当範囲）**: フェーズ2〜5（知覚の表、観測の一本化と縮小、戦闘の要約、判断状態とモード判断の分離）

## 次セッションでやること

1. **テスト実行**（このセッションではUnityを起動できず未実行。コンパイルも未確認）
   - EditMode: `CharacterSpatialTableTests`（5件）
   - PlayMode: `CharacterSpatialSync3DPlayTests`（4件）、既存の `EncounterObservation3DPlayTests` と `EncounterCombat3D` 系
   - 通ったら `designs/call-paths.json` の `AICore_CharacterSpatial3D` を `runtime_tested` にしてハッシュを記録
2. **空間表への追加（合意済み、行は16Bのまま）**
   - `ActorMotionFlags` に「胴の当たり判定が有効」の1ビットを追加（接近経路が `Body.enabled` を見ている。仲間の消滅中を区別する）
   - `ActorMotion3D.worldSlot` を「シーンの番号」に置き換え、番号から `Scene` と `PhysicsScene` の両方を引けるようにする（観測に残っている `character.gameObject.scene` の読み取りを消す）
   - `ActorBody3D` に高さを足元から計算する関数を追加（高さ = 2 ×（中心の高さ − 足元の高さ）。足元の定義は `CharacterMotor3D.FeetPosition`）
   - 接地点・地面の法線は**表に載せない**（地面に広がる攻撃とワープ着地が本人の値を発動時に読むだけ。`CharacterMotor3D` の接地情報から読む）
3. **判断基準を設計書と #270 に書く**: 表に載せるのは「多数のキャラを並べて読む／Burstジョブが読む／判断に使い同じ時点の値が要る」もの。それ以外は本人のコンポーネント（ハッシュから GameManager 経由で取得）から読む。#270 の機械検出も「ループ内で他キャラのコンポーネントを読む」箇所に絞る。あわせて「固定更新の合間にワープしたら `CharacterSpatialSampler3D.Sample` で1体を書き直す」決まりも書く
4. **フェーズ2（知覚の表）**: 着手前にユーザーへ方針を確認する。提案済みの案は、観測者ごとの見えている相手を一列に詰めた表（見えているか・最後に見た位置・時刻）、`RaycastCommand` でまとめて分割実行、空間表を元にした格子で候補を絞る、観測直前の書き直しを外して既存テストを1ステップ待つ形に直す

## 注意点・ブロッカー

- 観測（`EncounterObservation3D.Capture`）は今も直前に `GameManager.SampleCharacterSpatial()` を呼んで表を書き直している。既存テストが生成・瞬間移動の直後に観測するため。フェーズ2で外すかを判断する
- 胴の中心は `Collider.bounds` ではなく `TransformPoint(controller.center)` で計算している。瞬間移動の直後は `bounds` が1ステップ古いため
- 表の列はキャラの初回登録時に確保する（テストが Dispose を呼ばない場合のネイティブメモリ漏れを避けるため）
- `AIDecisionSystem`（Burst版の判断）は2D専用で、3Dのキャラは対象外（`AIObservationCoordinator` で除外）。#271 で一緒に撤去される見込み
- 3Dの現状の重さは、1キャラあたりのバイト数よりも「見る側ごとの観測の写し（`CompanionTactics3D` が周り全員分を仲間ごとに作る、約85B/体）」と「見えている相手の記録（`HashSet`、1組約40B）」が主因。計画では1キャラ約128Bを全体で1回だけ持ち（毎回の判断で読むのは約90B）、見えている相手は1組2Bになる
- 機能DB（`feature-log.db`）はgitignore対象で、このコンテナでは空だったため記録していない
- lint は1行 `if` の書き方への誤検知（`CS-BRACE-001`）のみ

## 関連ファイル

- `designs/systems/AIDataRefactor3D.md` — 再設計書（5.2 表の一覧、6 更新順、7 フェーズと担当、8 決定事項）
- `Assets/MyAsset/Core/Spatial/CharacterSpatialTable.cs` — 共有の空間表
- `Assets/MyAsset/Runtime/Character/CharacterSpatialSampler3D.cs` — 表への唯一の書き込み処理
- `Assets/MyAsset/Runtime/GameLoop.cs` — 固定更新末尾で `GameManager.SampleCharacterSpatial()` を呼ぶ
- `Assets/MyAsset/Runtime/AI/EncounterObservation3D.cs` — 表から読む観測
- `Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs` — 観測の写しを作っている箇所（フェーズ3の対象）
- `Assets/Tests/EditMode/CharacterSpatialTableTests.cs` / `Assets/Tests/PlayMode/CharacterSpatialSync3DPlayTests.cs`

## 関連リソース

- 関連 issue: #270 #271 #272 #273 #274 #275
- 関連 PR: なし（作成指示なし）
- 旧ブランチ `ccr-eb8ab5fe-y9zu95` にも同じコミットがある
