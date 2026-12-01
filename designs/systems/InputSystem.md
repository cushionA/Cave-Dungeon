# System: InputSystem

## 責務
キーボードとゲームパッドの入力を、各プレイヤー実装の移動・戦闘・操作へ渡す。設定の共通入口は [アクション定義](../../Assets/InputSystem_Actions.inputactions)。Unity Input SystemのAPIは [解決済みパッケージ](../../Packages/packages-lock.json) のバージョンで確認する。

## 3D遠征の入力

[PlayerCharacterInput3D](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) は `PlayerInput.actions` の `Player` マップを取得し、アクションごとに `started`、`performed`、`canceled` のうち必要なイベントを購読する。コールバック内で値を読み、移動ベクトルと入力の予約を保持する。`FixedUpdate` で移動方向をカメラ基準の水平ベクトルに変換し、移動とジャンプを `CharacterMotor3D` に渡す。戦闘入力は `GameActionRuntime` などに渡す。

マップの無効化やフォーカス喪失時は保持・予約入力を消去する。コンポーネントの無効化時は購読も解除する。入力の保持・消費・取消条件を変えるときは、対象操作の `PlayerCharacterInput3D` の部分クラスとテストを確認する。

移動方向の計算は [EditModeテスト](../../Assets/Tests/EditMode/PlayerCharacterInput3DEditModeTests.cs)、実際のアクション定義からの移動・ジャンプとマップ切替は [PlayModeテスト](../../Assets/Tests/PlayMode/PlayerCharacterInput3DPlayTests.cs) を参照する。

## 2D試作の入力

[PlayerInputHandler](../../Assets/MyAsset/Runtime/Input/PlayerInputHandler.cs) は、移動やジャンプを `PlayerInput` のメッセージで読み取り、攻撃とスプリントの保持・押下を `InputSystem.onAfterUpdate` のDynamicまたはFixed更新時にポーリングする。処理した [MovementInfo](../../Assets/MyAsset/Core/Movement/MovementInfo.cs) は、中央固定tickの `PrepareSimulationInput(currentTime)` で最新の接地状態に応じて公開し、同じtickのキャラクター制御に渡す。

Update・入力コールバック・固定tickは `InputSamplingClock` の単調時計を共有する。Attack・Dodge・Jumpの押下は受理後に消費し、拒否された先行入力は有効期限まで残す。Jumpの長押しは押下と別に保持する。無効化時は購読、保持・公開入力、入力の上書きを解除する。

同じ固定tickでの入力反映、先行入力の消費、無効化後の再入力は [PlayerInputSamplingTests](../../Assets/Tests/PlayMode/PlayerInputSamplingTests.cs) を参照する。

## 旧入力6項目の移植範囲

`SoA_DataFlowAudit/shared-input-consumer-gaps` は、旧2D試作で `BuildMovementInfo` が書き込み、ゲームプレイ側が読んでいない6項目の監査記録。状態異常の `RestrictInput` は、このうち会話と連携の値を取り消す。3D遠征ではこれら6項目を `MovementInfo` で渡す経路を移植対象外とする。共通アクション定義の各操作は次のとおり扱う。

| アクション | 3D遠征での接続と追跡先 |
|---|---|
| `Interact` | `PlayerCharacterInput3D.ConsumeInteraction` が押下時に選んだ対象の `NpcInteraction3D.TryInteract` を呼ぶ。会話とセーブ地点の操作はこの入口で扱う。[操作テスト](../../Assets/Tests/PlayMode/PlayerInteractionInput3DPlayTests.cs) |
| `Cooperation` | `PlayerCharacterInput3D.ConsumeCooperation` がシスターの `TryCooperate` を呼ぶ。`coordinate-native-3d-companion` と `equip-and-cast-native-3d-cooperation` で追跡する。[操作テスト](../../Assets/Tests/PlayMode/PlayerCooperationInput3DPlayTests.cs) |
| `WeaponSwitch` | `ExpeditionLoadoutPanel3D` が戦闘準備を開く。武器二枠・使用中の武器・物理盾を戦闘準備から選ぶ残りは `select-native-3d-active-weapon-and-shield` で追跡する。[画面テスト](../../Assets/Tests/PlayMode/ExpeditionLoadoutPanel3DPlayTests.cs) |
| `GripSwitch` | 3D側の購読は未接続。片手・両手の選択と装備重量を3D操作・戦闘に反映する経路は `apply-native-3d-equipped-weight-and-grip` で追跡する。操作方法はこの経路で決める。 |
| `Menu` / `Map` | 3D側の購読は未接続。ポーズ方針とマップピン・ミニマップは将来タスクのUI / QoLに残す。[将来タスク](../../docs/FUTURE_TASKS.md#ui--qol) |

## 入力タイミングの変更

入力の読取タイミングは各実装の契約に従う。2D試作の入力処理を修正するためのglobal `updateMode` の変更や、ランタイムからの手動 `InputSystem.Update()` は追加しない。操作感を変える場合は実機で入力・固定刻み・描画補間を含めて計測する。
