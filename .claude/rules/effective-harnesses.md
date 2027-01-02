# 引き継ぎと以前の進捗データ

通常の作業は [開始手順](../../AGENTS.md) で版と依存を確認し、[handoff](../skills/handoff/SKILL.md) と Issue、作業差分、[検証経路](../../designs/call-paths.json) を照合する。`bash scripts/init.sh` は進捗、旧状態、引き継ぎと手元の DB の概要を表示する。

## 以前の作業を引き継ぐとき

- [pipeline-state.json](../../designs/pipeline-state.json) と [スキーマ](../../designs/pipeline-state.schema.json) は既存記録との互換用。idle や空の DB を新規企画の開始指示として扱わない。通常の Issue 作業では初期化・更新しない。
- 明示的に以前の作業を継続する場合は [進捗](../../designs/claude-progress.txt)、phase、lastAction、未完了の機能と verifiableRequirements の ID・受入条件・テストを照合する。実装の前に [役割分担](agent-separation.md) に従い、承認済みの要件と保留点を分ける。テスト結果から passed / failed を区別し、未実行は合格に含めない。
- Claude Code の PostToolUse は状態ファイル更新時に [チェックポイント処理](../hooks/phase-boundary-commit.sh) を呼び出す。完了機能が増えると HEAD にローカルタグを付ける。検査時は `PHASE_HOOK_DRYRUN=1` を使う。タグは未コミットの変更を含まない。
- 戻す前に作業中の差分とDB、手配置と素材を保護する。別の作業ツリーで履歴を照合し、今回の対象だけを復元する。
