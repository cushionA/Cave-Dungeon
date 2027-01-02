# SisterGame の開発

3D ダンジョン探索アクション RPG。返答とコミットタイトルは日本語にする。

## 着手前

クラウドでは最初に [認証と版の確認](AGENTS.md) を行う。原則 GitHub の最新 main から開始する。指定されたブランチ・PR・コミットを優先する。git worktree list と git status --short --branch で作業先を確認する。別ツリーの変更を持ち込まない。

## 作業別の入口

- 素材の新規導入、再インポート、Import Settings 変更と Addressables 登録は [import-assets](.claude/skills/import-assets/SKILL.md) を参照する。
- 企画案は [game-design](.claude/skills/game-design/SKILL.md)、企画の反証は [stress-testing-game-concepts](.claude/skills/stress-testing-game-concepts/SKILL.md)、攻略の比較は [evaluate-gameplay](.claude/skills/evaluate-gameplay/SKILL.md)、素材の検品と試験交換は [bind-assets](.claude/skills/bind-assets/SKILL.md) を使う。
- マップと集団戦の設計は [level-design](.claude/skills/level-design/SKILL.md)、地形候補の生成は [procedural-gen](.claude/skills/procedural-gen/SKILL.md)、技・装備・個体AIの設定調査と数値変更は [edit-master-data](.claude/skills/edit-master-data/SKILL.md) を使う。
- 仕様・実装は [設計手順](.claude/rules/sdd-workflow.md) と [役割境界](.claude/rules/agent-separation.md) に従う。失敗テスト、最小実装、回帰確認を順に行う。
- Unity は [公式 CLI の操作手順](.claude/rules/unity-hooks.md) と [共有スキル一覧](.claude/skills/README.md) を使う。対象の Editor と作業パスを照合する。
- [ランタイム](Assets/MyAsset/CLAUDE.md)、[ゲーム UI](.claude/rules/game-ui.md)、[シーン](Assets/Scenes/CLAUDE.md) は対象のガイドを参照する。
- 企画、制作フロー、素材、ログ、Git、進捗管理は [運用詳細](CLAUDE-WORKFLOWS.md) の該当節を読む。コミットは `[種類](範囲)` の後にコロンと日本語タイトルを付ける。
