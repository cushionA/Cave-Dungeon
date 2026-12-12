---
name: create-feature
description: Create a new game feature using TDD workflow (test first, then implement, then record)
user-invocable: true
argument-hint: <FeatureName> [description]
model: sonnet
---

<!-- Wave 4 Phase 15 P15-T7 (Advisor Strategy): create-feature は Sonnet 固定。理由: TDD サイクル / Unity 規約適用 / feature-db 操作はパターンマッチ性が高い実行型タスク。Opus は overkill -->


# Create Feature: $ARGUMENTS

TDD ワークフローで新しいゲーム機能を作成する。

## Layer

このスキルは Two-layer 構成（[詳細](../_two-layer-design.md)）で運用している。

- **base.md** — TDD サイクル・git workflow・自己レビュー観点の汎用ロジック（プロジェクト非依存）。実行時に併読する: `@base.md`
- **本ファイル (SKILL.md, overlay)** — SisterGame / Unity 固有のテスト配置・規約参照・feature-db / イシュー連携・コミット規約のバインディング

base 層が要求する I/O コントラクトに対し、overlay は次のように具体値を供給する:

| base が要求する項目 | SisterGame での実体 |
|--------------------|----------------------|
| 仕様フォーマット | `instruction-formats/feature-spec.md` |
| 設計書（あれば） | `designs/systems/` 配下 |
| テストファイル配置 | `Tests/EditMode/{Name}Tests.cs` / `Tests/PlayMode/{Name}PlayTests.cs` |
| 結合テスト配置 | `Tests/EditMode/Integration_{Name}Tests.cs` |
| テスト実行 | `/run-tests` |
| コード規約 | `.claude/rules/unity-conventions.md` |
| アーキテクチャ規約 | `.claude/rules/architecture.md` |
| アセット規約 | `.claude/rules/asset-workflow.md` |
| 結合テスト規約 | `.claude/rules/test-driven.md` の「結合テスト」節 |
| 機能 DB 操作 | `python tools/feature-db.py add/update` |
| ブランチ命名 | `feature/<機能名>` |
| コミット書式 | `feat(scope): 機能名を実装` + `Co-Authored-By: Claude Opus 4.7 (1M context)` |
| 後回しタスク | GitHub Issues（`.claude/rules/issue-workflow.md`） |
| アセット要求登録 | `python tools/feature-db.py add-asset` |

---

## ステップ 0: ブランチ作成 + 事前チェック

base.md「ブランチ作成」に従う。SisterGame 固有のブランチ命名は `feature/<機能名>`（日本語 OK）。

### イシューからの開始

引数がイシュー（`#123` や URL）を指している場合:

1. `gh api repos/cushionA/Cave-Dungeon/issues/<N> --jq .body` で本文（背景・仕様・対象ファイル）を取得
2. タスクの情報を仕様整理（base.md ステップ 1）のインプットとして活用
3. 実装完了後、ステップ 7 の手順で PR から閉じられるようにする

### 重複検出

実装を始める前に既存機能との重複を確認する。

```bash
python tools/feature-db.py list
```

チェック項目:
- **同名・類似機能が存在するか**: 存在する場合はユーザーに報告
  - 「この機能は既存の XXX と重複しています。拡張で対応しますか？」
- **拡張で済むか**: 既存機能のテスト・実装ファイルを確認し、変更範囲を見積もる
- **新規作成が妥当か**: 完全に新しい場合のみ新規作成に進む

重複が見つかった場合:
- **拡張**: 既存テストにケース追加 → 既存実装を拡張 → feature-db は `update`
- **新規**: 通常の TDD フローへ進む

---

## ステップ 1: 仕様確認

base.md ステップ 1 に従い、`instruction-formats/feature-spec.md` フォーマットで機能仕様を整理する。

設計書がある場合（`designs/systems/` 配下）:
- 該当システムの設計書から機能仕様を読み取る
- コンポーネント構成、インタフェース、データフローを確認

---

## ステップ 2: テスト作成（Red）

base.md ステップ 2 に従う。`.claude/rules/test-driven.md` の追加規約も併読する。

- `Tests/EditMode/{FeatureName}Tests.cs`（必須）
- `Tests/PlayMode/{FeatureName}PlayTests.cs`（ゲームプレイ機能の場合）

テスト命名: `[機能名]_[条件]_[期待結果]`

---

## ステップ 3: Red 確認

base.md ステップ 3 に従う。

テスト実行手段（優先順位）:
1. **公式 unity-pipeline** のテスト手順（Unity エディタが起動中の場合）
2. **CLI**: `unity test`（エディタが閉じている場合）

---

## ステップ 4: 実装（Green）

base.md ステップ 4 に従う。SisterGame 固有の追加観点:

- コード規約: `.claude/rules/unity-conventions.md`
- アーキテクチャ準拠: `.claude/rules/architecture.md`（SoA、GameManager 中央ハブ、Ability 拡張）
- Prefab の派生: 同じ役割の Prefab があれば Prefab Variant にする（`.claude/rules/template-usage.md`）
- 必要アセットは `[PLACEHOLDER]` で仮配置（`.claude/rules/asset-workflow.md` 参照）

---

## ステップ 5: Green 確認

base.md ステップ 5 に従う。起動中のテストは公式 unity-pipeline でコンソールエラーも確認する。

---

## ステップ 5.5: 結合テスト作成

`.claude/rules/test-driven.md` の「結合テスト（Cross-System Testing）」セクションに従う。

**テスト設計チェックリスト**を確認し、該当する項目があれば結合テストを作成:

- 配置: `Tests/EditMode/Integration_{機能名}Tests.cs`
- 必須 3 観点: 既存ロジック呼び出し検証 / 状態シーケンス検証 / 境界値・不変条件検証

結合テストが不要なケース（純粋なデータ構造体、他システムへの依存がない独立ロジック）はスキップ可。

---

## ステップ 6: コードレビュー（自己チェック）

base.md ステップ 6 の汎用観点に加え、Unity 固有の観点を追加:

- [ ] Unity 規約に準拠しているか（命名、フォーマット、パフォーマンス）
- [ ] `[SerializeField] private` で publicフィールドを避けているか
- [ ] ScriptableObject で設定値を外出ししているか
- [ ] マジックナンバーは `const k_` で定数化しているか
- [ ] `GetComponent` を Awake/Start でキャッシュしているか
- [ ] `obj.tag == "..."` ではなく `CompareTag()` を使っているか
- [ ] `Vector3.Distance` を `sqrMagnitude` で代替できないか
- [ ] OnEnable/OnDisable でイベント subscribe/unsubscribe が対称か
- [ ] Addressable ハンドルは `Release` / `ReleaseInstance` で解放しているか

---

## ステップ 7: 記録

feature-db に完了記録を追加する。

```bash
# 新規作成の場合
python tools/feature-db.py add "$0" --tests テストファイルパス --impl 実装ファイルパス
python tools/feature-db.py update "$0" --status complete --test-passed N --test-failed 0

# 拡張の場合
python tools/feature-db.py update "既存機能名" --status complete --test-passed N --test-failed 0
```

### イシューの更新

イシューから開始した場合:
- PR を作るときは本文に `Closes #<N>` を書き、マージで閉じる
- 一部だけ対応した場合は、イシューに経過をコメントし、本文のチェックリストを更新する
- 実装中に見つけた後回しのタスクは `.claude/rules/issue-workflow.md` に従って起票し、番号をユーザーに報告する

---

## ステップ 8: Git コミット

base.md ステップ 8 に従う。SisterGame 規約:

- ブランチ確認: ステップ 0 で作成した `feature/<機能名>` にいること
- ステージング: テストファイルと実装ファイルを `git add`
- コミットメッセージ書式: `feat(scope): 機能名を実装`（日本語タイトル）
- プッシュ: `git push origin <branch>`
- Co-Authored-By 行: `Co-Authored-By: Claude Opus 4.7 (1M context) <noreply@anthropic.com>`

---

## ステップ 9: アセット要求

必要アセットがある場合は `instruction-formats/asset-request.md` フォーマットでリストアップし、feature-db にも登録する。

```bash
python tools/feature-db.py add-asset <id> "$0" <type> "<description>" --priority <high|medium|low> \
    --path "<Placement Map の配置パス>" --target "<対象GameObject>" "<コンポーネント>" "<プロパティ>"
```

Unity参照を持たない独立素材は配置パスだけを登録する。仕様にフォーマットの指定がある場合は `--format` も渡す。対象オブジェクトのあるシーンや Prefab は `--target-file`、代わりに置いた仮素材ファイルは `--placeholder` で渡す。

登録すると `designs/asset-manifest.json`（差し替え待ちの素材一覧の正本）も更新されるので、実装と一緒にコミットする。コミット前に `python tools/feature-db.py check-asset-manifest` で登録漏れがないことを確認する（PR の CI でも実行される）。

---

## ルール参照（再掲）

- テスト規約: `.claude/rules/test-driven.md`
- コード規約: `.claude/rules/unity-conventions.md`
- アーキテクチャ規約: `.claude/rules/architecture.md`
- アセット管理: `.claude/rules/asset-workflow.md`
- **既存機能の重複作成は絶対に避ける**。拡張で済む場合は拡張する
- 実装が大きくなりすぎた場合は分割を提案する

## TDD を分担する場合

小さな変更は一人で進める。分担時は [担当表](../../rules/agent-separation.md) に従い、tdd-test-writer が失敗条件、tdd-implementer が最小実装と合格結果、必要に応じて tdd-refactorer が改善前後の同じテスト結果を返す。進捗と DB は取りまとめ担当が一度だけ記録する。
