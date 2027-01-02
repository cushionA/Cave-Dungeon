# Cave-Dungeon の開発スキル

Codex と Claude Code で共有する手順と Claude Code 固有のスキルをまとめる。
旧名の移行先は [棚卸し記録](../../docs/SKILL_LIFECYCLE.md) を参照。採否の根拠は [防衛橋と工兵の検証](../../docs/reports/experiments/2027-01-01_skill-workflow.md)、[外部スキルの比較](../../docs/reports/experiments/2027-01-01_external-skills.md)、[用途別の点検](../../docs/reports/experiments/2027-01-01_skill-coverage.md) にある。

## 共通ファイルの管理

| 実体 | 相対リンクを置く場所 | 対象 |
|---|---|---|
| `.agents/skills/<name>` | `.claude/skills/<name>` | [Unity 公式](#公式スキルとプロジェクト手順) |
| `.claude/skills/<name>` | `.agents/skills/<name>` | [プロジェクト共通手順](#プロジェクト共通手順) |

公式ファイルとそのリンクは Git の管理対象から外す。新規環境では `bash scripts/setup-unity-skills.sh` を実行する。Cloud の通常のセットアップでも実行される。Unity CLI の管理記録は Codex 側だけにあるため、Claude Code 側は untracked と表示されることがある。リンク先の実体が同じことを検査する。

ディレクトリ単位で共有する。各実体の SKILL.md と同梱資料を一緒に扱い、リンク先のファイルを別々に更新しない。`bash scripts/setup-unity-skills.sh --check` は両方のファイルが同一であることを確認する。変更は次のセッションから利用する。

Git のシンボリックリンクが有効な環境でチェックアウトする。Windows では開発者モード等でリンク作成を許可し、`git clone -c core.symlinks=true` を使う。リンクが通常ファイルとして展開された場合、セットアップは既存ファイルを保持して停止する。Git Bash で `git config --get core.symlinks` と `test -L .agents/skills/run-tests` を確認する。設定変更だけでは展開済みのファイルは変わらない。元の作業ツリーを残し、別フォルダに `git clone -c core.symlinks=true <URL> <新しいフォルダ>` してから再実行する。リンク作成が禁止された環境では上表の実体を直接参照し、画面作業には [ゲーム UI 規約](../rules/game-ui.md) を使う。

## 公式スキルとプロジェクト手順

更新前は `unity skill install --list --local --format json` で状態を確認し、編集済みファイルは上書きしない。クラウド版では `using-unity` が公式手順の索引になる。

| 作業 | Unity 公式 | Cave-Dungeon で追加確認する内容 |
|---|---|---|
| Editor、テスト、依存管理 | unity-cli、unity-pipeline、unity-package-management | 対象ブランチ、run-tests、playtest、build-game |
| 3D の接触と検索 | fix-3d-physics-collisions、generate-editor-search-query | ActorRef、区画の PhysicsScene、床のレイヤー |
| 画面 | create-ui | [ゲーム UI 規約](../rules/game-ui.md)（未導入時も参照） |
| 画作り | light-scene、urp-postprocessing | 実行時の品質設定、カメラ、床予告の可視性 |
| 性能 | project-auditor-fixes | scripts/run-unity-performance.sh と同条件の測定結果 |

操作とテストの接続条件は [Unity の運用](../rules/unity-hooks.md) に従う。公式ファイルは直接改変せず、ゲーム固有の判断はこのリポジトリの規約に記す。

## プロジェクト共通手順

[セットアップ](../../scripts/setup-unity-skills.sh) の `project` と同じ範囲を両環境で使う。表の中から今回の目的に合うところを選ぶ。Claude Code の `disable-model-invocation: true` が付く `bind-assets`、`build-game`、`consume-future-tasks` は明示呼び出し用。

| 目的 | 入口と使い分け |
|---|---|
| 開始 | [cave-session-start](cave-session-start/SKILL.md) で Unity 認証と作業版、依存を確認 |
| 企画 | [game-design](game-design/SKILL.md) で既存の遊びを組み合わせて仮説と試作を比べる |
| 企画の反証 | [stress-testing-game-concepts](stress-testing-game-concepts/SKILL.md) で提示済みの案に対し、単純な攻略や報酬の抜け道を試し、主張別に判定 |
| マップ作成 | [level-design](level-design/SKILL.md) で平面図と階層を描き、[ミニマップなしで分かる分岐と帰路](level-design/SKILL.md#ミニマップなしで道を伝える)、仕掛け、[部屋の個性と攻略目的](level-design/references/room-identity.md)、[経路ごとの成長と解放](level-design/references/progression.md)、[遭遇](level-design/references/encounter.md) を設計 |
| マップの候補生成 | [procedural-gen](procedural-gen/SKILL.md) でシードから複数案を作り、門・寄り道・帰路を比べる。Unity の本番シーンには書き込まない |
| 技・装備の新規制作 | [create-combat-action](create-combat-action/SKILL.md) で入力から派生・命中までを接続。[create-equipment](create-equipment/SKILL.md) で武器、防具、コアの入手と着脱を確認 |
| 登場人物と戦術 | [create-character](create-character/SKILL.md) で敵・味方・ボス・召喚を制作。[create-tactics](create-tactics/SKILL.md) で行動と標的の選択を比較 |
| 成長・経済 | [game-economy](game-economy/SKILL.md) で騎士とシスターの成長間隔、戦利品、補給・魔法の購入と装備更新の時期を比較 |
| 戦闘演出 | [create-vfx](create-vfx/SKILL.md) で技に予告と命中演出を接続。遭遇の経過による台詞と登場は [create-event の戦闘中演出](create-event/references/encounter-cues.md) |
| 技・装備・AI | [edit-master-data](edit-master-data/SKILL.md) で参照元、同名データ、設定値の変更予定を確認 |
| 実装 | [create-feature](create-feature/SKILL.md) で承認済みの仕様をテストから実装。[consume-future-tasks](consume-future-tasks/SKILL.md) は複数 Issue の依存整理と進捗確認 |
| 素材 | [generate-assets](generate-assets/SKILL.md) で画像と音声の候補を用意。[import-assets](import-assets/SKILL.md) で取り込み、設定、Addressables を確認。[bind-assets](bind-assets/SKILL.md) で3Dの検品、試験交換と登録を確認 |
| 進行 | [create-event](create-event/SKILL.md) でイベントを制作し、[manage-flags](manage-flags/SKILL.md) で条件を照合 |
| 正しさ | [validate-scene](validate-scene/SKILL.md) で保存内容を照合。[run-tests](run-tests/SKILL.md) で素材の回帰選定と性能測定、[playtest](playtest/SKILL.md) で操作再現とセーブの復元確認 |
| 攻略の違い | [evaluate-gameplay](evaluate-gameplay/SKILL.md) で同条件の比較と[混戦の視認性・音](evaluate-gameplay/references/presentation.md)を記録 |
| アクションの手触り | [action-feel](action-feel/SKILL.md) で入力、刃と判定、[間合いと戦法](action-feel/references/combat-roles.md) を Unity で比較。[武器・魔法・敵・味方の釣り合い](action-feel/references/combat-balance.md) を評価 |
| UI・音声 | 公式 create-ui と [UI 規約](../rules/game-ui.md)、[遠征の音量と出力先](evaluate-gameplay/references/presentation.md) を確認 |
| スキル保守 | [writing-skills](writing-skills/SKILL.md) で用途と両クライアントの登録を棚卸し |
| レビュー | [adversarial-review](adversarial-review/SKILL.md) で反例と複数観点を確認。[security-review-local](security-review-local/SKILL.md) は PR の入力検査 |
| 引き継ぎ・配布 | [handoff](handoff/SKILL.md) の `list`・`resume`・`write` で索引とノートを扱う。[build-game](build-game/SKILL.md) でビルド |

## Claude Code 固有の任意の集計

[cost-report](cost-report/SKILL.md) と [compound-learn](compound-learn/SKILL.md) は手元で明示的に利用する。図の作成は [draw.io 資料](../refs/drawio/README.md)、キャラクター画は [画像制作の補足](generate-assets/references/character-design.md) を参照する。

## Archived

[保管場所と復元手順](_archive/README.md) に旧手順を残す。自動選択の対象になる `SKILL.md` と共有リンクは置かない。
