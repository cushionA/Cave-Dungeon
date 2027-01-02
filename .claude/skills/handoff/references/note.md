# 引き継ぎノート

`git status -sb`、`git log -1 --oneline`、比較先がある場合は `git diff --stat origin/main...HEAD` と未コミット差分を照合する。テストの対象、結果、未確認と次のコマンドを記す。公開できないログや一時 URL は転記しない。

```markdown
---
date: <YYYY-MM-DD>
session_topic: <短いタイトル>
status: in-progress | paused | needs-review | resolved
branch: <branch-name>
related_pr: <番号 or null>
last_commit: <short-hash>
---

## 現在地

- **完了タスク**:
  - <commit ハッシュ + 1 行サマリ>
- **進行中**:
  - <未完の作業内容>
- **未着手 (本ブランチ内)**:
  - <関連 Issue と残りの作業>

## 次セッションでやること

1. <具体的手順 1>
2. <具体的手順 2>
3. ...

## 注意点・ブロッカー

- <ハマり所、外部依存、判断保留事項>

## 関連ファイル

- `path/to/file.cs:123` — <短い説明>
- `path/to/another.md` — <短い説明>

## 関連リソース

- 関連 PR: #<番号>
- 関連イシュー: #<番号>
- 関連 WAVE_PLAN.md セクション: <Phase ID>
```

索引の `### handoffs/` 先頭にも追記する。

```markdown
- [<YYYY-MM-DD> <session_topic>](handoffs/<YYYY-MM-DD>_<slug>.md) — <status> / branch: <branch-name>
```
