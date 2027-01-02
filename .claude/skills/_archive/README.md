# 旧スキルの保管場所

この下の手順・コマンド・パスは当時の記録。現在の作業には [索引](../README.md) と [対応表](../../../docs/SKILL_LIFECYCLE.md) を使う。

- 2026-12-08 に保管した横スクロール用 design-stage、adjust-stage、導入を見送った tdd-guard-setup も含め、入口は `guide.md` またはスキル名の .md に改名した。補助ファイルは同じディレクトリまたは `<name>-base.md` に残す。
- 元の構成は `git ls-tree -r 700ba8bd -- .claude/skills .claude/rules` と `git show 700ba8bd:.claude/skills/<name>/SKILL.md` で確認できる。すでに保管済みだったものは `_archive/<name>` を指定する。ファイルの移動だけでは旧版の依存先は戻らない。
- 復元を希望する場合は [見直し手順](../writing-skills/SKILL.md) で現行の責務・コマンド・安全策と照合する。必要分を別の作業ツリーで検証し、採用する名前・索引・呼び出し元と必要なリンクを一緒に更新する。ここには `SKILL.md` を置かない。
