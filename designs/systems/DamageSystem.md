# System: DamageSystem
Section: 1 — MVP

## 責務
ダメージ計算の中核。攻撃側のDamageDataと防御側のステータスから最終ダメージを算出し、HP/アーマー/状態異常を適用する。

## 依存
- 入力: DamageData（WeaponSystemが生成）、DataContainer（防御ステータス）
- 出力: DamageResult、HP変更、状態異常蓄積、OnDamageDealtイベント

## 対象条件の共通契約（2026-10-27）

`AttackInfo.targetPolicy` に対象条件を設定し、`ActionCatalog` / `CombatDataHelper` が登録時に解決して近接・弾・DamageDataへ渡す。`overrideTargets = true` のとき `targets` のビット組合せを使い、`None` は明示的な対象なし。未指定は Attack / Support が Hostile、Recover が Friendly | Self。Supportの味方バフはFriendly等を明示し、効果種別と対象条件を独立して指定できる。

| 関係 | 共通の評価 |
|---|---|
| Self | 発生元と対象のActorRefが完全一致。hash再利用後の別世代を含めない |
| Friendly | Ally / Enemyの戦闘陣営ビットを共有する他個体 |
| Hostile | 双方が戦闘陣営を持ち、共有ビットがない他個体 |
| Neutral | 上記以外。Neutralだけの個体同士もFriendlyにしない |

`AttackTargetRules` が純関数としてこの評価を担う。近接の判定開始時と弾の発射時に `AttackContext` へ発生元陣営・対象条件を捕捉し、射手の消失や陣営変更後も保持する。対象の現在世代・現在陣営は各命中時に再照合する。近接・弾・爆発は命中数や重複記録より前に対象外を除き、対象外への接触で爆発や子弾を発動しない。

追尾も同じ対象条件で明示対象と自動候補を選ぶ。操舵対象の観測は固定tick開始時の一括処理なので、同tickの被弾callbackによる陣営変更が操舵へ反映されるのは次tick。命中可否はその場の陣営で再評価する。

`DamageReceiver` と純 `HitResolver` でも捕捉済み条件を再確認し、対象外ならHP・アーマー・SP・状態異常・反動・通知を変更しない。直接 `ReceiveDamage` へ渡す旧packetは、明示条件があれば発生元を解決して同じルールを適用し、解決できなければ拒否する。捕捉も明示条件もない旧packetは発生元なしダメージとの互換経路として維持する。通常の近接・弾経路は必ず捕捉済み条件を使う。

近接の回復効果、トラップ発射元の登録、Physicsレイヤー構成の変更は今回追加していない。対象条件は効果の実装を増やすものではない。

## 3D飛翔体と反射盾の表示

共有固定tickは、移動後の空間表を採取し、状態異常と行動を進めてから飛翔体を処理する。継続攻撃が物理を同期し、その後に被弾・起爆・床予告の終了がなければ、飛翔体は同じtick内の同期結果を使う。それらの通知で遮蔽物を動かせるため、通知後に次の物理判定を行う段では再同期する。シスターと遭遇の固定更新は、共有処理より前に射線と移動を確かめるため、それぞれの観測時点で同期する。照準・発射の再検査や、転移・出撃のように呼び出し時刻が独立した操作は、その直前に同期する。 [固定tickの順序](../../Assets/MyAsset/Core/GameManager/SimulationTickRunner.cs)・[継続攻撃](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialRepeat.cs)

Unity 6000.6.8f1 の Linux Editor バッチで、変更前の `a8b8e72f` と変更後の `87d5158a` を比較した。命中のない継続近接攻撃1件、飛翔体16発、固定tickごとに位置を変える遮蔽物1個を同じ物理空間に置いた。`Physics.SyncTransforms` の明示呼び出しに同じカウンターと `ProfilerMarker` を加え、固定tickを手動で5回予熱してから30回計測した。前後とも、飛翔体16発の継続と命中0件を照合するPlayModeの計測ケースが通過した。 [計測のイシュー](https://github.com/cushionA/Cave-Dungeon/issues/253)

| 指標 | 変更前 | 変更後 | サンプル |
| --- | ---: | ---: | --- |
| 1 tickあたりの明示的な同期回数 | 2.00 | 1.00 | 予熱を含む35 tickの平均 |
| 1回あたりの同期マーカー時間 | 9.80 µs | 16.81 µs | 単一描画フレームに集約した計測区間の平均 |
| 1 tickあたりの同期時間の推定 | 19.60 µs | 16.81 µs | マーカー平均時間と同期回数の積 |
| 固定tick全体の時間 | 0.03780 ms | 0.03755 ms | 30サンプルの中央値 |

この負荷では明示的な同期が固定tickごとに1回減った。同期マーカーの時間は各版で1集計しかなく、固定tick全体の中央値はいずれも約0.038 msだった。複数の負荷や描画フレームにわたるCPU時間の傾向は未計測。正しさは別途、被弾通知が壁を動かした直後の弾の接触と、同じ描画フレームで続けて行う固定tickを対象にする。 [遮蔽物と連続tickの回帰テスト](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Repeat.cs)

直射弾・拡散弾・着弾弾は、発射ごとに個別の射手世代、明示ロック、命中条件を記録する。発射した区画の表示プールから同じPrefabの表示を借り、初期位置と向きを設定する。発射遅延が終わると粒子を初期化済みの状態から再生し、軌跡の発生を再開する。Prefab未指定の球は新しい弾の半径に合わせる。表示の再利用可否はPrefab単位で判定する。独自の表示スクリプトは `ICombatVisualReset3D` で有効化前の初期化を実装できる。個別の初期化ができないPrefabは毎回複製し、発射の終了時に破棄する。遠征の開始と区画ロード時は、既存の戦闘素材の先読みで取得した `projectile-visual` ラベル付きPrefabを区画ごとに4体ずつ用意する。区画を閉じるとその区画の表示を、管理側を停止すると全区画の表示を解放する。[弾の実行](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs)・[表示の貸出と返却](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileVisualPool3D.cs)

発動・命中のエフェクトは、再利用できるPrefabを再生した区画でプールする。単発の粒子は設定どおり発生し、最後の粒子が消えるまで再生する。ループする粒子は1.25秒間発生を続け、その後は残っている粒子が消えるまで再生する。粒子のないエフェクトには1.25秒の表示時間を使う。区画で同時に発音できる攻撃音は32音とし、空きがないときは最も早く始まった音の発音元を再利用する。先に音が終わった場合も、エフェクトは再生した位置で終了を待つ。[再生と返却](../../Assets/MyAsset/Runtime/Combat/AttackPresentation3D.cs)

登録済みの3D個体本体の `CharacterController` は、接触したコライダーから世代付き `ActorRef` を直接引く。装備などの接触では、現在の親階層から最も近い個体の `Transform` を探し、現在の登録世代を得る。装備側の特別な通知なしで、コライダーの後付けや付け替えが次の照会に反映される。登録を解除した後も物理コライダーが残る個体は、命中対象と地形の両方から外す。[取得と解除](../../Assets/MyAsset/Runtime/GameManager.cs)・[個体の所有権](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.cs)・[登録のPlayModeテスト](../../Assets/Tests/PlayMode/CharacterActor3DPlayTests.cs)

反射盾は発動ごとに有効期限と反射面を持つ。盾の96×96の画像は初回発動時に生成し、同時に展開した盾と、期限切れ後に張り直す盾で共有する。画像を使用した最後の区画を閉じたときに、生成したSpriteとTexture2Dを解放する。[反射盾](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileReflectionShield3D.cs)

### 3D床攻撃の予告

床範囲攻撃と床に着弾する弾は、攻撃者の陣営にかかわらず照準時の接触点・法線・支持コライダーを記録し、そこで命中を判定する。赤い床予告を生成するのは、攻撃対象に敵対個体を含み、同じ3D物理空間にいる生存・非消失のプレイヤーと攻撃者の陣営が敵対するときだけ。標的がシスターでも、騎士が床範囲の外にいても、この条件で予告する。

攻撃半径と同じ半径の円を、記録した面の高さと傾きに合わせて一つ置く。橋の縁からはみ出す部分やメッシュの穴の上にも塗りと縁が続く。描画用の床レイを省き、円のSpriteを共有する。床が動くと円も追従し、床の消失や攻撃の中断で該当の予告を非表示にして床の区画のプールへ返す。再利用時は半径と姿勢を設定し直す。床の区画をアンロードすると、表示中と待機中の予告をまとめて破棄する。橋の下の階には別の円を投影しない。

命中には、攻撃対象が同じ支持コライダーに立ち、接地点が半径内かつ記録した面から高さ差0.08以内で、両者の接地法線の内積が0.9を超えることを要求する。円の真下の別階や、半径内でも隣の足場に立つ個体は対象外となる。[床の命中判定](../../Assets/MyAsset/Runtime/Combat/GroundAttack3D.cs)・[予告の描画](../../Assets/MyAsset/Runtime/Combat/AttackWarningPresentation.cs)・[表示の寿命](../../Assets/MyAsset/Runtime/Combat/GroundAttackWarning3D.cs)・[橋と穴での試験](../../Assets/Tests/PlayMode/GroundAttack3DPlayTests.WarningProjection.cs)

## 状態異常の防御データ（2026-10-27）

攻撃側は引き続き共通の `StatusEffectApplicationData`（効果・蓄積/即時・付与先・ガード規則）を渡す。防御側は `StatusEffectDefenseProfile` を `CombatStats.statusDefense` に保持し、`StatusEffectSystem` が付与時の対象の現在値を読む。攻撃packetへ防御側の耐性を捕捉しない。

- **設定元**: `CharacterInfo.statusDefense` と、武器・盾・コアそれぞれの `EquipmentStatModifiers.statusDefense`。いずれも共通/個別軽減、共通閾値倍率、15効果別の閾値・免疫を持つ値型。配列や可変参照をSoAの防御値に持たせない。
- **基礎耐性の互換**: 旧 `CharacterInfo.statusResistance` は名前・float型を保持し、登録時に `thresholdMultiplierBonus` へ一度加算する。既存tooltip/設計の意図どおり閾値を `1 + 値` 倍する値で、蓄積軽減率へ読み替えない。旧入力はInspectorで非表示、新規設定は `statusDefense` に統一する。旧値を新フィールドへ自動コピーしない。
- **軽減**: 素体と全装備の同じチャンネルを加算し、共通軽減と対象効果の個別軽減の和を利用時に0〜1へ制限する。既存 `guardStats.statusCut` は従来どおり残存蓄積へ乗算する。例: 共通0.2・毒個別0.25・旧cut0.5なら、蓄積100は `100 × (1 - 0.45) × (1 - 0.5) = 27.5`。
- **閾値**: 素体の個別閾値0は100、装備の個別閾値0は補正なし。装備の平坦補正がある場合は加算後に下限1とし、共通倍率 `1 + thresholdMultiplierBonus` を適用して再度下限1とする。共通倍率bonusも全装備から加算する。既定値ではraw0を維持し、利用時に100へ解決する。個別効果の仮バランス値は導入しない。
- **免疫**: 素体・全装備の指定をORで合成し、蓄積と即時付与の両方を拒否する。即時付与は軽減率や閾値を通らず、軽減率1だけで免疫にはならない。Sourceへの自己蓄積付与にも現在の防御値を使い、従来のSource向け旧cut0だけは維持する。
- **変更時**: 着脱のたびに基礎値から再導出し、補正を累積しない。免疫取得で既存異常・過去蓄積を自動解除しない。閾値変更も次の有効な蓄積入力から評価し、自動発症や治療を追加しない。

非有限な防御値は副作用の前に拒否する。装備入口でも先に検証し、不正装備で旧装備の解除やcallbackだけが実行される状態を防ぐ。低水準の `StatusEffectStore` / `StatusEffectManager` は従来のcut引数の互換入口と、防御値を明示する入口を持つ。ゲーム内の通常付与は現在の防御値を解決する `StatusEffectSystem` を使う。

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| DamageCalculator | ダメージ計算ロジック（純粋関数） | No |
| DamageReceiver | ダメージ受付・HP適用 | Yes (IDamageable) |
| StatusEffectManager | 状態異常の蓄積・発症・持続管理 | No (GameManager保持) |
| ArmorSystem | アーマー値の管理・削り・回復 | No |
| KnockbackApplier | ノックバック力の適用 | Yes |

## ダメージ計算式（参考コード準拠）

通常の3D近接攻撃と直進弾は、`AttackInfo.damageMultiplier` を技倍率として共通の属性別ダメージ計算に渡す。斬撃攻撃力20・斬撃防御力12でほかの補正がない命中は、倍率1.5で18、倍率2で25のHPダメージになる。装備別スキルの攻撃力参照は DF-03 の後続で扱う。 [威力入力の残りの仕様](../../docs/FUTURE_TASKS.md#3d化前のデータフロー整合2026-10-26)

### 1. 各属性ダメージ算出
```csharp
static float CalcElementDamage(float atk, float def, float motionValue)
{
    if (atk <= 0) return 0;
    return (atk * atk * motionValue) / (atk + def);
}
```

### 2. 合計ダメージ
```csharp
static int ComputeTotalDamage(DamageData data, ref CharacterDefStatus defStatus,
                               ref DefenseMultiplier atkMul, ref DefenseMultiplier defMul)
{
    float total = 0;
    total += CalcElementDamage(data.damage.physical, defStatus.physical, data.motionValue);
    total += CalcElementDamage(data.damage.fire, defStatus.fire, data.motionValue);
    total += CalcElementDamage(data.damage.thunder, defStatus.thunder, data.motionValue);
    total += CalcElementDamage(data.damage.light, defStatus.light, data.motionValue);
    total += CalcElementDamage(data.damage.dark, defStatus.dark, data.motionValue);

    total *= atkMul.allMultiplier * defMul.allMultiplier;

    if (defStatus.isStunned)
        total *= 1.2f;

    return Mathf.CeilToInt(total);
}
```

### 3. ガードダメージ計算
```csharp
static int ComputeGuardDamage(DamageData data, ref GuardStats guard,
                               ref DefenseMultiplier atkMul, ref DefenseMultiplier defMul)
{
    float total = 0;
    total += CalcElementDamage(data.damage.physical, 0, data.motionValue)
             * (100f - guard.physicalCut) * 0.01f;
    total += CalcElementDamage(data.damage.fire, 0, data.motionValue)
             * (100f - guard.fireCut) * 0.01f;
    // ... 各属性同様

    total *= atkMul.allMultiplier * defMul.allMultiplier;
    return Mathf.CeilToInt(total);
}
```

### 3D技の設定属性

通常の3D技では、正の `baseDamage` が一つでも設定された場合に技が使用する属性を明示したものとして扱う。各設定属性について、発動時の装備・成長反映後の攻撃力から素体の攻撃力を差し引いた補正を、技の設定値に一度だけ加える。明示した技の未設定属性は0とする。全属性が0の既存技は、全属性で従来の導出済み攻撃力を使う。装備別の命中時効果の参照と、盾スキルなどの攻撃力の参照規則には、既存の処理を使う。

`useEquipmentDamageSource` を有効にした3D技で正の基礎値を設定した場合は、各設定属性に参照元の攻撃補正を加える。Weapon は装備中の武器とコア、Shield は装備中の盾とコア、None はコアを直接加える。参照元が空欄ならその装備の補正は0。各装備の補正はDF-02と同じ式で、全装備と成長を反映した現在の能力値を使う。参照元以外の装備は直接の属性攻撃加算には入らない。全属性0または設定が無効なら前段の計算を使う。対象の防御と状態は命中時に読む。

#### 技の能力値係数と属性（#310）

技の `attributeScaling`（STR・DEX・INT の係数）は、正の基礎値を持つ技だけに効く。各設定属性の基礎値を、装備の攻撃補正と同じ式 `基礎値 × (1 + (STR係数×STR + DEX係数×DEX + INT係数×INT) / 100)` で伸ばしてから、上記の装備・成長補正を加える。係数が1つだけのときは `EquipmentStatCalculator.CalculateScaledAttack` と同じ端数処理になる。能力値は全装備と成長を反映した発動時の値（`SoACharaDataDic.GetAttributes`）を使う。全係数0なら基礎値をそのまま使う。全属性0の技では係数を使わず、エディタは警告を出す。[係数](../../Assets/MyAsset/Core/Damage/AttackAttributeScaling.cs)

技の属性は基礎値から決める。正の基礎値を持つ属性の組み合わせが技の属性になり、`attackElement` 欄は編集できず、検証時に基礎値の属性へ揃える。全属性0の技では、ダメージはキャラクターの全属性の攻撃力を使い、技の属性は `attackElement` 欄の値を使う（エディタの概要に表示する）。技の属性はダメージ計算には使わず、属性ゲート、表示、`AttackMotionData.attackElement` を読む処理に渡す（`AttackInfo.ResolveAttackElement`）。

#### 発動時に固定する値と命中時に読む値

| 時点 | 値 |
|---|---|
| 発動（`Active` 開始） | 技の基礎値と能力値係数、攻撃側の能力値、装備・成長補正、攻撃側の状態効果倍率（AttackMultiplier）。結果は `AttackContext` に入り、後で装備や能力値が変わっても変わらない |
| 命中 | 対象の属性防御と DefenseMultiplier、ガードのカット率、状況ボーナス、被ダメージ倍率と軽減 |

技の設定は技定義から捕捉し、装備・成長補正と攻撃側の状態効果倍率は `Active` 開始時に固定する。その後は既存の技倍率と対象の属性防御で命中を計算する。弩の刺突8と装備補正、炎円の炎8とコア補正、技の属性設定が全て0の騎士の剣について、実際の命中とHPで違いを確認する。

## 状態異常システム

### 蓄積モデル
```
蓄積量 = 装備の状態異常値 + モーションの状態異常値
ヒットごとに対象の蓄積カウンターに加算
蓄積カウンター >= 閾値 → 発症
発症後: 効果適用 + 蓄積リセット + 耐性一時上昇
```

### StatusEffectManager
```csharp
public class StatusEffectManager
{
    // 蓄積
    void Accumulate(int targetHash, StatusEffectId effect, float amount);

    // 発症チェック
    bool CheckThreshold(int targetHash, StatusEffectId effect);

    // Tick更新（DoT処理、持続時間カウント）
    void Tick(float deltaTime);
}
```

## データフロー
```
DamageDealer → DamageData生成
    ↓
DamageReceiver.ReceiveDamage(data)
    ↓
1. ガードチェック → ParryGuardSystem に委譲
2. ガード結果に応じてダメージ計算分岐
3. DamageCalculator.Compute() → 最終ダメージ
4. HP適用 → SoAコンテナ書き戻し
5. アーマー削り → ArmorSystem
6. 状態異常蓄積 → StatusEffectManager
7. ノックバック → KnockbackApplier
8. OnDamageDealt発火
9. HP <= 0 → OnCharacterDeath発火
```

## 3Dのアーマー回復

`CharacterInfo` の `armorRecoveryRate` と `armorRecoveryDelay` は個体登録時に `CharacterDefenseState` に入る。ダメージを受けると回復待ちを設定し、固定tickで待ちが終わった次のtickから `armorRecoveryRate` 毎秒で基礎アーマーを回復する。上限は共有の `maxArmor` とする。怯み・ガード崩れ・気絶・吹き飛びから復帰すると、そのtickで `maxArmor` まで回復する。

`GameManager` は固定tickで行動と飛翔体を進め、観測確定の前に `CharacterActor3D` から `DamageReceiver.TickRecovery` を呼ぶ。tick開始時に捕捉した世代が有効で、個体と受信側が稼働中の場合に処理する。死亡時にアーマー回復処理を停止し、途中で同じハッシュに再登録された個体は次のtickから更新する。

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| 属性別ダメージ計算 | (atk²×mv)/(atk+def) 式 | EditMode | High |
| ガードダメージ計算 | カット率適用 | EditMode | High |
| HP適用 | SoAコンテナへの書き戻し | EditMode | High |
| スタンボーナス | スタン中1.2倍 | EditMode | High |
| アーマーシステム | 削り・回復・怯み判定 | EditMode | High |
| 状態異常蓄積 | ヒットごとの加算・閾値チェック | EditMode | High |
| 状態異常発症・持続 | DoT/行動阻害/デバフの効果適用 | EditMode/PlayMode | Medium |
| ノックバック適用 | 方向・力の計算とRigidbody適用 | PlayMode | Medium |
| 防御倍率システム | バフ/デバフによる被ダメ増減 | EditMode | Medium |
| 無敵時間 | 被ダメ後の短い無敵フレーム | PlayMode | Medium |

## 設計メモ
- DamageCalculatorは純粋関数（static）でテストしやすくする
- 参考コードのMyHealth.csのComputeDamageOutput()をリファクタ
- 属性ダメージは5属性（物理/火/雷/光/闇）。参考コードの7属性から水・風を削除（GDDに合わせる）
  ※ GDDは7属性だがElement enumは4属性 → 要確認。ここではアーキテクチャ文書のElement enumを優先
- 無敵時間はデフォルト0.15秒（参考コード準拠）
