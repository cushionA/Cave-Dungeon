# 3D試作ステージのモデル一覧

花畑の道と大樹が開始地点。悪魔の家を拠点にして、洞窟の遠征跡からボス広間を経て最下層まで進む。

区画の雰囲気とキャラクターの外観は[コンセプト集](concept.md)を参照。制作前に[所持済みアセットの候補](#所持済みアセットの候補)を確認し、追加分と進捗は[追加制作リスト](#追加制作リスト)で管理する。

## キャラクター

- **悪魔の商人**　黒い鳥頭、スーツ、黒い羽根の翼一対。胴体と左右の翼を動かせる既存のリグを使う。
- **プレイヤーの骸骨騎士とシスター**　既存のリグ済みモデルを使う。騎士には制作済みの剣と盾を取り付ける。
- **[第一層の亡霊騎士](#第一層の亡霊騎士)**　寄生兵と同じ兜と鎧を着た元遠征隊員。両脚は人間の姿のまま。腰に剣を納め、胸に手を当ててから相手へ手を差し出す。
- **[初代聖女](#初代聖女)**　シスターと同じ蜂蜜色の髪と淡い青の瞳。修道服の裾とヴェールに長い年月の傷みが残る。身長160cmで、[骸骨騎士より20cm低い](stage-models/FirstSaint/Previews/Height.png)。
- **[ゴブリン工兵と工兵長](goblin-engineer-v2.png)**　横に張った大きな耳、低い鼻先、横長の口と牙、縦に細い瞳。くすんだ青緑の作業着と赤い首巻き、真鍮のゴーグルが目印。工兵長だけ背負い道具を付ける。

## エネミー

- **寄生騎士ボス**　顔全体を覆う兜、泥と血で汚れた金装飾の鎧、三段に広がる三対の虫の羽。サソリ尾は伸ばすと全身の約3倍。根元から自然に細くなり、先端の鉤針は厚みを持たせて鋭く絞る。溜めから前方への長射程の突きに使う。
- **寄生騎士2種**　左脚が虫に置き換わったサーベル騎士と、槍盾騎士。どちらも伸ばすと身長の約2倍あるサソリ尾と太い鉤針を付ける。サーベル騎士は細い尾を低く流し、槍盾騎士は太い尾を持ち上げる。鎧には同じ遠征隊の紋章を使う。
- **地上の虫2種**　低く速い洞窟甲虫と、鋏・尾が突き出たサソリ型。脚・鋏・尾を動かせる形状にする。
- **飛行する羽虫**　洞窟に棲む中型の羽虫。胴体から透けた翅を分け、飛行中のシルエットを地上種と区別できる形にする。
- **寄生射手**　頭部に虫が覆いかぶさった元遠征隊員。Tポーズの本体と弓を分ける。
- **壁に張り付く虫**　腹面が岩に付く扁平な体と外側に開く脚。頭の射出口を壁から剥がす方向に向け、遠隔攻撃時のシルエットを出す。
- **死者のなれ果て**　最下層の泥に沈んだ装備を着た、前かがみの元遠征隊員。

## 環境物

| 区画 | 既製アセット・制作済みモデルの利用方針 |
|---|---|
| 花畑の開始地点 | 大樹と根、草花、地面や道などの自然物には既製アセットを使う。[眠る騎士の配置例](stage-models/previews/06-sleeping-knight-under-tree.png)のように背を預けられ、立ち上がる足元が空く木を選ぶ。納品済みの大樹・道・花株は配置確認用に残す。 |
| 拠点の悪魔の家 | [所持素材3組](#悪魔の洋館と商店)と[商店の小物](#悪魔の商店)を組み合わせて、前庭、玄関ホール、大階段、二階回廊、シスターさんの寝室、地下書庫を歩けるUnityシーンを制作。 |
| 遠征跡からボス広間 | 制作済みの層状の岩壁、岩棚・床、石のアーチ、石橋、遠征隊の旗を使う。 |
| 最下層 | 制作済みの水たまりの縁、虫の卵の群れ、割れた盾・骨・瓦礫の塊を使う。 |

## 所持済みアセットの候補

2026年12月20日に手元の購入履歴で以下の17件の商品IDを照合した。名称からUnity Asset Storeの商品ページを開ける。悪魔の家では廃病院、修道院、Dungeon の3件を使用。

同日、ステージ制作と地下室用に11件（約13.5 GiB）を取得し、収録ファイルを確認した。制作PCでは一括取得したパッケージを `D:\UnityAssetStoreCache\Asset Store-5.x` に保管し、各プロジェクトには使用する部材だけを取り込む。下表の「取得済み」はローカルキャッシュにあるもの。街並みの2件とモンスターの2件は今回の取得対象外。

### 悪魔の洋館と商店

玄関から吹き抜けと左右に分かれる階段を見せ、暖かな窓明かり、濃い木材、えんじの布、金の鳥紋章で店を見分けられるようにした。歩行確認用の身長は180cm、目線は床から約166cm。騎士と初代聖女の実モデルを並べての確認は未実施。既存の小屋は比較用に残す。

| アセット | 用途と確認点 |
|---|---|
| [Abandoned Psychiatric Hospital](https://assetstore.unity.com/packages/3d/environments/urban/abandoned-psychiatric-hospital-188270) | 角石、軒飾り、梁、柱、腰壁、飾り棚、本、寝室のマットレスに使用。モデル8点とテクスチャ3点。 |
| [Colonial Convent Church Environment](https://assetstore.unity.com/packages/3d/environments/historic/colonial-convent-church-environment-282868) | 玄関アーチ、列柱、外壁、窓、カーテン、前庭の門、塀、敷石、ベンチ、椅子などに使用。モデル15点とテクスチャ8点。 |
| [Mega Fantasy Props Pack](https://assetstore.unity.com/packages/3d/environments/fantasy/mega-fantasy-props-pack-87811) | 取得済み。`Barrels`、`Boxes`、`Three firewoods` を野営地や倉庫の背景に使える。 |
| [Blacksmith's Forge](https://assetstore.unity.com/packages/3d/environments/fantasy/blacksmith-s-forge-17785) | 取得済み。石床、作業台、金床、ふいごを収録。今回の地下室は書庫にしたため未使用。 |
| [Medieval Town Exteriors](https://assetstore.unity.com/packages/3d/environments/fantasy/medieval-town-exteriors-27026) | 屋敷の外構や道沿いの建物。遠景用の外観と、近くで使う木箱・樽を分けて選ぶ。 |
| [Medieval Fantasy Town Village Environment - Demo Scenes](https://assetstore.unity.com/packages/3d/environments/fantasy/medieval-fantasy-town-village-environment-demo-scenes-280621) | 街並みや入口の構図の参考。デモに含まれるモデルと必要な別パッケージを確認。 |

### 洞窟と遠征跡

| アセット | 用途と確認点 |
|---|---|
| [Fantasy Dungeon ( Fantasy )](https://assetstore.unity.com/packages/3d/environments/fantasy/fantasy-dungeon-fantasy-267027) | 取得済み。洞窟の遺跡には `SM_Arch_Broken01`、`SM_Bridge_Arch`、`SM_Pillar03_Broken01` が候補。 |
| [Dungeon : Dungeons](https://assetstore.unity.com/packages/3d/environments/dungeons/dungeon-dungeons-115219) | 取得済み。悪魔の家の地下室に石床、階段、アーチ壁、天井、柱、門、旗、樽を使用。元モデル4点とテクスチャ6点。洞窟の通路にも流用できる。 |
| [Dwarven Dungeon (Throne Room)](https://assetstore.unity.com/packages/3d/environments/fantasy/dwarven-dungeon-throne-room-272234) | 取得済み。`SM_Throne`、`SM_BossRoomColumn`、`SM_BossRoomStairs` を広間の奥に寄せ、尾の予備動作が見えるよう中央を空ける案。 |
| [The Aftermath Environment (Medieval, Village)](https://assetstore.unity.com/packages/3d/environments/historic/the-aftermath-environment-medieval-village-283315) | 取得済み。遠征跡の破損壁 `SM_Destroyed_Wall_A`、瓦礫 `SM_Brick_Debris_Pile_A`、木箱 `SM_Crate_A_01` が候補。 |
| [Make Your Fantasy Game - Lite](https://assetstore.unity.com/packages/3d/environments/fantasy/make-your-fantasy-game-lite-8312) | 取得済み。`Coffin01`、`Gravestone01`、`Tomb01_a` など。亡霊騎士の周囲や追悼の場所の候補。 |
| [Shatter Stone: Starter Pack](https://assetstore.unity.com/packages/3d/props/shatter-stone-starter-pack-274477) | 取得済み。坑道向けに `Pickaxe`、`PyriteOre`、`PyriteOre_Pieces` を収録。破壊判定とドロップはゲーム側に合わせる。 |
| [Dragon Skeleton - Fantasy RPG](https://assetstore.unity.com/packages/3d/characters/creatures/dragon-skeleton-fantasy-rpg-59119) | 取得済み。`Bone Dragon v2` はキャラクター用のプレハブ。最下層の目印にする場合は静止姿勢と通行幅を確認。 |

### 開始地点と自然

| アセット | 用途と確認点 |
|---|---|
| [Low Poly Environment - Nature Free](https://assetstore.unity.com/packages/3d/environments/low-poly-environment-nature-free-lowpoly-medieval-fantasy-series-187052) | 取得済み。花畑用の `PT_Poppy_02`、草、松、果樹、岩、木橋を収録。大樹は騎士の背と根の干渉や立ち上がりに必要な空間を確認。 |
| [Viking Village](https://assetstore.unity.com/packages/3d/environments/viking-village-3d-sample-project-29140) | 取得済み。草地の `Meadow_Grass_01_Var1_Prefab`、シダ、低木、木造物、水辺を収録。サンプルの設定は分けて扱う。 |

### モンスターの動作確認

| アセット | 用途と確認点 |
|---|---|
| [GOLEM](https://assetstore.unity.com/packages/3d/characters/humanoids/fantasy/golem-3620) | 大型地上敵の移動・近接攻撃・怯みの試験候補。骨格と攻撃の当たり位置を確認。 |
| [Irval the Wyvern](https://assetstore.unity.com/packages/3d/characters/creatures/irval-the-wyvern-136677) | 飛行・着地・急降下の試験候補。付属モーションとゲーム側の移動制御を切り分ける。 |

## 追加制作リスト

地形と灯りは[洞窟の断面図](cave-overview.png)、水の流れと岸の漂着物は[最下層の探索視点](cave-depths-v2.png)を参照。店は悪魔の家に置き、断面図の店先は内装と照明の参考にする。

チェック済みの項目はモデル制作済み。地形と装飾は[洞窟の追加パック](#洞窟の追加パック)、挙動の確認用には[工兵と工兵長](#工兵と工兵長)と[戦闘と探索の小物](#戦闘と探索の小物)を用意した。シーン配置とゲーム内の動作確認は別途行う。

### 先に作る地形と通路

- [x] **洞窟口と天井**　外光が入る岩の開口部、張り出した岩天井、長短の鍾乳石。天井を分割し、広間の上にも光の抜け穴を作れるようにする。
  `Mouth`、`Overhang`、`Stalactites`
- [x] **岩壁の角と崖面**　既存の直線壁につなぐ内角・外角、橋の下まで伸びる縦長の岩壁、継ぎ目を隠す大小の崩落岩。
  `InnerCorner`、`OuterCorner`、`Cliff`、`Rubble`、`Boulder`、`Outcrop`
- [x] **岩棚の曲がりと分岐**　直線の岩棚につなぐ曲がり角、道が分かれる広い足場、はしごの乗り降りに使える端部。水際の乾いた道にも使う。
  `Bend90`、`Junction`、`LadderLanding`
- [x] **石橋の両端と下部**　既存の橋床に合わせる石の欄干、親柱、下に水を通す石組みのアーチ。
  `BridgeRails`、`BridgeVault`
- [x] **ボス広間の床と外周**　平らな中央床、円弧状の縁石、内側に反る牙のような岩柱と折れた岩柱。尾の突きが約6.1m届くため、中央床は継ぎ足して回避の余地を取れる形にする。
  `ArenaFloor`、`ArenaRim`、`Rib`、`BrokenRib`
- [x] **最下層への下り道**　崖沿いに回り込む斜面、短い石段、踊り場。広間の出口から水際の岩棚までつなぐ。
  `DescendingBend`、`Ramp`、`Stairs`

### 区画ごとの目印と小物

- [x] **悪魔の家**　棚の上に垂らす赤い天幕と金縁のカウンター掛け。入口と同じ鳥の紋章を入れる。
  `ShopValance`、`RavenRunner`
- [x] **シスターさんの寝室**　廃病院のマットレスに木枠、枕、白い寝具、星の刺繍を入れた青紫の布を合わせた。[二階の寝室](stage-models/RavenManor/Previews/Bedroom.png)を回廊に接続済み。
- [x] **地下書庫**　商店側の[アーチ](stage-models/RavenManor/Previews/VaultEntry.png)から[地下室](stage-models/RavenManor/Previews/Vault.png)へ往復できる。[本棚](stage-models/RavenManor/Previews/Archive.png)と[封印の門](stage-models/RavenManor/Previews/TrialGate.png)を設置済み。本を読む操作と[チャレンジ](../../../designs/systems/ChallengeMode.md)への接続は未実装。
- [x] **遠征隊の野営跡**　支柱と張り綱の付いた布テント、片側が潰れた天幕、木箱、樽、車輪の外れた荷車。
  `ExpeditionTent`、`FallenTent`、`Chest`、`Cask`、`LostWheelCart`
- [x] **遠征路の防柵**　杭を交差させた木柵と破損した柵、旗竿。既存の遠征旗に色あせた白地の差分を加え、盾や槍を立て掛ける。
  `Palisade`、`SplinteredFence`、`StandardPole`、`IvoryStandard`
- [x] **橋と下り道の灯り**　既存の吊り灯を掛ける鉤付きの支柱と壁金具。橋のたもとと曲がり角で道の先を示す。
  `LanternPost`、`WallHook`
- [x] **最下層の崩れた回廊**　既存の石のアーチを連ねる石積みの壁、折れた溝付き石柱、傾いた梁、水が伝う段状の石床。
  `ArcadeWall`、`FlutedRuin`、`FallenBeam`、`CascadeShelf`
- [x] **水際の漂着物**　半分埋まった胸甲と兜、肋骨、泥に張り付く破れた旗布。既存の盾・骨・瓦礫と組み合わせ、遠征隊の紋章が水面からのぞくようにする。
  `SiltedArmour`、`DrownedBanner`
- [x] **虫の巣**　岩の割れ目に卵を固定する繊維状の巣、割れた卵殻、脱皮した甲殻。既存の卵の群れと重ね、壁際にも使う。
  `BroodWeb`、`ShedCarapace`

### 水・汚れ・光の表現

- [ ] **水の流れ**　橋の下の細い水路、岩棚から落ちる細い滝、着水時のしぶきと波紋。最下層の段差には薄く流れ落ちる水を使う。
- [ ] **浅瀬と泥**　既存の水たまりの縁につなぐ広い浅瀬用の水面、赤黒い泥、濡れた岩のマテリアル。乾いた足場と水面の反射に差を付ける。
- [ ] **遠征の痕跡**　広間の床の血痕、岩肌を伝う泥と血の筋、水際の堆積物を重ねるデカール。
- [ ] **光と空気**　店や通路の暖色の灯り、広間の天井から差す光と舞う埃、暗い最下層でアーチと道の縁を照らす灯り。

### 既存モデルに付ける動き

試作では**シスター以外の人型**に共通のAnimator Controllerとクリップを優先して使う。騎士、工兵・工兵長、商人、人型の敵、ボスで、各自に必要な動きだけを使う。シスターは専用の動きを用意する。

- [x] **待機・歩行の共用**　工兵・工兵長・初代聖女・亡霊騎士は共通の `FieldHumanoid` を使う。体格が同じ工兵と工兵長はAvatarとクリップも共用する。初代聖女と亡霊騎士はそれぞれ専用のAvatarを使い、待機の仕草・歩幅・腕振り・接地を調整したクリップに差し替える。
- [x] **[寄生兵の剣撃と構え](#寄生騎士と寄生射手の動作確認)**　亡霊騎士のリグを4体に流用。サーベルの斬り下ろし、槍盾の防御、弓の引き絞り、ボスの大槍と翼をUnityで確認した。
- [ ] **ほかの人型への適用**　騎士、商人、人型の敵で待機と歩行を試す。走行・跳躍・着地・回避・はしご昇降、怯み・ガード崩れ・吹き飛び・起き上がり・死亡を各1組から試す。足滑りや接地のずれが目立つ体格だけ調整する。
- [ ] **武器別に共用**　剣撃・盾防御・盾打撃・槍突き・射撃・詠唱は、構えと握り位置が合う役で共用する。弓と弩のように手の動きが異なる場合や、危険攻撃の予備動作を見分けにくい場合に差し替える。
- [ ] **シスター専用**　待機・移動・昇降・被弾などの基本動作から、剣撃・射撃・連携支援まで個別に用意する。
- [ ] **人型の固有動作**　騎士が木に背を預けた姿勢から立ち上がる動き、商人の翼を使う仕草、死者のなれ果てが泥から身を起こす動き。
- [ ] **寄生騎士ボス**　大槍の投擲と鎖の引き戻し、尾を突き出す前の溜めと踏み込み。既存の尾の突きに胴体と翼の動きを合わせる。
- [ ] **虫**　甲虫の歩行と突進、サソリの鋏と尾の攻撃、壁虫が頭を持ち上げて撃つ動き。飛行虫の羽ばたきは既存クリップを使う。

現行モックの[仮クリップ](../../../Assets/Animations/ExpeditionMock3D)は `Body` や `Knight pose` などの子オブジェクトを動かす。リグ済みの人型では、まず共通の歩行と剣撃で足の接地と握り位置を確認する。技ごとの例外は既存の[Attack Motions](../../../Assets/MyAsset/Runtime/Character/CharacterActor3D.ActionMotions.cs)に指定し、[技の予備・有効・復帰のタイミング](../../../designs/systems/WeaponSystem.md#3dのモーション再生)に合わせる。

### 実装済みの挙動を見分けるための追加候補

仮の形状でも判定は試せる。以下は[実装経路](../../../designs/call-paths.json)とPlayModeテストに対応する、ゲームカメラで動きを確認するための候補。上から順に試す。

- [x] **坑道の弩と短いボルト**　既存の長弓と矢を加工し、弩の本体・弦・装填する矢を分けた。剣から持ち替えるときの手の位置、構え、発射、反動を確認する。[武器切替のテスト](../../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.cs)
- [x] **ゴブリン工兵と工兵長**　工兵の素体を共用し、工兵長は[ハンマーと青緑の寝具を付けた背負い道具](engineer-pack.png)で区別する。通常召喚と増援に同じ素体を使い、追従・集合・射撃の向きを確認する。[同行と号令](../../../Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs)・[シスターと工兵の攻撃](../../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.cs)
- [ ] **射撃と魔法の見分け**　弩の直進弾、追尾弾、床で炸裂する弾、反射訓練の弾は同じ仮Prefabを参照している。短い矢、曲がる光跡、着弾時の火花で区別し、反射の瞬間に進行方向の変化を見せる。[反射のテスト](../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.ProjectileReflection.cs)
- [x] **レバーと爆発樽**　支点で傾くレバー、既存の樽 `Cask` に導火線と警告帯を足した爆発樽、起爆後の破片を用意した。敵とシスターが操作地点に向かう動き、射撃による連鎖を試す。[敵のレバー操作](../../../Assets/Tests/PlayMode/EncounterCombat3DPlayTests.Levers.cs)・[シスターの操作](../../../Assets/Tests/PlayMode/CompanionController3DPlayTests.Levers.cs)・[連鎖起爆](../../../Assets/Tests/PlayMode/ExplosiveChain3DScenePlayTests.cs)
- [ ] **戦闘時の構えと反応**　騎士の片手・両手の構え、盾を構えた移動、盾打撃、ガード崩れを追加。敵は通常攻撃と危険攻撃の振りかぶりを変え、反応ガード、跳躍と着地、射撃位置を変えた後の狙い直しを付ける。[防御と段差移動](../../../Assets/Tests/PlayMode/EncounterCombat3DPlayTests.cs)・[遮蔽時の射撃](../../../Assets/Tests/PlayMode/EncounterCombat3DPlayTests.ProjectileObstructions.cs)
- [x] **壁蹴りの目印**　既存の石碑に付ける習得用の印と、岩壁に蹴る位置を示す擦れ跡を用意した。開通先には既存の扉を使う。[能力の習得と再訪](../../../Assets/Tests/PlayMode/NativePermanentAbilityRoute3DPlayTests.cs)

**既存モデルで試す役**　[橋の集団戦](../../../Assets/Scenes/GroupBattle3DTestScene.unity)の敵前衛には寄生騎士、後衛には寄生射手、味方盾兵には工兵と盾を流用する。指揮官は旗や肩布で区別する。射手の移動は防柵の左右を通れる場合と通れない場合で比べる。

**ボスの確認範囲**　[遠征モック](../../../Assets/Scenes/ExpeditionMock3DScene.unity)の番人は床攻撃とHP半分での段階移行を試せる。移行時の無敵と増援は[専用テスト](../../../Assets/Tests/PlayMode/BossEncounter3DPlayTests.cs)で扱う。寄生騎士の大槍の回収・尾の突き、飛行虫の空中追跡、壁虫の壁面行動は、モデルの有無とゲーム内の実装を分けて確認する。

## ギミック

- **商店**　会話位置がわかるカウンターと、商品を置ける棚。
- **セーブ・転移地点**　既存の遠征モックで使う石碑と台座の外観。
- **ボス広間の出入口**　石のアーチと開閉する扉を別部品にする。
- **はしご**　洞窟の高低差をつなぐ、木製の支柱と等間隔の横木。設置時に上端と下端に足場を確保する。
- **[全マップ共通の宝箱](#全マップ共通の宝箱)**　通常とレアの2種類。通常は木の平蓋と黒鉄の帯、レアは赤い丸蓋と金の縁取り、青緑の宝石で区別する。野営跡の木箱 `Chest` は従来どおり背景用。

## アイテム

- **回復薬**　小瓶、栓、赤い薬液が離れた形に見えるモデル。
- **火炎瓶**　回復薬と取り違えにくい、布芯と太い瓶のモデル。
- **通貨**　商店と洞窟で共用する硬貨と小袋。

## 装備

- **プレイヤー**　片手剣と盾は独立したモデル。泥と傷のある鉄に控えめな真鍮の縁取り。
- **ボス**　金細工と赤石を付けた長柄の大槍。槍と鎖をそれぞれ別にし、槍の石突に鎖の接続環を置く。
- **寄生騎士**　サーベル、歩兵槍、遠征隊の紋章入りの盾を別部品にする。
- **寄生射手とプレイヤー**　同じ弓を敵装備と拾得品に使う想定。弓の本体、弦、矢を別パーツにする。

## 制作順と絵柄

既存の岩壁・岩棚・石橋に接続する地形を優先する。入口からボス広間を経て最下層まで歩けるようにし、ゲームカメラから見える範囲に合わせて野営跡や水際の小物を作る。

人物は既存のシスターと騎士のレンダーを基準に、アニメ調の面と輪郭に揃える。生成用の人型はTポーズで、正面・背面・左右を個別の画像にする。服はマットな面、金属は明暗のまとまりと傷、岩は大きな地層で形を出す。花畑と拠点には暖色、洞窟は灰青とくすんだ金、最下層は赤黒い泥を使う。

制作ツールは素材ごとに選ぶ。地形は接続寸法、人物は輪郭と動かしやすさ、小物は既存の装備や紋章との統一感を優先する。Hi3Dの利用は全体で400クレジット前後を目安にする。

小物は既存素材の流用やローカル制作を優先し、難しい造形にはHi3D v3.0 Flashなど最新の低消費モデルを使う。[Web版MCP](https://www.hi3d.ai/mcp)と[Open Platform](https://docs.hi3d.ai/en/api/getting-started/pricing)は別会計。送信前に利用先の見積もりを確認し、手持ちの材質で仕上げられる場合は形状だけを生成する。

## モックで機能を試す場所

今すぐ遊べる検証版は[遠征モック](../../../Assets/Scenes/ExpeditionMock3DScene.unity)。[操作手順](../../../docs/reports/experiments/2026-11-25_expedition-mock-3d.md)と[画面集](field-route/index.html)に、坑道、防衛橋、番人戦、残響の洞穴をまとめた。下表は本編用の配置案を含む。悪魔の洋館は[独立したプロジェクト](#悪魔の商店)で確認する。

| 場所 | 確認する操作 |
|---|---|
| 花畑の道と大樹 | 起き上がり後の移動、カメラ、傾斜、騎士とシスターの同行 |
| 悪魔の家 | 会話、売買、装備変更、回復薬と火炎瓶の持ち替え、セーブ |
| 坑道の分岐と橋 | 戦術編集、連携と号令、召喚、斜面・橋の上下での射線、転移地点の往復 |
| 射手と壁虫の通路 | ロックオン、投射物、防御と反射。弓を拾って使う挙動は装備実装につなぐ |
| 岩棚と上下段 | 木製はしごと上端・下端の足場。昇降処理を接続したら往復を確認する |
| ボス広間と最下層 | 大槍の投擲・引き戻し、尾の遠距離突き、撃破後の進行、飛行敵と地上敵の視認 |

## モデルの接続点

| モデル | 接続点 |
|---|---|
| 盾と剣 | 盾の裏に `ForearmGrip`、剣の柄に `Grip` |
| 大槍と鎖 | 槍の柄に `Grip`、石突の環に `ChainAnchor` |
| 弓と矢 | `BowGrip`、弦の両端 `StringLower` と `StringUpper`、矢をつがえる `ArrowNock` |
| サソリ尾 | キャラクター側の `TailSocket` に尾の原点を合わせる。針の先は `StingerTip` |
| 木製はしご | 上り下りの始点を置く `ClimbBottom` と `ClimbTop` |
| ボス広間の扉 | 中央から開く各扉を `LeftGateHinge` と `RightGateHinge` で動かす |
| 壁に張り付く虫 | 壁に合わせる `WallContact`、射出口の `ShotOrigin` |
| 通常・レア宝箱 | 箱の底面中央が原点。背面の `Lid` を軸に蓋が開く。中身の表示位置は `LootAnchor` |

## ローカルの納品データ

Gitには遠征モックが使うモデル、洋館の自作部分、確認画像と検証記録を収録した。以下の編集用モデル、単体の配布パッケージ、洋館の内覧動画へのリンクは制作PCで開く。洋館の購入素材は[復元手順](#悪魔の商店)を参照。

### 寄生騎士と寄生射手の動作確認

[Unityパッケージ](stage-models/ExpeditionCombat/SisterGame-ExpeditionCombat.unitypackage)・剣撃動画 [MP4](stage-models/ExpeditionCombat/Previews/SaberSlash.mp4) / [GIF](stage-models/ExpeditionCombat/Previews/SaberSlash.gif)・[Unityでの測定結果](stage-models/ExpeditionCombat/verified.tsv)

[亡霊騎士のリグ](stage-models/GhostKnight/Hi3D/GhostKnight-Hi3D.blend)から指と左右の握り位置を含む52本を共用し、体格に合わせて肩・肘・手首の位置とウェイトを調整した。各モデルの武器は鎧と別メッシュ。元の[武器なしの素体](stage-models/enemies/humanoid/README.md)はそのまま残した。追加のHi3D消費はなし。

| モデル | 2秒の動作 | 確認箇所 | 編集用データ |
|---|---|---|---|
| サーベル騎士 | [SaberSlash](stage-models/ExpeditionCombat/Previews/SaberSlash.png) | 虫の左脚を軸に踏み込み、右手で斬り下ろす。13節の尾と鉤針が腰に遅れて動く。 | [Blender](stage-models/ExpeditionCombat/Blend/SaberKnight.blend)・[GLB](stage-models/ExpeditionCombat/GLB/SaberKnight.glb) |
| 槍盾騎士 | [PikeGuard](stage-models/ExpeditionCombat/Previews/PikeGuard.png) | 右手に歩兵槍を持ち、左手で盾を出す。 | [Blender](stage-models/ExpeditionCombat/Blend/PikeKnight.blend)・[GLB](stage-models/ExpeditionCombat/GLB/PikeKnight.glb) |
| 寄生射手 | [BowDraw](stage-models/ExpeditionCombat/Previews/BowDraw.png) | 左手で弓を支え、右手で弦を引いて戻す。矢の発射は含まない。 | [Blender](stage-models/ExpeditionCombat/Blend/ParasiteArcher.blend)・[GLB](stage-models/ExpeditionCombat/GLB/ParasiteArcher.glb) |
| 寄生騎士ボス | [WardenBrace](stage-models/ExpeditionCombat/Previews/WardenBrace.png) | 大槍を前に倒し、三対の翼を開く。 | [Blender](stage-models/ExpeditionCombat/Blend/ParasiteBoss.blend)・[GLB](stage-models/ExpeditionCombat/GLB/ParasiteBoss.glb) |

Unity 6000.7.0f1の別プロジェクトに再インポートし、各Humanoidの動きを60コマずつ確認した。パッケージの `Assets/ExpeditionCombat/Prefabs` にある4体は、それぞれ動作確認用のControllerでループ再生する。本編のAIや攻撃判定には未接続。尾を取り付けたのはサーベル騎士だけで、ほかの3体にも `TailSocket` を残した。

[FBX単体](stage-models/ExpeditionCombat/FBX/)を使う場合は同じフォルダーの画像も一緒に取り込む。Humanoidのクリップでは、Maskで `TailSocket` 以下と左右の翼を有効にする。パッケージは設定済み。

剣撃動画はBlenderで制作した。下図はUnityで再生した各姿勢の頂点を取り出してBlenderで描画したもの。上段はサーベル騎士の振り上げから振り抜きまで、下段は射手、ボス、槍盾騎士の構え。

![Unityで再生した4体の姿勢](stage-models/ExpeditionCombat/Previews/UnityPoses.png)

### 悪魔の商店

[内覧動画](stage-models/RavenManor/Previews/Walkthrough.mp4)・[外観](stage-models/RavenManor/Previews/Gate.png)・[玄関ホール](stage-models/RavenManor/Previews/Atrium.png)・[踊り場](stage-models/RavenManor/Previews/Landing.png)・[前庭](stage-models/RavenManor/Previews/Court.png)

Unity 6000.7.0f1 で [RavenManor/Unity](stage-models/RavenManor/Unity) をプロジェクトとして開く。[Assets/Scenes/RavenManor.unity](stage-models/RavenManor/Unity/Assets/Scenes/RavenManor.unity) を再生すると玄関から始まる。WASDで移動、右ドラッグで視点操作、左Shiftで走る。背後のアーチをくぐると前庭に出られる。外門は閉じている。

[Blenderのホール試作](stage-models/RavenShop/Blender/ManorStudy.blend)を基に、前庭と館内を一つの[プレハブ](stage-models/RavenManor/Unity/Assets/RavenManor/RavenManor.prefab)にまとめた。歩行用カメラと操作はプレハブの外に置いた。商人は展示用で、会話、売買、セーブ、花畑との転移は本編に未接続。

屋内は商店と読書スペースを兼ねた玄関ホール、二階の寝室、地下書庫の3部屋。踊り場で右に上がり、[回廊](stage-models/RavenManor/Previews/ChamberRoute.png)を進むと左手に[十字の飾りのある両開き扉](stage-models/RavenManor/Previews/ChamberDoor.png)がある。その他の部屋は用途が決まったときに増やす。

玄関から左手の商店へ進み、カウンター手前の西壁のアーチをくぐる。右に曲がって[石段](stage-models/RavenManor/Previews/Stairs.png)を4 m下り、右手に入ると地下書庫。入口の左に本棚、右に[開いた本と羽根ペンの机](stage-models/RavenManor/Previews/ArchiveDesk.png)、奥に鳥の紋章で封じた門がある。プレハブの `09   Anchors` に階段下 `VaultLanding`、本棚前 `VaultShelf`、門前 `TrialGate` を用意した。

[寝室の扉](stage-models/RavenManor/Unity/Assets/RavenManor/ManorChamberDoor.cs)は最初は閉じている。近づいて扉の方を向き、Eまたはゲームパッドの上側のフェイスボタン（Y／△）を一度押すと[奥に開く](stage-models/RavenManor/Previews/ChamberEntry.png)。もう一度押すと閉まる。[寝室側](stage-models/RavenManor/Previews/InnerDoor.png)からも操作できる。扉の動く範囲に立っているときは、一歩下がってから閉める。

[寝室の試作](stage-models/RavenManor/Previews/Chamber.png)には廃病院の `Mattress` と `Bedside_Table` を使用。`Bed_01`～`Bed_04` はいずれも鉄柵付きのため、木枠を新作した。編集用の `SisterChamber.blend` とベッド単体の `SisterBed.fbx`、`SisterBed.glb` は購入素材を含むためローカルの `stage-models/RavenManor/Chamber/` に置く。単体モデルは幅1.26m、長さ2.22m、高さ1.33m。FBXとGLBをBlenderに再読込して、寸法と三角形数（11,456）を確認した。

2026年12月20日、WindowsのUnity 6000.7.0f1で独立プロジェクトの[PlayModeテスト](stage-models/RavenManor/Unity/Assets/Tests/RavenManorPlayTests.cs)が5件とも成功（`RavenManorPlayTests`、`6489b200` を基にした作業ツリー）。CharacterControllerで前庭、商店、読書机、左右の階段と回廊、寝室、地下書庫を往復し、カウンター、手すり、外門、ベッド、枕元の棚、地下の本棚と封印の門が通行を止めることを確認した。寝室の扉はキーボードとゲームパッドの模擬入力で両側から開閉し、閉扉時の通行制限、遠距離からの操作制限、敷居上での挟み込み防止を確認した。内覧動画はUnityのカメラで撮影。

SisterGameへの取り込み用にローカルの `stage-models/RavenManor/SisterGame-RavenManor.unitypackage` を用意した。本編の `Assets/InputSystem_Actions.inputactions` をそのまま使う。パッケージと購入素材本体はGitの対象外。[使用した44点](stage-models/RavenManor/sources.tsv)を別のWindows環境で復元する場合は、廃病院、修道院、Dungeon : Dungeons の3製品をUnityのキャッシュに取得してから、初回起動前に `RavenManor` フォルダーで `python restore_licensed.py` を実行する（Python 3.11以上）。復元対象は歩行用プロジェクトの購入素材とそのインポート設定。

[店の全景](stage-models/RavenShop/Previews/RavenShop.png)・[カウンター](stage-models/RavenShop/Previews/Counter.png)・[本棚](stage-models/RavenShop/Previews/RavenBookcase.png)・[編集用データ](stage-models/RavenShop/Blender/RavenAtelier.blend)

[Unityパッケージ](stage-models/RavenShop/SisterGame-RavenShop.unitypackage)の収録範囲は `Assets/RavenShop/Prefabs` の以下7点。洋館、商人、カウンターは配置例にのみ登場する。

| 用途 | プレハブ |
|---|---|
| 鳥の紋章を飾った本棚。幅1.90m、高さ2.53m、奥行き0.54m | `RavenBookcase` |
| 積み本、開いた帳簿、封蝋付きの巻物 | `BoundVolumes`、`OpenLedger`、`SealedScrolls` |
| 羽根ペンとインク、天秤、燭台 | `QuillAndInk`、`ApothecaryScale`、`CandleStand` |

7点で27,918三角形。2,048pxのテクスチャとマテリアルを共用し、本棚だけにBox Colliderを設定した。[Unity 6000.7.0f1の再読込結果](stage-models/RavenShop/verified.tsv)では全点の底面がローカルY=0。

### 第一層の亡霊騎士

#### 指と装備を分けて動かすHi3D版

[Unityパッケージ](stage-models/GhostKnight/Hi3D/SisterGame-GhostKnightHi3D.unitypackage)・[Blender](stage-models/GhostKnight/Hi3D/GhostKnight-Hi3D.blend)・[GLB](stage-models/GhostKnight/Hi3D/GhostKnight-Hi3D.glb)・[FBX](stage-models/GhostKnight/Hi3D/FBX/GhostKnight.fbx)・[部品の配置](stage-models/GhostKnight/Hi3D/Previews/Parts.png)・[動作動画](stage-models/GhostKnight/Hi3D/Previews/Gesture.mp4)

装備を外した[Tポーズの鎧](stage-models/GhostKnight/Hi3D/Source/GhostKnight-TPose.glb)に、Hi3D Agentの自動リグを1回実行した。消費は14クレジット。[自動リグの出力](stage-models/GhostKnight/Hi3D/Source/GhostKnight-Rig.glb)の50本に左右の握り位置を加えた。元の8Kテクスチャを戻し、肩から手首までは鎧に合わせた関節位置とウェイトを使った。左右10本の指を個別に動かし、胴体や反対の手を引っ張らないことをBlenderとGLBで確認した。

| メッシュ | 取り外せる範囲 |
|---|---|
| `ExpeditionArmor` | 兜と肩当ては首・上腕とつながっているため本体に含めた。 |
| `SwordHilt` | 柄、鍔、柄頭。納刀姿用で刀身は含まない。 |
| `Scabbard` | 鞘、金具、吊り帯。柄とは別に表示を切り替えられる。 |

3つのメッシュは同じ骨格を使い、柄と鞘は腰に追従する。Unityでの配置先は `Assets/GhostKnightHi3D/Prefabs/GhostKnight.prefab`。共通の `FieldHumanoid` を使い、待機時は胸に手を当ててから指を開く。[Unityでの検品結果](stage-models/GhostKnight/Hi3D/verified.tsv)を参照。既存のプレハブと本編のシーンは変更していない。

#### 比較用の25骨版

[Unityパッケージ](stage-models/GhostKnight/SisterGame-GhostKnight.unitypackage)を読み込むと `Assets/GhostKnight/Prefabs/GhostKnight.prefab` と共通の `Assets/GoblinEngineer/Motion` が入る。身長約1.80m、82,731三角形。ゲーム本編のシーンには未配置。

- **流用元**　[槍盾騎士のTポーズ原画](enemy-references/parasite-pike/01_front.png)を元に制作した[寄生兵の素体](stage-models/enemies/humanoid/parasite-pike.blend)を使った。亡霊版では尾の取付点を外し、鞘に納めた剣を追加した。
- **腕**　肩・肘・手首を左右とも鎧の内側の関節に合わせ、肩当て・前腕・手甲のウェイトを修正。[肘を85度曲げた比較](stage-models/GhostKnight/Previews/Elbows.png)は左が流用元、右が修正版。[修正済みの共用素体](stage-models/GhostKnight/Rig/ExpeditionKnight.blend)には尾の取付点を残した。既存の敵モデルは変更していない。
- **動き**　専用のAnimator Override Controllerで待機を[胸に手を当ててから相手へ手を差し出す9.6秒のループ](stage-models/GhostKnight/Previews/Gesture.mp4)に差し替えた。会話との連動は未実装。`IsWalking` で歩行に切り替える。指は手甲と一緒に動く。
- **編集**　[Blender](stage-models/GhostKnight/GhostKnight.blend)と[GLB](stage-models/GhostKnight/GLB/GhostKnight.glb)は実体のある鎧。[FBX](stage-models/GhostKnight/FBX/GhostKnight.fbx)単体には同梱の `Armor.jpg` と `MetalRough.jpg`（Gが粗さ、Bが金属度）を割り当てる。足先の透過と霧はUnityのURP用。
- **検品**　別のUnity 6000.7.0f1プロジェクトで再読込し、[Humanoid、25本の骨、ウェイト未設定0頂点、待機と歩行の往復](stage-models/GhostKnight/verified.tsv)を確認した。

### 初代聖女

[Unityパッケージ](stage-models/FirstSaint/SisterGame-FirstSaint.unitypackage)を単独で読み込むと、`Assets/FirstSaint/Prefabs/FirstSaint.prefab` が入る。工兵と共用の `Assets/GoblinEngineer/Motion` を含む。ゲーム本編のシーンには未配置。

- **原本**　[正面Tポーズ](first-saint-tpose.png)からHi3D Web版のQualityで再生成した[採用モデル](stage-models/FirstSaint/Source/first-saint-hi3d-latest.glb)は1,985,484三角形。[顔の比較](stage-models/FirstSaint/Previews/Flash-Quality.png)は左がFlash版、右が採用したQuality版。
- **調整**　8Kのテクスチャを維持して116,000三角形に軽量化。ヴェールとスカートの段差をならし、後ろ裾に繰り返し現れた弧を除くために布地のUVを調整した。[Blender](stage-models/FirstSaint/FirstSaint.blend)と[GLB](stage-models/FirstSaint/GLB/FirstSaint.glb)にはテクスチャを同梱。[FBX](stage-models/FirstSaint/FBX/FirstSaint.fbx)は同じフォルダーのPNGを使う。
- **リグと動き**　Humanoidの骨22本、頂点ごとに最大4本のウェイト。`IsWalking` で待機とその場歩行を切り替える。表情、指の個別操作、布の物理演算は含まない。
- **検品**　Unity 6000.7.0f1の別プロジェクトに再インポートし、Humanoid判定と待機・歩行の往復を確認。歩行時の靴底と床の差は約0.7〜1.2mm。[測定結果](stage-models/FirstSaint/verified.tsv)・[全身の四方向](stage-models/FirstSaint/Previews/Views.png)・[歩行動画](stage-models/FirstSaint/Previews/Walk.mp4)。動画はUnityから歩行1周期分の頂点位置を20コマ取り出し、Blenderで前後から描画した。

### 工兵と工兵長

[Hi3D版の工兵](stage-models/GoblinEngineer/Hi3D/Engineer-Hi3D.glb)と[工兵長を含むUnityパッケージ](stage-models/GoblinEngineer/Hi3D/SisterGame-EngineerHi3D.unitypackage)は比較用に別保存した。[腕を曲げた比較](stage-models/GoblinEngineer/Hi3D/Previews/Elbows.png)の左が従来版、右がHi3D版。工兵1体の自動リグと調整に合計32クレジットを使用。工兵長は同じ素体の `PackSocket` に別パーツの背負い道具を装着する。[両方の検品結果](stage-models/GoblinEngineer/Hi3D/verified.tsv)。

`stage-models/GoblinEngineer/SisterGame-GoblinEngineer.unitypackage` を単独で読み込む。配置用Prefabは `Assets/GoblinEngineer/Prefabs` の `GoblinEngineer` と `EngineerChief`。召喚・会話・当たり判定は既存の[ゲーム側Prefab](../../../Assets/MyAsset/Data/PLACEHOLDER_GoblinEngineer3D.prefab)で扱い、表示の差し替えは未実施。

- **素体**　採用した正面画1枚をWeb版Hi3D公式MCPに渡し、v3.0 Flash、非公開、テクスチャあり、PBRなしで1回生成。見積もりは2クレジット。約62万三角形の原本を59,999三角形に調整した。足元原点で高さ約1.62m。
- **リグ**　23本の骨に各頂点最大4本のウェイトを割り当てた。背負い道具は `PackSocket` に取り付けた。指は手袋ごと動かし、表情や指先の個別操作は含まない。
- **動き**　共通のAnimator Controllerで `IsWalking` を有効にするとその場で歩行し、無効にすると待機に戻る。歩行は既存の騎士モックと同じ0.66秒周期。移動はゲーム側で行う。
- **編集**　`Engineer.blend` にはテクスチャを同梱。非表示の `EngineerChief_ToolPack` を表示すると工兵長の装備を確認できる。`FBX` と `GLB` はリグ済みの共通素体。生成直後の原本は `Source/engineer-hi3d-raw.glb`。
- **検品**　別のUnity 6000.7.0f1プロジェクトで再インポートし、Humanoid判定、腕の変形、待機から歩行への往復を確認。結果は `verified.tsv`。歩行中に測った靴底と床のずれは約1.5mm以内。`Previews/Crew.png` はポーズの確認用。`Previews/Walk.mp4` はUnityの歩行1周期から20コマの頂点位置を取り出し、Blenderで前後から描画したもの。左が工兵長、右が工兵。

### 戦闘と探索の小物

`stage-models/FieldKit/SisterGame-FieldKit.unitypackage` を単独で読み込むと、`Assets/ExpeditionFieldKit/Prefabs` に7点が入る。既存の樽、長弓、矢と同じ絵柄でローカル制作した。Hi3D消費は0。形状と共通テクスチャは `FieldKit/GLB` と `FieldKit/FBX`、Unityでの確認結果は `FieldKit/verified.tsv` にある。

| 配置用Prefab | 操作と接続先 |
|---|---|
| `MineCrossbow`、`ShortBolt` | 右手は `Grip`、左手は `ForeGrip`。発射時は `LoadedBolt` と `StringDrawn` を隠し、`StringLoose` を表示する。飛翔体には長さ約47cmの `ShortBolt` を使い、`ShotOrigin` のローカル+Zに向けて飛ばす。 |
| `MineLever` | AnimatorのBool `IsOn` で切り替える。台座は固定。高さ約35cmの支点で取っ手が約0.33秒かけて72度動く。 |
| `PowderCask`、`CaskDebris` | 導火線の火花は `Spark` で表示を切り替える。起爆時は樽を当たり判定ごと無効にし、同じ足元に破片を置く。 |
| `WallKickSeal`、`WallKickScuff` | 青緑の二重矢印を石碑と岩壁で共用。正面はローカル−Z。擦れ跡は薄いメッシュなので平らな岩肌に沿わせる。 |

攻撃の判定、起爆処理、レバー操作、能力の解放は既存のゲーム側で扱う。パックは表示とレバーのアニメーションを提供し、各シーンのスクリプトには未接続。

**工兵長の背負い道具**　`stage-models/EngineerPackFit` に、ローカル制作したGLB、FBXとプレビューを保存。幅約53cm、奥行き約30cm、高さ約51cm。背中側の中央付近を原点にしてある。工兵長のPrefabでは82.5%に縮めて使う。

### 全マップ共通の宝箱

`stage-models/TreasureChests/SisterGame-TreasureChests.unitypackage` を単独で読み込む。配置用Prefabは `Assets/TreasureChests/Prefabs` にある。両方とも幅約1.33mで、当たり判定と蓋の回転軸は共通。マップ固有の紋章や報酬は含めていない。

| 種類 | Prefab | 閉じた高さ | 開いた高さ |
|---|---|---|---|
| 通常 | `TreasureCommon` | 約0.77m | 約1.36m |
| レア | `TreasureRare` | 約0.95m | 約1.40m |

- **配置**　正面はローカルの−Z方向。どちらにも差し替えられるよう、原点から背面の壁まで1.05m、床から上に1.5m程度の空間を取る。
- **開閉**　共通AnimatorのBoolパラメーター `IsOpen` を `true` にすると約0.64秒で104度まで開き、`false` にすると閉じる。`Body` と当たり判定は動かない。
- **報酬**　中身の表示物は `LootAnchor` の子に置く。報酬の付与や取得済み状態の保存はマップ側で設定する。遠征モックの `WorldItemPickup3D` との連動は未接続。
- **形式**　同じフォルダーの `GLB` は開く動作を収録。`FBX` は本体と蓋を分けたモデルと共有テクスチャ。`Previews` に開閉前後の画像、`verified.tsv` にUnityで測定した寸法と開閉結果がある。

### 洞窟の追加パック

`stage-models/Relief/SisterGame-Cave-Relief.unitypackage` を読み込むと、`Assets/CaveRelief/Prefabs` に42点が入る。地形と橋が21点、遠征隊の道具が11点、店の装飾が2点、最下層の遺構と漂着物が8点。既存の49点とは別に読み込める。開始地点の自然物は含まない。

- **配置**　UnityではPrefabを使う。全点でURP用マテリアルとテクスチャを共有し、31点には簡略化した当たり判定を付けた。残る11点は装飾用。FBXの `Collision_` で始まるメッシュは当たり判定専用で、Prefabでは描画しない。
- **通路**　通常の道幅は2.4m。分岐と広間の床は4.8m四方。曲がり角は内半径2.4m、外半径4.8mで、原点は円の中心。`DescendingBend` は90度で1.6m下り、直線の `Ramp` は4.8mで1.2m、`Stairs` は3.2mで1.44m上る。階段の当たり判定は斜面にした。
- **橋**　橋の中央の歩行面に `BridgeVault` と `BridgeRails` の原点をそろえる。既存パックの `stone-bridge` は同じ向きで原点を約0.485m下げて重ねる。橋床の当たり判定は `BridgeVault` に含む。
- **広間**　`ArenaRim` は内半径8.4mの外周を16分割したもの。広間の中心を原点に22.5度刻みで回し、出入口の部分を空けて使う。岩柱は外周に沿って独立して置ける。
- **素材と確認画像**　`Relief/GLB` は外観のみ、`Relief/FBX` は当たり判定用メッシュを含む。寸法と三角形数は `Relief/inventory.tsv`、Unityの読込結果は `Relief/verified.tsv` に記録。幅・奥行き・高さの単位はm。`Relief/Previews` の配置例では、橋床・吊り灯・赤い旗・カウンター・棚・石のアーチなどに既存パックを併用した。
- **検証範囲**　Unity 6000.7.0f1、URP 17.7.0の別プロジェクトへパッケージを再インポートした。全42点の外観メッシュの寸法・三角形数とマテリアル参照を確認し、橋床を含む8種類の足場で各10か所、計80か所の下向きレイが歩行面に当たった。本編での移動・カメラ・戦闘は未確認。

### 既存の49点

- Unity用モデルパッケージは `stage-models/SisterGame-Prototype-Models.unitypackage`。パッケージを読み込むと、`Assets/ModelPack` にモデル、URPマテリアル、テクスチャが入る。内訳は環境物・ギミック・装備・アイテム36点、商人1体、人型の敵5体、虫の敵4体、差し替え用の尾3種。
- FBXは `stage-models/unity-fbx/` にあり、GLBと同じく部品ごとに分けた。色と法線をUnityに割り当てる作業はパッケージに含む。シーンに配置する際は、武器や尾を各モデルの接続点に合わせる。
- 商人の編集用リグは `merchant-3d/model/merchant-rig.blend`、人型エネミーの元データは `stage-models/enemies/humanoid/`。商人の左右の翼とボスの6枚の翼を個別に動かせる。飛行虫には羽ばたきクリップがある。
- `stage-models/previews/` に、大樹で眠る騎士やボスの長距離突きなど、モデルを組み合わせて描画した配置例がある。
- Unity 6000.7.0f1の隔離プロジェクトで49点の読み込みを確認した。Humanoid Avatar、URPマテリアル、飛行虫のクリップ、接続点、尾の突き位置の結果は `stage-models/unity-import-verification.json` に記録した。
- Hi3D公式MCPの見積もりは商人45、人型の敵227、虫104、合計376クレジット。環境物、ギミック、武器、小物、尾はBlenderで制作した。
