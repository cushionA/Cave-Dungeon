# 役割と引き継ぎ

小さな作業は一人で進める。分担時は依頼元が要件、編集範囲、検証条件を渡す。各担当はルートの AGENTS.md を共有する。

| 担当 | 役割 | 返す情報 |
|---|---|---|
| [`init-agent`](../agents/init-agent.md) | 新機能の要件と受入条件を決める | 要件 ID、仕様、未決事項 |
| [`coding-agent`](../agents/coding-agent.md) | 機能を実装し、検証と進捗を取りまとめる | 要件別の差分、検証結果、残課題 |
| [`script-generator`](../agents/script-generator.md) | 設計済みの C# 部品を既存の更新経路に組み込む | 変更ファイル、接続先、検証手順 |
| [`tdd-test-writer`](../agents/tdd-test-writer.md) | 新機能の失敗テストを先に作る | 失敗したテスト名、実行条件、期待値と実測値 |
| [`tdd-implementer`](../agents/tdd-implementer.md) | 失敗テストを満たす最小の実装を行う | 実装箇所、同じテストの再実行結果 |
| [`tdd-refactorer`](../agents/tdd-refactorer.md) | 合格済みの機能を挙動を保って整理する | 変更理由、互換性、変更前後の結果 |
| [`test-writer`](../agents/test-writer.md) | 既存機能の回帰テストと不足ケースを補う | 再現ケース、対象、実行結果 |
| [`asset-manager`](../agents/asset-manager.md) | 3D モデルと素材の割当を管理する | 割当先、仮素材、未解決の参照 |
| [`scene-builder`](../agents/scene-builder.md) | 人間が制作したシーンと Prefab の編集を補助する | 所属シーン、変更した階層、再読込結果 |
| [`stage-builder`](../agents/stage-builder.md) | 3D 区画の動線と遭遇の案を設計する | 実測図、手配置との境界、候補ごとに validate-scene で確認する位置と期待値 |
| [`ui-builder`](../agents/ui-builder.md) | 遠征とタイトルの画面、入力、フォーカスを設計する | 画面、状態の参照先、操作と表示の確認項目 |
| [`playtest-orchestrator`](../agents/playtest-orchestrator.md) | 3D の実行シナリオと障害調査を取りまとめる | 対象と実行数、再現条件、観測した証拠と未確認範囲 |
| [`reviewer-optimizer`](../agents/reviewer-optimizer.md) | 再利用、割り当て、更新負荷と保守性をレビューする | 根拠と具体的な改善案、score |
| [`reviewer-skeptic`](../agents/reviewer-skeptic.md) | 境界条件、状態遷移、外部入力による障害をレビューする | 破綻条件と反証方法、score |

## 実行と記録

- init-agent が検証可能な要件を定義する。承認は依頼元が確認する。実装を取りまとめる coding-agent だけが担当分の実測結果を Feature DB と該当する進捗に記録する。設計変更は designs/call-paths.json と照合する。
- 分割した TDD は失敗を確認し、最小実装で合格させ、必要なときだけ構造を整理する。同じテスト条件を共有する。起動や依存解決の失敗は機能の失敗と区別する。
- [接地情報の試行結果](../../docs/reports/analysis/2026-12-21_tdd-ground-observation.md)を踏まえ、小規模な修正は1人で進める。個体の世代や観測範囲など、実装から独立して期待値を検討する価値がある場合は3分割を選ぶ。整理する理由がなければその判断と再実行結果を残す。
- Unity 操作は [公式 CLI 手順](unity-hooks.md)、テストは [run-tests](../skills/run-tests/SKILL.md) に従う。シェル権限のない担当は依頼元に実行を引き継ぐ。同一ファイルの編集と同一 Editor の操作は直列化する。

## 引き継ぐ情報

- init と coding は別の文脈で進める。探索中の仮説が要件として扱われないよう、承認済みの仕様・設計・タスクと要件 ID だけを引き継ぐ。未決事項は依頼元が解決する。
- Red 担当には仕様と公開契約を渡し、実装を見せない。Green 担当には失敗テスト、再現手順、ログと対象コードを渡し、仕様を見せない。親の履歴を丸ごと共有しない。期待値に疑義があれば依頼元が仕様と照合する。
- 要件が矛盾した場合、または同一機能の検証が 3 回連続で失敗した場合、担当は再現条件、試した対処、未決事項を返す。独自にコミットやプッシュを行わない。
- 旧パイプラインの状態を明示的に引き継いだときだけ coding-agent が designs/pipeline-state.json の failedAttempts[機能名] に連続失敗数を記録する。停止時は phase を blocked にし、lastAction に機能名・停止理由・再現手順・次に必要な判断を記す。矛盾だけでも直ちに停止する。解決後の成功で該当機能の回数をリセットする。
