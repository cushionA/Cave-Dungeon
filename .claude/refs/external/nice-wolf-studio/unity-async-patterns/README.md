# 区画の読込とキャンセルを調べる

[出典とライセンス](../README.md) の 6.3 向け資料を遠征用に要約。`unity docs --package com.unity.addressables --content` と [先読み処理](../../../../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.StageAssets.cs) を先に読む。

- 読込要求とハンドルの所有者を特定する。退場、再入場、失敗、より新しい要求が先に完了する順で、旧結果の破棄と参照解放が一度ずつ行われるか確認する。待機側を取り消しても読込自体が止まるとは限らない。
- 待機後のオブジェクト寿命・世代とメインスレッドへの復帰を確認する。Unity Awaitable のインスタンスを使い回さない。既存の呼び出し契約を確認してから [キャンセルの例](references/async-cancellation-patterns.md) を参照する。
- 実シーンでは `AuthoredAddressables_` の PlayMode テストで読込中に別の所有者が参加した場合と退場中の再要求を確認する。
