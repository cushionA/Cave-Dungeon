# System: EquipmentSystem
Section: 1 — MVP

## 責務
装備の装着・脱着管理、ステータス再計算、AbilityFlag管理、重量比率計算。装備変更時に全関連ステータスを再計算してSoAコンテナに書き戻す。

## 依存
- 入力: EquipmentDefinition（ScriptableObject）/ IEquippable、任意の IEquipmentStatsProvider、DataContainer
- 出力: EquipmentStatus更新、OnEquipmentChangedイベント、OnAbilityFlagsChangedイベント

## 実装済みの補正入力と再計算（2026-10-26）

装備の変更入口は `GameManager.Equipment`。遠征の装備選択には `EquipmentStore.ApplyLoadout`、単一枠を明示して着脱するときは `Equip / Unequip` を使う。能力の再導出・成長・恒久能力の正本は `GameManager.Stats` の `CharacterStatsSystem` と `CharacterStatCalculator.CalculateDerived`。旧 `EquipmentStore.Recalculate / GrantAbilityFlags` と `EquipmentStatCalculator.Calculate` は互換入口としてのみ委譲する。`GetHolder` は着脱操作を公開しない読取専用viewを返す。Weapon・Shield・Coreのうち現在有効なスロットから毎回再導出する。`IEquippable` だけを実装する既存装備は数値補正なしとして使用できる。数値補正を持つ装備は任意の `IEquipmentStatsProvider.StatModifiers` を供給し、`EquipmentDefinition` はInspectorの `_statModifiers` から供給する。各補正の初期値は0、ガード上書きは無効なので、既存アセットの数値は維持する。

`EquipmentStatModifiers` の入力は次のとおり。

| 入力 | 意味 |
|------|------|
| `attributes` | STR/DEX/INT/VIT/MND/ENDの加算・減算 |
| `attackBonus` / `defenseBonus` | キャラクター全体への7属性別攻防加算。技ごとの武器・盾の参照元選択とは別 |
| `strengthScaling` / `dexterityScaling` / `intelligenceScaling` | 当該装備の攻撃加算値に適用する係数。0なら能力スケーリングなし |
| `bonusHp` / `bonusMp` / `bonusStamina` / `bonusArmor` | 各最大値への明示的な加算・減算 |
| `overridesGuard` / `guardStats` | 片手は左手、両手は右手の定義で上書きする。空欄・未設定は素体、明示的な禁止は `GuardDirection.None` |

再計算の原本は `CharacterBaseStats`・`CharacterGrowth`・全装備（装着時の写し）。前回の導出結果へ差分を足し引きしない。

1. 最終6能力 = 基礎6能力 + 成長配分 + 有効装備の能力補正。装備3枠の能力補正と重量は正負を含めて `long` で合算し、各集計を `int` の範囲に収める。基礎・配分・装備集計の和も `long` で求める。
2. 最大HP = 基礎最大HP + (配分VIT + 装備VIT) × 既存の10 + 明示HP加算。最大MPも配分MND・装備MNDに既存の5を使用する。基礎VIT/MNDを重ねて加算しない。END等に未定義の倍率は追加しない。
3. 各装備の攻撃加算へ、既存式を拡張した `bonus × (1 + (STR係数×STR + DEX係数×DEX + INT係数×INT) / 100)` を適用し、素体攻撃へ合算する。装備の導出、攻撃発動、技の基礎値とも、係数ごとの積を `double` で合算し、`bonus × (100 + 合計補正率) / 100` を `int` の範囲に収めてゼロ方向に丸める。例えば加算100にSTRとDEXで合計5%なら、係数の数によらず105になる。防御は素体防御と全装備の防御加算を合算する。攻防は合算後の負値を0に制限する。
4. 現在HP/MP/SP/アーマー・位置を保持し、装備込みの最終上限に対して一度だけ制限する。上限を増やしても現在値は回復させず、死亡済みのHP0も復活させない。HPを持つキャラクターの最大HPは最低1とし、装備変更だけで死亡通知を迂回してHP0へ落とさない。
5. 攻撃・防御・ガードの利用値は `CombatStats` に一本化し、装備の6能力加算は `EquipmentStatus.attributeModifiers` へ保持する。`GetAttributes` は同じ加算を参照する。最大アーマーは `CharacterVitals.maxArmor` を正本とし、回復処理もそこを参照する。ガード時間や回復待ち時間は維持する。
6. 書き戻し後に装備・能力フラグ・ステータス変更を通知する。成長変更も同じ再計算経路へ通す。

状態効果の攻防倍率は従来どおり命中時に適用し、装備の導出値へ焼き込まない。重量の合計・能力フラグの反映は既存の共通入口で継続する。重量上限の算出、持ち方の性能差、技ごとの攻撃入力契約（DF-03）、装備選択UI・見た目の切り替えはこの数値反映とは別の接続項目。

### 複数枠の確定と再開時の現在量

武器変更で両手持ちから片手へ戻るとき、ロードで選択が変わるとき、装備欄を無効にするときは、武器・選択中の盾・コア・持ち方を一緒に決める。`ApplyLoadout` は変更枠の定義をすべて検証し、未変更の写しを保持する。最終的に有効な装備で上限・攻防・ガード・重量・フラグを一度だけ再計算し、現在量を制限する。HP100でHP−30の武器とHP＋30の盾が同時に有効なら100を維持する。盾の有効・無効だけの変更では着脱通知を出さない。[装備選択の試験](../../Assets/Tests/PlayMode/PlayerCombatLoadout3DPlayTests.cs)・[全枠と通知の試験](../../Assets/Tests/EditMode/EquipmentSnapshotTests.cs)

再開時の `Loaded` 購読で同じ騎士が再登録された場合、成長は新しい登録で反映する。セーブ地点は装備を同期し、ワールドの保存管理者、ロード世代、騎士、進行所有者と登録世代を再確認してから、保存時の現在量を新しい上限まで復元する。敗北後の再挑戦だけは最後にHPを全快する。[復元処理](../../Assets/MyAsset/Runtime/World/ExpeditionSavePoint3D.cs)・[再登録の試験](../../Assets/Tests/PlayMode/ExpeditionSavePointMockPlayTests.cs)

### 装着時の写し取りと着脱通知（#316）

`EquipmentHolder.Equip` は、装備の重量・能力フラグ・数値補正（`StatModifiers`）・命中時効果・ジャストガード成功時の効果を装着時に写し取る。再計算と攻撃の補正はこの写しを読み、定義（`EquipmentDefinition` など）を後から変えても、外すまで反映しない。変えた定義を反映するには、同じ装備を付け直す（`Equip` に同じ装備を渡すと、写しを取り直して `OnUnequip`→`OnEquip` を呼ぶ）。

`OnEquip` / `OnUnequip` は、スロットと写しを確定してから呼ぶ（前の装備の `OnUnequip`、新しい装備の `OnEquip` の順）。通知の中から同じ持ち主の装備を着脱する呼び出しと、その持ち主の登録解除は `InvalidOperationException` で拒否する。通知が例外で抜けても確定したスロットは戻さない。前の装備の `OnUnequip` が例外で抜けても、新しい装備の `OnEquip` は呼ぶ。`EquipmentStore` は能力値をスロットに合わせ、スロットが変わっていれば成功時と同じく `OnEquipmentChanged` を出してから例外を伝える（スロットが変わる前に拒否した場合は通知しない）。登録解除では、ある装備の `OnUnequip` が例外で抜けても残りのスロットを外し、最初の例外を伝える。`OnEquipmentChanged` などの通知を受けてからの着脱は、従来どおりできる。

`GameManagerCore` と `GameManager` は、着脱通知中の解除と観測中の行変更を、身体と世代の対応表に触れる前に拒否する。解除が始まった後に通知で失敗した場合は、残りの枠、SoA行、行動定義の参照も片付ける。`OnCharacterRemoved` を一度発行してから例外を伝え、同じキーで次の世代を登録できる状態にする。[登録・例外・数値の試験](../../Assets/Tests/EditMode/Integration_EquipmentRegistrationTests.cs)・[身体との対応の試験](../../Assets/Tests/PlayMode/CharacterStatRegistrationFlowTests.cs)

## 3D回避速度の重量補正

`CharacterInfo` の `dodgeWeightCapacity` に正の有限な容量、`dodgeSpeedByWeightRatio` に速度倍率のカーブを設定すると、3D騎士の回避開始時に `EquipmentStatus.totalWeight / dodgeWeightCapacity` をカーブへ渡す。1を超える比率もカーブに渡す。未設定または無効な値では従来の速度を使用する。速度は回避開始時の値を使い、回避時間、無敵、消費SP、キャンセルを維持する。既存のキャラ定義は従来の速度を使う。[回避速度の算出](../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialDodge.cs)

正の有限な基準容量を作者が指定すると、配分・装備によるSTRとENDの増減に個別係数を掛け、基準容量に加える。係数は有限の非負値で既定は0。算出した容量は0以上とし、総装備重量とともにSoAに保持する。比率は1で制限せず、容量0で重量があれば有限値の上限を使う。装備画面の能力値欄は同じ容量を表示し、新しく始まる3D回避は同じ比率をカーブに渡す。基準容量が未設定の場合は、既存のSoAの容量・比率を維持し、回避には従来の作者指定容量を使う。

`staminaRecoveryByWeightRatio` を設定した3Dの騎士は、同じSoAの重量比率を使用して回復中の増分だけにカーブ倍率を適用する。導出容量、カーブ、正の有限な評価値がそろわない場合は倍率1を使う。配分済みの回復率、消費後の待機、回避中の回復停止、現在のスタミナ上限は既存の処理を使う。

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| EquipmentStore / EquipmentHolder | 着脱・装着時の補正・有効な装備 | No |
| CharacterStatsSystem / CharacterStatCalculator | 持ち方の反映・能力値の再計算 | No |
| EquipmentStatus | 個体ごとの持ち方、重量、能力加算とフラグ | No |
| EquipmentDefinition | 武器・盾・コアの定義と武器・コア別の技 | No |
| PlayerCombatLoadoutSelection | 武器枠・盾・コア・魔法の選択と保存 | No |
| PlayerCombatLoadout3D | 騎士への装備反映、持ち替えの受付と技・構えの選択 | Yes |
| ExpeditionLoadoutPanel3D | 戦闘準備での装備変更と性能の表示 | Yes |

## 3D遠征の武器枠と盾

装備画面では武器 1・武器 2・盾・コア・連携の順で設定済みの枠を並べる。空き枠にも「＋」を表示する。枠を選ぶと、その下に対応する交換候補をアイコンで表示する。マウスを重ねるかフォーカスを移すと右の品名・絵・性能差が更新され、決定するまで現在の装備を維持する。[画面の見本](../ui/DESIGN.md)・[枠と操作の試験](../../Assets/Tests/PlayMode/ExpeditionPreparationTabs3DPlayTests.cs)

遠征メニューの「装備」で二つの武器枠を編集し、「この枠の武器を使う」で通常攻撃の武器を切り替える。所持する武器から選び、別枠にある品を選ぶと両枠の内容が入れ替わる。使用中の武器を空き枠に移した場合は、移動先の枠でその武器を使い続ける。使用中の枠を空にすると、もう一方に所持中の武器がある場合はそちらを使用する。攻撃・詠唱・ガードの実行中は、使用中の武器と盾の変更を受け付けない。

物理盾を設定した場合は「盾」に所持する装備を表示する。盾の装備定義から防御性能を共有値に反映し、表示用の子オブジェクトを設定した場合は騎士の登録世代と選択に合わせて表示する。片手持ちで盾を外すと騎士本人のガード設定を使う。二つの武器・使用中の枠・盾は同じスロットに保存し、武器が一つの旧スロットでは最初の枠に復元する。盾だけを変更した旧スロットでも[武器・コアの初期付与](ItemIdentity3D.md#現在の定義と参照)を続ける。旧魔法枠には新たに技を付与しない。[戦闘準備](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs)・[装備の反映](../../Assets/MyAsset/Runtime/Character/PlayerCombatLoadout3D.cs)・[装備の保存](../../Assets/MyAsset/Core/Inventory/PlayerCombatLoadoutSelection.cs)

遠征モックでは補給箱で試作盾と坑道の鉄盾を一つずつ入手し、「装備」の盾枠で選択する。試作盾は騎士のガード性能を引き継ぐ。鉄盾は武器技を優先し、重量4・前方ガード・物理60%軽減・炎雷聖闇30%軽減・受け値40%。両方の盾が試作用プレートを共用する。所持と選択は同じスロットから復元する。

[補給箱の受領記録](../../Assets/MyAsset/Core/Inventory/WorldItemCollection.cs)は配置と品目ごとに残る。追加前に開封した枠でも、同じ箱を調べると坑道の鉄盾、惑わしのコアのうち未受領の品を受け取れる。新規開始時に所持する惑わしのコアは、開封時に個数を増やさず受領済みにする。熾火のコアは旧品のID 4213を引き継ぐ。装備中の品や旧版のセーブに残る魔法枠はそのままで、売却済みの回復薬も補充しない。[既存の遠征を再開する試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.cs)

G／△の短押しで片手持ちと両手持ちを切り替える。0.35秒以上押して離すと、もう一方の武器枠に装備した武器へ持ち替える。攻撃・詠唱・ガードの実行中は切り替えられない。両手持ちでは選択した盾を保持したまま、その効果と表示を外し、片手持ちに戻すと再適用する。持ち方は現在の騎士の一時状態で、使用武器の変更・スロット復元・騎士の再登録で片手持ちに戻る。

### 持ち方ごとの参照先（#451）

右手が武器、左手が盾。`PlayerCombatLoadoutSelection.ShieldId` は保存する選択、`EquipmentHolder.SelectedShield` は所持を確認して装着した品、`EquipmentHolder.Shield` は今構えている品を表す。両手持ちで左手をしまっている間も、盾の選択を変更・解除できる。

スロット復元時は読み込んだ盾の選択を反映し、装備処理の無効化時は盾を外してから片手持ちに戻す。しまっていた旧盾の補正で現在HPなどが一時的な上限まで減ることを防ぐ。

| 状態 | ガード性能・構え | 固有技と直接加算する装備 |
|---|---|---|
| 片手、左手あり | 左手 | 左手＋コア。左手に技がなければ発動しない |
| 同じ盾で「武器技優先」 | 左手のまま | 右手＋コア |
| 片手、左手が空 | 左腕で構え、素体値を使う | 右手＋コア |
| 両手とも空 | 左腕で構え、素体値を使う | なし |
| 右手の武器を両手持ち | 右手の武器 | 右手＋コア |
| 片手に戻す | 現在選択中の左手。空なら素体 | 戻した盾の優先設定に従う |

参照先が `overridesGuard = false` なら素体の設定を一式使う。ジャストガードの発生待ちと持続時間もこの参照先の `guardStats` で指定する。片手の左手が空でも右手武器のガード性能は使わない。素体または有効な上書きの方向が `None` なら通常・ジャストガードとも不可。受け値・カット率が0でも方向が有効なら防げる。[方向・技中の防御・ガード崩れ](ParryGuardSystem.md)

| 処理 | 参照する値 | 更新の時点 |
|---|---|---|
| 6能力・7属性の攻防・状態異常耐性・各最大値・重量と容量・装備フラグ | 素体、成長、右手、片手時の左手、コア。固有・恒久フラグは別途合成 | 装着・解除、持ち方変更、成長・恒久能力更新、再登録時に再導出し、書き戻してから通知。現在量は上限までに制限し回復させない |
| 回避・スタミナ回復 | 有効装備の重量と容量から速度倍率を決定 | 回避は開始時、回復は回復量の計算時。攻撃速度は維持 |
| 弱・強・ガード攻撃 | 右手の武器とコア、持ち方で技を選ぶ。ガード攻撃は有効な盾とガード行動が必要 | 入力時。属性加算は技の設定に従う |
| 固有技・手動の弱強派生 | 選んだ手とコア。派生には元の手を引き継ぐ。技倍率・溜め・削り・消費は各技の定義 | 行動開始時に手・命中時効果を固定し、成立した段の消費を精算。攻撃判定開始時に能力・攻撃補正・攻撃側状態倍率を捕捉 |
| 魔法を伴う強攻撃 | 武器に設定された近接技と追加弾 | 技ごとに知力補正を設定し、追加弾のMPは発射時に消費 |
| 被弾 | 現在の防御・耐性、上表のガード設定、技の防御時間と方向 | 命中時に判定。戦闘準備の現在のガード欄も同じ `CombatValues.guardStats` を読む |

持ち替えを受け付けると、盾の数値・重量・フラグ・命中時効果をまとめて切り替える。片手に戻すと装着時の値が一度だけ復帰する。武器枠の切り替え、装備変更、ロードで古い予約を破棄し、拒否された持ち替えでは進行中の行動と予約を維持する。コアを外すと武器本来の技に戻る。[入力から被弾までの実測](ExpeditionCombatMeasurements.md)

両手持ちの間は、武器の攻撃力の能力値補正で STR を 1.5 倍（端数切り捨て）として計算する。共有値の攻撃力と、技の基礎値に武器の補正を足す攻撃の両方に効く。盾・コアの補正、技そのものの能力値係数、画面に出す能力値は変えない。攻撃速度はモーションの設定に従い、持ち方や重量では変えない（[#311](https://github.com/cushionA/Cave-Dungeon/issues/311)）。[計算](../../Assets/MyAsset/Core/LevelUp/CharacterStatCalculator.cs)・[切り替え](../../Assets/MyAsset/Core/LevelUp/CharacterStatsSystem.cs)

### ジャストガード成功時の状態効果

[装備定義](../../Assets/MyAsset/Core/ScriptableObjects/EquipmentDefinition.cs) の `On Hit Status Effects` で発動条件（`guardRule`）を「ジャストガード成功時」（`JustGuard`）にする。例として、`AttackUp` の効果定義を指定し、`Immediate` と `Source` を選ぶと、弾いた装備者自身の攻撃力が上がる。攻撃者に弱体化を返すには `Weakness` と `HitTarget` を選ぶ。倍率、持続時間、重複上限は既存の効果定義に従う。

[装備の効果](../../Assets/MyAsset/Core/Equipment/EquipmentHolder.cs)は装着時に発動条件で分ける。ジャストガードが成立すると、片手持ちなら盾、両手持ちなら武器の効果に続き、コアの効果を一度ずつ適用する。片手で盾が空ならコアだけを使う。発動は弾くたびに判定し、[成功後の2秒間](ParryGuardSystem.md#ガード成立と復帰)と効果自体の持続時間は別々に管理する。通常ガード、ガード崩れ、ガード入力だけでは発動しない。自分の攻撃や飛翔体の命中効果にも含めない。

### 魔法を使える武器

遠征では武器定義の `WeaponActions` に専用の強攻撃、二段目、構えからの弱・強を設定する。旧セーブの魔法枠は保持し、遠征の技選択には使用しない。

[光波剣](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionLightwaveSword.asset)（4204）と[炎の魔導書](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionGrimoire.asset)（4205）は初期所持品。既存のセーブでも商人からそれぞれ10で購入できる。試作盾を使う場合は両手持ちにすると武器の構えが使える。[各武器の魔法](MagicSystem.md)

### 3Dの武器とコアで決まる技

[EquipmentDefinition](../../Assets/MyAsset/Core/ScriptableObjects/EquipmentDefinition.cs) の武器に弱攻撃の列、強攻撃、固有技、ガード攻撃を設定できる。弱攻撃の列を設定しなければ既存の装備候補の攻撃を使う。コア別の設定は装着中のコア定義と一致した最初の組を採用する。その組で設定した技だけを置換し、共通設定を触らずに技を追加できる。武器とコアのID、能力値補正、装備枠はそのまま維持する。交換後の入力から新しい組を使い、発動済みの技の判定は開始時の定義に従う。

技ごとの優先順は次のとおり。上にある項目で指定がなければ、下の項目へ進む。弱攻撃は列をまとめて入れ替える。列が空の場合は下の列を使う。ルールの検証は[持ち方とコアの組み合わせ](../../Assets/Tests/EditMode/WeaponGripActionTests.cs)を参照。

1. 両手で、かつ装着中のコアに一致する行の `twoHandedActions`
2. 装着中のコアに一致する行の `actions`
3. 両手のときの武器の `_twoHandedActions`
4. 武器の基本の `_weaponActions`

武器スキル（Shift＋右クリック／L2）では、片手持ちで有効な盾があればその盾の技を使う。盾の「武器技優先」を有効にした場合、盾を外した場合、両手持ちで盾が無効な場合は武器の固有技を選ぶ。優先設定がない盾の技が空欄なら発動しない。

戦闘準備の武器・コア・盾のページは、現在のガードに使う手・方向・受け値・属性別カット率と、現在使える固有技の名前、消費MP、消費スタミナ、溜めの可否を表示する。技がない場合は「なし」と表示する。武器の消費スタミナには、装着中のコアで決まる弱攻撃の初段を使う。武器技を優先する盾にはその旨を表示する。

固有技の発動後に弱・強で派生する場合は、選ばれた固有技の `transitions` に `LightAttackInput` または `HeavyAttackInput` を設定し、`signalId` は 0、`onCompletion` は有効、`next` は派生先の3D攻撃にする。戦闘準備に弱派生・強派生の技名と追加消費を表示する。攻撃判定中または後隙に、経過時間・命中条件を満たした最初の一入力だけを受け付ける。ガードを離しても入力できる。元の固有技が自然終了した後に次の技を開始し、開始できたときだけ派生先の消費を支払う。派生先は追加入力時の正面を基準に踏み込む。手動の地上近接派生も、ロックせずに[左スティックで向き直る](InputSystem.md#ロックせずに振り向く)ことができる。自動遷移は対象外。設定のない技では従来の操作を維持する。

完了時は `transitions` の先頭から条件を満たす一つを実行する。追加入力がなかった場合に使う無条件の自動遷移は、弱・強の入力派生より後に置く。派生が確定してから次の技が始まるまで、追加の弱・強入力で技を上書きできない。

武器・コア・有効な盾・持ち方が変わると、未発動の武器入力、連撃、固有技の派生予約を破棄する。防御性能の定義を共有する別の盾への交換や、独立した行動になる派生（`detached`）でも同様に扱う。進行中の攻撃は元の定義を使い続ける。装備変更が拒否された場合は元の予約も維持する。セーブ再開時は保存された武器とコアからもう一度技を選ぶ。組み合わせの変更、派生先、消費、命中、セーブ再開の検証には[テスト用装備](../../Assets/Tests/PlayMode/PlayerCombatLoadout3DPlayTests.cs)を用いる。遠征では[実際の装備と入力](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Ember.cs)も照合する。

### 遠征での相性と成長（[#435](https://github.com/cushionA/Cave-Dungeon/issues/435)）

[騎士の剣](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionSwordEquipment.asset)に残り火のコアまたは熾火のコアを合わせると、初段と固有技が変わる。コアの詳細には手持ちの武器との組み合わせ、戦闘準備の先頭には盾と持ち方を反映した現在の固有技が表示される。

| 組み合わせ | 初段 | 盾を外すか、両手持ちか、坑道の鉄盾で使える武器技 |
| --- | --- | --- |
| 騎士の剣 × 探索 | 弱攻撃・一段 | 踏み込み斬り |
| 騎士の剣 × 残り火／熾火 | 逆方向に振り返す「残り火の一閃」。威力、削り、消費、時間は通常初段と同じ | [火走り](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionEmberTechnique.asset)。判定中か後隙に弱で返し斬り、強で火断ち |
| 坑道の弩 × 全コア | 弩の通常射撃 | なし |
| 坑道の重弩 × 熾火以外 | 一体を貫通する通常射撃 | なし |
| 坑道の重弩 × 熾火 | 一体を貫通する通常射撃 | [三連火矢](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionCinderVolley.asset)。時間差で三発を放ち、初弾の直撃時に周囲も巻き込む |

剣と熾火のコアを両手で使うと、弱三段目が「火断ち」、強が[熾火の崩し](../../Assets/MyAsset/Data/PLACEHOLDER_ExpeditionCinderHeavy.asset)に変わる。初段と二段目は片手と同じ。火断ちは火走りから強を入れた場合と同じ技を参照する。熾火の崩しは通常の強と同じ動きを使い、踏み込みと消費、削りを変える。専用の設定は熾火のコアの行だけに置いた。武器またはコアを選ぶと両手で変わる技を確認できる。ロードはこれまでと同じく片手から始まる。

片手で試作盾を持つと盾打撃を優先する。残り火は知力+4・炎+6・最大MP+5。補給箱の熾火は知力+4を含む最終知力に応じて炎が伸び、最大MPの加算はない。補給箱の小火輪は遠くまで届く火輪に比べ、近距離で速く発動してMPを多く使う。補給箱の癒やしの矢は傷ついた味方を追尾する。初期の弩は技量、地面で拾う重弩は筋力と両手持ちで威力が上がる。重弩と鉄盾の重さは回避速度を落とす。[入力と数値](ExpeditionCombatMeasurements.md)を参照。

2D試作 `5dc9fc85` と3Dの保存対象は所持品、装備ID、キャラの配分。装備個体ごとの強化段階は保存しない。旧版で使われた具体的な組み合わせ表は確認できていないため、火走り、三連火矢や各拾得品の性能は今回の試作用に決めた。

## インタフェース

| 処理 | 入口と参照値 |
|---|---|
| 装備の選択と保存 | `PlayerCombatLoadoutSelection` が武器枠・盾・コアの所持品IDを保持する。盾とコアは `k_EmptyItem` で解除できる |
| 着脱 | `EquipmentStore.ApplyLoadout / Equip / Unequip` が装着時の補正を更新し、`CharacterStatsSystem.Recalculate` で反映する |
| 持ち替え | `PlayerCombatLoadout3D.TrySwitchGrip` が受付を判定し、`CharacterStatsSystem.SetGripMode` が持ち方と有効な装備を一度に反映する |
| 選択中と有効な盾 | `EquipmentStore.GetHolder(ownerHash).SelectedShield` は選択中の盾。`Shield` は両手持ちの間だけ空になる。持ち替えでは着脱通知を繰り返さない |
| 実際の防御性能 | `GetCombatValues(ownerHash).guardStats` を被弾判定と戦闘準備の表示で共有する |
| 固有技とガード攻撃 | `PlayerCombatLoadout3D.ResolveTechnique / ResolveGuardAttack` で有効な装備と技を確認する |
| 持ち方・重量 | `GetEquipmentStatus(ownerHash)` の `gripMode`、`totalWeight`、`weightRatio` |

## データフロー
```
装備変更要求 → EquipmentStore.ApplyLoadout / Equip / Unequip
    ↓
1. 変更枠の検証・写し取りを済ませ、全スロットと持ち方を確定
2. 攻撃力再計算（武器基礎値 + スケーリング(能力値)）
3. 属性防御を再計算し、持ち方に対応したガード性能を別に選択する
4. 重量比率再計算（有効装備重量 / 最大重量）
5. 有効装備の能力フラグと固有・恒久能力を合成
6. 現在量を最終上限で制限してSoAへ書き戻し、変更枠の OnUnequip → OnEquip を呼ぶ
7. 武器 → コア → 盾の順で変更枠の OnEquipmentChanged、フラグ変化時は OnAbilityFlagsChanged を通知
8. OnCharacterStatsChanged を通知
9. 3Dの装備表示を同期（武器・盾の表示先と構え）
```

## 装備変更アニメーション

### 3Dの待機・歩行・ガード

[騎士の装備欄](../../Assets/MyAsset/Runtime/Character/PlayerCombatLoadout3D.cs)に、その身体で使うクリップを登録する。武器の能力値を別の身体で共有しても、骨格やオブジェクトの階層が異なる場合は、それぞれの身体に合うクリップを指定できる。

1. `PlayerCombatLoadout3D.baseStance` の `idle`、`walk`、`guard` に、基本のAnimator Controllerが使う元のクリップを指定する。クリップの参照が置換の単位になる。別々に差し替えたい状態には、それぞれ異なる元クリップを割り当てる。
2. 武器欄の `oneHandedStance` と `twoHandedStance` に、持ち方ごとのクリップを指定する。空欄は基本に戻る。両手の空欄には片手の設定を引き継がない。
3. 盾欄の `stance` は片手で盾を装備している間に限り、指定した動作だけを武器より優先する。ガードだけ指定すれば、待機と歩行は武器の設定を維持する。盾を外すか両手にすると盾の指定が消える。

[個体ごとの差し替え](../../Assets/MyAsset/Runtime/Animation/EquipmentStance3D.cs)は元のControllerを共有したまま、変更があるときにだけ専用の `AnimatorOverrideController` を用意する。変更したクリップはまとめて適用する。技の再生中は差し替えを保留し、再生終了後に表示中の武器に合わせる。無効化時には元のControllerに戻す。セーブにクリップは保存しない。読込時は片手と復元した武器・盾の組み合わせから選び直す。

| 遠征での比較 | 待機・歩行 | ガード |
| --- | --- | --- |
| 騎士の剣を片手で持ち左手が空、または両手とも空 | 基本 | 空いた左腕を胸の前に出す。剣は右手だけで持ち、剣先を右肩の外側に上げる |
| 騎士の剣を両手で持つ | 両手を柄に寄せる | 剣を高く上げる |
| 坑道の弩・重弩を片手で持つ | 右腕で弩を持ち、左腕は自由に動く | 基本 |
| 坑道の弩・重弩を両手で持つ | 左手で銃床を支える | 両腕で弩を上げる |
| 片手と試作盾・坑道の鉄盾 | 武器の設定 | 試作盾は胸の前、鉄盾は左腕を高く上げて構える |

試作盾と鉄盾は同じ仮モデルを使う。ガード中は左腕に加え、子の `Practice shield` の位置と回転もクリップで指定し、握り手の前で盾の面を相手に向ける。ガードを解くと元の位置と向きに戻る。

[試作シーンでの試験](../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Stances.cs)では、遷移後のクリップ、手の位置と盾の向き、攻撃中の装備変更、片手への復帰、盾の復元を確認する。攻撃別の動作、溜め、回避、空中、被弾や戦闘判定の時間はこの設定では変更しない。

### コア装備変更
3Dでは、対応する武器の技と一緒にモーションを選ぶ。相性の設定がない組み合わせは通常のクリップを使う。

## EquipmentStatus（SoA構造体）
```csharp
public struct EquipmentStatus
{
    // 装備参照（ScriptableObjectへのindex or ID）
    public int weaponId;
    public int shieldId;
    public int coreId;
    public GripMode gripMode;

    // 攻撃・防御・ガードの導出値はCombatStatsに保持する。
    public AbilityFlag activeFlags;        // 全装備の合算フラグ
    public float weightRatio;              // 重量比率 (0.0~1.0+)
    public int totalWeight;
    public int maxWeightCapacity;
    // ジャストガードの発生待ち・持続時間は CombatStats.guardStats を参照する。
}
```

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| 装備装着・脱着 | スロット管理と検証（必要能力値チェック） | EditMode | High |
| 攻撃力スケーリング計算 | 基礎値 + AnimationCurve(能力値) | EditMode | High |
| 重量比率計算 | totalWeight / maxCapacity(STR, END依存) | EditMode | High |
| 性能倍率算出 | weightRatio → AnimationCurve → 各性能倍率 | EditMode | High |
| AbilityFlag合算 | 武器+盾+コア+コンビネーション効果 | EditMode | High |
| 持ち替え（GripMode切替） | OneHanded⇔TwoHanded、スキル参照先変更 | EditMode | Medium |
| スキル優先判定 | GripMode+shield.weaponArts → SkillSource | EditMode | Medium |
| コンビネーション効果 | 装備組み合わせボーナス判定 | EditMode | Medium |
| アニメーション切替 | 武器・持ち方・盾に応じた待機・歩行・ガードの選択 | PlayMode | High |
| 盾スプライト切替 | 盾変更時のビジュアル差し替え | PlayMode | Medium |

## 空の装備枠

空き枠の重量・能力加算・命中時効果はゼロ。インベントリに素手アイテムは追加しない。左手が空なら盾のモデルを隠し、片手の基本ガードで左腕を上げる。両手とも空のときも素体のガード性能を使える。

## 設計メモ
- 装備変更は頻繁ではないので、変更時に全再計算しても問題なし
- 重量性能カーブはAnimationCurveで設定（Common_Section1 §5参照）
- コンビネーション効果は線形走査（データ量が少ないため十分高速）
- 必要能力値を満たさない装備も装着可能だが、大幅なペナルティ（攻撃力半減等）
