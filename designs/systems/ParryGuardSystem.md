# System: ParryGuardSystem
Section: 1 — MVP

## 責務
ガード・ジャストガード・ガードブレイクの判定。ガード入力からガード状態管理、ジャストガードのタイミングウィンドウ管理を行う。

## 3Dの処理経路

[PlayerCharacterInput3D](../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) が構えを要求し、[GameActionRuntime](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs) がガード行動と経過時間を管理する。被弾時に [GuardJudgmentLogic](../../Assets/MyAsset/Core/Guard/GuardJudgmentLogic.cs) が防御結果とスタミナ削りを決め、[HitResolver](../../Assets/MyAsset/Core/Damage/HitResolver.cs) がHP・スタミナ・アーマーと被弾反応に反映する。受信側の `DamageReceiver` が `OnDamageDealt` を通知し、ガード結果があれば `OnGuardEvent` も通知する。

## ガード判定フロー

2D・3D共通の被弾判定では、技に指定したガードポイントの効果時間中に通常ガードが成立する。攻撃方向、ガード不能属性、ガードダメージとスタミナを通常どおり評価する。ジャストガードの受付時間は実際のガード行動が管理する。[共通被弾判定](../../Assets/MyAsset/Core/Damage/HitResolver.cs)

[持ち方ごとの参照先](EquipmentSystem.md) は片手なら左手、両手なら右手の武器。片手で盾なし、素手、参照する装備の `overridesGuard` が無効のときは、素体の方向・水平角・7属性カット率・状態異常カット率・受け値をまとめて使う。「武器技優先」は構えとガード判定を変えない。

`GuardDirection.None` は手動ガード不可。構え、通常ガード、連続受付中を含むジャストガード、盾を構えるガード攻撃を使えない。受け値0は削りをそのまま受け、カット率0はその属性を軽減しない。どちらもガード禁止の指定にはならない。技の `Equipment` 方向は装備の可否に従い、技独自の方向・時間やシスターの自動バリアは個別に判定する。

3Dでは、`GuardStats.horizontalGuardAngle3D` に水平の全角を度で指定できる。`Front` は正面、`Back` は背面を中心とする。たとえば `Front` の90度は正面から左右45度まで有効で、境界も含む。`Both` は全周。未指定の0は従来の半周判定を使い、真横は前方に含める。防御者と攻撃原点が水平面上で重なる場合も従来の前後判定を使う。

飛翔体の直撃は接触時の進行方向の逆向き、近接は攻撃原点、爆風は爆心に向かう方向を防御者の水平面に投影する。通常ガード・ジャストガード・ガードポイントに同じ角度判定を使う。背面ダメージ補正と2Dは従来の前後判定を使う。[3D被弾入口](../../Assets/MyAsset/Runtime/Combat/DamageReceiver.cs)

盾の状態異常カット率は、ガードポイントを含む通常ガード・ジャストガードに成功したときだけ、[耐性適用後の蓄積](DamageSystem.md)を軽減する。構えを解いたとき、範囲外の方向から攻撃を受けたとき、ガードが崩れたとき、防御不能の攻撃を受けたときは、装備中でもこの軽減は働かない。

### 技ごとのガードポイント（#431）

[ActionEffect](../../Assets/MyAsset/Core/Actions/ActionEffect.cs) で `GuardPoint` に開始時刻・持続時間・防御方向を指定する。開始時刻を含み、終了時刻を含まない。技を中断すると効果も消える。

| 効果 | 役割 |
|---|---|
| `GuardPoint` | 指定した方向からの攻撃を通常ガードできる。既存の技と方向未指定の技は `Equipment` で装備の方向を使う。`Front`・`Back` は装備の水平角を維持して中心方向を変える。`Both` は全周。 |
| `GuardAttack` | ガード成立時、スタミナが不足しても残量まで払ってガード崩れを防ぐ。単独ではガード判定を生まない。 |
| `SuperArmor` | 無防備な方向やガード不能の攻撃でHPが減っても、怯みと吹き飛びを防ぐ。ガード崩れと死亡は防げない。 |

有効なガードポイントの範囲を合算する。たとえば水平角90度で前と後の二つを同時に指定しても真横を防げない。通常ガードと重なったときは、構えで防げる範囲だけがジャストガードの対象になる。技だけで防げる方向には通常ガードを適用する。

遠征モックの片手剣と試作盾では、ガード攻撃の開始から0.3秒間は上の三効果が同時に働く。0.02秒の15回目でも0.01秒の30回目でも、0.3秒に達すると硬直に移って三効果が切れる。直前まで防げた正面の攻撃や背面からの吹き飛ばしも、この時点から通る。盾の固有技「試作盾の打撃」にはこの防御を付けていない。[技と盾の被弾テスト](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.Defense.cs)・[方向、終了、中断のテスト](../../Assets/Tests/PlayMode/DamageReceiver3DPlayTests.cs)

### ガード成立と復帰

以下はスタミナを使う通常の防御。シスターの[常時バリア](CompanionAI_Basic.md)は、攻撃や連携中も全方向を守り、ガード削りだけを共有MPから引く。ガード削り6の試験攻撃を正面、背面、側面から連携中のシスターに当てると、HP・スタミナ・連携の実行は維持され、MPだけが合計18減る。能動的な防御の角度とタイミングを満たす場合に限り、ジャストガードの判定も行う。

1. 構えまたは技の防御範囲と攻撃方向が合致し、行動阻害中でない場合に判定する。
2. 構えの開始から0.1秒以内、または前回のジャストガードから6秒未満ならジャストガードを優先する。`JustGuardImmune` はこの判定を飛ばす。`Unguardable` 単独ならジャストガードは可能。
3. ジャストガードにならず `Unguardable` が付いていれば被弾する。その他の攻撃のスタミナ削りは `max(0, guardDamage - guardStrength)`。残量が削りと同じでも防げる。削り10に残量9では9を使ってガードが崩れ、1秒拘束された後に再びガードできる。この間の通常追撃でHPは減るが、怯みによる短縮も1秒の再開始も起きない。致死と有効な吹き飛ばしは優先する。
4. 通常ガードは属性カットを適用し、ジャストガードはHPダメージを0にする。どちらも怯みを防ぐ。ガードが崩れるとカットは適用されない。

### 盾を構えたままのスタミナ回復

3Dで盾を構えている間も、消費後の待ち時間が過ぎると自然回復する。通常のガード行動中で、片手持ちの盾が有効な間だけ、重量補正後の回復速度に `CharacterInfo.shieldGuardStaminaRecoveryMultiplier` を掛ける。初期値は80％。毎秒20なら毎秒16になり、盾を下ろすと待ち時間を追加せず元の速度に戻る。

盾を装備しただけのとき、両手持ちで盾をしまっているとき、技のガードポイントやシスターの常時バリアだけで防いでいるときには減速しない。ジャストガードの即時回復量も維持する。[試作盾・鉄盾と両手持ちの試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.CombatNumbers.cs)

### ジャストガードとパリィの区別

成功時に受け手のスタミナを15、基礎アーマーを10、それぞれ上限まで回復してから削りを計算する。近接では `armorBreakValue × (1 - justGuardResistance / 100)`、飛翔体では0。抵抗値は受け手のアーマー削りにだけ使う。

遠征モックでスタミナ20、アーマー0、削り4、抵抗50%から近接をジャストガードすると35と8になる。連続受付中に飛翔体をジャストガードすると50と18になる。どちらも攻撃者の行動状態は変わらない。攻撃者を崩すパリィの成立条件は未決定で、ここでは追加しない。

## ジャストガードフィードバックの演出案（エフェクト・SE）

カメラの揺れは演出案の段階にある。現行3Dはガード結果を `OnGuardEvent` で通知する。旧2D向けのプリセット名による揺れ要求は、発行元・購読先がなく廃止した。3Dに導入するときは実際のカメラで強度と持続時間を確認する。

### ジャストガード成功時
```
JustGuard成功 → GuardFeedback.OnJustGuard()
    1. 微小ヒットストップ（3-5フレーム、Time.timeScale=0.1）
    2. パーティクルエフェクト: 盾衝突点に小さい光の破裂（白/青、0.2秒）
    3. SE: 金属的な高音の弾き音（"sfx/guard/just-guard"）
    4. カメラシェイク: 微小（amplitude=0.05, duration=0.1s）
```

### 通常ガード成功時
```
Guard成功 → GuardFeedback.OnGuard()
    1. SE: 鈍い防御音（"sfx/guard/block"）
    2. パーティクル: 小さい火花（0.1秒）
    3. スタミナバー点滅
```

### ガードブレイク時
```
GuardBreak → GuardFeedback.OnGuardBreak()
    1. SE: 盾が弾かれる重い音（"sfx/guard/break"）
    2. パーティクル: 盾が光って砕ける演出（0.3秒）
    3. カメラシェイク: 中程度
    4. 行動不能スタン開始（キャラクターが大きく仰け反る）
```

### ジャストガード不可攻撃の警告
敵がJustGuardImmune攻撃を繰り出す際に、プレイヤーに視覚的な警告を表示する。
```
敵のJustGuardImmune攻撃の予備動作開始
    → 攻撃者の武器/体に赤い警告エフェクト（パーティクル or SpriteGlow）
    → 警告SE: 低い不穏な音（"sfx/warning/unblockable"）
    → プレイヤーは回避を選択すべきシグナル
```

### フィードバック定義（ScriptableObject）
```csharp
[CreateAssetMenu]
public class GuardFeedbackData : ScriptableObject
{
    [Header("ジャストガード")]
    public GameObject justGuardEffect;       // パーティクルプレハブ
    public AudioClip justGuardSE;
    public float hitStopDuration;            // ヒットストップ時間
    public float hitStopTimeScale;           // ヒットストップ中のTimeScale
    public float cameraShakeAmplitude;
    public float cameraShakeDuration;

    [Header("通常ガード")]
    public GameObject guardEffect;
    public AudioClip guardSE;

    [Header("ガードブレイク")]
    public GameObject guardBreakEffect;
    public AudioClip guardBreakSE;
    public float breakStunDuration;

    [Header("JG不可攻撃の警告")]
    public GameObject unblockableWarningEffect;
    public AudioClip unblockableSE;
    public float warningLeadTime;            // 攻撃の何秒前から表示するか
}
```

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| ガード状態管理 | ボタン押下→ガード開始/終了 | PlayMode | High |
| ジャストガード判定 | タイミングウィンドウ内の攻撃検出 | EditMode | High |
| ガードブレイク判定 | スタミナ不足時のガード崩壊 | EditMode | High |
| 背面攻撃判定 | ガード方向と攻撃方向の比較 | EditMode | High |
| JG抵抗計算 | justGuardResistance → アーマー削り率 | EditMode | High |
| JG不可攻撃 | JustGuardImmune → JG判定スキップ | EditMode | Medium |
| ガード方向（前面のみ） | 正面からの攻撃のみガード有効 | EditMode | Medium |
| JG成功エフェクト・SE | ヒットストップ+パーティクル+弾き音 | PlayMode | High |
| 通常ガードSE | 防御音+火花 | PlayMode | Medium |
| ガードブレイク演出 | 砕け演出+重い音+スタン | PlayMode | High |
| JG不可攻撃警告 | 赤い警告エフェクト+不穏SE（敵予備動作時） | PlayMode | High |

## 設計メモ
- 参考コードのParryAbility + MyHealthのGuardCheck()をリファクタ
- 盾ごとのジャストガード受付時間と旧 `AttackInfo.isParriable` は判定に使っていない（#312）。
- ガードブレイク時は一定時間行動不能（スタン）
- 強化ガード（参考コードのguardPower×1.3）は一旦保留。必要なら追加
