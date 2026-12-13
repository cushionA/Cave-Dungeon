---
description: lint hook (Phase 11) の誤検知 / 真検知を集計するログ。Phase 11 P11-T8 (error 昇格) の判定材料。
---

# lint observation log (Wave 2 Phase 11 P11-T6)

PR #47 で導入された `tools/lint_check.py` の出力を集計し、`LINT_PHASE=error` 昇格判定（P11-T8）の材料にする。

## 運用ルール

- **観察期間**: 2026-04-25（PR #47 マージ）〜 2026-05-02（1 週間）
- 各セッション末に hook 出力（stderr）から検出された findings を本ファイルに追記
- `判定` 列で「真検知 / 誤検知 / 保留」を分類
- **誤検知が 3 件以上**になった時点で `lint-patterns.json` の該当パターンを修正
- **誤検知 3 件以下** & **規約準拠コードで warning 0 件**を確認できたら P11-T8 (error 昇格 PR) へ進む

## 集計フォーマット

```markdown
## YYYY-MM-DD

| 時刻 | severity | pattern id | ファイル:行 | 判定 | メモ |
|------|---------|-----------|------------|------|------|
| HH:MM | error/warning/info | <id> | <path>:<line> | 真検知/誤検知/保留 | 短い説明 |
```

判定区分:
- **真検知** — 規約違反を正しく指摘した。コード側を修正
- **誤検知** — 規約に準拠しているのに警告。`lint-patterns.json` の regex 修正 or `exclude` 設定で対応
- **保留** — 判定難 or 仕様確認中

## 観察ログ

### 2026-04-25（観察開始日）

| 時刻 | severity | pattern id | ファイル:行 | 判定 | メモ |
|------|---------|-----------|------------|------|------|
| - | - | - | - | - | 観察期間開始。エントリは hook 出力に応じて随時追記 |

### 2026-04-26

*エントリなし*

### 2026-04-27

*エントリなし*

### 2026-04-28

*エントリなし*

### 2026-04-29

*エントリなし*

### 2026-04-30

*エントリなし*

### 2026-05-01

*エントリなし*

### 2026-05-02（観察期間終了 / P11-T8 判定日）

*エントリなし*（観察期間中、hook 出力は記録されなかった）

### 2026-12-08（全ファイル調査）

観察ログが空だったため、`python3 tools/lint_check.py --file` を `Assets/MyAsset` と `Assets/Integration` の C# 411 ファイルに実行して判定した（[#344](https://github.com/cushionA/Cave-Dungeon/issues/344)）。昇格後に差し戻しの対象になるのは error だけなので、error を全件、warning は件数の多いものを分類した。

修正前: 4108 件。

| severity | pattern id | 件数 | 判定 | メモ |
|---------|-----------|-----|------|------|
| error | CS-STYLE-001 | 96 | 真検知 | `var` の使用。既存コードに広く残る |
| error | CS-FIELD-002 | 28 | 真検知 | `[SerializeField] private` の名前に `_` が付く |
| error | CS-RESOURCE-001 | 21 | 誤検知 | `OnEnable` の後のファイル全体から `+=` を探し、`OnDisable` より後の別メソッドの購読に一致していた |
| error | CS-PERF-001 | 6 | 誤検知 | `Update` の外にある `new` まで一致していた |
| error | CS-ASSET-001 | 2 | 誤検知 | `#if UNITY_EDITOR` の中（[規約](asset-workflow.md)で許可） |
| error | CS-LIFECYCLE-DESTROYIMMEDIATE-001 | 1 | 誤検知 | `Application.isPlaying` が false のときだけ呼ぶ（`StatusEffectPresentationController.cs:120`） |
| error | CS-NAME-004 | 1 | 誤検知 | コメント中の英単語 interface に一致 |
| warning | CS-BRACE-001 | 2881 | 誤検知 | 条件に括弧が入れ子になると、中括弧があっても一致していた |
| warning | CS-NAMESPACE-001 | 61 | 誤検知 | `^` が各行の先頭に一致し、名前空間の宣言より後の行から検査していた |
| warning | CS-LIFECYCLE-FAKENULL-001 | 318 | 保留 | Unity の Object 以外（例: `AnimationBridge`）にも一致する。型がわからないと判定できない |
| warning | CS-PERF-006 | 75 | 誤検知 | `Awake` の中でキャッシュする `GetComponent` にも一致する |
| warning | CS-EVENT-001 | 21 | 誤検知 | CS-RESOURCE-001 と同じく、`Awake` の外の `+=` まで一致する |

#### 調整（2026-12-08）

| pattern id | 調整 |
|---|---|
| CS-RESOURCE-001 | `OnEnable` / `OnDisable` の本体（式形式、または入れ子 3 段までのブロック）だけを読む。`code_only` |
| CS-PERF-001 | `Update` の本体だけを読む。`Vector2`〜`4`・`Quaternion`・`Color` など構造体の `new` は除く。`code_only` |
| CS-ASSET-001 / CS-LIFECYCLE-DESTROYIMMEDIATE-001 | 新しい `skip_editor_only` で `#if UNITY_EDITOR` の中を除く。後者は `StatusEffectPresentationController.cs` を理由付きで `exclude` に追加（Unity で検証済みの呼び出し経路のため、コードには目印を書かない） |
| CS-NAME-004 / CS-BRACE-001 / CS-NAMESPACE-001 | `code_only` でコメントと文字列を除く。BRACE は括弧の入れ子 3 段まで対応し、`#if` を除く。NAMESPACE はファイル全体で `namespace` を探す（検出行は 1 行目） |

修正後: 1143 件。error は真検知の CS-STYLE-001（96）と CS-FIELD-002（28）だけになった。CS-BRACE-001 の残り 8 件はすべて中括弧のない 1 行の `if`（真検知）。消えた検出が見逃しでないことは、`OnDisable` のないファイル（`ExplosiveProp3D.cs` の `OnEnable` は購読しない）と `Update` 本体の `new`（0 件）を別の方法で数えて確かめた。テストは `tools/test_lint_check.py` の `PatternPrecisionTests`。

未調整の warning（CS-LIFECYCLE-FAKENULL-001、CS-PERF-006、CS-EVENT-001）は、error 昇格後も差し戻しの対象にならないため残した。

---

## 集計サマリ（P11-T8 判定用）

2026-12-08 の全ファイル調査（調整前）:

| 区分 | 件数 |
|------|------|
| 真検知（severity: error） | 124 |
| 真検知（severity: warning） | 8（CS-BRACE-001、調整後に残ったもの） |
| 真検知（severity: info） | 未分類 |
| 誤検知 | error 31 / warning 3038（7 パターン、調整済み）、warning 96（2 パターン、未調整） |
| 保留 | 318（CS-LIFECYCLE-FAKENULL-001） |

### 昇格判定

- [x] 誤検知 3 件以下 — error の誤検知は調整後 0 件。warning は差し戻しの対象外
- [x] 規約準拠コードで `--file` モードを実行し warning 0 件 — 元の見本 `ProjectileHitProcessor.cs` は 3D 移行で削除済みのため、`Assets/MyAsset/Runtime/AI/EncounterObservation3D.cs` と `Assets/MyAsset/Core/Save/SaveManager.cs` で確認
- [x] 誤検知パターンを `lint-patterns.json` で調整済み

3 つとも満たした。2026-12-13 に `LINT_PHASE=error` を既定にした（[#344](https://github.com/cushionA/Cave-Dungeon/issues/344)）。PostToolUse は exit 2 のときだけ stderr を Claude に返すため、error の検出は exit 2 で差し戻す（[運用ガイド](lint.md)）。既存コードに多い `var` を含む範囲を書き換えると差し戻される。

## 関連

- `.claude/rules/lint.md` — phase 切替条件（本ファイルの判定基準と整合）
- `.claude/rules/lint-patterns.json` — パターン source of truth（誤検知時はここを調整）
- `.claude/hooks/post-edit-dispatch.sh` / `.claude/hooks/lint-check.sh` — hook 経路
- `tools/lint_check.py` — 検査本体
- WAVE_PLAN.md L713 (P11-T6) / L715 (P11-T8)
