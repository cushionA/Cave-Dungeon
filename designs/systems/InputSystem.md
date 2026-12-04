# System: InputSystem

## 責務
キーボードとゲームパッドの入力を、各プレイヤー実装の移動・戦闘・操作へ渡す。設定の共通入口は [アクション定義](../../Assets/InputSystem_Actions.inputactions)。Unity Input SystemのAPIは [解決済みパッケージ](../../Packages/packages-lock.json) のバージョンで確認する。

## 3D遠征の入力

[PlayerCharacterInput3D](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) は `PlayerInput.actions` の `Player` マップを取得し、アクションごとに `started`、`performed`、`canceled` のうち必要なイベントを購読する。コールバック内で値を読み、移動ベクトルと入力の予約を保持する。`FixedUpdate` で移動方向をカメラ基準の水平ベクトルに変換し、移動とジャンプを `CharacterMotor3D` に渡す。戦闘入力は `GameActionRuntime` などに渡す。

マップの無効化やフォーカス喪失時は保持・予約入力を消去する。コンポーネントの無効化時は購読も解除する。入力の保持・消費・取消条件を変えるときは、対象操作の `PlayerCharacterInput3D` の部分クラスとテストを確認する。

移動方向の計算は [EditModeテスト](../../Assets/Tests/EditMode/PlayerCharacterInput3DEditModeTests.cs)、実際のアクション定義からの移動・ジャンプとマップ切替は [PlayModeテスト](../../Assets/Tests/PlayMode/PlayerCharacterInput3DPlayTests.cs) を参照する。

## 遠征のキーコンフィグ

タイトルの「設定」、または遠征メニューの「設定」タブから「キーコンフィグ」を開く。キーボード・マウスとゲームパッドを選び、変更する操作にフォーカスするかポインターを重ねると、その操作の説明を読める。行を決定し、新しい入力を指定する。同じ種類の操作で割り当てが重なれば交換し、交換できない競合では元の割り当てを保つ。入力待ちは取り消せる。両デバイスを初期値に戻す操作も用意する。[設定画面](../../Assets/MyAsset/Runtime/UI/ExpeditionConfigPanel.cs)・[割り当て処理](../../Assets/MyAsset/Runtime/Input/ExpeditionKeyBindings.cs)

割り当ては端末のプレイヤー設定に保存する。遠征のセーブスロットを替えても設定を引き継ぎ、次回起動時と騎士の入力アセットが変わった際に反映する。設定画面の移動・決定・取消はUIマップを使う。[設定画面の試験](../../Assets/Tests/PlayMode/ExpeditionConfigPanel3DPlayTests.cs)・[入力の試験](../../Assets/Tests/PlayMode/ExpeditionKeyBindingsPlayTests.cs)

割り当ての保存先は `Expedition.PlayerBindings.v1`。入力定義を編集してGUIDが変わった場合は、アクション名・デバイスグループ・元の入力パス・複合入力の部位がすべて一致する候補が1件あれば復元する。初期化時はこの設定機能が上書きした入力を元に戻す。他の入力機能から後で指定された割り当ても保持する。保存値が破損している場合は、新しい割り当てを確定した時点で元の文字列を `Expedition.PlayerBindings.v1.corrupt` に退避する。

## 2D試作の入力

[PlayerInputHandler](../../Assets/MyAsset/Runtime/Input/PlayerInputHandler.cs) は、移動やジャンプを `PlayerInput` のメッセージで読み取り、攻撃とスプリントの保持・押下を `InputSystem.onAfterUpdate` のDynamicまたはFixed更新時にポーリングする。処理した [MovementInfo](../../Assets/MyAsset/Core/Movement/MovementInfo.cs) は、中央固定tickの `PrepareSimulationInput(currentTime)` で最新の接地状態に応じて公開し、同じtickのキャラクター制御に渡す。

Update・入力コールバック・固定tickは `InputSamplingClock` の単調時計を共有する。Attack・Dodge・Jumpの押下は受理後に消費し、拒否された先行入力は有効期限まで残す。Jumpの長押しは押下と別に保持する。無効化時は購読、保持・公開入力、入力の上書きを解除する。

同じ固定tickでの入力反映、先行入力の消費、無効化後の再入力は [PlayerInputSamplingTests](../../Assets/Tests/PlayMode/PlayerInputSamplingTests.cs) を参照する。

## 旧入力6項目の移植範囲

旧2D試作の `BuildMovementInfo` は、ゲームプレイ側が読んでいない6項目を書き込む。状態異常の `RestrictInput` は、このうち会話と連携の値を取り消す。3D遠征ではこれら6項目を `MovementInfo` で渡す経路を移植対象外とする。共通アクション定義の各操作は次のとおり扱う。

| アクション | 3D遠征での接続と追跡先 |
|---|---|
| `Interact` | `PlayerCharacterInput3D.ConsumeInteraction` が押下時に選んだ対象の `NpcInteraction3D.TryInteract` を呼ぶ。会話とセーブ地点の操作はこの入口で扱う。[操作テスト](../../Assets/Tests/PlayMode/PlayerInteractionInput3DPlayTests.cs) |
| `Cooperation` | `PlayerCharacterInput3D.ConsumeCooperation` がシスターの `TryCooperate` を呼ぶ。`coordinate-native-3d-companion` と `equip-and-cast-native-3d-cooperation` で追跡する。[操作テスト](../../Assets/Tests/PlayMode/PlayerCooperationInput3DPlayTests.cs) |
| `WeaponSwitch` | Tab／左トリガーで戦闘準備を開く。武器二枠・使用中の武器・物理盾を選べる。連携タブでは、所持している連携ワープを装備し、騎士の行き先をシスターのそばかロックオン中の敵の背後から選べる。[画面テスト](../../Assets/Tests/PlayMode/ExpeditionLoadoutPanel3DPlayTests.cs) |
| `GripSwitch` | G／右スティック押し込みで、装備した武器の片手・両手持ちを切り替える。両手持ちにすると選択中の盾の効果が止まる。[装備入力テスト](../../Assets/Tests/PlayMode/PlayerCombatLoadout3DPlayTests.cs) |
| `Menu` | Esc／Startで消耗品ベルトの編集画面を開く。閉じると遠征操作に戻る。NPCとの会話中にも開いてしまう問題は `isolate-player-input-through-native-npc-conversation` で追跡する。[画面テスト](../../Assets/Tests/PlayMode/ConsumableBeltPanel3DPlayTests.cs)・[機能DB](../call-paths.json) |
| `Map` | M／Selectで3D遠征の全体マップを開く。「閉じる」またはキャンセルで移動・戦闘の入力に戻る。ポーズ時の進行方針とマップピン・ミニマップは将来タスクで追跡する。[地図設計](MapSystem.md)・[将来タスク](../../docs/FUTURE_TASKS.md#ui--qol) |

遠征HUDの「次の周回へ」「開始」「戻る」は、同じクリックで騎士の攻撃を予約しない。フィールドを直接クリックすると通常どおり攻撃する。

## 入力タイミングの変更

入力の読取タイミングは各実装の契約に従う。2D試作の入力処理を修正するためのglobal `updateMode` の変更や、ランタイムからの手動 `InputSystem.Update()` は追加しない。操作感を変える場合は実機で入力・固定刻み・描画補間を含めて計測する。


### 遠征の会話・戦術卓・増援編成

工兵長やシスターとの会話中、または戦術卓を開いている間は騎士の入力をUIマップへ切り替える。会話の応答、戦術の保存・戻るだけを受け、終了時にはその画面が取得した探索入力を復帰する。増援編成はフィールドの操作と併用できるため、編成パネル内のクリックで騎士の攻撃を開始しない。パネル外のクリックは通常の攻撃を受け付ける。
