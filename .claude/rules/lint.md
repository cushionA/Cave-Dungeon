---
description: PostToolUse 静的分析 hook (lint_check.py) の検査内容・誤検知抑止方法・phase 切替条件を成文化
---

# lint hook 運用ガイド (Wave 2 Phase 11 P11-T7)

PR #47 で導入された PostToolUse 静的分析 hook（`tools/lint_check.py` + `.claude/hooks/lint-check.sh` + `.claude/hooks/post-edit-dispatch.sh`）の運用ルールを定義する。

## 何が検査されるか

`Write` / `Edit` / `MultiEdit` の対象ファイルが `.cs` の場合、PostToolUse 直後に **`tools/lint_check.py`** が起動し、以下を検査する。

### 検査パターンの source of truth

- **`.claude/rules/lint-patterns.json`** — 検査パターンの regex / severity / source ヒット履歴を含む
- **`.claude/rules/lint-patterns.schema.json`** — 上記 JSON の構造定義（draft-07）

各パターンは `id` / `severity (error / warning / info)` / `regex` / `message` / `source`（規約ファイルの引用箇所）を持つ。
詳細リストは `.claude/rules/wave0-audit.md` § B（regex + source 対応表）を参照。

### 主要カテゴリ

| カテゴリ | 例 |
|---------|-----|
| 命名規則違反 | `var x = 1;` （`var` 禁止）、`private string Name;`（`_camelCase` 違反）、`const int MaxSpeed = 10;`（`k_PascalCase` 違反） |
| MonoBehaviour パフォーマンス | `Update` 内の `new List<>()`、`obj.tag == "Player"` 文字列比較、`Vector3.Distance` ホットパス使用 |
| アーキテクチャ違反 | `FindObjectOfType<T>()`、ランタイムでの `AssetDatabase`、`Resources.Load`、`Core/` 配下の `Debug.Log` |
| イベント / リソース管理 | OnEnable/OnDisable の subscribe/unsubscribe 非対称、`Addressables.LoadAssetAsync` without `Release` |
| Unity 規約 | `[SerializeField] public`、`obj.tag ==` 文字列比較、Allman ブレース違反、タブインデント |

### 入力モード

`tools/lint_check.py` は以下の起動方法をサポート:

| モード | 用途 |
|-------|------|
| `--hook-stdin` | hook から呼ばれる本番経路（`.claude/hooks/lint-check.sh` 経由）。stdin で Claude Code hook JSON を受け取り、`tool_input.file_path` / `tool_input.content` / `tool_input.new_string` を解析 |
| `--file <path>` | 開発時の手動チェック。既存ファイル全体を解析 |
| `--diff <base>...<head>` | マージベースから PR の HEAD までの追加行を検査 |

### PRで旧Inputを検査する

GitHub Actions の `Unity lint / legacy-input` は `CS-INPUT-001` を使い、自前のゲームコードで旧 `UnityEngine.Input` の呼び出しが追加・有効化されると失敗する。ローカルでも同じ差分を検査できる。

```bash
python tools/lint_check.py --phase error --rule CS-INPUT-001 --diff origin/main...HEAD
```

違反時は終了コード `1`、設定や差分取得のエラー時は `2` を返す。

### PRでパフォーマンスの確認箇所を出す

同じワークフローで、`Assets/MyAsset/Core`、`Assets/MyAsset/Runtime`、`Assets/Integration` の変更から次の候補を警告として出す。ランタイムの性能レビューに使うため、既存の物理クエリルール2件もこの範囲に揃える。各配下の `Editor`、`Debug`、`Tests` を除く。

| ルール | 確認箇所 |
|---|---|
| `CS-PERF-NONALLOC-001` | 3D・2Dのヒット配列を返す物理キャスト |
| `CS-PERF-NONALLOC-002` | 3D・2Dのコライダー配列を返す重なり判定 |
| `CS-PERF-SCENE-SEARCH-001` | `GameObject.Find`、`FindObjectsByType` によるシーン検索 |

```bash
python3 tools/lint_check.py --phase warn --rule CS-PERF-NONALLOC-001 --diff origin/main...HEAD
```

警告を受けたら呼び出し頻度とゲーム内での経路を確認し、必要な場合は [T5のパフォーマンス計測](../skills/playtest/references/test-types/t5-performance.md) に進む。警告だけならジョブは成功し、検査設定や差分取得のエラーはジョブを失敗させる。

## phase 設計（warn → error の段階昇格）

検査結果は重大度に応じて 2 phase で運用する:

| Phase | 環境変数 | 動作 | 用途 |
|-------|---------|------|------|
| **error**（デフォルト、現行） | `LINT_PHASE=error` または未設定 | error severity の findings を検出すると、PostToolUse が **exit 2** で終わり、stderr が Claude に返る（差し戻し）。ツールは実行済みなので、Claude が続けて修正する | 規約違反コードを実際に差し戻す運用 |
| **warn** | `LINT_PHASE=warn` | findings を stderr に出力するだけで、PostToolUse は **常に exit 0**（Claude には返らない） | 夜間バッチ、緊急退避 |

**現行は error フェーズ**（2026-12-13、[#344](https://github.com/cushionA/Cave-Dungeon/issues/344)）。2026-12-08 の全ファイル調査で誤検知を調整し、昇格条件を満たした（[観察ログ](lint-observation-log.md)）。

- Claude Code の PostToolUse は、exit 2 のときだけ stderr を Claude に返す。exit 1 はユーザーへの表示だけで Claude には届かない。そのため `lint-check.sh` は `lint_check.py` の終了コード 1（error の検出）を 2 に変え、`post-edit-dispatch.sh` がそれを返す。
- `lint_check.py` の終了コード 2（設定や hook 入力の誤り）は差し戻さず、exit 1（非ブロッキング）にする。想定外の例外も終了コード 2 にする（Python の既定の異常終了 1 を error の検出と取り違えないため）。それ以外の想定外の終了コードや、実行できる Python が見つからないときも、警告を出して exit 1 にする。`post-edit-dispatch.sh` は後続のフックを実行してから exit 1 で終わり、lint が動いていないことを利用者に表示する。
- `Edit` / `MultiEdit` は差し替えた文字列だけを、`Write` はファイル全体を検査する。既存コードに残る `var`（CS-STYLE-001）や `_` 付きの `[SerializeField]`（CS-FIELD-002）を含む範囲を書き換えると差し戻される。そのときは書き換えた範囲で直す。直せない理由がある場合（シリアライズ名を変えられない等）は、ユーザーに伝えたうえで続ける。
- 確認は `python3 -m unittest tools.test_lint_check` の `LintHookPhaseTests`。

### 昇格条件

P11-T8 で `LINT_PHASE=error` をデフォルト化する条件:

1. **観察期間**（PR #47 マージから 1 週間以上経過）の hook 出力ログを `lint-observation-log.md` に集計済み
2. **誤検知件数 3 件以下**（または該当パターンを `lint-patterns.json` で調整済み）
3. **規約準拠コードで warning 0 件**（既存ファイルで 1 ファイル以上を `--file` モードでサンプル検証）

## 誤検知時の抑止方法

検査が誤検知（false positive）を出している場合、以下の優先順で対応する。

### 優先 1: regex の調整（恒久対応）

`.claude/rules/lint-patterns.json` の該当パターンの `pattern` フィールドを修正。例:

```json
{
  "id": "CS-PERF-002",
  "severity": "warning",
  "pattern": "\\.tag\\s*==\\s*\"",
  "message": "CompareTag() を使用（文字列比較は遅い）"
}
```

コメントと文字列を検査から外すには、正規表現を工夫せずに `"code_only": true` を付ける。`#if UNITY_EDITOR` の中を外すには `"skip_editor_only": true` を付ける（`#elif` / `#else` の側は検査する）。メソッドの中だけを見たい場合は、本体の中括弧の対応をたどる形で書く（例: CS-RESOURCE-001、CS-PERF-001）。`[\s\S]*?` でファイルの残り全体を探すと、別のメソッドに一致して誤検知になる。

調整したら、元の誤検知と正しく検出すべき例を `tools/test_lint_check.py` に足す。2026-12-08 の調整内容は [観察ログ](lint-observation-log.md) にある。

### 優先 2: パターン除外（特定ファイル）

`.claude/rules/lint-patterns.json` の各パターンに `exclude` 配列を追加（schema が glob を受け付ける）。
除外するパスごとに `exclude_reasons` で理由を書く。
※ Phase 21 改良タスクと連動（`security-patterns.json` の `exclude` 拡張と同じ仕組み）。

### 優先 3: phase=warn にロールバック（緊急退避）

重大な誤検知で作業が進まない場合、環境変数で即座に warn に戻せる:

```bash
# 一時的（このシェルセッションのみ）
export LINT_PHASE=warn

# 永続的: 既定値を warn に戻す（#392 の merge commit を revert する）
git revert -m 1 <#392 の merge commit>
```

フックは `LINT_PHASE` が未設定なら error として動く。warn に戻すと、検出は表示されるが差し戻されない。

## 観察ログの記録方法

`.claude/rules/lint-observation-log.md` に以下のフォーマットで誤検知 / 真検知を集計する:

```markdown
## YYYY-MM-DD

| 時刻 | severity | pattern id | ファイル | 判定 | メモ |
|------|---------|-----------|---------|------|------|
| 14:23 | warning | CS-PERF-002 | Combat.cs:42 | 真検知 | tag 比較を CompareTag に修正 |
| 15:01 | warning | MD-EMOJI-001 | README.md | 誤検知 | regex が re.error、MD ファイル除外要 |
```

判定列:
- **真検知**: 規約違反を正しく指摘 → 規約に従ってコード修正
- **誤検知**: 規約に準拠しているのに警告 → パターン調整 or 除外設定
- **保留**: 判定難 / 仕様確認中

## phase 切替フローの早見表

```
[初期] PR #47 マージ (2026-04-25)
  ↓
[観察] LINT_PHASE=warn (デフォルト) — 観察期間
  ↓ 1 週間 + 誤検知 3 件以下（2026-12-08 の全ファイル調査で充足）
[昇格] P11-T8 で LINT_PHASE=error をデフォルト化 (2026-12-13, #344)
  ↓
[現在] error 検出で PostToolUse exit 2 → stderr が Claude に返り、Claude が修正する
```

## トラブルシューティング

### Q. PostToolUse が遅い / 毎回 hook が走って煩わしい
A. `.claude/settings.json` の `matcher` で対象を絞り込む（現状は `Write|Edit|MultiEdit`）。
.cs 以外のファイルは `lint-check.sh` 内で early exit する設計（exit code 3）。

### Q. JSONSchema バリデーションエラー（lint-patterns.json）
A. `tools/lint_check.py` は jsonschema 外部依存なしで手動検証（id 形式 / severity / 必須フィールド）。
スキーマ違反時は `SCHEMA ERROR` を stderr に出力し、終了コード `2` を返す。

### Q. `MD-EMOJI-001` の regex error が出る
A. `[\u{1F300}...]` は Python re では不正な Unicode escape。`tools/lint_check.py` は `re.error` を catch して該当パターンを WARN として skip し、他のパターン処理を継続する設計。

### Q. Hook が呼ばれていない気がする
A. `.claude/settings.json` の `PostToolUse` matcher 確認:
```bash
cat .claude/settings.json | python -m json.tool
```
`bash .claude/hooks/post-edit-dispatch.sh < /dev/null` が動くかも確認（exit 3 = .cs 以外で skip、それ以外なら成功）。

## 関連

- `.claude/rules/lint-patterns.json` — 検査パターンの source of truth
- `.claude/rules/lint-patterns.schema.json` — JSON Schema
- `.claude/rules/lint-observation-log.md` — 観察ログ（P11-T6 で集計）
- `.claude/rules/wave0-audit.md` § B — 各パターンの規約引用
- `tools/lint_check.py` — Python 静的分析ツール
- `.claude/hooks/post-edit-dispatch.sh` — PostToolUse dispatcher
- `.claude/hooks/lint-check.sh` — lint phase wrapper
- WAVE_PLAN.md L704-715 — Phase 11 タスク定義
