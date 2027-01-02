---
name: playtest
description: 3D試遊（playtest）、遠征デバッグ、自動入力での不具合再現、セーブ・再開・再挑戦や区画往復の動作確認に使う。
user-invocable: true
argument-hint: "[full|fix] [--feature FeatureName] [--combat-only] [--movement-only]"
---

# Play Test: $ARGUMENTS

feature-dbに登録された機能をエディタ実行で検証するSkill Graphワークフロー。
自動検証は Unity Test Framework、起動中のEditorを観察する操作は 公式 unity-pipeline を使う。

攻略経路やバランスを比べる場合は [evaluate-gameplay](../evaluate-gameplay/SKILL.md) に条件と指標を引き継ぐ。
入力の暴発、剣の空振り、届きすぎの再現には [action-feel の計測](../action-feel/SKILL.md) を使う。入力から解決された装備技とテストから直接指定した技を分けて記録する。

## 再開・再訪を試す

[遠征デバッグ](../../../docs/wiki/遠征デバッグ.md) の一時保存先かテスト専用の枠を使う。既存のプレイヤーデータを上書きしない。[保存仕様](../../../designs/systems/SaveSystem.md) に沿って、操作前・書込確定後・再開後の区画、座標、フラグ、配置ID、所持品、残金を記録する。区画往復、同じ枠の再読込、別枠、タイトルからの再開、敗北後の再挑戦、次周を区別する。旧版データやプロセス再起動が必要な依頼は実際に確認できた条件だけを報告する。

## このスキルの使い所

- **エディタ実行検証のオーケストレーション**スキル。単純なテスト実行ではない
- T1-T9 のテストタイプ設計・実行、シーン環境構築、バグ発見→修正ループ、レポート生成までを一気通貫
- 典型例: feature-db 機能群の一括検証、リリース前の総合テスト、バグ調査
- **Unity Test Runner を回すだけで十分**なら `/run-tests` を使う。

## Skill Graph

```
START
  │
  ├─[arg == "full" or no arg]──→ GRAPH:FULL_WORKFLOW
  │   └─[複数機能指定時]────────→ batch-test.md の GRAPH:BATCH_ORCHESTRATE
  ├─[arg == "fix"]─────────────→ GRAPH:FIX_ISSUES
  └─[その他]───────────────────→ GRAPH:FULL_WORKFLOW（引数をフィルタとして使用）
```

---

## GRAPH:FULL_WORKFLOW

6ステップの完全プレイテストサイクル。

```
[0. PREFLIGHT] ─→ [1. PLAN] ─→ [2. DESIGN] ─→ [3. REVIEW] ─→ [4. EXECUTE] ─→ [5. EVALUATE]
                                     ↑              │                              │
                                     └──[不足]───────┘              [テスト不足]→ [1]に戻る
                                                                    [バグ]→ FIX → [4]に戻る
                                                                    [完了]→ REPORT → END
```

### Step 0: PREFLIGHT

1. 対象の作業ツリーとUnity版を確認する。Linuxでは [README](../../../README.md#codex-cloudでのunity実行) の手順で環境を確認する。
2. [3Dシーンとフィクスチャ](references/test-scene-architecture.md) から対象に合う組を選ぶ。[T6](references/test-types/t6-preflight.md) に沿ってシーン、設定、依存コンポーネントを照合する。
3. 操作や目視確認が必要な場合は、`unity status --project-path "$PWD"` で対象のEditorへ接続し、既存の3Dシーンを開く。自動テストのフィクスチャは対象シーンを自分で用意する。

### Step 1: PLAN

テスト対象機能を受け取り、必要なテストタイプを判断する。

```
[1a. LOAD_FEATURES]
  │ ├─[--feature指定あり]──→ 指定機能のみ取得
  │ ├─[--combat-only]──────→ 攻撃系+防御系カテゴリの機能を抽出
  │ ├─[--movement-only]────→ 移動系カテゴリの機能を抽出
  │ └─[指定なし]───────────→ python tools/feature-db.py list --status complete + in_progress
  │
  └──→ [1b. GATHER_FEATURE_CONTEXT]
         │ 各機能の実装詳細を収集:
         │   python tools/feature-db.py get "機能名" → 実装ファイル・テストファイルパス取得
         │   Read: 実装ファイル → public API、状態変数、依存コンポーネントを把握
         │   Read: 既存テストファイル → カバー済みケースを把握
         │   Read: Architect/ の関連設計文書（必要時のみ）
         │
         └──→ [1c. MAP_TO_MATRIX]
                │ Read: references/feature-test-matrix.md
                │ 各機能をマトリクスに照合:
                │   - 機能カテゴリを特定
                │   - ◎必須/○推奨/△任意テストを列挙
                │   - 既存フィクスチャのテスト名とアサーションを確認
                │
                └──→ 出力: 機能ごとの「必要テストタイプリスト」
                       → Step 2 へ
```

### Step 2: DESIGN

各テストタイプの専門家（t*.md）が、機能の要件に基づいてテストを設計する。
シーン環境の要件もここで決定する。

```
[2a. DESIGN_PER_TYPE]
  │ Step 1 で必要と判断されたテストタイプごとに:
  │   Read: references/test-types/ の該当手順
  │   専門家の知識 + 機能の実装詳細 → テスト設計を生成
  │
  │ 各専門家が設計する内容:
  │   - T1: EditModeテストケース（検証項目・境界値・期待結果）
  │   - T2: PlayModeの入力シナリオ（操作・待機・アサーション）
  │   - T3: スナップショット検証項目（何をEvalで取得し何と比較するか）
  │   - T4: Animator遷移パス（検証する状態遷移・パラメータ）
  │   - T5: パフォーマンス計測シナリオ（負荷条件・閾値）
  │   - T7: 動的操作シナリオ（操作→期待状態の組み合わせ）
  │   - T8: UI検証項目（要素名・期待値・同期条件）
  │   - T9: スクリーンショットタイミング（どの状態で撮るか）
  │
  └──→ [2b. DESIGN_SCENE_REQUIREMENTS]
         │ テスト設計から必要なシーン環境を決定:
         │   Read: references/test-environment-profiles.md
         │   - 各テストフェーズでどのプロファイルが必要か
         │   - キャラクター配置・有効/無効の切替計画
         │   - 地形・障害物の要件
         │   ★ プロファイルは参考。テスト内容から「何が必要か」を論理的に判断する
         │
         └──→ 出力: テストタイプ別の設計 + シーン環境計画
                → Step 3 へ
```

### Step 3: REVIEW

レビュー専門家が、機能の実装コードとテスト設計を見比べて十分性を判断する。

```
[3a. REVIEW_SUFFICIENCY]
  │ Read: references/test-review-checklist.md （レビュー専門家の知識をロード）
  │
  │ 各機能について:
  │   実装コードの「テストすべき側面」を列挙
  │     - 公開API・状態遷移・分岐条件・境界値・副作用・エラーパス
  │   テスト設計がそれらを網羅しているか照合
  │
  │ 判定:
  │   - 網羅: 続行
  │   - 不足: 具体的な不足箇所を指摘 → Step 2 に戻る（不足箇所のみ再設計）
  │
  │ ★ レビューループ上限: 2回。2回で収束しなければ現状の設計で進行し、
  │   レポートに「レビュー未収束」として記載
  │
  └──→ Step 4 へ
```

### Step 4: EXECUTE

- T1は `bash scripts/run-unity-tests.sh EditMode` で実行する。必要な場合は `UNITY_TEST_FILTER` でフィクスチャやテスト名を指定する。
- T2や自動化済みのT3・T4・T7・T8は `bash scripts/run-unity-tests.sh PlayMode` で実行する。次の操作は既存の3Dシーンを読み込み、実際の入力経路を通して剣の命中まで確認する。

  ```bash
  UNITY_TEST_FILTER=Game.Tests.PlayMode.CharacterMotor3DScenePlayTests.AuthoredScene_LeftMouseButton_StartsOneSwordAttackAndDamagesTheTarget \
    bash scripts/run-unity-tests.sh PlayMode
  ```

- バッチ実行の前に、同じ作業ツリーを開いているEditorを閉じるか、別の作業ツリーで実行する。Editorでテストする場合はUnity Test Runnerの対象ケースを選ぶ。
- 追加の目視確認（T3・T4・T7・T8・T9）は対象の3Dシーンを開いてPlayし、操作や検証は各手順に従う。必要な場合は [T5](references/test-types/t5-performance.md) に沿って計測する。終了時はPlayを停止する。

### Step 5: EVALUATE

結果を分析し、次のアクションを決定する。

```
[5a. COLLECT_RESULTS]
  │ `unity command console get -- --since "$cursor"`
  │ Read: テスト出力先の results.xml と editor.log
  │ Step 4 の各テスト結果を集約
  │
  └──→ [5b. ANALYZE]
         │ → GRAPH:ANALYZE_ERRORS の手順で分析
         │
         └──→ [5c. DECIDE_NEXT_ACTION]
                │
                ├─[全Pass]──→ [5d. REPORT] → feature-db更新 → END
                │
                ├─[バグ発見]──→ GRAPH:FIX_ISSUES
                │                └─[修正完了]→ Step 4 に戻る（再テスト）
                │                └─[修正失敗]→ [5d. REPORT]（問題記載）→ END
                │
                └─[テスト不足が判明]──→ Step 1 に戻る
                   （実行中に想定外の挙動を発見し、
                    現在のテスト設計ではカバーできないケース）
```

---

## GRAPH:ANALYZE_ERRORS

エラーログを分析して問題を分類する。
**実行モード**: EditMode（PlayMode Exit 後に呼ばれる）。ランタイム状態の検証は FULL_WORKFLOW の Step 4 で PlayMode 中に取得済みの結果を使う。

```
[1. COLLECT_LOGS]
  │ `unity command console get -- --since "$cursor"`
  │ Read: テスト出力先の results.xml と editor.log
  │ Step 4 の自動テストと操作確認の結果を参照（T3/T4/T7/T8のデータ）
  │
  └──→ [2. INSPECT_SCENE]
         │ EditModeで取得可能な静的情報を検証:
         │ Editor 検索 → キャラクターの存在・レイヤー確認
         │ コンポーネント一覧 → コンポーネント構成確認
         │ `unity command script eval` → 静的設定値の読み取り（EditModeで有効な範囲）
         │ Prefab の参照照合 → プレハブ整合性確認（必要時）
         │ ※ ランタイム状態（HP値、Animator状態等）はStep 4の結果を使う
         │
         └──→ [3. CATEGORIZE]
                │ エラーを分類:
                │
                │ A. コンパイルエラー → スクリプト修正が必要
                │ B. ランタイムエラー → 参照切れ・コンポーネント未アタッチ
                │ C. 物理/レイヤー問題 → 対象のCollider、3Dレイヤーマスク、物理シーンの不一致
                │ D. AI行動問題 → 観測、標的世代、戦術設定、行動受付の不一致
                │ E. 入力問題 → PlayerCharacterInput3Dの入力設定、マップ、バッファのタイミング
                │ F. ロジックエラー → SoAデータ不整合、状態遷移バグ
                │ G. パフォーマンス問題 → スパイク、GCアロケーション
                │
                └──→ [4. ROOT_CAUSE]
                       │ 各エラーの根本原因を特定
                       │ references/known-issues.md の既知パターンと照合
                       │ 関連ソースファイルを Read で確認
                       │
                       └──→ [5. REPORT]
                              │ 構造化レポート出力
                              └──→ END
```

---

## GRAPH:FIX_ISSUES

分析結果に基づいて修正を適用する。**リトライ上限: 3回**。超過時はユーザーに報告して終了。

```
[1. READ_ANALYSIS]
  │ 直前のANALYZE_ERRORS結果を参照
  │ OR コンソールログから問題を再特定
  │ retryCount = 0
  │
  └──→ [2. PLAN_FIX]
         │ 修正計画を立案:
         │   - 影響範囲の確認
         │   - 既存テストへの影響
         │   - 最小限の変更で修正可能か
         │
         └──→ [3. APPLY_FIX]
                │ コード修正を適用
                │ retryCount++
                │
                ├─[retryCount > 3]──→ [ESCALATE]
                │                      │ 修正試行3回超過。変更をrevert提案し、
                │                      │ 問題の詳細をユーザーに報告して判断を仰ぐ
                │                      └──→ END
                │
                └──→ [4. VERIFY]
                       │ `unity command script recompile` と recompile_status
                       │
                       ├─[compile error]──→ [3. APPLY_FIX] (修正を調整)
                       │
                       └─[success]──→ [5. TEST]
                                       │ `scripts/run-unity-tests.sh` で対象モードとケースを再実行
                                       │ 公式の Editor 検索とコンポーネント照会 で修正対象を直接検証
                                       │ `unity command script eval` で状態値を確認（必要時）
                                       │
                                       ├─[test failure]──→ [3. APPLY_FIX] (修正を調整)
                                       │
                                       └─[all pass]──→ [6. RECORD_ISSUE]
                                                        │ references/known-issues.md に追記:
                                                        │   - 症状、根本原因、修正内容、確認方法
                                                        │   - 該当する調査パターンがなければ追加
                                                        │
                                                        └──→ [7. DONE]
                                                               │ 修正内容をサマリー出力
                                                               └──→ RETURN (呼び出し元に戻る)
```

---

## テスト種別と機能マッピング

9種のテストタイプ（T1-T9）と、機能カテゴリごとの適用マトリクスで構成される。

### テスト種別一覧（詳細は各 references/test-types/t*.md を参照）

| ID | テスト種別 | 実行モード | 役割 |
|----|-----------|-----------|------|
| T1 | EditModeロジック | EditMode | ロジック単体検証の専門家 |
| T2 | 3D入力シナリオ | PlayMode | 入力→動作フローの専門家 |
| T3 | シーン状態スナップショット | PlayMode | ランタイム状態検証の専門家 |
| T4 | Animator状態 | PlayMode | アニメーション遷移の専門家 |
| T5 | パフォーマンス回帰 | PlayMode | パフォーマンス計測の専門家 |
| T6 | プリフライト（門番） | EditMode | 実行前整合性チェックの専門家 |
| T7 | 動的シーン操作 | PlayMode | エッジケース検証の専門家 |
| T8 | UI検証 | PlayMode | UI同期・表示検証の専門家 |
| T9 | スクリーンショット | PlayMode | ビジュアルエビデンスの専門家 |

### テスト種別の使い方

各 `t*.md` は**テスト設計の専門家**として機能する:
1. Step 2 (DESIGN) で Read してロードする
2. 機能の実装詳細を入力として渡す
3. 専門家の知識に基づいてテストケースを設計する

### レビュー専門家

`references/test-review-checklist.md` に定義。
テスト設計の十分性を、機能の実装コードと照合して判断する。

### 機能-テスト組み合わせマトリクス

詳細: `references/feature-test-matrix.md`

機能カテゴリ（移動系/攻撃系/UI系 等）ごとに◎必須/○推奨/△任意のテストタイプを定義。
Step 1 (PLAN) でこのマトリクスを参照してテスト計画を立てる。

### 適用ルール
1. **◎が1つでもFail → feature-db: in_progress**
2. **○のみFail → complete可能、レポートに警告**
3. **△ → 時間が許す場合のみ**
4. **T6 Fail → 他テスト中断**（Step 0 で実施済み）

### バッチテスト（複数機能一括）

複数機能を同時テストする場合は `batch-test.md` のワークフローを使用。
テスト種別ごとにグルーピングし、PlayMode Enter/Exit を最小化する。

## レポートテンプレート（統一フォーマット）

FULL_WORKFLOW / batch-test / playtest-orchestrator agent が共通で使うフォーマット。

```
=== Play Test Report ===
Date: YYYY-MM-DD
Scene: [scene name]
Mode: [Full / Batch / Single Feature]
Features: [テスト対象機能リスト]

### Test Result Matrix
| 機能名 | T1 | T2 | T3 | T4 | T5 | T6 | T7 | T8 | T9 | PM | 判定 |
|--------|----|----|----|----|----|----|----|----|----|----|------|
| ...    | ✅ | ✅ | — | — | — | ✅ | — | — | — | ✅ | Pass |
凡例: ✅Pass / ❌Fail / ⚠Warning / —Skip / PM=PlayModeテスト

### Summary
- Total features: N
- Pass: N / Fail: N / Warning: N

### Issues Found
1. [機能名][Tx] 問題詳細
   - File: path/to/file.cs:line
   - Root cause: 説明
   - Fix: applied / proposed / needs-investigation

### Performance (T5, 該当時)
- Avg frame time: N ms
- Spikes: N frames > 33ms (rate%)
- Top allocators: [sample names]

### Evidence (T9)
- [screenshot paths]

### Coverage Gaps
- [機能名]: Tx テストが未作成

### Known Issues Updated
- [新規追加した known-issues.md エントリ]
```

---

## feature-db 更新ルール

GRAPH:FULL_WORKFLOW の Step 5 で、テスト結果に基づいて feature-db を更新する。

### 更新判定

1. **feature-db から対象機能を取得**: `python tools/feature-db.py list` で全機能一覧を取得
2. **テスト結果と照合**: 各テストタイプの結果を機能ごとに分類
3. **ステータス更新**:
   - 対象機能の◎テスト全Pass → `python tools/feature-db.py update "機能名" --status complete --test-passed N --test-failed 0`
   - ◎テストに失敗あり → `python tools/feature-db.py update "機能名" --status in_progress --test-passed N --test-failed M`
   - テスト対象外（テストが存在しない）→ 更新しない（レポートにギャップとして記載）

### 注意事項
- T2の結果はPlayMode統合テストであり、個別機能のステータスに直接マッピングしにくい場合がある
- その場合はテストレポートに「手動確認推奨」として記載し、feature-dbは変更しない

## Editor 操作

起動中のEditorを操作する場合は 公式 unity-pipeline のコマンドを使う。作業ツリーを照合し、接続できなければ、実行できるUnity Test Frameworkのケースで確認する。バッチ実行はEditorへの接続確認を必要としない。

コードを変更した場合は、対象のテストを再実行してコンパイルと挙動を確認する。シーンの状態を直接確認できる場合は、ログに加え `Eval` やProfilerも使う。

## 参考資料

- `references/known-issues.md` — 3D の診断と再現記録
- `references/test-scene-architecture.md` — 3Dのシーン、フィクスチャ、用途
- `references/auto-input-patterns.md` — Input Systemでの入力シナリオ設計
- `references/test-environment-profiles.md` — テスト環境プロファイル定義
- `references/test-review-checklist.md` — レビュー専門家のチェックリスト
- `references/feature-test-matrix.md` — 機能-テスト組み合わせマトリクス
