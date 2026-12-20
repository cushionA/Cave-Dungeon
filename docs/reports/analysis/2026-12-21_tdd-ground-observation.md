# 接地情報の観測を3人に分けて実装した結果

2026-12-21、Windows、Unity 6000.7.0f1 の EditMode。#332 のうち、同じ判断で対象の足元・支持床・接地状態を取得する機能に限定した。参照元は #417 の `d1cd31be`。コーディネーターが公開する型と仮の戻り値を用意し、各担当は別の作業者として順に引き継いだ。Unity は同じ作業ツリーでコーディネーターだけが実行した。

## 3段階の結果

| 担当 | 渡したものと作業 | 接地の3件 | 同時に実行したテストを含む結果 |
| --- | --- | --- | --- |
| tdd-test-writer | 公開する値と利用条件をもとに、実装を参照せずにテストを追加 | 3件とも取得成功の期待値 true に対し false | 58件成功、3件失敗 |
| tdd-implementer | 変更禁止のテストと失敗箇所を引き継ぎ、観測ごとの保存と参照条件を実装 | 3件成功 | 91件成功 |
| tdd-refactorer | 合格した差分を読み、整理が必要か点検 | 3件成功 | 120件成功 |

対象は `AIObservationContextTests` の以下の3件。追加のテスト数が異なるため、各段階はこの3件の結果で比較した。最後の120件には計測用のテストも含む。

- `AIObservation_ActorGround_KeepsFeetSceneAndSurfaceOnlyForTheSampledTick`
- `AIObservation_ActorGround_DistinguishesAirborneFromUnsampled`
- `AIObservation_ActorGround_OnlyExposesVisibleActorsOfTheCurrentGeneration`

登録時に視認を確定すると遅延評価が失われる。読み取り時の確認と保存時の確認は分けて残した。観測の更新、世代の置換、破棄も別々の寿命を扱うため、整理担当はコードを変更しなかった。期待値の修正、担当間の差し戻しはいずれも0件。

## 続ける条件

同じ #332 で1人が担当したゲーム側の接続では、同じ物理ステップで移動を2回行ったため2回目が無視された。ステップごとに呼べる `Simulate` を使って再実行した。`TacticsCapture_ActorGroundFollowsSightAndRefreshesAfterLeavingFloor` を含む PlayMode の45件が成功した。この問題は共通観測だけのテストでは発見できない。担当を分けても実際の操作経路の確認が必要になる。

3分割では、未観測と非接地を区別する期待値を実装担当が変えずに済んだ。一方、仮実装の準備と2度の引き継ぎが必要で、今回は整理による差分がなかった。異なる作業を比較しているため所要時間の優劣は判断できない。小さな修正は1人で進め、世代の扱いや観測範囲など、期待値を独立して検討する価値がある場合に3分割を選ぶ。
