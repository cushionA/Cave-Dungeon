# Handoffs — セッション間引き継ぎノート

セッションをまたぐ作業の記録。`/handoff list` で索引と直近3件を確認し、`/handoff resume` で未完の作業を照合する。次回へ残す場合は `/handoff write` で [書式](../../../.claude/skills/handoff/references/note.md) に沿って `YYYY-MM-DD_<slug>.md` を作る。セッションの開始・終了時には案内だけが表示される。

## 運用ルール

- **新規 entry は `_registry.md` の handoffs/ セクション最上部にも 1 行追加**
- コミットと共有を依頼された場合は、作業ブランチでPRと一緒に main へ入れる（別ブランチにだけ置くと、main から始まる次のセッションから見えない）
- PR をマージしたら、ノートの `status` と索引の行を `resolved` にそろえる
- 直近のノートはファイル名の日付で選ぶ。clone 直後は更新日時がそろうため `ls -t` は使わない
- 解決した entry（status: resolved）は 1 ヶ月後に削除候補
