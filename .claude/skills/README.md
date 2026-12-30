# Cave-Dungeon の開発スキル

Codex と Claude Code で共有する手順と Claude Code 固有のスキルをまとめる。
公式の declarative skill dependency は未実装（[Issue #27113](https://github.com/anthropics/claude-code/issues/27113) で議論中）のため、**本ドキュメントが人間向けの依存宣言**として機能する。

## 共通ファイルの管理

| 実体 | 相対リンクを置く場所 | 対象 |
|---|---|---|
| `.agents/skills/<name>` | `.claude/skills/<name>` | 下表の Unity 公式 9 件 |
| `.claude/skills/<name>` | `.agents/skills/<name>` | [cave-session-start](cave-session-start/SKILL.md)、run-tests、validate-scene、playtest、build-game、bind-assets、manage-flags、create-event |

公式ファイルとそのリンクは Git の管理対象から外す。新規環境では `bash scripts/setup-unity-skills.sh` を実行する。Cloud の通常のセットアップでも実行される。Unity CLI の管理記録は Codex 側だけにあるため、Claude Code 側は untracked と表示されることがある。リンク先の実体が同じことを検査する。

ディレクトリ単位で共有する。各実体の SKILL.md と同梱資料を一緒に扱い、リンク先のファイルを別々に更新しない。`bash scripts/setup-unity-skills.sh --check` は両方のファイルが同一であることを確認する。変更は次のセッションから利用する。

Git のシンボリックリンクが有効な環境でチェックアウトする。Windows では開発者モード等でリンク作成を許可し、`git clone -c core.symlinks=true` を使う。リンクが通常ファイルとして展開された場合、セットアップは既存ファイルを保持して停止する。Git Bash で `git config --get core.symlinks` と `test -L .agents/skills/run-tests` を確認する。設定変更だけでは展開済みのファイルは変わらない。元の作業ツリーを残し、別フォルダに `git clone -c core.symlinks=true <URL> <新しいフォルダ>` してから再実行する。リンク作成が禁止された環境では上表の実体を直接参照し、画面作業には [ゲーム UI 規約](../rules/game-ui.md) を使う。

## 公式スキルとプロジェクト手順

プロジェクトルートで `bash scripts/setup-unity-skills.sh` を実行すると Unity CLI が Codex と Claude Code の両方に必要なスキルを導入する。更新は `unity skill install --list --local --format json` で状態を確認し、編集済みファイルは上書きしない。クラウド版では `using-unity` が公式手順の索引になる。

| 作業 | Unity 公式 | Cave-Dungeon で追加確認する内容 |
|---|---|---|
| Editor、テスト、依存管理 | unity-cli、unity-pipeline、unity-package-management | 対象ブランチ、run-tests、playtest、build-game |
| 3D の接触と検索 | fix-3d-physics-collisions、generate-editor-search-query | ActorRef、区画の PhysicsScene、床のレイヤー |
| 画面 | create-ui | [ゲーム UI 規約](../rules/game-ui.md)（未導入時も参照） |
| 画作り | light-scene、urp-postprocessing | 実行時の品質設定、カメラ、床予告の可視性 |
| 性能 | project-auditor-fixes | scripts/run-unity-performance.sh と同条件の測定結果 |

操作とテストの接続条件は [Unity の運用](../rules/unity-hooks.md) に従う。公式ファイルは直接改変せず、ゲーム固有の判断はこのリポジトリの規約に記す。

## 設計原則

1. **Primitive skill は他 skill を呼ばない**（依存ゼロを維持）
2. **Composition skill（上位オーケストレータ）のみが他 skill を呼ぶ**
3. **Skill 同士の直接呼び出しは最小化**。Claude（モデル）がオーケストレータとなり、各 skill の出力を読んで次の呼び出しを判断する
4. **共通の入力/出力フォーマット**（feature-db、pipeline-state.json、designs/*.md）で skill 間の疎結合を保つ

## スキル分類

### Composition（オーケストレータ）

他 skill を呼び出して複雑ワークフローを回す。

| スキル | 主な呼び出し先 |
|--------|--------------|
| `build-pipeline` | `design-game` → `design-systems` → `create-feature` |
| `consume-future-tasks` | `create-feature`（Agent 並列）、`run-tests` |
| `playtest` | Unity Test Framework と公式 unity-pipeline |

### Design（設計・計画）

| スキル | 入力 | 出力 |
|--------|------|------|
| `design-game` | コンセプト | `designs/game-design.md` |
| `design-systems` | セクション | `designs/systems/*.md`, `feature-db` 登録、`designs/sprints/*.md`（旧 `plan-sprint` 統合） |

### Implementation（実装）

| スキル | 入力 | 出力 |
|--------|------|------|
| `create-feature` | 機能名 | テスト + 実装コード、feature-db 更新 |
| `create-event` | 台詞と演出のメモ | イベントの設計書 + Unity での組み立て作業一覧 |
| `create-ui` | UI仕様 | Unity 公式手順と既存画面に沿った UI |

### Verification（検証）

| スキル | 入力 | 出力 |
|--------|------|------|
| `run-tests` | テスト対象 | results.xml と editor.log、機能別の実測結果 |
| `playtest` | 機能リスト | 総合レポート、バグ修正コミット |
| `validate-scene` | シーン | 整合性レポート |
| `simplify` | コード変更 | 改善コミット |

### Assets（アセット）

| スキル | 入力 | 出力 |
|--------|------|------|
| `generate-assets` | pending アセット | 画像生成（Kaggle）/ 音声マッチング、音声インデックス管理内包 |
| `generate-char-designs` | キャラ設定 | キャラデザ案（Flanime + ComfyUI） |
| `bind-assets` | 本番アセット | プレースホルダー差し替え |

### Stage/Content

| スキル | 用途 |
|--------|------|
| `manage-flags` | グローバル/マップローカルフラグ管理 |
| `create-balance-sheet` | バランスデータ CSV/Excel |
| `create-map-reference` | ステージ設計 HTML 視覚ガイド |

### Auxiliary（補助・オプション）

パイプラインフロー外。人間判断で呼ぶ。

| スキル | 用途 |
|--------|------|
| `drawio` | draw.io 図生成 |
| `build-game` | 最終ビルド実行 |

## 依存グラフ（Mermaid）

```mermaid
graph TD
  BP[build-pipeline]
  CFT[consume-future-tasks]
  DG[design-game]
  DS[design-systems]
  CF[create-feature]
  RT[run-tests]
  PT[playtest]
  GA[generate-assets]
  BA[bind-assets]
  FDB[(feature-db)]
  PSJ[(pipeline-state.json)]

  BP --> DG
  BP --> DS
  BP --> CF
  BP -.state.-> PSJ

  CFT --> CF
  CFT -.test via Unity CLI.-> RT

  DG -.writes.-> FDB
  DS --> FDB
  CF --> FDB
  CF --> RT

  GA --> FDB
  BA --> FDB
  PT -.reads.-> FDB
```

## 循環依存の回避

- Skill は runtime が循環依存を検出した場合に abort する（`currently loading` セットによる検知）
- 新規 skill 追加時は**他 skill を呼ばない primitive から始め**、必要に応じて composition skill に昇格させる
- 既存の composition skill（`build-pipeline` / `consume-future-tasks` / `playtest`）が肥大化した場合は、内部ステップを別 skill に抽出するより、**reference ドキュメント**（`references/*.md`）に切り出す（`playtest/references/test-types/t*.md` の方式を踏襲）

## Two-layer skill definition（Wave 2 Phase 10 で導入）

Overstory の base.md（HOW）/ overlay（WHAT）方式を試験導入している。
- **base.md**: 状態機械・I/O・エラー処理・TDD サイクルなど**プロジェクト非依存**の手順論理
- **SKILL.md (overlay)**: SisterGame 固有の呼び先 skill / 参照 rules / artifact / コミット規約のバインディング

詳細設計と判定基準は [`_two-layer-design.md`](_two-layer-design.md) を参照。

### 採用 skill

| スキル | base.md | overlay (SKILL.md) | 試験導入日 |
|--------|---------|---------------------|------------|
| `build-pipeline` | [base.md](build-pipeline/base.md) — state machine、phase 遷移、整合ルール | [SKILL.md](build-pipeline/SKILL.md) — `/design-game`/`/design-systems`/`/create-feature` 呼び出し、SisterGame の phase 1-4 詳細 | 2026-04-25 |
| `create-feature` | [base.md](create-feature/base.md) — TDD サイクル、git workflow、自己レビュー観点 | [SKILL.md](create-feature/SKILL.md) — Unity test 配置、feature-db 連携、イシュー連携、Unity 規約参照 | 2026-04-25 |

新しい手順は既存のプロジェクト固有の役割に重複しないかを確認する。
**全適用は不要** — 判定基準（規模、HOW/WHAT 比、再利用見込み）に従って個別判定する。

## Archived

`.claude/skills/_archive/` に移したスキル。`/<name>` では呼び出されない。戻すときは `git mv` で `.claude/skills/` に移す。

| スキル | 日付 | 理由 |
|--------|------|------|
| `design-stage` | 2026-12-08 | 2D 横スクロールの書式（`stage-layout-2d`）が前提。3D の手順は [#324](https://github.com/cushionA/Cave-Dungeon/issues/324) で用意する |
| `adjust-stage` | 2026-12-08 | `design-stage` の出力を調整するスキル。同上 |
| `tdd-guard-setup` | 2026-12-08 | TDD-Guard の導入を見送った（[#343](https://github.com/cushionA/Cave-Dungeon/issues/343)） |

## 参考

- [Skill Collaboration Pattern](https://www.mindstudio.ai/blog/claude-code-skill-collaboration-pattern)
- [Extend Claude with skills（公式）](https://code.claude.com/docs/en/skills)
- [Declarative skill dependencies proposal (Issue #27113)](https://github.com/anthropics/claude-code/issues/27113)
