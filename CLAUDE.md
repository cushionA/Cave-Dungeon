# SisterGame の開発

3D ダンジョン探索アクション RPG。返答とコミットタイトルは日本語にする。

## 着手前

クラウド実装は原則 GitHub の最新 main から開始する。指定されたブランチ・PR・コミットを優先する。git worktree list と git status --short --branch で作業先を確認し、[共通手順の冒頭](AGENTS.md) に従い fetch して差を確認する。別ツリーの変更を持ち込まない。

## 作業別の入口

- 仕様・実装は [設計手順](.claude/rules/sdd-workflow.md) と [役割境界](.claude/rules/agent-separation.md) に従う。失敗テスト、最小実装、回帰確認を順に行う。
- Unity は [公式 CLI の操作手順](.claude/rules/unity-hooks.md) と [共有スキル一覧](.claude/skills/README.md) を使う。対象の Editor と作業パスを照合する。
- [ランタイム](Assets/MyAsset/CLAUDE.md)、[ゲーム UI](.claude/rules/game-ui.md)、[シーン](Assets/Scenes/CLAUDE.md) は対象のガイドを参照する。
- 企画、制作フロー、素材、ログ、Git、進捗管理は [運用詳細](CLAUDE-WORKFLOWS.md) の該当節を読む。コミットは `[種類](範囲)` の後にコロンと日本語タイトルを付ける。
