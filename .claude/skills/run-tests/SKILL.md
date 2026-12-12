---
name: run-tests
description: "Cave-Dungeon の機能別テストを選択し、Unity の実測結果と未検証範囲を記録する。"
argument-hint: "[EditMode|PlayMode|All] [--feature FeatureName] [--watch]"
---

# 変更した経路の検証

1. [操作手順](../../rules/unity-hooks.md) から対象を確定する。機能指定時は `python3 tools/feature-db.py get "機能名"`、designs/call-paths.json、実在するフィクスチャを照合する。設計とシーンの再現には [playtest](../playtest/SKILL.md) を使う。
2. Linux で Editor が閉じていれば `bash scripts/setup-codex-unity.sh --check`。純粋な計算は `bash scripts/run-unity-tests.sh EditMode`、入力・衝突・遷移は PlayMode、全件はフィルターを解除して All を使う。部分実行の例は `UNITY_TEST_FILTER=PlayerCharacterInput3DPlayTests bash scripts/run-unity-tests.sh PlayMode`。その他の環境は公式の unity-cli に従う。
3. 起動中は公式の unity-pipeline に従い `unity command test status` で空きを確認する。`unity command test run --mode playmode --async-tests true` の後、終了まで状態を確認する。EditMode は editor、両方なら all。--watch 指定時は終了後のシーンと新規ログも確認する。
4. 実行版、フィルター、終了値、成功、失敗、除外、成果物を記録する。バッチでは results.xml と editor.log、接続中は完了した実行の詳細を確認する。ゼロ件や中断、再試行だけの成功を全件合格に含めない。機能単位で実測した場合のみ取りまとめ担当が `python3 tools/feature-db.py update "機能名" --test-passed N --test-failed N` で記録する。
