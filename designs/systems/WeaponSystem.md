# System: WeaponSystem
Section: 1 — MVP

## 責務
武器の攻撃実行、コンボ管理、チャージ攻撃、スキル発動。AttackMotionDataに基づく攻撃フローの制御。

## 依存
- 入力: InputSystem（AttackInputType）、EquipmentSystem（WeaponData/ShieldData）、DataContainer
- 出力: DamageDealer（ヒットボックス生成）、アニメーション駆動

## 現在の実行定義契約（2026-10-28）

`ActionDefinition` / `AttackInfo` / `MotionDefinition` は編集用の入力で、`ActionCatalog.Register` が到達する遷移グラフ全体を検証・捕捉してから共通実行器へ登録する。失敗時は既存の登録を維持し、循環参照は登録IDへ解決する。同じSOの再登録と後から作る空中・落下variantは、初回の捕捉値を使う。

3D個体が使う技・消耗品のアクションと単体モーションは、使用者の登録世代ごとに保持する。技は初回に捕捉した遷移先まで共有し、最後の使用者が退場した時にカタログと実行器の両方から登録を外す。別区画の使用者が残れば同じ定義を使い続け、全員の退場後に再入場するとその時点の設定から登録する。明示的に登録した定義はセッション全体で保持する。発射済みの弾は命中演出を自分で保持し、射手の退場後も着弾まで再生できる。[定義の登録と解放](../../Assets/MyAsset/Runtime/Combat/ActionCatalog.cs)

- `ActionDefinitionSnapshot` は費用・時間・移動・効果・遷移をprivateな不変payloadへ捕捉し、実行状態・照会・通知はその参照と同じ読取専用ビューを共有する。入力配列・返却値から内部定義を書き換えられず、派生登録用の `ToData()` だけが独立した編集可能コピーを返す。このmanaged参照は実行定義側の所有物で、Native格納用のキャラ構造体へ入れない。
- `UpdateDefinition`は値と配列要素を比較し、内容が同じなら既存の捕捉済みpayloadを再利用する。同じ配列参照でも要素変更を検出し、内容が変われば独立した定義を再捕捉する。queued要求・versionや実行中snapshotの意味は維持する。
- `ActionDefinitionValidator` が有限・非負の数値、enum/flags、遷移のID・trigger・時間、時間合算を検証する。カタログは表示・攻撃・弾・空中物理と派生値のoverflowも登録前に検証する。0秒の技、Held/Manual、有限負値のキャンセル無効指定は維持する。
- カタログの技packet配列は非公開とし、`CreateAttack()` / `CreateMagic()` が実行ごとのコピーを返す。攻撃開始時は近接用か弾用の必要な片方だけを生成する。費用・占有・寿命は `ActionExecutionSystem`、攻撃値や装備効果の捕捉は既存の実行開始・発射契約へ接続する。
- `MotionPresentationData` はモーション・レイヤー・ブレンド・ループ・マスクを捕捉し、表示時に元SOの値を読み直さない。クリップ・マスク・音はUnityObject参照として保持し、内容の複製やAddressablesの解放管理は行わない。
- `AttackExecutionSettings` は入力受付窓と空中・落下物理を捕捉する。Playerは受理後に登録済みSOの識別子から取得するため、0秒で実行が完了していても設定を失わない。SOを実行中に編集しても登録済み動作へ反映せず、再読込み・ホットリロードは別途明示的な契約が必要。

[行動実行器](../../Assets/MyAsset/Core/Actions/ActionExecutionSystem.cs) の `Signal` は `HitConfirmed` と `Custom` のみを受け付ける。開始・段階変更・解放・終了は実行器が生成し、攻撃入力は専用の受付で検証する。外部から段階変更を再送して同じ判定を発動させることはできない。[命中と防御の処理順](DamageSystem.md#3dのデータフロー)

射撃の命中派生は、発射した技が自然終了する固定更新の飛翔体判定まで受け付ける。解決されたダメージ（バリア吸収を含む `totalDamage`）が正で、ガードに成功しなかった場合に元の行動IDへ命中を伝える。完了時の派生は一度だけ予約し、開始できたときに費用を払う。中断・死亡・終了後の弾で新しい技は始まらない。弾はその後も寿命まで飛ぶため、派生できる距離は弾の射程より短くなり得る。制作時は [攻撃設定](../../Assets/MyAsset/Editor/AttackInfoEditor.cs) で弾速、発射待ち時間と硬直を確認する。[終了前後の試験](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.ProjectileTiming.cs)

2026-10-28のコピー整理は、外部.NET/C#9の純回帰650件と、累積変更C#103ファイル×3構成の構文確認で検証した。Unity型/API・Native SoA・物理/ライフサイクルの実行とProfiler計測は未実施。詳細は[構造体コピーの整理記録](../struct-copy-flow.json)、実行証拠は`/workspace/.cave-dungeon/action-flow-harness/copy-flow-final-*`と`CopyFlow-README.txt`を参照する。

以下の構成表・例にはMVP時の設計案を含む。現在の受付・費用・寿命は上記の共通実行契約を参照する。

## 3Dプレイヤーの装備と武器魔法

[遠征メニュー](UISystem_Basic.md#遠征メニュー)の「装備」で武器1・武器2・盾・コアの各枠を選び、所持している候補から交換する。「アイテム」では所持品を閲覧できる。Esc／Startで開くと時間が止まり、Tab／Viewの長押しで開くと戦闘が進む。魔法は[光波剣と炎の魔導書](MagicSystem.md)の技として使う。初期所持を受け取った既存セーブは店で魔導書を購入できる。

近接技の `AttackInfo.companionProjectile` に別の直射技を指定すると、攻撃判定の開始時にその弾も生成する。近接は箱、飛翔体は弾の半径・寿命・貫通・爆発範囲を使い、基礎威力・倍率・属性補正・命中済みの対象を別々に持つ。追加弾のコストは親の `projectileExtraMp`、発射条件は `projectileChargeThreshold`（0なら常時、正の値なら最大溜めのみ）。スタミナは一振りで一度だけ消費する。

### 遠征モックで短剣を試す（#704）

`ExpeditionMock3DScene` の新規開始時に短剣（4206）を所持する。「装備」の武器枠で選び、盾の技が優先される場合は盾を外すか両手持ちにする。初段は前進なし。既存の剣の仮モデルを短くして既存クリップを再利用した。本編の入手先、既存セーブへの配布、美術と数値の採用は未決。

| 操作 | モックでの挙動 | 仮の消費 MP |
| --- | --- | --- |
| L2／左 Ctrl | 当身は予備 0.08 秒、受付 0.20 秒、後隙 0.34 秒。敵の直接近接を受け、背後に安全な床がある場合だけ無効化して移動。飛翔体、範囲攻撃、着地不可時は通常の被弾処理 | 4 |
| 成立後の自動攻撃 | 背後で攻撃者に向き、背後斬りの予備 0.07 秒に無敵を設定。別の敵には振り替えない。発生から後隙終了までに選んだ派生を終了時に開始 | 0 |
| 弱攻撃（R1） | その場で同じ攻撃者に 0.10 秒間隔で最大 3 回 | 2 |
| 強攻撃（R2／X）を保持 | カメラ基準の移動方向へ毎秒 10 m、最長 0.42 秒。方向入力なしは正面。無敵なし。実際の移動区間で敵ごとに一度だけ判定し、解放で終了 | 3 |

当身の接続先は `AttackInfo.counterStrike`。受付中に接触したら、その個体の世代を含む識別子を添えて次の固定更新へ渡す。すれ違い斬りは `heldSweep` で通常の正面判定を止める。予約中に強攻撃を離した場合、または追加 MP が足りない場合は追撃分を消費しない。出始めだけ無敵にする案との比較、集団戦での有利不利は試遊で判断する。

#### #704 の当身と追撃の検証

Linux Editor 6000.7.0f1 で [短剣の PlayMode 試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Dagger.cs) を実行。入力と移動は実際の固定更新を使い、当身と派生の時計はテストから進めた。以下は同じ遠征モックの決めた配置での結果で、プレイヤーの成功率や実戦の平均値ではない。

| 条件 | 結果 |
|---|---|
| R1 で背後の敵に密着 | 背後斬り後の初撃は10、連撃は合計30ダメージ。移動は0.12 m未満。連撃中の反撃は受ける |
| R2 で敵の列を横切る | 8固定更新で1.60 m進み、進路上の2体に20と16ダメージ。解放位置より先と進路外には命中しない |
| R2 の短押しと長押し | 3固定更新で0.60 m、押し続けると残り有効時間の上限で4.15 m。移動方向を入力したまま解放しても終了 |
| 高所と狭路 | 先端まで1.10 mの床では1.00 mで中断し接地。通路内では1.80 m進み、横壁の向こうの敵は無傷 |
| R2 出始めの比較 | 技開始から0.045秒で同じ敵の攻撃を受ける。0.07秒の無敵を仮設定すると被弾せず、無敵を外すと被弾。背後への移動だけを保護し、攻め続けるリスクを残すため後者を維持 |

両追撃とも残り MP が1なら発動せず、追撃分を引かない。別の敵をロック中に2体の攻撃を続けて受けても、最初の攻撃者だけに背後斬りを返す。R2 はロックを保って後退できる。強攻撃はパッドの R2、キーボードの X、左 Shift とマウス左ボタンの組み合わせで、攻撃ボタンを離した時点で止まる。

## 3Dの作者指定チャージ

`chargeTimeMin` が0の技は従来どおり押下で実行する。正の最小時間を設定した技では、予備動作の後に溜めへ進み、同じ個体がボタンを離すか最大時間に達すると有効時間へ進む。途中で離すと短押しと同じ段の強攻撃になり、通常の振り抜きとその技のモーション値を使う。`chargeTimeMax` に達した時だけ溜め攻撃を自動発動し、その段のモーション値に `chargeDamageMultiplier` を掛ける。押し続けても次の一撃は出ない。溜め中は設定した `chargeLoopClip` を繰り返し、3Dでループが未設定なら予備動作クリップの最終ポーズを保持する。溜め攻撃では `chargedActiveClip` を使い、未設定の技では `activeClip` を使う。マルチロック対応の押下・解放は標的選択を優先する。入力の無効化や個体の交代で解除された保持は攻撃を発動しない。 [攻撃定義](../../Assets/MyAsset/Core/ScriptableObjects/ActionDefinition.cs)・[3D入力](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs)

技の登録時に `chargeSound` と `chargeCompleteSound` を捕捉する。長押しで溜めに入ると開始音を、同じ実行が `chargeTimeMax` に達すると完了音を、騎士の位置で各1回鳴らす。最大到達時は完了音に続いて攻撃が出る。溜めに入る前の解放では開始音を鳴らさず、途中での解放・中断・個体交代では未到達の完了音を鳴らさない。

## 3Dのモーション再生

キャラクターの `Animation Controller` に表示用の `CharacterAnimationController` を設定する。そのAnimatorで基本姿勢と技のクリップを混ぜる。試作の騎士は `Speed`、`Grounded`、`Guarding`、`Dodging` をAnimatorに渡して待機・歩行・空中・ガード・回避を表示する。座標と接地は3Dモーターが確定する。[3Dキャラクター](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.cs) [再生処理](../../Assets/MyAsset/Runtime/Animation/CharacterAnimationController.cs)

シスターの剣・弾と工兵の弾は、各個体の `Attack Motions` に技と身体用のモーションを指定する。シスターの表示物と、工兵の出撃時に取り付けるモデルの `Body` を、同じ技の予備・有効・復帰に合わせて動かす。個体に割り当てのない技は技定義の表示を使う。[本体の表示設定](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.ActionMotions.cs)

騎士の怯み、ガード崩れ、押し戻し、起き上がりには本体の反応クリップを指定する。押し戻しから起き上がりへの切り替えはモーターの着地に従う。致死時は死亡クリップの最終姿勢を敗北画面の間保持し、再挑戦した新しい個体は待機姿勢で始まる。[身体の再生処理](../../Assets/MyAsset/Runtime/Animation/CharacterAnimationController.cs)

武器は技と表示用の子オブジェクトを指定する。魔法とアイテムはそれぞれの行動定義からモーションを取る。3Dの非ループクリップは共通実行器のフェーズ進捗に合わせて再生する。予備動作・有効時間・硬直、命中・発射・アイテム消費は共通実行器と各効果処理で進む。実行中の技は選択済みのクリップと武器表示を保ち、完了や中断で姿勢レイヤーを片付ける。[装備と武器表示](../../Assets/MyAsset/Runtime/Character/PlayerCombatLoadout3D.cs) [共有実行](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs)

3Dの通常技では、`AttackInfo.effectSoundInfo` の発動用Prefab（`castEffect`）と効果音（`attackSound`）を登録時に捕捉し、技が `Active` に入ったときに発生元の位置で一度再生する。近接・床範囲・飛翔体の命中が成立したときは、捕捉した `hitEffect` と `hitSound` を被弾個体の位置で再生する。[受け手の演出](ParryGuardSystem.md#騎士が攻撃を受けたときの音と光)が設定されているときは、ガード結果に合わせて命中演出を切り替え、鳴らす音は一つにする。空振り・無敵などで無効となった接触では命中演出を出さない。発射後に射手が消えても弾は捕捉済みの命中演出を使用する。未設定の演出は省略し、音源とPrefabは該当する3Dシーンで生成・回収する。単発Prefabの表示時間は1.25秒。アイテムの効果と既存の攻撃予告はそれぞれの経路で再生する。[3Dの演出再生](../../Assets/MyAsset/Runtime/Combat/AttackPresentation3D.cs)

発動・命中・溜めの音源は再生する区画ごとに共有する。同時に鳴る音には別の3D音源を貸し出し、再生が終わるとゲーム時間の停止中でもクリップ参照を外して次の音に再利用する。併設した演出Prefabは単独で表示を続け、音源の再利用で表示位置を変えない。区画を解放すると再生中・待機中の音源をともに破棄する。

## コンポーネント構成

| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| WeaponHolder | 武器スロット管理・攻撃入力ルーティング | Yes (IAbility) |
| ComboTracker | コンボ進行管理（チェーン追跡） | No |
| ChargeHandler | チャージ攻撃の溜め時間管理 | No |
| DamageDealer | ヒットボックス生成・当たり判定・DamageData生成 | Yes |
| AttackMover | 攻撃時移動制御（突進/停止/すり抜け/運搬） | Yes |
| ProjectileEmitter | 飛翔体発射（エフェクト弾） | Yes |

## インタフェース
```csharp
public class WeaponHolder : MonoBehaviour, IAbility
{
    AbilityType Type => AbilityType.Attack;

    // 攻撃要求
    void RequestAttack(AttackInputType inputType);

    // 状態
    bool IsAttacking { get; }
    int CurrentComboStep { get; }
    AttackMotionData CurrentMotion { get; }
}
```

## コンボシステム詳細

以下の自動遷移・通常コンボ・攻撃フローは初期案。3Dで使う [攻撃データ](../../Assets/MyAsset/Core/Combat/AttackMotionData.cs) と [連撃の受付](#3d遠征の剣の連撃と固有技) を参照する。

### 提案｜isAutoChain の動作
```
[モーション0: motionValue=0.3, isAutoChain=true]   ← 入力なしで自動遷移
    ↓ (自動)
[モーション1: motionValue=0.2, isAutoChain=true]   ← 自動遷移続行
    ↓ (自動)
[モーション2: motionValue=1.5, isChainEndPoint=true] ← チェーン終端（大技）
```

### 提案｜通常コンボ（isAutoChain=false）
```
[弱1: inputWindow=0.4s] → (弱入力) → [弱2: inputWindow=0.4s] → (弱入力) → [弱3]
                         → (強入力) → [派生強1]
```

### 提案｜攻撃フロー
```
1. RequestAttack(inputType)
2. ComboTracker.GetNextMotion(inputType) → AttackMotionData or null
3. スタミナチェック → Consume(staminaCost)
4. アニメーション再生
5. AttackMover.StartMove(distance, duration, contactType)
6. DamageDealer.Activate(motionData) → ヒットボックス有効化
7. 接触時に、攻撃ごとの命中記録で対象数・対象別回数・間隔を照合
8. 命中を受け付けたら DamageData生成 → IDamageable.ReceiveDamage()
9. isAutoChain → 自動で次モーションへ / else → inputWindow内の入力待ち
10. コンボ終了 → リカバリーモーション → 行動可能に
```

### 持続する判定の多段ヒット

`AttackInfo` の「持続ヒット」で、一体あたりの上限回数と再命中までの秒数を指定する。上限が 0 または 1 の攻撃は従来どおり一体につき一回。たとえば上限 3、間隔 0.15 秒なら、最初の命中からさらに 0.15 秒以上空けて二回目、三回目を受け付ける。判定は固定更新の刻みで行うため、設定した秒数を経過した次の判定が再命中の候補になる。

命中履歴は攻撃の有効時間ごとに作り、対象を登録世代付きの `ActorRef` で区別する。対象が判定から出ても、同じ攻撃が続く間は回数と間隔を引き継ぐ。2D の近接は接触中、3D の近接と直接の床範囲攻撃は `Active` 中に再判定する。再命中時もその場の接触や床の条件を照合する。

## 攻撃移動 (AttackMover)

3Dプレイヤーの接地中の近接攻撃では、`ActionMovementProfile` に設定した固定方向の移動を適用する。向きは攻撃が受理された時点の水平な正面を使う。`startTime` から `duration` の間、設定した `speed` で前進する。`duration` が 0 の場合は攻撃の終了まで前進する。固定ステップが移動区間の境界をまたぐときは重なった時間に応じた距離を `CharacterController` に渡す。壁と床は通常の3D移動と同じ衝突判定を使う。回避を先に処理し、攻撃の中断後は前進しない。

固定方向の前進には、近接攻撃が実行中に `HorizontalMovement` を占有している必要がある。固定方向の技がこの行動リソースを占有している間、ジャンプ入力は既存の猶予時間だけ保留される。猶予内に攻撃が終了し、接地していれば踏み切る。この制限は前進の速度や移動区間の設定に依存しない。

入力量に応じた技移動、空中での攻撃移動、敵への接触時のすり抜け・停止・運搬は別途接続する。

```csharp
public class AttackMover
{
    void StartMove(float distance, float duration, AttackContactType contactType);
    // contactType:
    //   PassThrough → 敵をすり抜けて移動継続
    //   StopOnHit   → 敵に接触で停止
    //   Carry       → 敵を押しながら移動（運搬）
}
```

## 3D遠征の剣の連撃と固有技

`AttackInfo.dodgeBufferBeforeRecovery` で地上の通常近接技ごとに後隙からの回避を許し、直前の入力を受け付ける秒数を指定する。0で無効。剣と光波剣が共有する通常弱一〜三段と、残り火・熾火のコアによる[差し替え初段](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionEmberLight.asset)で0.12秒。片手・両手で共通。強攻撃、固有技、魔法、固有技の派生と共有する「火断ち」には設定しない。攻撃受付時の値を使い、回避成立でその連撃を終える。[回避入力の規則](InputSystem.md) と[検証記録](ExpeditionCombatVerification.md)を参照。

[弱攻撃の入力](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.Combo.cs) は、攻撃の有効時間と復帰中に次の一回を予約できる。前段が自然に終わった後に次段を実行する。予約していなければ、前段の終了からその段の実行IDで取得した `AttackExecutionSettings.InputWindow` 秒間だけ次段を受け付ける。受付窓0.6秒は0.02秒の更新30回で閉じる。初段と後続段のどちらも、共有する登録を全て解放して再登録したときに定義の編集を反映する。中断、入力の無効化、持ち替え、コア変更、別の手を使う行動の開始で予約を捨てる。強攻撃が拒否されても弱の予約を保持する。盾なしや両手持ちでガードを押し続けた場合、予約した次段がガードの自動再開に優先する。最終段の後は初段に戻る。

| 遠征の剣の仮設定 | モーション値 | スタミナ | MP | ガード削り | アーマー削り | 踏み込み距離の上限 |
|---|---:|---:|---:|---:|---:|---:|
| 弱一段 | 1 | 5 | 0 | 10 | 10 | 静止 1、前進 1.25、疾走 1.5 |
| 弱二段 | 1.2 | 7 | 0 | 12 | 12 | 1.2 |
| 弱三段 | 1.8 | 12 | 0 | 20 | 20 | 1.8 |
| 強 | 1.5 | 25 | 0 | 20 | 20 | 0.9 |
| 踏み込み斬り | 1.8 | 12 | 5 | 20 | 20 | 2.4 |
| ガード攻撃 | 1 | 7 | 0 | 10 | 10 | 0 |

[剣と光波剣の弱初段](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionSwordLight1.asset) は、地上で前進した直後に限り踏み込みを延ばす。直前の固定更新で進んだ速度のうち、攻撃方向の成分が通常移動または疾走速度の85%以上あることが条件。前進を離すのと同時に弱を押してもよい。静止、壁押し、横移動、後退、回避の速度は使わない。

前進時の延長は0.03秒。直前に疾走した弱初段は実際の前進速度を維持し、0.12秒に0.18秒を足した0.30秒間移動する。壁に押し当てた状態では疾走攻撃にならない。

地上の手動近接では、[ロックせずに振り向く操作](InputSystem.md#ロックせずに振り向く) で、騎士の正面と残りの踏み込みを入力方向にそろえる。移動キーは踏み込みを持つ段の開始時に反映し、左スティックは予備動作の途中でも向きを直せる。真後ろにも直接振り向ける。通過済みの距離は戻さず、判定は新しい正面を使う。各段の予備動作が終わるか、持続時間が正のアーマーかスーパーアーマーが最初に始まると方向を固定する。効果の終了後にも再開しない。溜めに移った後、ガード攻撃の開始直後、攻撃判定中、後隙では固定。[連携ワープ](CoopAction.md#ワープ連携)に成功した瞬間は、攻撃の向きと残りの踏み込みを対象に向ける。移動速度、移動時間、判定形状、威力、攻撃コストは変わらない。

剣の強攻撃は予備動作0.3秒、溜め1秒。押下から1.3秒で2.5倍の一撃を自動で出す。途中で離すと通常の薙ぎ払い、溜め切ると剣を高く上げて斜めに振り抜く。二段目は `heavyFollowUp` を使い、未設定なら初段を再使用する。二段目の押下と解放を別々に予約し、初段の自然終了後だけ開始する。装備変更・割り込み時は予約を消す。

独立した武器スキル入力（Shift＋右クリック／L2）は [持ち方と装備](EquipmentSystem.md) に従って固有技を選ぶ。試作盾の固有技は盾打撃。坑道の鉄盾では武器の技を優先する。剣はコアによって踏み込み斬りか火走り、重弩は熾火のコアで三連火矢を使う。技の費用や行動の占有で拒否された場合はガードを維持する。光波剣にも剣の固有技とコア別の変化を設定している。剣の固有技は最初の0.15秒で、踏み込み斬りは最大2.4 m、火走りは最大0.9 m前進する。

### 遠征で見分ける剣の軌道と敵の構え

通常の弱攻撃は騎士から見て左へ払い、二段目で右へ切り返し、三段目で頭上から前へ振り下ろす。強攻撃は溜めの間、右肩の外に剣を引いたまま保ち、解放時に左へ大きく振る。残り火・熾火のコアを装着した剣は初段を替える。熾火のコアで剣を両手持ちした場合は三段目も「火断ち」に替える。踏み込み斬りは弱三段、火断ちは強の表示を使う。各技の攻撃範囲、威力、削り、消費や踏み込みは技の定義が決める。[剣先の位置と復帰の試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.SwordPoses.cs) では騎士の座標系で軌道を確認する。

東橋の敵は検証用の待機兵も含む28体すべてが [身体ごとの技と被弾姿勢](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.ActionMotions.cs) を持つ。[表示制御](../../Assets/MyAsset/Runtime/Animation/CharacterAnimationController.cs) が予備動作・判定中・復帰の進み具合に合わせて近接と射撃の構えを再生する。`Visual/Body` の回転で子のメッシュを動かす。移動や当たり判定は本体が受け持ち、射出口は `Visual/ShotAnchor` に残す。赤い攻撃予告とHUDは独立して表示する。[橋の確認試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Bridge.cs) は全28体の表示構造を調べ、近接と射撃から1体ずつ選んで構え、打撃または発射、復帰、怯みを確認する。

## スキル実行
```
1. GetActiveSkillSource() → Weapon or Shield
2. if Weapon: weaponData.skillMotions[index] + weaponData.skillMpCosts[index]
   if Shield: shieldData.shieldSkills[index] + shieldData.skillMpCosts[index]
3. MP消費チェック → 攻撃実行（通常攻撃と同じフロー）
4. スキル攻撃力参照:
   - Weapon skill → 武器の攻撃力
   - Shield skill → 盾の攻撃力
```

## 提案｜MVPの機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| 弱攻撃チェーン | lightAttacks配列を順に実行 | PlayMode | High |
| 強攻撃チェーン | heavyAttacks配列を順に実行 | PlayMode | High |
| コンボ派生 | 弱→強の派生ルート | PlayMode | High |
| isAutoChain自動遷移 | 入力なしで次モーションへ自動遷移 | PlayMode | High |
| ヒットボックス・当たり判定 | コライダーベースのダメージ判定 | PlayMode | High |
| 攻撃時移動 | 3種の接触タイプによる移動制御 | PlayMode | High |
| チャージ攻撃 | 溜め時間によるモーション切替 | PlayMode | Medium |
| スキル発動 | MP消費技、参照先武器/盾の切替 | PlayMode | Medium |
| 空中攻撃 | aerialAttacks配列の実行 | PlayMode | Medium |
| 落下攻撃 | 空中から急降下攻撃 | PlayMode | Medium |
| 飛翔体発射 | ProjectileConfig設定に基づく弾発射 | PlayMode | Medium |
| ヒット数制限 | 対象数と、対象ごとの命中回数・間隔を制御 | EditMode / PlayMode | Medium |

## 履歴｜MVPの設計メモ
- 参考コードのWeaponAbillity.csを大幅リビルド。ActType enumの冗長な分岐を排除
- isCombo → isAutoChain にリネーム（意味を明確化）
- 攻撃モーションはすべてAttackMotionData配列で統一管理
- DamageDealerはヒットした対象のhashをDictionaryで追跡し、同一対象への重複ヒットを防止
