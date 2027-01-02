---
name: handoff
description: 引き継ぎ索引や最新ノートの確認、前回作業の再開、セッション終了時の引き継ぎ作成に使う。
argument-hint: "list [分類] | resume [日付・slug] | write [slug]"
---

# 引き継ぎの確認と作成

- `list [分類]` または引数なしで [索引](../../../docs/reports/_registry.md) の分類と直近3件の日付・題・状態・ブランチを表示する。分類名を索引で照合し、該当する一覧を新しい順に最大10件示す。`docs/reports/handoffs/` の日付付きノートを新しい順に読み、README を除外する。索引や該当ノートがない場合はその旨を返す。自動再開しない。
- `resume [日付・slug]` は指定したノートか最新の in-progress / paused を選ぶ。複数候補や解決済みだけなら選択肢を示す。ブランチ、last_commit、現状の差分、参照ファイルと未解決事項を照合し、不一致を伝える。自動でブランチや状態を変更しない。完了・進行中・残り・障害と具体的な再開手順を示す。
- `write [slug]` は [書式](references/note.md) で `docs/reports/handoffs/YYYY-MM-DD_<slug>.md` と索引の handoffs 欄先頭を更新する。同名のノートは保護する。セッションの生ログや機密を含めない。コミットと公開は明示依頼時のみ。

SessionStart と Stop は案内だけを行う。作業ブランチから main へ共有する理由は [効果の記録](../../../docs/reports/analysis/2026-12-08_handoff-registry-effect.md) を参照する。
