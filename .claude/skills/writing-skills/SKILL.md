---
name: writing-skills
description: 開発スキルの追加、既存手順の見直し、四半期の棚卸しで責務の重なりと検証実績を確認するときに使う。
argument-hint: "<name> | review-existing <name> | quarterly-audit"
---

# スキルの作成と見直し

- 名前指定時は [索引](../README.md) の近い用途、既存の CLI・wiki・規約を確認する。同じ入力と確認作業を共有できるなら既存の入口から参照資料へつなぐ。
- 独立した目的があれば `.claude/skills/<name>/SKILL.md` にディレクトリと同じ `name`、使う場面を具体的に表す `description`、入力・確認手順・完成条件・失敗時の戻し方を書く。公式ファイルは編集しない。Codex と Claude Code の両方で使う作業は索引の「プロジェクト共通手順」に載せ、[セットアップ](../../../scripts/setup-unity-skills.sh) の project と相対リンクも更新する。
- `review-existing` では古いパス、未導入ツール、過剰な権限や自動処理を確認。実装のヘルプと照合し、既存の例で試す。比較条件、通過した検査、達成できたことと不足を残す。
- `quarterly-audit` は [棚卸し手順](../../../docs/SKILL_LIFECYCLE.md) に従う。保管・削除は事前に意向を確認する。Git の言及数だけで利用状況を推測しない。
- 登録漏れの確認では直近の変更、未完 Issue、CLI のヘルプ、利用者が予定する作業を照合する。手動限定、公式の別名、既存の付属資料、未実装の機能を分ける。
- 索引と参照元を更新し、`bash scripts/setup-unity-skills.sh --check` と `python3 -B tools/check_reference_links.py`、`python3 -B -m unittest discover -s tools -p 'test_check_reference_links.py'` で共有表・リンク・名称を照合する。
