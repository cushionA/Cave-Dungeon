# `docs/compound/` — Compound Engineering Learnings

実装・レビュー・運用で得られた**再利用可能な教訓**を YAML frontmatter 付き markdown として蓄積するディレクトリ。

Every 社 Kieran Klaassen の [Compound Engineering 4 ステップループ](https://github.com/EveryInc/compound-engineering-plugin)（Plan → Work → Review → **Compound**）の最終ステップの成果物置き場。

## 目的

- **50% 新機能開発 / 50% institutional knowledge 蓄積**の時間配分を実現
- コンテキストが**新鮮なうち**に compound することで、`/compact` や会話終了時に失われる具体情報を保存
- 将来の Claude セッションが参照することで、同じ失敗の繰り返し・再学習コストを削減

## ファイル命名規則

```
YYYY-MM-DD-<slug>.md
```

- `YYYY-MM-DD` — 学びが発生した日付
- `<slug>` — ハイフン区切りの短い要約（英語・ローマ字可）

例: `2026-04-24-pr44-pipeline-refactor.md`

## フォーマット（`_template.md` 参照）

```yaml
---
topic: <1 行要約>
date: YYYY-MM-DD
outcome: <パターン名 or 結論>
related_pr: <PR 番号 or リンク>
files_affected:
  - <path1>
  - <path2>
tags: [<tag1>, <tag2>]
---

## Context
（なぜこの学びが発生したか、状況の説明）

## Pattern
（再利用可能な抽出された教訓・原則）

## Examples
（具体的な実例、コード片や設定）

## Anti-patterns
（避けるべきこと、ハマったポイント）

## Related
（他の関連する compound エントリへのリンク）
```

## 運用

### 手動で記録する

再現条件と根拠を確認できたら [compound-learn](../../.claude/skills/compound-learn/SKILL.md) で起草・レビューする。共有設定の Stop で会話は抽出しない。下書きと会話ログはローカルにとどめ、公開可能な要約だけを人が選ぶ。

## 昇格ルール（月次 review）

1. **複数エントリで同じパターンが出現** → `.claude/rules/` or `Architect/` 内のドキュメントに昇格
2. **パイプライン全体に関わる気づき** → CLAUDE.md or plan file に反映
3. **機能 TODO として残っている** → GitHub Issues に起票（`.claude/rules/issue-workflow.md`）
4. **古くなった・無関係になった** → 削除 or アーカイブ

## 参考

- [Every Inc: Compound Engineering](https://github.com/EveryInc/compound-engineering-plugin)
- [知見を規約や設計に反映する条件](../../.claude/rules/compound-promotion.md)
