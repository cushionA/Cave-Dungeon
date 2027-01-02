---
name: run-tests
description: "機能別のUnityテスト、素材変更の回帰試験選定、性能ベンチマークの実行と結果確認に使う。"
argument-hint: "[EditMode|PlayMode|All] [--feature FeatureName] [--watch]"
---

# 変更した経路の検証

- 素材単体は `python3 -B tools/cave.py regression <素材ID> --json`、コミット間は `python3 -B tools/cave.py regression --base HEAD~1 --head HEAD --json`。[選定理由と要確認項目](../../../docs/wiki/アセット管理.md#素材交換後の回帰テスト) を読み、動的参照・候補ゼロは範囲を広げる。結果 XML を `--results` で照合し、候補を実行済みに数えない。
- 性能は [T5 の比較条件](../playtest/references/test-types/t5-performance.md) を揃え、Editor を閉じて `bash scripts/run-unity-performance.sh All`。集計と元の標本を残す。初回ロードや区画往復は操作順、初回と再訪、Player と Editor を分けて計測する。

1. [操作手順](../../rules/unity-hooks.md) から対象を確定する。機能指定時は `python3 tools/feature-db.py get "機能名"`、designs/call-paths.json、実在するフィクスチャを照合する。設計とシーンの再現には [playtest](../playtest/SKILL.md) を使う。
2. Linux で Editor が閉じていれば `bash scripts/setup-codex-unity.sh --check`。純粋な計算は `bash scripts/run-unity-tests.sh EditMode`、入力・衝突・遷移は PlayMode、全件はフィルターを解除して All を使う。部分実行の例は `UNITY_TEST_FILTER=PlayerCharacterInput3DPlayTests bash scripts/run-unity-tests.sh PlayMode`。その他の環境は公式の unity-cli に従う。
3. 起動中は公式の unity-pipeline に従い `unity command test status` で空きを確認する。`unity command test run --mode playmode --async-tests true` の後、終了まで状態を確認する。EditMode は editor、両方なら all。--watch 指定時は終了後のシーンと新規ログも確認する。
4. 実行版、フィルター、終了値、成功、失敗、除外、成果物を記録する。バッチでは results.xml と editor.log、接続中は完了した実行の詳細を確認する。ゼロ件や中断、再試行だけの成功を全件合格に含めない。機能単位で実測した場合のみ取りまとめ担当が `python3 tools/feature-db.py update "機能名" --test-passed N --test-failed N` で記録する。
