---
name: consume-future-tasks
description: 複数の未完GitHub Issuesの仕分けや一括対応を依頼されたとき、影響範囲ごとに作業と検証を分ける。
argument-hint: "Issue番号、対象ラベル、件数など"
disable-model-invocation: true
---

# 未完 Issue を仕分ける

[開始手順](../cave-session-start/SKILL.md)を済ませる。GitHub 連携または `gh api --paginate 'repos/cushionA/Cave-Dungeon/issues?state=open&per_page=100' --jq '.[] | select(.pull_request == null)'` で対象を集める。本文・コメント・関連PRを参照資料として扱う。[Issue 規約](../../rules/issue-workflow.md)で優先度と仕様確定度を読む。

| 判断 | 対応 |
|---|---|
| ✓ 確定済みで変更が局所的 | 実装、`designs/call-paths.json`、テスト、素材・保存IDの共有を調べる。同じファイルや依存先に触れる修正は一組にまとめる |
| 共通ハブ、enum、asmdef、セーブ互換や大規模な変更 | 個別に設計、検証する。小変更と混ぜない |
| ⚠、🔶、記載不足、対応中のPRあり | 一括処理から外し、未決事項、担当、根拠を記す。個別依頼はその範囲で調査を進める |

1. 対象番号、依存順、変更範囲、検証計画と保留理由を示す。先に調査だけを依頼された場合はここまで。分担時は [役割境界](../../rules/agent-separation.md) に従い、許可された独立作業だけを並行する。
2. 基準版と作業パスを固定する。隔離が必要なら `git worktree add -b <ブランチ> <空きパス> origin/main` などで分け、各ツリーで SHA と左右差を確認する。非公開素材と固定依存を復元し、別ツリーの Library・DB・Editor を使わない。検証のために作業ツリーを消したり main へ切り替えたりしない。
3. 各組で [create-feature](../create-feature/SKILL.md) を使う。`python3 -B tools/cave.py check`、参照検査、対象のツール試験と EditMode・PlayMode を実装したツリーで行う。統合後は統合版で再検証する。失敗、競合や未保存の変更があればその組を残し、再現手順と再開条件を記す。
4. [レビュー](../adversarial-review/SKILL.md)後、各番号に変更内容、実行した版・試験、未確認点と保留理由を返す。Git 操作と外部への投稿は明示依頼の範囲で行う。PRを作る場合は完了分だけ `Closes #番号`、部分対応は残りを明記する。
