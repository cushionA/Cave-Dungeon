---
description: Unity 特化 hook の用途・有効化方法・注意点 (Wave 3 Phase 22)
---

# Unity-specific hooks (Wave 3 Phase 22)

PostToolUse / pre-build / post-build / pre-release の 4 種類の hook を Unity プロジェクト向けに整備した雛形と運用ガイド。
**本 PR では雛形のみ配置、settings.json への登録はユーザー判断**。

## 4 つの hook

| hook スクリプト | トリガー | 用途 |
|----------------|---------|------|
| `.claude/hooks/unity-console-check.sh` | PostToolUse(Write/Edit/MultiEdit) | UniCli の `Console.GetLog` でエラーを検出 (P22-T1) |
| `.claude/hooks/pre-build-validate.sh` | ビルド前 | 対象シーンと参照素材の仮素材検査 / asmdef 件数 / UniCli コンパイル確認 (P22-T2) |
| `.claude/hooks/post-build-test.sh` | ビルド後 | UniCli または Unity Editor のバッチモードで PlayMode テスト実行 (P22-T3) |
| `.claude/hooks/pre-release-size-check.sh` | リリース前 | APK / IPA / exe サイズ回帰検出 (P22-T4) |

## フックの実装状況

すべて**雛形実装**として配置。**UniCli (`.claude/skills/unicli/`) を最優先 backend** として動作する。Editor 起動中なら Named Pipe IPC で最速・最軽量。Editor 未起動・UniCli 未インストール環境では skip / batch mode フォールバック。

### Backend 優先順序（UniCli 優先方針）

> **本プロジェクトでは UniCli を最優先で使う。**
> Named Pipe IPC で起動コストがほぼゼロ、Editor のロックも競合しない。
> シェルフック内の MCP 経路は未実装。ビルド後テストは Editor を閉じた環境でバッチモードを使える。

| 優先度 | backend | 条件 | 特徴 |
|-------|---------|------|------|
| **🥇 第一選択** | **unicli** | Unity Editor 起動中 + UniCli インストール済み | **最速・最軽量** (Named Pipe IPC)、ロック競合なし |
| 🥈 第二（将来） | claude-mcp | MCP CLI 整備後（現状未確立） | unity-mcp サーバー経由 |
| 🥉 第三 | batch | ビルド後テストで `UNITY_PATH` を指定し、対象プロジェクトの Editor を閉じた状態 | Editor をフルロード |
| ⏸ 退避 | skip | いずれも不可 | warning なしで exit（開発を止めない） |

`UNITY_CLI_BACKEND` の値はフックごとに異なる。ビルド後テストは `auto`（UniCli の次にバッチモード）、`unicli`、`batch` を選べる。コンソール検査は `auto`、`unicli` を使う。ビルド前検査は `shell` で UniCli を省略できる。
ローカルで UniCli を使う場合は `unicli check` で接続を確認する。コンソール検査は接続できない場合に警告を出さず終了する。

### 各 hook の実装状況

| hook | unicli backend | batch backend | mcp backend |
|------|----------------|---------------|-------------|
| `unity-console-check.sh` | ✅ `Console.GetLog --json` で error 件数取得 | - | TODO |
| `pre-build-validate.sh` | TODO (`unicli exec` で asmdef 検証) | 対象シーンの仮素材を検査 | - |
| `post-build-test.sh` | ✅ `TestRunner.RunPlayMode --json` | ✅ `Unity -batchmode -runTests` | - |
| `pre-release-size-check.sh` | - (ファイルシステムのみ) | - | - |

## 有効化方法 (将来)

### PostToolUse hook (unity-console-check)

`.claude/settings.json` の PostToolUse に追加:

```jsonc
{
  "hooks": {
    "PostToolUse": [
      {
        "matcher": "Write|Edit|MultiEdit",
        "hooks": [
          { "type": "command", "command": "bash .claude/hooks/post-edit-dispatch.sh" },
          { "type": "command", "command": "bash .claude/hooks/unity-console-check.sh" }
        ]
      }
    ]
  }
}
```

**注意**: 既存の `post-edit-dispatch.sh`（lint hook）と競合しないよう、配列で並列に登録するか、dispatcher 内に統合する。

### pre-build / post-build / pre-release

- ローカル: `Makefile` または `tools/build.sh` から呼び出し
- CI: GitHub Actions の build job の前後ステップで実行

## 環境変数

| 変数 | デフォルト | 用途 |
|------|-----------|------|
| `UNITY_HOOK_PHASE` | warn | unity-console-check の error 昇格制御 |
| `UNITY_PATH` | スクリプト内の旧 Windows 向け固定パス | post-build-test のバッチ実行時は [ProjectVersion.txt](../../ProjectSettings/ProjectVersion.txt) の版に合う Editor の実行パスを明示する |
| `BUILD_OUTPUT_DIR` | `Builds/` | pre-release-size-check の対象ディレクトリ |
| `SIZE_REGRESSION_THRESHOLD_PCT` | 10 | pre-release-size-check の警告閾値 |

## 注意点

- ビルド後フックのバッチモードは、同じプロジェクトを Editor で開いているとロックが競合する。起動中は UniCli に接続する。通常のテスト実行は [run-tests スキル](../skills/run-tests/SKILL.md) を参照する。
- 対象シーンを指定する場合は `bash .claude/hooks/pre-build-validate.sh --release --scene Assets/Scenes/SampleScene.unity` を使用する。複数シーンは `--scene` を繰り返す。省略時は Build Settings の有効なシーンを検査する。
- 対象シーンと、そのシリアライズ済み参照から到達する Prefab・音声・画像等のうち、次のものがリリース時のエラーになる。`--dev` では検出ファイルを表示して続行できる。
  - ファイル名が `PLACEHOLDER_` で始まる（YAMLでない音声・画像もファイル名で判定する）
  - YAML内の名前（`m_Name`、Prefabの名前の上書きを含む）が `[PLACEHOLDER]` または `PLACEHOLDER_` で始まる
- **サイズ履歴**: `.claude/build-size-history.tsv` に追記される。`.gitignore` に追加推奨（リリースタグ単位で git にコミットする運用も可）

## P22-T5〜T7 (外部 skill 輸入) について

WAVE_PLAN.md L783-786 の以下は、2026-04-25 のブロッカー対応で判断済み（Nice-Wolf-Studio から16スキルを採用し、TheOne Studio などの残候補は見送り。経緯は `.claude/rules/_attribution.md` と `docs/reports/research/2026-04-25_external-skills-evaluation.md`）:

- **P22-T5**: Unity App UI Plugin 動作確認 + 導入判定
- **P22-T6**: TheOne Studio skills の C# 9 規約と Architect/ 整合性チェック
- **P22-T7**: 選定した外部 skill を `.claude/skills/` にインポート

Unity App UI Plugin（P22-T5）を改めて検討する場合は、イシューを起票する（`.claude/rules/issue-workflow.md`）。

## 関連

- WAVE_PLAN.md L778-786 (Phase 22 タスク定義)
- 関連 PR (Phase 11 lint hook 既存): #47
- 関連 PR (Phase 13 TDD agent): #54
- `.claude/hooks/post-edit-dispatch.sh` — 既存 dispatcher (PR #47)
- `tools/lint_check.py` — 既存 lint 検査 (PR #47)
