# System: InputSystem

## 責務
キーボードとゲームパッドの入力を、各プレイヤー実装の移動・戦闘・操作へ渡す。設定の共通入口は [アクション定義](../../Assets/InputSystem_Actions.inputactions)。Unity Input SystemのAPIは [解決済みパッケージ](../../Packages/packages-lock.json) のバージョンで確認する。

## 3D遠征の入力

[PlayerCharacterInput3D](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) は `PlayerInput.actions` の `Player` マップを取得し、アクションごとに `started`、`performed`、`canceled` のうち必要なイベントを購読する。コールバック内で値を読み、移動ベクトルと入力の予約を保持する。`FixedUpdate` で移動方向をカメラ基準の水平ベクトルに変換し、移動とジャンプを `CharacterMotor3D` に渡す。戦闘入力は `GameActionRuntime` などに渡す。

マップの無効化やフォーカス喪失時は保持・予約入力を消去する。コンポーネントの無効化時は購読も解除する。入力の保持・消費・取消条件を変えるときは、対象操作の `PlayerCharacterInput3D` の部分クラスとテストを確認する。

移動方向の計算は [EditModeテスト](../../Assets/Tests/EditMode/PlayerCharacterInput3DEditModeTests.cs)、実際のアクション定義からの移動・ジャンプとマップ切替は [PlayModeテスト](../../Assets/Tests/PlayMode/PlayerCharacterInput3DPlayTests.cs) を参照する。

### 遠征の剣の入力

| 操作 | キーボード・マウス | ゲームパッド |
|---|---|---|
| 弱攻撃・次段入力 | 左クリックまたは Enter | 西ボタン |
| 強攻撃・溜めて解放／触媒武器で選択魔法 | X | 右トリガー（RT） |
| 盾を構えたまま剣で攻撃 | 右ボタンを押しながら左クリック | 左ショルダーを押しながら西ボタン |
| 武器スキル（装備の固有技） | Q | 右ショルダー（RB） |
| 持ち方の切り替え | G | 右スティック押し込み長押し |
| ロックオン・解除 | 中クリック | 右スティック押し込み短押し |
| ロック対象変更 | ホイール上で右、下で左 | 右スティックを左右に倒す |
| 地図 / 戦闘準備 | M / Tab | View（Select）短押し / 長押し |
| 回避 / 地上の疾走 | 左 Shift を短押し / 移動しながら長押し | 左スティックを短く押す / 倒して押し続ける |
| ジャンプ / 助走ジャンプ | Space / 疾走中に Space | 南ボタン / 疾走中に南ボタン |
| 空中の近接弱 / 落下攻撃 | 空中で左クリックか Enter / X | 空中で西ボタン / 右トリガー |

武器スキルはガードを押さずに発動できる。強攻撃はガードの有無にかかわらず使用中の武器で決まる。[触媒](MagicSystem.md)を持つと選択魔法になり、空の魔法枠では何も出ない。固有技からの強派生が受け付けられる間は派生を優先する。弱攻撃は対応武器と有効な盾があればガード攻撃になる。固有技に溜め時間が設定されていれば、押し続けてから離すと溜めて放つ。ガード攻撃のロック中にガードを離すと対象選択を取り消す。装備・コアの条件と入力の受付時間は [装備](EquipmentSystem.md) と [武器](WeaponSystem.md) を参照。

### 溜め攻撃を回避で中断する

剣の強攻撃は、地上で溜めに入ってから解放するまで回避できる。強攻撃を押したままパッドの左スティックを短く押し込む。キーボードでは X を押したまま左 Shift を短押しする。どちらも0.25秒未満で回避ボタンを離す。移動入力があればその方向に、なければ正面へ回避する。溜め中は向き直しが終わっていても回避の方向を選べる。

[回避](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialDodge.cs) が成立したときだけ溜めを中断する。強攻撃の消費は返らず、回避分を1回消費する。不足時は溜めを継続する。回避後に強攻撃を離しても振り出さない。溜めに入る前の予備動作や、解放して判定が出た後はこの中断の対象外。[入力試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.DodgeCancel.cs)

### 地上の弱攻撃から回避する

剣と触媒剣の通常弱攻撃は各段の攻撃判定終了前0.12秒から回避の短押しを予約できる。判定中は攻撃を続け、後隙に入ると次段より前に回避を試す。後隙で直接短押ししてもよい。スタミナは回避成立時に消費する。怯みなどで攻撃が中断された場合、別の攻撃へ進んだ場合、操作を切り替えた場合は予約を引き継がない。

### ロックせずに振り向く

地上の近接攻撃で、攻撃ボタンを押した後でも左スティックを倒すと、カメラから見た入力方向へ予備動作中だけ向きを直せる。入力処理後の大きさが0.3未満なら現在の向きを保つ。予備動作中に有効な入力があれば、次の固定更新でその方向を直接向く。真後ろへの180度反転も可能。敵の位置には吸い付かない。ロックを入れた時点でその段の補正は終わり、ロック中に出した技は途中で解除しても補正しない。キーボード、空中攻撃、弩の射撃、詠唱には適用しない。

[入力と各段の基準](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) から、移動を処理する前に [予備動作の方向](../../Assets/MyAsset/Core/Actions/ActionExecutionSystem.cs) を更新する。弱連撃と固有技の手動派生は段ごとに向き直しの可否を判定する。歩行や回避キャンセルの可否は変えない。[パッド操作の検証](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.LockOn.cs)

### ロックオン

[対象の選択と解除](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.LockOn.cs) では騎士とカメラの両方から見える15m以内の敵を探す。画面中央に近い敵を優先し、距離も考慮する。水色の点がロック対象。左右への切り替えは現在の印から画面上で近い敵へ移り、候補がいなければ今の対象を保つ。スティックは一度中央へ戻すと次を選べる。

騎士は敵を向いて横移動・後退・回避できる。踏み込み中は技の方向を優先する。直射弾は発射時に射程と射線を満たすロック対象の高さも狙う。マルチロック対応の攻撃は条件を満たせばこの敵を最初にマークし、以降のスティック入力は金色の印の追加に使う。対象選択、号令の照準、左Altによるカーソル操作中はカメラの自動旋回も止まる。

対象の死亡、敵対解除、18m超の離脱、0.35秒以上の遮蔽、操作マップの切り替えやロードで解除する。別の敵へは自動で移らない。[試遊シーンの入力試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.LockOn.cs)・[複数の敵と遮蔽の試験](../../Assets/Tests/PlayMode/PlayerMultiLockInput3DPlayTests.cs)

## 遠征のキーコンフィグ

タイトルの「設定」、または遠征メニューの「設定」タブから「キーコンフィグ」を開く。キーボード・マウスとゲームパッドを選び、変更する操作にフォーカスするかポインターを重ねると、その操作の説明を読める。行を決定し、新しい入力を指定する。同じ種類の操作で割り当てが重なれば交換し、交換できない競合では元の割り当てを保つ。入力待ちは取り消せる。両デバイスを初期値に戻す操作も用意する。[設定画面](../../Assets/MyAsset/Runtime/UI/ExpeditionConfigPanel.cs)・[割り当て処理](../../Assets/MyAsset/Runtime/Input/ExpeditionKeyBindings.cs)

ゲームパッドの短押し・長押しは0.35秒を境に区別し、同じボタンの組で入れ替える。従来の割り当てが新しい既定キーを使っていた場合は、入れ替えで空いたキーへ新しい操作を移す。割り当ては端末のプレイヤー設定に保存する。遠征のセーブスロットを替えても設定を引き継ぎ、次回起動時と騎士の入力アセットが変わった際に反映する。設定画面の移動・決定・取消はUIマップを使う。[設定画面の試験](../../Assets/Tests/PlayMode/ExpeditionConfigPanel3DPlayTests.cs)・[入力の試験](../../Assets/Tests/PlayMode/ExpeditionKeyBindingsPlayTests.cs)

割り当ての保存先は `Expedition.PlayerBindings.v1`。入力定義を編集してGUIDが変わった場合は、アクション名・デバイスグループ・元の入力パス・複合入力の部位がすべて一致する候補が1件あれば復元する。初期化時はこの設定機能が上書きした入力を元に戻す。他の入力機能から後で指定された割り当ても保持する。保存値が破損している場合は、新しい割り当てを確定した時点で元の文字列を `Expedition.PlayerBindings.v1.corrupt` に退避する。

## 遠征の操作

| アクション | 3D遠征での接続と追跡先 |
|---|---|
| `Look` | 遠征モックでマウスの移動量と右スティックの傾きから騎士を中心にカメラを回す。左Altを押している間はマウスポインターを解放する。UI操作、マルチロック選択、現場指示の照準中はカメラを回さない。[入力](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs)・[追従と遮蔽](../../Assets/MyAsset/Runtime/Camera/CameraFollow3D.cs)・[検証](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.FieldRoute.cs) |
| `Interact` | `PlayerCharacterInput3D.ConsumeInteraction` が押下時に選んだ対象の `NpcInteraction3D.TryInteract` を呼ぶ。最寄りの会話相手と扉の操作範囲が重なった場合は、扉を優先する。会話・セーブ地点・レバーの操作はこの入口で扱う。操作対象が使用可能なレバーなら、遠征HUDに設定した案内（標準は「調べる」）を表示する。操作圏外、再使用待ち、メニュー操作中は消す。[操作テスト](../../Assets/Tests/PlayMode/PlayerInteractionInput3DPlayTests.cs) |
| `Cooperation` | `PlayerCharacterInput3D.ConsumeCooperation` がシスターの `TryCooperate` を呼ぶ。`coordinate-native-3d-companion` と `equip-and-cast-native-3d-cooperation` で追跡する。[操作テスト](../../Assets/Tests/PlayMode/PlayerCooperationInput3DPlayTests.cs) |
| `WeaponSwitch` | Tab／View長押しで戦闘準備を開く。武器二枠・使用中の武器・物理盾を選べる。連携タブでは、所持している連携ワープを装備し、騎士の行き先をシスターのそばかロックオン中の敵の背後から選べる。[画面テスト](../../Assets/Tests/PlayMode/ExpeditionLoadoutPanel3DPlayTests.cs) |
| `GripSwitch` | G／右スティック押し込み長押しで、装備した武器の片手・両手持ちを切り替える。両手持ちにすると選択中の盾の効果が止まる。[装備入力テスト](../../Assets/Tests/PlayMode/PlayerCombatLoadout3DPlayTests.cs) |
| `Menu` | Esc／Startでポーズ画面を開く。開いている間は `Time.timeScale` を 0 にし、「再開」「消耗品ベルト」「全体マップ」「設定」を選べる。全体マップは時間を止めたまま開き、ピンも置ける。ベルト編集・全体マップ・設定は閉じるとポーズ画面へ戻り、再開かキャンセルで時間と遠征操作が戻る。時間を止めるのはポーズ画面だけで、全体マップ（M/Select）・メニュー・戦闘準備・店・転移・会話の間は時間が流れる。会話中や、ほかの処理で時間が止まっているときは開かない。NPCとの会話中の入力の扱いは `isolate-player-input-through-native-npc-conversation` で追跡する。[画面テスト](../../Assets/Tests/PlayMode/ConsumableBeltPanel3DPlayTests.cs)・[ポーズの画面テスト](../../Assets/Tests/PlayMode/ConsumableBeltPanel3DPlayTests.Pause.cs)・[機能DB](../call-paths.json) |
| `Map` | M／View（Select）短押しで3D遠征の全体マップを開く。「閉じる」またはキャンセルで移動・戦闘の入力に戻る。ポーズ時の進行方針とマップピン・ミニマップは [#337](https://github.com/cushionA/Cave-Dungeon/issues/337) で追跡する。[地図設計](MapSystem.md) |

遠征HUDの「次の周回へ」「開始」「戻る」は、同じクリックで騎士の攻撃を予約しない。フィールドを直接クリックすると通常どおり攻撃する。

## 入力タイミングの変更

入力の読取タイミングはアクションのコールバックと固定更新の順に従う。操作感を変える場合は実機で入力・固定刻み・描画補間を含めて計測する。


### 遠征の会話・戦術卓・増援編成

戦術卓の「行動と条件」ではモードの基本行動と行動ルール数を一覧で確認できる。同名のモードも一覧、自動切り替え、ショートカットで共通の番号から識別できる。モードを選ぶと行動ルールが最初に開き、基本設定と狙う相手の条件が続く。「入れ替え・管理」からモードの交換、プリセット保存、削除ができる。モードが2つ以上あれば、切り替え前と切り替え先を指定して自動切り替えの条件を追加できる。

モード詳細の保存は編集中の戦術に反映する。戦術卓の「保存して反映」でシスターが使い始める。プリセットの編集中は「プリセットを保存」で内容だけを更新できる。「別名で保存」は編集内容を新しいプリセットにコピーする。ショートカットに割り当てた方向を入力しながら連携を押すとモード切り替えが優先される。連携ワープなどの装備技を使う場合は方向を離して連携を押す。

同じ部屋で遭遇が進行中なら、話しかけ操作とDialogue Systemの台詞選択の両方で会話開始を抑止する。通常の会話では両者が向き合い、工兵長は依頼の提示時に共有のモーション一覧から会釈を再生する。イベント中はTimelineの向きを維持する。

工兵長やシスターとの会話中、または戦術卓を開いている間は騎士の入力をUIマップへ切り替える。会話の応答、戦術の保存・戻るだけを受け、終了時にはその画面が取得した探索入力を復帰する。増援編成はフィールドの操作と併用できるため、編成パネル内のクリックで騎士の攻撃を開始しない。パネル外のクリックは通常の攻撃を受け付ける。

会話中に騎士が死亡したとき、セーブを読み込んだとき、会話中の部屋を離れたときは、会話の動作と入力の停止を解除する。隣接区画の追加読み込みだけでは中断しない。番人戦でシスターが射撃を警告している間も、騎士の移動、ガード、回避を受け付ける。

[遠征での入力と実戦の確認記録](ExpeditionCombatVerification.md) に、弱・強・固有技の押し分け、詠唱と溜めの回避中断、長押しとジャンプの差をまとめた。
