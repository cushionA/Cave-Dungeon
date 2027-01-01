# System: PlayerMovement

[3Dの入力](InputSystem.md)を固定更新で受け取り、地上の移動、回避、助走とジャンプを処理する。
接地は足元を支える面の法線で判定する。空中で壁に触れても再跳躍できず、後退とジャンプを同時に入力しても床の衝突を解除しない。

## 遠征の移動と回避

通常遠征と暁鐘遠征の初期設定では、WASD／左スティックでカメラを基準に移動する。[入力設定](../../Assets/InputSystem_Actions.inputactions) の `Player` マップを使う。

| 操作 | キーボード | ゲームパッド |
| --- | --- | --- |
| 移動方向へ回避 | 移動中に Space を短押し | 移動中に下ボタン（A／×）を短押し |
| 騎士の向きを保って後退 | 移動入力なしで Space を短押し | 移動入力なしで下ボタンを短押し |
| 疾走 | 移動しながら Space を長押し | 移動しながら下ボタンを長押し |
| 小ジャンプ | 疾走中に C | 疾走中に L3（左スティック押し込み） |

接地中に疾走ボタンを短く押して離すと、離した時点の移動入力で回避か後退かを決める。スタミナ消費・無敵時間・速度は共通の回避行動を使い、壁や地面との接触は3Dモーターが処理する。[3D回避入力](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.Dodge.cs) [3Dモーター](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs)

同じボタンを0.25秒以上押して地上を移動すると疾走する。遅延・加速を含むモーターの速度に `MoveParams.sprintSpeedMultiplier` を掛け、毎固定更新に `sprintStaminaPerSecond` の時間分を消費する。未設定なら倍率1.6、毎秒10。壁で進めなくても地上で移動入力が続けば消費する。移動入力なし、ガード、移動不能、回避、踏み込み、空中では消費せず、スタミナが尽きたらボタンを押し直す。入力の所有者・マップ切替をまたいで長押しも短押しも持ち越さない。[共通の消費計算](../../Assets/MyAsset/Core/Movement/GroundMovementLogic.cs)

## 助走とジャンプの受付

[入力処理](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) は、疾走を続けて地上で実際に走った後の押下を次の固定更新に渡す。押下時と固定更新時の両方で、[助走判定](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.Player.cs) は接地と直前の走行速度を要求する。[モーター](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs) 自体には足場を離れた直後の踏切猶予 `coyoteTime` があるが、遠征の通常入力では接地が先に必要になる。

| 押した時の状態 | 結果と再入力 | PlayMode の確認箇所 |
| --- | --- | --- |
| 助走が始まる前 | 地上で疾走してから押し直す | [PlayerDodgeInput3DPlayTests](../../Assets/Tests/PlayMode/PlayerDodgeInput3DPlayTests.cs) の `SprintJump_RequiresARunningStepAndPreservesForwardSpeedWithoutAirDrain` |
| 足場を歩いて離れた直後 | 空中では踏み切れない。着地して再び助走してから押す | [PlayerJumpInput3DPlayTests](../../Assets/Tests/PlayMode/PlayerJumpInput3DPlayTests.cs) の `Jump_AfterWalkingOffLedgeCannotTakeOff` |
| 落下中 | 着地しても自動で跳ばない。助走してから押し直す | 同クラスの `Jump_PressedWhileFallingDoesNotReplayAtLanding` |
| スタミナ不足 | 回復しても自動で跳ばない。必要量を満たし、助走中に押し直す | 同クラスの `GroundJump_WithReplenishedExactCostUsesAuthoredHeightAndSpendsOnce` |

現行の入力処理は `jumpBufferTime` を参照しない。拒否された押下は着地や回復まで保存しない。登録済みプレイヤーは `CharacterInfo.jumpHeight` と重力から踏切速度を決める。受理時に `jumpStaminaCost` を一度だけ消費し、着地で行動を終了する。開始通知中に中断されても同じ押下は再利用しない。

[3D試作シーン](../../Assets/Scenes/CharacterMotor3DTestScene.unity) は坂・橋とその下を使って移動と接地を調べる。シーンの `PlayerInput` も同じ入力設定を参照する。試験で未登録のモーターを直接動かすときの踏切や遭遇リンクの軌道は、遠征でのボタン操作とは別にモーターの設定を使う。

地上で走った直後、進行方向へ跳ぶと助走の速度を引き継ぐ。方向転換すると前方成分に応じて加速が弱まり、静止か反転で消える。跳躍の高さと消費は通常ジャンプと同じで、踏切時に消費するスタミナはジャンプの分だけ。遭遇リンクの速度は個別の設定を使う。[助走と空中の挙動](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.Player.cs)・[鉱山の外周で通常と助走を試す](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.PassageSafety.cs)

空中の近接弱攻撃は、装備した技の `airHangDuration` の間、`airHangGravityScale` で重力を調整する。`aerialMoveDirection` の X は攻撃開始時の前方、Y は鉛直方向の初速を示す。移動速度は技の設定を使い、速度未設定なら `aerialMoveSpeedDefault` を使う。方向がゼロならその場で滞空する。空中で始めた弱攻撃は一連の連撃が終わると、着地まで新たな初段を出せない。

空中の近接強攻撃は溜めずに前方へ落下する。`divingForwardSpeed` と `divingGravityMultiplier` に従い、接地と予備動作の両方が完了した時に通常の近接判定を一度行う。着地硬直 `divingLandingRecoveryDuration` は同じ行動グループに属し、着地前に中断された場合は命中判定も硬直も発生しない。どちらの空中攻撃も地上の踏み込みを再開しない。飛翔体と地面指定の強攻撃には落下攻撃の変換を適用しない。[入力から攻撃までの試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Movement.cs)

3Dプレイヤーのスタミナは共通の固定更新で回復する。消費後は能力値の回復待ち時間を使い、枯渇時はキャラクター設定の枯渇ペナルティを使う。回避中は自然回復を止め、回復は現在の最大値まで行う。[3Dスタミナ回復](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.cs)

[盾を構えたままのスタミナ回復](ParryGuardSystem.md#盾を構えたままのスタミナ回復) は、重量補正後の速度の80％が初期値。盾を下ろすと通常の速度に戻る。両手持ちで盾をしまっている間はガードしても減速しない。

試作シーンの初期操作では左クリックまたはパッドのRB／R1で剣を振る。[ボタン割り当て](InputSystem.md)を参照。騎士と敵は `CharacterActor3D` として `GameManager` の共通個体台帳に登録される。剣は攻撃の有効フレームに前方の3D範囲を調べる。橋の敵術師は予備動作中に橋の高さで攻撃半径を円表示し、有効フレームに同じ床の範囲内に立つ敵対個体へダメージを与える。

検証シーンで追尾弾を強攻撃に設定し、右トリガーを押している間は、右スティックの8方向で標的を最大3体まで選べる。右トリガーを離すと有効な標的へ追尾弾を一発ずつ放つ。キーボードではXの押下で最初の標的を選び、離すと発射する。部屋の術師も同じ3D飛翔体の処理を使う。騎士への明示ロックを保ったまま接近する弾は、操作カメラに応じた画面端に弧を表示する。

橋の敵術師の爆発弾は、予備動作で標的の接地面に着弾点を決め、そこに赤い円を表示する。橋の端を越えて円が見えても、下の階にいる個体には当たらない。騎士宛ての弾には飛来方向の警告も出る。弾が届くと、円内で同じ床に立つ攻撃対象にダメージが入る。詠唱の中断や飛行中の遮蔽で着弾が取り消されると、床予告が消える。

右クリックまたはパッドの左肩ボタンを押している間はガードを構える。部屋の西側の下段には、通常の近接攻撃をする敵とジャストガード不可の攻撃をする敵がいる。ジャストガード不可の攻撃では、予備動作の開始時に警告音が鳴る。

### 3D移動への状態異常の反映

騎士・シスター・敵・召喚が使う `CharacterMotor3D` は、登録中の個体の `CharacterStatusEffects` を固定更新で参照する。スタンまたは凍結中は通常の水平移動と新しい跳躍を受け付けず、解除後は入力に応じて移動と跳躍を再開する。遅延・加速の速度倍率は通常の水平移動とAIが使う経路計算の速度に反映する。空中では重力による移動を続け、強制ノックバックは指定された速度で進める。
