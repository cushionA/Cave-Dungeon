# System: DamageSystem
Section: 1 — MVP

## 責務
ダメージ計算の中核。攻撃側のDamageDataと防御側のステータスから最終ダメージを算出し、HP/アーマー/状態異常を適用する。

## 依存
- 入力: DamageData（WeaponSystemが生成）、DataContainer（防御ステータス）
- 出力: DamageResult、HP変更、状態異常蓄積、OnDamageDealtイベント

## 行動アーマー破壊時の割り込み

[HitResolver](../../Assets/MyAsset/Core/Damage/HitResolver.cs) の `interruptAction` は、行動アーマーを削り切ったことによる割り込みの有無を記録する。致死時は偽になる。[DamageReceiver](../../Assets/MyAsset/Runtime/Combat/DamageReceiver.cs) は `result.hitReaction` で怯み・吹き飛びなどを開始する。`interruptAction` を追加の中断命令として処理すると二重に中断する。連続被弾時は最初の怯みを継続することを [3D被弾試験](../../Assets/Tests/PlayMode/DamageReceiver3DPlayTests.cs) で確認する。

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

遠征の剣・光波剣の弱、強、固有技、ガード攻撃、コアによる差し替えと派生、試作盾の打撃の計12技は、対象の `Enemy` と遮蔽の `Default | Ground` を別に指定する。東橋の敵の近接と、シスターが使う共通の剣技（`PLACEHOLDER_KnightSword3D`）も `Ground` を遮蔽に含む。この剣技は騎士・シスターのプレハブと戦闘試験シーンでも同じ設定を使う。遠征の壁を挟む場合は近接のダメージ、アーマー削り、状態付与、起爆、命中通知を発生させない。[遮蔽と起爆物のテスト](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.cs)・[実際の遠征の壁でのテスト](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.cs)

同じ固定更新で複数の近接攻撃が有効になるとき、[行動実行処理](../../Assets/MyAsset/Core/Actions/ActionExecutionSystem.cs)は先に全員の防御・無敵時間を進め、開始時に割り当てた行動IDの昇順に命中を判定する。先の一撃で怯み、ガード崩れ、気絶、死亡を受けて中断した行動は命中しない。スーパーアーマーで中断を防げた場合は相打ちになる。自然終了時の自動派生も同じ順で予約する。[別の部屋のガード解除順を入れ替える試験](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.MeleeOrder.cs)

飛翔体は [接触時刻の早い順](MagicSystem.md) にガード・状態異常・撃破を解決する。直撃は入射方向、巻き込まれた相手は爆心を基準にする。回避無敵の個体に対する無効な直撃では貫通回数を消費しない。

## 遠征の与ダメージ表示（#667）

[遠征HUD](../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) は騎士から敵への `DamageResult.totalDamage` が正なら、怯みの有無にかかわらず被弾時の体の中心を基準に右側へ数値を出す。頭上の反応と中央のロック印はそのまま残す。表示の仮設定は同じ世代への0.25秒以内の連撃を合算し、最後の命中から0.75秒で消す。画面外とカメラの後方では隠す。退場・再生成後も数値は元の地点に固定し、HUDの無効化や遠征の再開で破棄する。[表示と世代交代](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.NavigationHud.cs)・[リトライ](../../Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.cs)

## 3D飛翔体と反射盾の表示

東橋の射手は `EncounterCombatant3D.avoidOverlappingShots` を有効にする。AIが複数を狙うとき、発射直前に主標的側から順に [ProjectileManager3D.FirstActorOnShot](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs) で初回接触を予測する。実弾と同じ球の掃引、身体、陣営、世代、障害物の判定を使い、同じ身体に届く2発目以降を控える。手前の第三者も判定に含め、ロック先は変更しない。

この制限は一度の発射内での直線予測に限る。移動、追尾、反射で発射後に射線が変われば同じ相手にも当たる。複数の射手、プレイヤーの手動指定、シスターの複数ロック、着弾時のダメージ処理には適用しない。

手動で印を付けて詠唱を開始した攻撃魔法は、発射前にその敵が死亡した場合、[死亡時の体の中心](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialCombat.cs) を目標に残す。同一世代・同一物理空間の印だけを処理する。射手から出る追尾弾が対象で、[出現と発射の待機中](../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs) に倒れた場合も含む。手を離れる時の射出口から狙い、追加弾の開き角を保つ。以後は警告も再捕捉も行わず直進し、壁や他の敵との接触は通常どおり扱う。他の生きた印は追尾を続ける。標的が生きたまま射程外・遮蔽に入った場合や、登録を外れただけの場合は、この処理を使わない。飛行中の標的喪失、AIの自動選定、標的の位置から発生する弾は従来の設定に従う。[発射待ちと複数の印の試験](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.ProjectileLaunch.cs)

通常の追尾弾でも [攻撃設定](../../Assets/MyAsset/Core/ScriptableObjects/AttackInfo.cs) の `projectileInfo.homingAcceleration` を発射時の弾に渡す。0なら一定、負なら飛行時間に応じて旋回が弱まる。強度が尽きると直進する。[東橋の隊長の弾](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionCaptainBolt3D.asset) は初期強度6、毎秒−8。飛び始めて0.75秒で追尾が終わる。通常射手とシスターの弾は個別の設定を保つ。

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

攻撃側は引き続き共通の `StatusEffectApplicationData`（効果・蓄積/即時・付与先・ガード規則）を渡す。防御側は `StatusEffectDefenseProfile` を `CombatStats.statusDefense` に保持し、`StatusEffectSystem` が付与時の対象の現在値を読む。攻撃開始時の耐性は使わない。

`StatusEffectDefenseProfile.Resolve` は合成した軽減率を一時的な `ResolvedStatusEffectDefense` に保持し、蓄積の判定まで倍精度を保つ。キャラクターごとの15効果の設定は従来のサイズで保持する。

- **設定元**: `CharacterInfo.statusDefense` と、武器・盾・コアそれぞれの `EquipmentStatModifiers.statusDefense`。いずれも共通/個別軽減、共通閾値倍率、15効果別の閾値・免疫を持つ値型。配列や可変参照をSoAの防御値に持たせない。
- **基礎耐性の互換**: 旧 `CharacterInfo.statusResistance` は名前・float型を保持し、登録時に `thresholdMultiplierBonus` へ一度加算する。既存tooltip/設計の意図どおり閾値を `1 + 値` 倍する値で、蓄積軽減率へ読み替えない。旧入力はInspectorで非表示、新規設定は `statusDefense` に統一する。旧値を新フィールドへ自動コピーしない。
- **軽減**: 素体と全装備の同じチャンネルを加算し、共通軽減と対象効果の個別軽減の和を利用時に0〜1へ制限する。近接と飛翔体の命中では、ガードポイントを含む通常ガード・ジャストガードに成功した場合だけ、残存蓄積に `1 - guardStats.statusCut` を掛ける。共通0.2・毒個別0.25・盾0.5で蓄積100を受けると、非防御・範囲外・崩れ・防御不能では55、ガード成功時は `Ignore` で27.5、`Block` で0になる。[盾の有効条件](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.StatusEffects.cs)
- **閾値**: 素体の個別閾値0は100、装備の個別閾値0は補正なし。装備の平坦補正がある場合は加算後に下限1とし、共通倍率 `1 + thresholdMultiplierBonus` を適用して再度下限1とする。共通倍率bonusも全装備から加算する。既定値ではraw0を維持し、利用時に100へ解決する。個別効果の仮バランス値は導入しない。
- **免疫**: 素体・全装備の指定をORで合成し、蓄積と即時付与の両方を拒否する。即時付与は軽減率や閾値を通らず、軽減率1だけで免疫にはならない。付与元への自己蓄積は付与元の現在の耐性だけを使う。
- **変更時**: 着脱のたびに基礎値から再導出し、補正を累積しない。免疫取得で既存異常・過去蓄積を自動解除しない。閾値変更も次の有効な蓄積入力から評価し、自動発症や治療を追加しない。

非有限な防御値は副作用の前に拒否する。装備入口でも先に検証し、不正装備で旧装備の解除やcallbackだけが実行される状態を防ぐ。低水準の `StatusEffectStore` / `StatusEffectManager` は従来のcut引数の互換入口と、防御値を明示する入口を持つ。ゲーム内の通常付与は現在の防御値を解決する `StatusEffectSystem` を使う。

### 未発症の蓄積の減衰（#665）

[StatusEffectStore](../../Assets/MyAsset/Core/Damage/StatusEffectStore.cs) は、軽減後の蓄積が正のときだけ同じ対象・効果の猶予を更新する。最後の入力から戦闘時間で5秒経過した時点で10、以後1秒ごとに合計から10ずつ減らす。複数人から付与されても減少量は同じ。0に達した未発症の行は通知せず破棄する。次の入力で残量に加算し、閾値以上ならその攻撃の付与元で発症する。発症中の継続時間と周期は独立し、終了しても次回分の残量を維持する。退場時は蓄積と経過時間をともに破棄する。[単体・一括更新の境界](../../Assets/Tests/EditMode/StatusEffectStoreBoundaryTests.cs)・[戦闘中の再付与](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.StatusEffects.cs)

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| DamageCalculator | ダメージ計算ロジック（純粋関数） | No |
| DamageReceiver | 3Dの被弾受付・現行世代と防御の照合・被弾後の反応と通知 | Yes |
| HitResolver・HpArmorLogic | ガードと追撃の判定、HP・鎧・スタミナの増減、被弾反応の選択 | No |
| StatusEffectSystem・StatusEffectStore | 世代付き効果の蓄積・発症・期限・周期、SoAの要約と陣営の同期 | No |
| GameActionRuntime・CharacterMotor3D | 被弾反応の実行、吹き飛びの移動と着地 | No・Yes |

## ダメージ計算式

### 1. 各属性ダメージ算出

[DamageCalculator](../../Assets/MyAsset/Core/Damage/DamageCalculator.cs) は、発動時の攻撃値と命中時の防御値にそれぞれ状態効果の倍率を掛け、小数点以下を切り捨てる。斬撃、打撃、刺突、炎、雷、光、闇を個別に計算する。攻撃値が0以下ならその属性は0。正の場合は `攻撃値² × 技倍率 ÷ (攻撃値 + max(0, 防御値))` の小数点以下を切り捨て、下限を1とする。斬撃攻撃力20・斬撃防御力12なら、技倍率1.5で18、倍率2で25。

[攻撃強化・防御強化・弱体化](../../Assets/MyAsset/Core/Damage/CharacterStatusEffects.cs)は、それぞれ攻撃値・防御値・被ダメージを増やす。付与元ごとの倍率 `(1 + 補正率) ^ 重複数` を掛け合わせてから値に適用する。たとえば攻撃力25なら、同じ付与元から40%を2回受けた場合も、異なる付与元から40%ずつ受けた場合も `25 × 1.4² = 49` になる。

倍率と軽減率は、小数点以下6桁までで元の単精度入力に戻せる最短の小数を使う。それで表せない値は入力の精度を保つ。攻撃20・防御10で技倍率1.8なら24、1.799999なら23。設定どおりに整数となる境界と、実際に端数がある場合を区別する。[計算の境界](../../Assets/Tests/EditMode/DamageCorCalcTests.cs)・[近接と飛翔体](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.DamageValues.cs)

### 2. 合計ダメージ

通常ガードの属性別カットは合計前に適用する。7属性は64ビット整数で合計し、1から `int.MaxValue` の範囲に収める。たとえば2属性が各15億なら合計は2,147,483,647になる。

ガード成功時を除き、属性合計に[状況補正](../../Assets/MyAsset/Core/Damage/SituationalBonusLogic.cs)の最大倍率を一つだけ適用する。既定はカウンター1.3倍、背面1.25倍、追撃1.2倍。追撃対象は怯み、ガード崩れ、行動状態の気絶、状態異常の `Stun`。重複しても追撃は一度だけ。正面から基準10の攻撃を受けると `Stun` 中は12、凍結単独では10。

次に被ダメージ倍率、技の軽減、アーマー破壊時の1.3倍を順に適用し、各段階で小数点以下を切り捨てる。技の軽減が複数あれば最大の軽減率を使う。10の60%軽減は4、90の1.3倍は117。HPは0で止まり、残りHP3への20ダメージは計算値 `totalDamage` が20、実際の減少量 `hpLost` が3になる。[被弾処理](../../Assets/MyAsset/Core/Damage/HitResolver.cs)・[発動時の攻撃強化と命中時の防御強化・軽減](../../Assets/Tests/PlayMode/DamageReceiver3DPlayTests.cs)

### 3. ガードダメージ計算

通常ガードでは[属性別カット計算](../../Assets/MyAsset/Core/Damage/DamageCalculator.cs)で防御力を反映した各属性のダメージに `1 - カット率` を掛け、小数点以下を切り捨ててから合計する。カット率の範囲は0〜1。鉄盾の物理60%カットで斬撃10なら4、斬撃11でも4、斬・打・刺各10なら計12になる。[鉄盾と致死判定](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.DamageValues.cs)。合計の下限は1で、その後に被ダメージ倍率と行動中の軽減が掛かる。ジャストガードのHPダメージは0。[スタミナ削りとジャストガードの回復](ParryGuardSystem.md) はこのHP計算とは独立している。

[受け値](../../Assets/MyAsset/Core/Guard/GuardJudgmentLogic.cs)は全員共通で0〜1の割合とし、通常ガード時の消費を `ガード削り × (1 − 受け値)` で求める。騎士はスタミナ、[シスターのバリア](SisterProgression.md)はMPで支払う。バリアで防いだときはこの消費だけをMPから引く。削り10・受け値0.7なら消費3。端数を残して残量と比較し、ガード崩れを防ぐ効果がなければ、残り3なら成功、2.99ならガード崩れとなる。ジャストガードは消費0。受け値は属性別HPカット、アーマー削り、防御不能時の被害、毒などの周期ダメージには使わない。[スタミナとMPの境界](../../Assets/Tests/EditMode/HitResolverTests.cs)

### 敵の弱点と攻撃属性の設定（#549）

- **AIが見る弱点**は [CharacterInfo](../../Assets/MyAsset/Core/ScriptableObjects/CharacterInfo.cs) の「属性防御力」で調整する。装備などを反映した各属性の防御力が0以下なら、[ActorCombatSummary](../../Assets/MyAsset/Core/DataContainer/ActorCombatSummary.cs) はその属性を弱点に含める。たとえば炎の防御力が0なら炎が弱点になり、1に上げると外れる。AIが狙う相手の条件は [TargetFilter.weakPoint](../../Assets/MyAsset/Core/AI/Core/TargetFilter.cs) で指定する。
- **技の攻撃属性**は [AttackInfo](../../Assets/MyAsset/Core/ScriptableObjects/AttackInfo.cs) の「ダメージ」にある `baseDamage` の各属性に正の値を入れて指定する。全属性0の技では「属性」の `attackElement` を使う。`CharacterInfo.baseAttack` は素体の攻撃力を設定する欄。

`CharacterInfo.weakPoint` と `CharacterInfo.attackElement` は旧データの保持用に残し、インスペクターから隠す。どちらも本編の判定には使われていない。`14f5a3e7` で追跡中の CharacterInfo アセット14件はいずれも両欄が0で、移行対象はない。[設定と判定の試験](../../Assets/Tests/EditMode/AIObservationContextTests.cs)

### 3D技の設定属性

通常の3D技では、正の `baseDamage` が一つでも設定された場合に技が使用する属性を明示したものとして扱う。各設定属性について、発動時の装備・成長反映後の攻撃力から素体の攻撃力を差し引いた補正を、技の設定値に一度だけ加える。明示した技の未設定属性は0とする。全属性が0の既存技は、全属性で従来の導出済み攻撃力を使う。固有技とその入力派生の例外は次項に示す。

`useEquipmentDamageSource` を有効にした3D技で正の基礎値を設定した場合は、各設定属性に参照元の攻撃補正を加える。Weapon は装備中の武器とコア、Shield は装備中の盾とコア、None はコアを直接加える。参照元が空欄ならその装備の補正は0。各装備の補正はDF-02と同じ式で、全装備と成長を反映した現在の能力値を使う。参照元以外の装備は直接の属性攻撃加算には入らない。全属性0または設定が無効なら前段の計算を使う。対象の防御と状態は命中時に読む。

#### 武器スキル入力と手動派生（#451）

[固有技を選んだ手](EquipmentSystem.md)を `ActionRequest.techniqueHand` として渡し、入力派生にも引き継ぐ。`useEquipmentDamageSource` の有無によらず、選んだ手とコアだけから直接の攻撃加算と命中時効果を取る。正の基礎値があればその属性だけを補正し、全属性が0なら素体の全属性に同じ手とコアの補正を加える。反対側の装備による6能力の上昇は、有効な装備なら他の行動と同様に反映する。両手持ちの筋力1.5倍は武器の攻撃加算に一度だけ適用する。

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

### 遠征での付与源（[#437](https://github.com/cushionA/Cave-Dungeon/issues/437)）

[遠征シーン](../../Assets/Scenes/ExpeditionMock3DScene.unity)と参照先の技・装備を対象に、効果の設定と実行経路を分けて確認する。

| 設定元 | 現在の設定 |
|---|---|
| シスターの連携 | 防御支援（4241）は防御倍率 1.4、攻撃支援（4242）は攻撃倍率 1.25。どちらも2秒、重複上限1。反射盾と連携ワープは専用処理を使う |
| 騎士の剣・坑道の弩・試作盾、探索・残り火のコア | 技や装備の命中時に付与する状態効果は未設定。装備中の能力値補正は時間制の状態効果とは別に管理する |
| 追尾弾・火輪、訓練相手・敵術師・ボス等の攻撃 | 状態効果の設定なし。火輪の炎ダメージだけでは火傷は発症しない |
| 火炎瓶（4102） | 消耗品の使用技を `Skill` として登録する。炎属性の範囲攻撃を沈黙中も使用でき、発動時に1個を消費する。火傷の設定はない |

以下の毒・火傷・行動制限などは、試験で技や装備に設定するか、対象へ直接付与する。これらを遠征で得られる武器や敵の能力として数えない。

### 付与・更新・解除

- 命中時は技と攻撃装備の設定を順に処理する。`Block` は通常ガードとジャストガードで不発、`Ignore` はガード結果を問わない。技の `JustGuard` はその技がジャストガードされたときだけ発動し、`Source` は技の使用者、`HitTarget` は防いだ相手。
- その後、[防御側の装備](EquipmentSystem.md#ジャストガード成功時の状態効果)の `JustGuard` を処理する。付与元は防御者。射手がすでに退場した場合も防御者への効果は有効で、同じ枠に登録された別の個体に反撃効果を渡さない。対象の免疫、耐性、即時付与・蓄積の処理は共通。
- 蓄積は現在の耐性を適用してから同じ対象・効果の合計を閾値と照合する。到達時に蓄積をリセットして発症する。盾または個別耐性で80%軽減した蓄積100なら、5回目で発症する。カット率・蓄積・周期ダメージは小数6桁までで元の単精度入力に戻せる最短の小数を使う。盾と耐性を合成した後も判定まで精度を保つ。33.3と66.7の合計は100に達し、実際に閾値を下回る値は切り上げない。[軽減と発症の境界](../../Assets/Tests/EditMode/StatusEffectDefenseStoreTests.cs)発症による耐性の自動上昇は実装されていない。
- [StatusEffectStore](../../Assets/MyAsset/Core/Damage/StatusEffectStore.cs) は同じ対象・効果・付与元への再付与で残り時間を更新し、指定上限まで重複数を増やす。周期の進み具合を引き継ぎ、期限までの回数分だけダメージを計上する。失効・解除後の再付与は1段階から始まる。
- 飛翔体から発症した毒などの周期被害には、[発射時の報酬の帰属](LevelUpSystem.md#レベルアップフロー)も記録する。即時付与では付与した攻撃、蓄積では閾値に達した攻撃の情報を使う。同じ対象・効果・付与元への再発症では周期被害の設定と帰属を一緒に更新する。飛翔体以外から付与した効果は、致死時の付与元の所属で判定する。
- `Tick` と `TickAll` は [SimulationTime](../../Assets/MyAsset/Core/Common/SimulationTime.cs) の共通境界判定を使う。経過時間と周期の端数を倍精度で積算し、期限を越えた時間は切り捨てる。固定間隔0.02秒で2秒の支援は100回、6秒の混乱は300回で終了し、10秒間・周期2秒の毒は期限ちょうどの5回目まで数える。
- 持続時間・周期・更新幅は、元の単精度値に戻せる場合だけミリ秒またはマイクロ秒単位の値として積算する。到達判定は入力と同じ単精度で比較する。周期0.3秒なら0.9秒を一度に進めても0.02秒ずつ45回に分けても3回、0.9秒の直前の単精度値では2回になる。
- [StatusEffectSystem](../../Assets/MyAsset/Core/Damage/StatusEffectSystem.cs) は同じ更新で失効する全員の明細・要約・戦闘陣営を反映してから通知する。通知中に世代交代した相手への旧通知と周期ダメージは破棄する。被害の消費が終わるまでシステムの更新には再入できない。
- 周期ごとに `tickDamage × 重複数` に前回の端数を加え、整数分だけHPを減らす。端数は同じ対象・効果・付与元の再付与時に引き継ぎ、解除・失効で破棄する。0.5の毒を4重で4周期受けると合計8、0.75の毒を2重で4周期なら1、2、1、2の合計6になる。[更新幅と端数の検証](../../Assets/Tests/EditMode/StatusEffectStoreBoundaryTests.cs)
- 周期ダメージは同じ効果行の複数回分を一つにまとめ、最初にHPが減る周期が早い行から適用する。更新開始からその周期までの残り時間を、到達判定と同じ単精度で比較する。同時なら発症順を使う。致死後の行は適用しない。長い更新で複数の行の周期が交互に来る場合も、通知と撃破の判定は行ごとの合計が単位になる。
- 沈黙・凍結・スタンは発症した時点の対象世代と実行IDを使って中断する。持続が固定間隔以下でも中断は有効。強制反応、表示専用の行動、発射済みの弾、失効後の新たな行動には引き継がない。
- 一時的な攻撃強化の解除後は装備中の補正だけが残り、装備を外すと素の値へ戻る。耐性装備の着脱で発症済みの効果や蓄積を消さない。

### 行動とダメージの確認範囲

| 効果 | 3D戦闘での扱い |
|---|---|
| 沈黙 | [ActionCatalog](../../Assets/MyAsset/Runtime/Combat/ActionCatalog.cs) は `AttackCategory.Magic` に `Cast` を付ける。弾の有無は発射形式に使う。火輪・追尾弾・シスターの支援は沈黙中に開始できず、坑道の弩は使用できる。火輪の詠唱中に沈黙すると発動前に中断する。技が明示した `Cast` も維持する |
| 凍結・スタン | 自発移動と行動開始を制限し、予備動作中の弩を中断する。落下と外力による移動は継続する。解除後は再び移動・射撃できる |
| 毒などの周期ダメージ | `tickDamage` と `tickInterval` を指定して発生させる。訓練相手ではHP、シスターではMPを減らす。[#317](https://github.com/cushionA/Cave-Dungeon/issues/317) のMPバリアは [#439](https://github.com/cushionA/Cave-Dungeon/issues/439) で常時ガードに対応。発症後の周期ダメージはガード判定を通さずにMPから引く。消滅中も残り時間は進み、周期ダメージの再適用は止まる |
| 麻痺 | 発症・失効を記録できる。固有の行動失敗判定は未接続 |
| 暗闇 | 発症・失効を記録できる。固有の視界・命中補正は未接続 |
| 呪い | 発症・失効を記録できる。固有の能力値・被ダメージ補正は未接続 |
| 混乱 | [惑わしのコア](ConfusionMagic.md) で敵雑兵だけを一時的に味方化する。敵の狙いと攻撃判定が切り替わり、失効・解除で元に戻る |

麻痺・暗闇・呪いは近接攻撃の命中先とダメージ、操作制限と補正値を比較している。発動率や倍率の設定は未決定。混乱は騎士に使っても操作と陣営は変わらない。

### 2D版と同じ部分・変わった部分

[2D版の比較元 5dc9fc85](https://github.com/cushionA/Cave-Dungeon/tree/5dc9fc85dd44431edbf7262812aeffff4181ffc3/Assets/MyAsset/Core/Damage) と照合すると、`StatusEffectStore`、`CharacterStatusEffects`、`StatusEffectApplicationLogic` の比較当時の実装は共通。現在の3D版は上記の期限処理と通知順に従う。15効果それぞれで閾値100に50を2回、持続2秒、上限2とした比較では、発症・失効・免疫・重複上限・個別解除と各倍率の結果が一致した。倍率用の試験値0.25では、減速は移動0.75倍、加速は移動1.25倍、攻撃強化・防御強化・弱体化はそれぞれ攻撃・防御・被ダメージが1.25倍になる。

- 3DではMND成長を発症閾値に反映し、遠征シーンの周期ダメージでシスターのMPバリアを参照する。
- 2Dの [ActionCatalog](https://github.com/cushionA/Cave-Dungeon/blob/5dc9fc85dd44431edbf7262812aeffff4181ffc3/Assets/MyAsset/Runtime/Combat/ActionCatalog.cs#L217) も飛翔体の有無で詠唱を分類していた。今回の変更で「沈黙中は魔法使用不可」という[共通仕様](Common_Section1.md)に合わせた。
- [混乱の専用処理](../../Assets/MyAsset/Core/AI/Confusion/ConfusionEffectProcessor.cs) は両版にある。2Dの敵・仲間AIには解除通知の購読があった。比較時点では状態異常の発症から専用処理を起動する経路が両版とも確認できなかった。3D遠征では共通ストアの発症と解除を戦闘所属に接続し、専用処理による二重の時間管理を避けた。

**確認用のPlayModeテスト**

[遠征シーンの連携と訓練相手](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.StatusEffects.cs)、
[火炎瓶の使用と威力](../../Assets/Tests/PlayMode/ExpeditionConsumablesMockScenePlayTests.cs)、
[技・装備・重複と解除](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.StatusEffects.cs)、
[耐性・免疫と飛翔体](../../Assets/Tests/PlayMode/StatusDefensePipelinePlayTests.cs)、
[移動制限と速度](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.MovementStatus.cs)、
[シスターの消滅・復帰](../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs)。

## 3Dのデータフロー

1. [ActionExecutionSystem](../../Assets/MyAsset/Core/Actions/ActionExecutionSystem.cs) は固定更新で予備動作から判定へ入る攻撃について、他の行動の経過を進めてから判定開始を通知する。[GameActionRuntime](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs) は `Active` の公開後に実行と世代を再確認し、有効なら命中判定または発射へ進む。
2. [DamageReceiver](../../Assets/MyAsset/Runtime/Combat/DamageReceiver.cs) は対象の世代・物理空間・陣営を照合し、行動中の効果とガードの経過を実行器から読む。[ジャストガード後の構え直し](ParryGuardSystem.md#ガード成立と復帰)には近接と飛翔体で同じ固定更新の時刻を使い、更新外は `Time.time` を使う。近接を弾いたときの削りは `HitResolution.attackerArmorBreak` として現行の攻撃者に通知前に適用する。防御者の `DamageResult.armorDamage` と `actionArmorDamage` には含めない。
3. [HitResolver](../../Assets/MyAsset/Core/Damage/HitResolver.cs) がガード、ダメージ、アーマー、被弾反応を解決する。生存中は反応の開始、技と装備の状態付与、混乱中の誤爆集計へ進む。シスターのバリアではMPを精算する。被害量の表示には実際に減った `hpLost`・`mpLost` と被弾時点の `defenderMaxHp` を使い、`totalDamage` の既存の用途と区別する。
4. 直接被弾と周期ダメージのどちらでも致死時は死亡を確定し、進行所有者が撃破を裁定する。元の世代が有効なら残存する状態効果を消去する。
5. [GameEvents](../../Assets/MyAsset/Core/GameManager/GameEvents.cs) が被弾を通知し、防御判定があればガード通知、致死なら世代付き死亡通知、互換の死亡通知へ進む。最後に同じ騎士・スロット・ロード世代なら経験値、レベル、通貨の変化を通知する。途中で交代した所有者に再裁定させない。

## 3Dの被弾反応（#432）

敵の死亡が確定した時点で移動用の `CharacterController` を止める。死亡姿勢を表示する本体は残る。固定更新でも生死と同期し、復活時や再利用前に死亡処理が無効化した身体だけを戻す。騎士やシスターには適用しない。

[HitResolver](../../Assets/MyAsset/Core/Damage/HitResolver.cs) では、攻撃力とモーション値から計算するHPダメージ、ガード時のスタミナ削り `guardDamage`、アーマー削り `armorBreakValue` を別々に扱う。[ガード判定](ParryGuardSystem.md) が成功した場合は通常の怯みと吹き飛びを防ぐ。ガードが崩れるとスーパーアーマーよりガード崩れを優先する。

[HpArmorLogic](../../Assets/MyAsset/Core/Damage/HpArmorLogic.cs) は行動アーマーから先に削り、余りで基礎アーマーを0まで削る。超過分は次の技に持ち越さない。両方の合計が正から0になった一撃だけ、HPダメージを1.3倍にして小数点以下を切り捨てる。

| 被弾前の状態 | 削り切る直前 | 削り切った一撃 | その後の追撃 |
|---|---|---|---|
| 基礎アーマーのみ | HPもアーマーも減る。怯まない | 残量0。被弾前に残っていたので怯まない | 0のまま受ければ怯む。吹き飛ばし力があれば吹き飛ぶ |
| 技の行動アーマーあり | 行動アーマーから減り、技は続く | 行動アーマーを失うと、基礎が残っていても技が中断する | 怯み中の追撃では基礎も0として扱う。同じ怯みを開始し直さない |
| スーパーアーマー中 | HPもアーマーも減る | 残量0でも技は続く | 効果中は怯まず、終了後は通常の判定に戻る |
| 無敵・起き上がり中 | 被弾を受け付けない | 削りなし | 効果終了後に通常の判定へ戻る |

ガード崩れ中の通常追撃はHPを減らし、元の1秒の拘束と残り時間を保つ。ガード崩れと怯みから吹き飛びには移行できる。`KnockbackImmunity` は吹き飛びを怯みに変換する。ガード崩れ中だけは元の拘束を維持する。着地後の起き上がりが終わると再入力できる。致死時は死亡処理が優先され、被弾反応やアーマー回復は始めない。

[遠征モックの被弾テスト](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.Defense.cs) では騎士と敵の役割を入れ替えて確認する。敵の基礎8に削り4、次に40を当てても消費は各4。次に付いた行動アーマー8は同じ削り4を一度耐え、二度目に怯む。[3D受信側テスト](../../Assets/Tests/PlayMode/DamageReceiver3DPlayTests.cs) では同一フレームの追撃、中断、吹き飛びと着地、再入力、死亡時の回復停止も扱う。

## 3Dのアーマー回復

[CharacterInfo.CreateRegistration](../../Assets/MyAsset/Core/ScriptableObjects/CharacterInfo.cs) が `armorRecoveryRate` と `armorRecoveryDelay` を登録データに入れ、[GameManagerCore](../../Assets/MyAsset/Core/GameManager/GameManagerCore.cs) が登録通知より前に `CharacterDefenseState` に書き込む。[CharacterActor3D](../../Assets/MyAsset/Runtime/Character/CharacterActor3D.cs) は `OnEnable` で登録できた個体の値を `Start` で読み直さない。無効化後に再び登録すると、その時点の設定を取り込む。[登録と再登録の試験](../../Assets/Tests/PlayMode/DamageReceiver3DPlayTests.cs)

ダメージを受けると回復待ちを設定し、固定tickで待ちが終わった次のtickから `armorRecoveryRate` 毎秒で基礎アーマーを回復する。上限は共有の `maxArmor` とする。怯み・ガード崩れ・気絶・吹き飛び・状態異常の `Stun` が重なった場合は、生存したまま最後の一つが終わった時点で `maxArmor` まで回復する。同じ固定更新内で最後の硬直が終わった直後に次の攻撃が当たる場合は、被弾による削りの前に全快させる。更新末に同じ終了を二度処理しない。状態異常は実際の行動状態を上書きしない。凍結単独では全快しない。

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
- 3Dでは [Element](../../Assets/MyAsset/Core/Common/Enums.cs) の斬撃・打撃・刺突・炎・雷・聖・闇の7属性を使い、攻撃・防御・ガード時のカット率を属性ごとに計算する。
- 無敵時間はデフォルト0.15秒（参考コード準拠）
