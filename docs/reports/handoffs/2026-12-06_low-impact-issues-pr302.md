---
date: 2026-12-06
session_topic: 影響範囲の小さいイシュー5件（PR #302）をUnityで検証する
status: needs-review
branch: claude/nifty-maxwell-usakiw
related_pr: 302
last_commit: ec3ab76
---

## 現在地

- **完了タスク**（すべてプッシュ済み。PR #302 は下書き）:
  - `561eb3a` #284: `check-call-path-references` に段のメンバー実在検査を追加し、食い違っていた4段を修正
  - `b9098f3` #283: `ModeController` が一度割り当てたモードIDを記憶して再利用。使い切った場合だけ戦術外のIDを回収
  - `5787668` #285: 手動の指定中に号令が終わったら、手動で選んだモードを残す。設計書（AIDataRefactor3D.md）を更新
  - `ec3ab76` #268: 弾の表示と被弾演出の待機プールを、区画・プレハブごとに32個まで（`PooledCombatVisual3D.k_MaxIdlePerPrefab`）にする
- **進行中**:
  - C# の変更はUnityでのテストが未実行。作業環境にUnityがなく、Roslynの構文検査だけ通過している
- **見送り**:
  - #80 L5（`ManagedCharacter` を Runtime へ移動）。インターフェース化すると `TryGetManaged` 等の `!= null` でUnityのnull判定が効かず、SoA生成器の対応も未確認のため
  - #284 の古い検証ハッシュ（334本中318本）。Unityの全件実行が通ったコミットで更新する
  - #268 の状態異常演出・ドロップ品（イシューの条件が未成立）

## 次セッションでやること

1. `git fetch origin claude/nifty-maxwell-usakiw` してブランチを取得し、Unityでコンパイルエラーがないことを確認する
2. EditMode: `AICore_ModeControllerTests` を実行（追加3件。66,000回の戦術入れ替えを含むので数秒かかる）
3. PlayMode: `CompanionController3DPlayTests` の `TacticsEvaluate_OrderEndsDuringManualMode_KeepsManualModeAfterExpiry` / `TacticsEvaluate_OrderEndsWithoutManualMode_RestoresPreOrderMode`、`SpatialCombat3DPlayTests.ProjectileVisuals3D_*` を実行
4. 既存のシスター・探索号令・弾の表示のPlayModeも回帰確認する。可能なら全件実行
5. 全件が通ったら、そのコミットで `designs/call-paths.json` の関連経路の検証ハッシュと notes を更新し、`python3 -B tools/feature-db.py check-call-path-references` と `python3 -B -m unittest tools.test_feature_db` を通す
6. PR #302 を下書きから戻し、#283・#285・#268 をクローズ。#80 は L5 を見送った理由をコメントして扱いを決める。#284 はハッシュ更新後にクローズ

## 注意点・ブロッカー

- 新しいPlayModeテスト `ProjectileVisuals3D_VolleyAboveIdleLimit_DestroysVisualsBeyondTheLimit` は、`CreatePrimitive` のCubeをテンプレートに40発を一斉に撃つ。待機数が32になる前提。`SupportsPrefab` が Cube を受け付けない場合は失敗する
- #285 の判定は `ModeArbiter` の最優先提案が `Manual` かどうか（`CompanionTactics3D.HasManualPriority`）。手動の期限処理が先に走るため、同じ評価で期限が切れた場合は号令前のモードに戻る
- lint の `CS-BRACE-001` 警告は、Allman形式で中括弧を付けた行への誤検知

## 関連ファイル

- `tools/feature-db.py` — `_missing_step_members`（段のメンバー検査）
- `Assets/MyAsset/Core/AI/Core/ModeController.cs` — `AllocateModeId` / `ForgetModesOutside`
- `Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs` — `UpdateOrderMode` / `HasManualPriority`
- `Assets/MyAsset/Runtime/Combat/Projectile/ProjectileVisualPool3D.cs`、`Assets/MyAsset/Runtime/Combat/AttackPresentation3D.cs` — 待機上限
- `designs/systems/AIDataRefactor3D.md` — 号令解除時の戻り先の説明

## 関連リソース

- 関連 PR: #302
- 関連イシュー: #284、#283、#285、#268、#80
