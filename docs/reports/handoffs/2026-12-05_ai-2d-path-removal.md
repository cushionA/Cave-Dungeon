---
date: 2026-12-05
session_topic: 2D AI経路の撤去（#271のAI部分）とフェーズ3着手前の整理
status: needs-review
branch: feature/AI2D経路撤去
related_pr: null
last_commit: e8fb744a
---

## 現在地

[#271](https://github.com/cushionA/Cave-Dungeon/issues/271) のうち AI 部分だけを撤去した（方針A）。2Dのキャラは本体として残り、AIを持たない。3D の挙動は変えていない。前提のフェーズ1〜2は PR #278 でマージ済み。

- **完了タスク**（`dbd37920..e8fb744a`、すべてプッシュ済み）:
  - `9f341739` 判断ルールのテストを2Dの判断経路から外した
  - `c12e6503` 2DのAI経路と行動ハンドラ群を撤去した
    - 削除: AIDecisionSystem / AIObservationCoordinator / EnemyController / CompanionController / AISceneGimmickController / RuntimeFieldOrders / ActionBase と各ハンドラ
    - `ActionExecutor` は backend への受け渡しだけになった
  - `f8594d35` 孤立した部品とそのテストを削除した（FollowBehavior、StanceManager、ModeTransitionEditor、AIInfoConverter、SensorSystem、DamageScoreConnector、SpatialTargetRegistry）
  - `44adf970` 判断カーネルから2Dの物理シーンとギミック操作を外した
    - 観測 / 照会 / コンパイル済みモード / `ActionCommand` / `ActionExecutor.ExecuteInteraction` / 判断ループの分岐
    - `AISceneGimmick` と `AICombatValues` を削除
  - `7c9c4e55` AIInfo 一式を削除した（定義、エディタ、メニュー、プレースホルダー資産6件、CoreTestScene の参照6行）
  - `d604bb37` 仲間スタンスの列挙型と `GameEvents` の通知を削除した
  - `e8fb744a` 呼び出し経路14本を検証済みに戻した
    - 未検証に下げていた11本は撤去前の検証段階に戻した
    - 消したメソッドを指していた3本は、段と題名を現行コードに合わせた
    - ハッシュは `7c9c4e55` の内容で記録した
- **Unityでの検証**: `7c9c4e55` まではユーザー環境で全EditModeと全PlayModeが成功した（件数は未記録）。`d604bb37`（スタンス削除）以降は未コンパイル。
- **このセッションの制約**: クラウドコンテナでは Unity を起動できない。コンパイルとテストは別セッションに委ねる。

## 挙動の変化（意図どおり）

- 2Dの敵は待機するだけになった。
- 2Dの仲間に残ったのは、MP・消滅と復帰・単純追従だけ。
- 2Dのプレイヤーの号令は、受け手がいないので拒否される。
- 判断条件「周囲のオブジェクト」（`ObjectNearby`）は常に不成立になる。
- 即時行動のオブジェクト操作（`InstantAction.InteractObject`）は、保存番号を保つため欠番として残した。行動ピッカーには表示しない。
  - 3D のルールでこの行動が選ばれると、実行側は非対応として何もしない（以前はルールが飛ばされていた）。3D の UI ではもともと選べない。

## 次セッションでやること

1. **Unityでコンパイルとテストを実行する**（Unity 6000.6.8f1）
   - `git fetch origin feature/AI2D経路撤去 && git checkout feature/AI2D経路撤去 && git pull`
   - コンパイルを確認する。特に `d604bb37`（`Core/Common/Enums.cs` と `Core/GameManager/GameEvents.cs` からのスタンス削除）
   - EditMode と PlayMode を全件実行する。手順は [run-tests](../../../.claude/skills/run-tests/SKILL.md)
   - CoreTestScene を開き、参照切れの警告が出ないことを確認する
2. **呼び出し経路の残りのハッシュ（ユーザーの判断待ち）**
   - このブランチで変えたファイルを含む検証済み経路が、ほかに125本ある。検証段階はそのままで、ハッシュだけが古い。
   - 主なファイル: `DamageReceiver.cs`、`GameManagerCore.cs`、`GameManager.cs`、`CompanionTactics3D.cs`、`AIObservationContext.cs`、`AIQueryKernel.cs`
   - 選択肢は2つ。全テストが通ったコミット（`7c9c4e55`、または手順1で通ったコミット）の内容でまとめて更新するか、そのまま残すか。
   - 更新したら `python3 -B tools/feature-db.py check-call-path-references` と `python3 -B -m unittest tools.test_feature_db` を実行する。
3. **PR を作るか**: ユーザーの指示待ち。作るなら base は main。
4. **フェーズ3の本体**（方針をユーザーに確認してから着手する）
   - 内容: 周囲を見る戦術で、重複している個体データを共有する。そのうえで、各人の候補・射線・受け取った報告を区別する。
   - 前提と計測値: [前回の引き継ぎ](2026-12-05_ai-dataflow-3d-phase1.md#フェーズ3に引き継ぐこと) と [設計書](../../../designs/systems/AIDataRefactor3D.md)
   - 移行時の照合: 16対32の同一配置で、本人のHP条件、敵1体の選択、敵32体のカウントの3条件について、標的・行動・発行回数を照合する。
   - 共有表に載せる基準: 多数のキャラを並べて読む値、Burst ジョブが読む値、判断に使い同じ時点の値が要る値。それ以外は本人のコンポーネントから GameManager 経由で読む。

## 注意点・ブロッカー

- **呼び出し経路の記録** `designs/call-paths.json` は CI が検証する（`.github/workflows/reference-links.yml`）。
  - 接続済みの経路は、存在するファイルを指す必要がある。
  - ソースを変えたら、該当する経路の段・テスト・ハッシュを見直す。
- 次の経路は、今回とは無関係に以前から存在しない処理を指している。未対応のまま。
  - `terrain-aware-action-selection` が `EncounterCombatant3D.HoldProjectileGuard` を指す
  - `deploy-sister-summons` が `EncounterCombat3D.TryChooseTarget` を指す
  - `reserve-native-3d-attack-slots` が `ActionExecutionSystem.GroupChanged` を指す
- 弾・爆発物・複数ロック・`GameManager.PhysicsSceneOf` には `PhysicsScene2D` が残っている。AI 以外の2D経路なので、今回の範囲外として残した。
- 過去の計画記録には、削除した型の説明が残っている。履歴として残した。
  - `designs/systems/*.md`、`Architect/*.md`、`designs/soa-data-flow-audit.json`
- lint の警告は既存パターン由来のものだけ（1行 `if`、`?.`、`Vector2.Distance` など）。今回の変更で新しい違反は出ていない。
- 機能DB（`feature-log.db`）は gitignore 対象で、このコンテナでは空だった。記録していない。

## 関連ファイル

- `Assets/MyAsset/Core/AI/Core/ActionExecutor.cs` — backend への受け渡しだけになった実行器
- `Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs` — 観測を受ける判断ループ（ギミック分岐を削除）
- `Assets/MyAsset/Core/AI/Core/AIObservationContext.cs` / `AIQueryKernel.cs` / `AICompiledMode.cs` — 共通の判断カーネル（フェーズ3の対象）
- `Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs` — 3D 仲間の戦術。唯一の本番の command backend
- `Assets/MyAsset/Runtime/Character/EnemyCharacter.cs` / `CompanionCharacter.cs` — AI を外した2Dキャラ
- `Assets/Tests/EditMode/RecordingActionBackend.cs` / `AIObservationTestCapture.cs` — 2D の判断経路に代わるテスト用の部品
- `designs/call-paths.json` — 呼び出し経路の記録

## 関連リソース

- 関連 issue: #271（2D撤去）、#270、#272〜#275
- 関連 PR: #278（フェーズ1〜2、マージ済み）。本ブランチの PR は未作成
- 前回の引き継ぎ: [2026-12-05_ai-dataflow-3d-phase1.md](2026-12-05_ai-dataflow-3d-phase1.md)
