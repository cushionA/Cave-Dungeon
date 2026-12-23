# System: PlayerMovement

現行の移動は [3Dのキャラクターコントローラー](#3dのキャラクターコントローラー) と [3Dの壁蹴り](#3dの壁蹴り) を参照する。
Section: 1 — MVP

## 責務
プレイヤーキャラクターの移動制御。AbilityFlagに基づいて使用可能な移動手段を動的に変更する。

## 依存
- 入力: InputSystem（MovementInfo）、DataContainer（MoveStatus, EquipmentStatus）
- 出力: キャラクター位置・速度の更新

## 旧2Dの物理境界と固定更新（2026-10-26）

当時の共通基底は`BaseCharacter`、Abilityの契約は`IAbility`。以下のWalkAbility等の表は設計案を含み、実際の移動はPlayer/Enemy/Companionと共通Coreロジックで実行する。

物理の入口は`BaseCharacter.Physics.cs`へ集約する。速度・重力・位置・力積・移動リセット・衝突レイヤー・一時停止・接地/壁/床すり抜けは`ICharacterPhysics2D`へ委譲し、`RigidbodyCharacterPhysics2D`が既存Physics2Dを操作する。`CreateCharacterPhysics()`が差替え口。既存Rigidbody getterと`ApplyMovement(owner, Rigidbody2D)`は互換入口。Projectileと未接続legacy SimpleEnemyBrainは今回の境界の対象外。

`GameManager.FixedUpdate`から`SimulationTickRunner`を一度呼び、以下の順に全キャラを進める。派生キャラの独立したFixedUpdateは廃止する。

1. ActorRefで対象世代を固定し、前の物理ステップの位置・接地を取得。
2. 処理済み入力を全キャラへ公開。
3. 状態効果・共有行動・弾・資源を更新し、共通AI観測を確定。
4. 全キャラの`SimulateCharacterTick`で判断・移動計算。
5. 全キャラの`ApplySimulationPhysics`で共通行動の最終移動補正・衝突モードを反映。
6. Unityの通常のPhysics2Dが移動・衝突を解決し、次tickでその結果を取得。

各段階で世代とGameObject生存を再確認する。componentが無効でも物理観測は取得し、入力・判断・最終補正は有効なcomponentだけ実行する。死亡時の派生cleanupも維持する。

制御中の物理setterはread-after-write互換のため即時反映する。全書込みを最後まで遅延するコマンドバッファではなく、Unity物理前に判断と最終補正を完了する契約。明示速度入力があったtickだけ実速度から共通移動へのfallbackを更新し、受理済みHeld移動要求を旧速度0で上書きしない。

通常ジャンプ・壁蹴り・床すり抜けの受理時に押下だけを消費し、拒否時の先行入力と長押しは保持する。当時のステージとPhysics2Dを維持する設計で、3D/DOTS Physics移行時には座標・Collider・接地/壁クエリ・床すり抜け・接触イベントとステージを併せて対応する。

## 3Dのキャラクターコントローラー

`CharacterMotor3DTestScene` は3Dの移動と接地を試すシーン。WASD・左スティックでカメラ基準のXZ方向へ移動し、Space・パッドのA／×ボタンでジャンプする。坂から橋へ上がり、橋の下も通れる。[3D試作シーン](../../Assets/Scenes/CharacterMotor3DTestScene.unity)

`PlayerCharacterInput3D` は既存の `Player/Move` と `Player/Jump` を固定更新でモーターへ渡す。`CharacterMotor3D` はUnityの `CharacterController` で移動し、ワールド座標の足元・速度・向きと、実際に接地したコライダー・接触点・法線を公開する。

登録済みプレイヤーの通常ジャンプは `CharacterInfo.jumpHeight` と3Dモーターの重力で踏切速度を決める。着地前の入力保存時間は `jumpBufferTime`、歩いて足場を離れた直後の踏切猶予は `coyoteTime` が指定する。いずれも0で対応する猶予を無効化できる。共通行動実行器が押下を受理すると `jumpStaminaCost` を一度だけ消費し、着地で行動を終了する。開始通知中に中断された場合も、受理済みの押下は消費される。空中やスタミナ不足で拒否した押下は入力保存時間内だけ再試行し、個体や入力マップの切替で破棄する。未登録のモーター試作と遭遇リンクの軌道は、引き続き既存のモーター設定を使う。

接地中は Shift／パッドの左スティック押し込みを短く押して離すと回避する。移動入力があればカメラ基準の入力方向へ、入力がなければ騎士の正面へ進む。スタミナ消費・無敵時間・速度は共通の回避行動を使い、壁や地面との接触は3Dモーターが処理する。[3D回避入力](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.Dodge.cs) [3Dモーター](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs)

同じボタンを0.25秒以上押して地上を移動すると疾走する。遅延・加速を含むモーターの速度に `MoveParams.sprintSpeedMultiplier` を掛け、毎固定更新に `sprintStaminaPerSecond` の時間分を消費する。未設定なら倍率1.6、毎秒10。壁で進めなくても地上で移動入力が続けば消費する。移動入力なし、ガード、移動不能、回避、踏み込み、空中では消費せず、スタミナが尽きたらボタンを押し直す。入力の所有者・マップ切替をまたいで長押しも短押しも持ち越さない。[共通の消費計算](../../Assets/MyAsset/Core/Movement/GroundMovementLogic.cs)

地上で走った直後、進行方向へ跳ぶと助走の速度を引き継ぐ。方向転換すると前方成分に応じて加速が弱まり、静止か反転で消える。跳躍の高さと消費は通常ジャンプと同じで、踏切時に消費するスタミナはジャンプの分だけ。壁蹴りと遭遇リンクの速度は個別の設定を使う。[助走と空中の挙動](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.Player.cs)・[鉱山の外周で通常と助走を試す](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.PassageSafety.cs)

空中の近接弱攻撃は、装備した技の `airHangDuration` の間、`airHangGravityScale` で重力を調整する。`aerialMoveDirection` の X は攻撃開始時の前方、Y は鉛直方向の初速を示す。移動速度は技の設定を使い、速度未設定なら `aerialMoveSpeedDefault` を使う。方向がゼロならその場で滞空する。空中で始めた弱攻撃は一連の連撃が終わると、着地まで新たな初段を出せない。

空中の近接強攻撃は溜めずに前方へ落下する。`divingForwardSpeed` と `divingGravityMultiplier` に従い、接地と予備動作の両方が完了した時に通常の近接判定を一度行う。着地硬直 `divingLandingRecoveryDuration` は同じ行動グループに属し、着地前に中断された場合は命中判定も硬直も発生しない。どちらの空中攻撃も地上の踏み込みを再開しない。触媒武器の強攻撃は魔法を選び、落下攻撃に変換しない。[入力から攻撃までの試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Movement.cs)

3Dプレイヤーのスタミナは共通の固定更新で回復する。消費後は能力値の回復待ち時間を使い、枯渇時はキャラクター設定の枯渇ペナルティを使う。回避中は自然回復を止め、回復は現在の最大値まで行う。[3Dスタミナ回復](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.cs)

試作シーンでは左クリックまたはパッドのX／□で剣を振る。騎士と敵は `CharacterActor3D` として `GameManager` の共通個体台帳に登録される。剣は攻撃の有効フレームに前方の3D範囲を調べる。橋の敵術師は予備動作中に橋の高さで攻撃半径を円表示し、有効フレームに同じ床の範囲内に立つ敵対個体へダメージを与える。

触媒武器で追尾弾を選び、右トリガーを押している間は、右スティックの8方向で標的を最大3体まで選べる。右トリガーを離すと有効な標的へ追尾弾を一発ずつ放つ。キーボードではXの押下で最初の標的を選び、離すと発射する。部屋の術師も同じ3D飛翔体の処理を使う。騎士への明示ロックを保ったまま接近する弾は、操作カメラに応じた画面端に弧を表示する。

橋の敵術師の爆発弾は、予備動作で標的の接地面に着弾点を決め、そこに赤い円を表示する。橋の端を越えて円が見えても、下の階にいる個体には当たらない。騎士宛ての弾には飛来方向の警告も出る。弾が届くと、円内で同じ床に立つ攻撃対象にダメージが入る。詠唱の中断や飛行中の遮蔽で着弾が取り消されると、床予告が消える。

右クリックまたはパッドの左肩ボタンを押している間はガードを構える。部屋の西側の下段には、通常の近接攻撃をする敵とジャストガード不可の攻撃をする敵がいる。ジャストガード不可の攻撃では、予備動作の開始時に警告音が鳴る。

### 3D移動への状態異常の反映

騎士・シスター・敵・召喚が使う `CharacterMotor3D` は、登録中の個体の `CharacterStatusEffects` を固定更新で参照する。スタンまたは凍結中は通常の水平移動と新しい跳躍を受け付けず、解除後は入力に応じて移動と跳躍を再開する。遅延・加速の速度倍率は通常の水平移動とAIが使う経路計算の速度に反映する。空中では重力による移動を続け、強制ノックバックは指定された速度で進める。

## 旧2Dのコンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| BaseCharacter | Ability管理・フレーム更新 | Yes |
| WalkAbility | 地上移動 | Yes (IAbility) |
| JumpAbility | ジャンプ（可変高度） | Yes (IAbility) |
| DashAbility | 地上/空中ダッシュ | Yes (IAbility) |
| WallKickAbility | 壁蹴り（AbilityFlag.WallKick必要） | Yes (IAbility) |
| WallClingAbility | 壁張り付き（AbilityFlag.WallCling必要） | Yes (IAbility) |
| DropAttackAbility | 落下攻撃（空中から急降下） | Yes (IAbility) |
| GroundDetector | 接地判定（Raycast） | Yes |
| WallDetector | 壁接触判定（Raycast） | Yes |

## 旧2Dのインタフェース
各Abilityは `IAbility` を実装。BaseCharacterが毎フレームMovementInfoを配信。

```csharp
// AbilityFlagチェック
bool CanExecute()
{
    AbilityFlag flags = GameManager.Instance.Data
        .GetEquipmentStatus(owner.ObjectHash).activeFlags;
    return flags.HasFlag(AbilityFlag.WallKick);
}
```

## 旧2Dのデータフロー
```
MovementInfo → BaseCharacter → 各IAbility.Execute(info)
                                    ↓
                              Rigidbody2D.velocity更新
                                    ↓
                       GroundDetector/WallDetector → IsGrounded/IsTouchingWall更新
```

## 旧2Dの機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| 地上移動 | 左右移動、速度はMoveStatus依存 | PlayMode | High |
| ジャンプ | 可変高度ジャンプ（ボタン押し時間で変化） | PlayMode | High |
| 接地判定 | Raycastベースの地面検出 | PlayMode | High |
| ダッシュ | 地上ダッシュ（スタミナ消費） | PlayMode | High |
| 壁蹴り | AbilityFlag依存、壁接触+ジャンプ入力で発動 | PlayMode | Medium |
| 壁張り付き | AbilityFlag依存、壁接触中に滑り落ち減速 | PlayMode | Medium |
| 重量ペナルティ反映 | weightRatio → 移動速度/ダッシュ速度補正 | EditMode | Medium |
| 落下攻撃遷移 | 空中+下入力+攻撃 → DropAttackAbilityへ遷移 | PlayMode | Medium |

## 3Dの壁蹴り

騎士のジャンプ入力は、接地中または足場を離れた直後の猶予内では通常ジャンプに使う。通常ジャンプの離陸条件を満たさず空中にいる場合は、装備・素体・恒久取得を合成した `CharacterFlags.AbilityFlags` に `WallKick` があり、直近の固定ステップで接触した側面が有効なら壁を蹴る。法線の水平成分に沿って壁から離れる方向へ速度8、上へ速度10を適用する。水平速度の上書きは蹴ったステップだけで、次のステップから通常入力に戻る。最後に蹴ったコライダーを続けて蹴るには着地が必要。ジャンプ入力は通常ジャンプまたは壁蹴りが実行された時点で消費する。[3Dモーター](../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs)

## 旧2Dの設計メモ
- 壁蹴り/壁張り付きのAbility自体はSection1で実装するが、それを有効化する装備はSection2
- GroundDetectorは複数Raycast（足元3点）で安定した接地判定
- 重量ペナルティはEquipmentManager.OnWeightChanged → MoveStatus再計算で反映
- Abilityの排他グループ: Movement（Walk/Dash）、Aerial（Jump/WallKick）、Combat（Attack/Guard）

遠征の鉱山、坑道、闘技場の外周では、低壁の床側から通常ジャンプしても陸地の外へ出ない高さまで衝突範囲を設ける。着地後は同じ位置から歩いて探索を続ける。坑道につながる鉱山北口は、隣接する床が読み込み済みのときに通行できる。
