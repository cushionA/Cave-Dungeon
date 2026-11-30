---
name: run-tests
description: Run Unity tests and report results
user-invocable: true
argument-hint: [EditMode|PlayMode|All] [--feature FeatureName] [--watch]
---

# Run Tests: $ARGUMENTS

Unity Test Frameworkでテストを実行し、結果をレポートする。

## このスキルの使い所

- **単純な Unity Test Runner 実行のみ**を担当する。テスト設計やオーケストレーションはしない
- 典型例: 機能実装後の Pass 確認、CI 的な回帰チェック、feature-db 更新
- シーン構築・複数機能の一括検証・バグ修正ループが必要なら `/playtest` を使う
  （`/playtest` は内部的に本スキルを呼ばず、直接 Unity CLI/MCP を叩く）

## テスト実行方法

### UnityエディタにMCPで接続済みの場合

対象の作業ツリーを開いているエディタに接続する。`run_tests` に `mode="EditMode"` または `mode="PlayMode"` を渡し、返された `job_id` で `get_test_job` を呼ぶ。完了までは `wait_timeout=60` と `include_failed_tests=True` で結果を確認する。

### WindowsローカルのCLI

対象プロジェクトをエディタで閉じ、対象のプロジェクトルートでUnity CLIを実行する。使用するEditor版は [ProjectVersion.txt](../../../ProjectSettings/ProjectVersion.txt) から解決される。`All` の場合は両方のモードを実行する。

```bash
unity test . --mode EditMode --output TestResults-EditMode.xml --non-interactive
unity test . --mode PlayMode --output TestResults-PlayMode.xml --non-interactive
```

Unity Editorを直接起動する場合は、プロジェクト指定の版の実行ファイルに `-batchmode -runTests` を渡す。`-quit` はテスト完了前に終了するため併用しない。引数の詳細は [テスト規約](../../rules/test-driven.md#cli-引数cicd) を参照する。

### Linux x86_64・Codex Cloud

[環境のセットアップ](../../../README.md#codex-cloudでのunity実行) 後に、対象のプロジェクトルートで [テストランナー](../../../scripts/run-unity-tests.sh) を実行する。`All` は `EditMode` または `PlayMode` に置き換えられる。

```bash
bash scripts/run-unity-tests.sh All
```

## テスト実行後の追加チェック

### コンソールエラー確認（MCP経由）

テスト自体はPassしていても、ランタイムエラーが出ている場合がある。

```python
read_console(
    action="get",
    types=["error", "warning"],
    count="20",
    format="detailed"
)
```

**重要**: 以下のパターンに注意:
- テストPassだがコンソールにNullReferenceException → 実行時に問題あり
- `MissingComponentException` → コンポーネント未アタッチ
- `LayerMask` / `Tag` 関連のwarning → Unity設定の問題

### シーン検証（MCP経由・オプション）

`--watch` オプション指定時、テスト後にシーンの健全性も確認する:

```python
# シーン階層を取得
manage_scene(action="get_hierarchy", page_size=100)

# スクリーンショットで視覚確認
manage_camera(action="screenshot", capture_source="scene_view", include_image=True, max_resolution=512)
```

## 結果解析

### TestResults.xml 解析（CLI使用時）
今回の実行で生成されたNUnit XMLを読み、実行・成功・失敗・スキップの件数と失敗理由を報告する。XMLが生成されない場合や実行件数が0の場合は、実行ログから原因を確認する。

### レポート出力

```
=== Test Results ===
Platform: [EditMode|PlayMode]
Total: N | Passed: N | Failed: N | Skipped: N
Console Errors: N（テスト外のエラー）

[失敗テストがある場合]
FAILED:
- TestName: エラーメッセージ

[コンソールエラーがある場合]
CONSOLE ERRORS:
- エラーメッセージ（テスト外で発生）
```

## feature-db 更新

```bash
python tools/feature-db.py update "機能名" --test-passed N --test-failed N
```

`--feature FeatureName` 指定時は、そのfeatureのテストファイルのみを実行対象とする。

## 特定機能のテスト実行

`--feature` オプションでfeature-dbから対象テストファイルを特定し、そのテストのみ実行する。

```bash
# feature-dbからテストファイルを取得
python tools/feature-db.py get "FeatureName"
# → tests: ["Assets/Tests/EditMode/FeatureTests.cs"]

# MCP経由で特定テストを実行
run_tests(mode="EditMode", test_names=["FeatureTests.TestMethod1", "FeatureTests.TestMethod2"])
```
