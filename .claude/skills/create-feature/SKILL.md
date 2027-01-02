---
name: create-feature
description: 確定した機能・不具合修正を既存の3D経路に組み込み、失敗例からテスト、実装、検証記録までを進める。
argument-hint: "機能名、Issue番号またはURL"
---

# 一つの変更を完了させる

1. [開始手順](../cave-session-start/SKILL.md)に従い `git worktree list`、`git status --short --branch`、対象パスと SHA を記録する。指定版と手元の変更を保護する。Issue なら本文と最新コメントを読み、[設計手順](../../rules/sdd-workflow.md)で既存機能、`designs/call-paths.json` と受入条件を照合する。
2. [テスト規約](../../rules/test-driven.md)に沿って現行のフィクスチャに最小の再現条件を足す。計算は `Assets/Tests/EditMode/`、操作・衝突・遷移は `Assets/Tests/PlayMode/`。まず [対象名を絞って実行](../run-tests/SKILL.md) し、期待する理由で失敗することを確認する。環境不備、コンパイル失敗や実行0件は別に直す。補助ツールは `python3 -B -m unittest discover -s tools -p 'test_対象.py'`。
3. [ランタイム](../../../Assets/MyAsset/CLAUDE.md)の SoA と GameManager の境界、世代付き ActorRef、[Unity 規約](../../rules/unity-conventions.md)を守って実装する。配置や共有素材は [制作手順](../../../docs/wiki/3D制作.md)に従う。仮素材は [bind-assets](../bind-assets/SKILL.md) の一覧へ登録する。
4. 同じ失敗例を再実行し、影響する既存ケースも確認する。システム間の変更は実際の呼出、状態遷移、境界値と不変条件も試す。`python3 -B tools/cave.py check` と `python3 -B tools/feature-db.py check-call-path-references` を実行する。新しいエラー、イベントの解除、ハンドル解放、再訪、ホットパスの割り当てをレビューする。
5. 受入条件・接続に差があれば対応する設計と経路を更新し、検証した範囲だけ feature-db に記録する。実行版、環境、モード、フィルター、成功・失敗・除外、未確認点を [PR様式](../../../.github/pull_request_template.md) に合わせて報告する。コミット・プッシュ・公開は [Git規約](../../rules/git-workflow.md) と明示依頼に従う。
