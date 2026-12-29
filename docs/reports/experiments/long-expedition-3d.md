# 暁鐘遠征を試遊する

行方の分からない鐘守親子を追い、六つの地域で仕掛けを動かして、最奥の暁鐘を鳴らす。システム試験と素材差し替えのために、野営地と24区画を Unity のシーンとして保存してある。再構築せずに遊べる。

## 始め方と再開

Unity 6000.7.0f1 では [LongExpeditionTitle.unity](../../../Assets/Scenes/LongExpeditionTitle.unity) を開いて Play する。タイトルを省いて野営地から試す場合は [LongExpedition3D.unity](../../../Assets/Scenes/LongExpedition3D.unity) を開く。区画単体には騎士やゲーム管理用オブジェクトがない。

Linux の試遊用 Player はリポジトリのルートから次のコマンドで作る。[ビルドの準備と他のプラットフォーム](../../../.claude/skills/build-game/SKILL.md)

```bash
python3 tools/build_player.py --target StandaloneLinux64 --mode mock --scenes long-expedition \
  --output Build/LongExpedition/LongExpedition.x86_64 --report Build/LongExpedition-report.json
```

`--scenes long-expedition` は暁鐘遠征、`--scenes expedition` は通常遠征を起動する。どちらも起動シーンは `ExpeditionBootstrap`。レポートの `longExpedition` で長編の指定を確認できる。

### 空きスロットから取水堰まで

以下は標準設定。割り当てを変更した場合はゲーム内の表示に従う。パッドの上下左右は右手側の4ボタンの位置を指す。

| 操作 | キーボード・マウス | ゲームパッド |
|---|---|---|
| 移動・視点 | WASD・マウス | 左・右スティック |
| 調べる | E | 右ボタン（B／○） |
| ポーズを開く | Esc | Start |
| 項目の選択・決定 | 矢印キー・Enter | 十字キー・下ボタン（A／×） |
| 消耗品を使う | R | 左ボタン（X／□） |

1. タイトルで空きスロットを選び、野営地で開始する。出発位置の左前に近づき「回復薬を拾う」と出たら **E またはパッドの右ボタンを1回押す**。回復薬を3個拾ってもベルトの枠は「空き」のまま。
2. ポーズ画面の「消耗品ベルト」を開く。空き枠を選んで決定し、「選択中の枠に登録」の下にある「回復薬 ×3」を決定する。「登録しました」と枠の薬名を確認し、「閉じる」→「再開」で探索に戻る。HP が減ったら、登録した枠で **R またはパッドの左ボタン** を押して使う。
3. 青緑の床矢印に沿って北へ進み、取水堰で金の矢印をたどる。菱形の下で「E　取水門を上げる」（パッド表示例「B　取水門を上げる」）が出たら調べるボタンを1回押す。灯りが青緑に変わると操作済み。各地域の最初の区画は左右どちらか一つ、ほかは二つとも必要。入口と門の近くに条件が出る。赤い矢印の先で探索経験値と回復薬または火炎瓶を入手できる。
4. 門の先で金の角の隊長を倒す。4の倍数の区画では代わりに番人と戦う。番人の残りHPが半分になると増援が来る。第24区画の柵を抜け、鐘の下で最後のレバーを操作すると踏破。
5. 区画が読み込まれて活動中になると転移先が開き、自動保存する。踏破時にも保存する。再開は同じタイトルの同じスロットから。野営地のセーブ地点を調べて開通済みの行き先を選ぶ。各区画の入口から北へ30 m、左へ5 m の青緑の菱形からも転移できる。

左クリックで弱攻撃、X で強攻撃、右クリックでガード、中クリックでロックオン。M で全体マップを開く。[操作一覧](../../../designs/systems/InputSystem.md)

シスターと通常編成の工兵は、転移などで36 mを超えて離れた場合や区画解放で落下した場合に、騎士の着地後に近くの空いた足場へ合流する。

セーブ先は暁鐘遠征が `LongExpedition3D`、通常遠征が `ExpeditionMock3D`。同じ番号のスロットも別々に保存する。再開地点は野営地。区画内のすべての操作が即座にディスクへ書かれるわけではない。途中で終了するときは次の区画へ進むか、野営地へ転移して手動保存する。

![水晶庭園の入口。左手の青緑の菱形が転移地点、床の矢印が進行方向。Unity PlayMode のカメラ映像、HUD を除く。](long-expedition-geode.png)

## 行程

| 区画 | 地域 | 経由地と終点 | 番人の初期行動 | 増援 |
|---|---|---|---|---|
| 01–04 | 燐光の水路 | 取水堰 → 泥の船着場 → 無人の渡し → 大水車の砦 | 追撃 | 1体 |
| 05–08 | 灰炉鉱山 | 風穴 → 鉱車の待避線 → 鋳鐘工房 → 鎖吊りの炉心 | 狙撃 | 1体 |
| 09–12 | 水晶庭園 | 天窓 → 塩の苗床 → 屈折回廊 → 双音の結晶宮 | 追撃 | 2体 |
| 13–16 | 風葬回廊 | 風読み台 → 旗手の広場 → 空棺の列柱 → 鳴動する風琴 | 狙撃 | 2体 |
| 17–20 | 沈黙書庫 | 目録室 → 封蝋庫 → 透かしの書見台 → 禁書の大扉 | 追撃 | 3体 |
| 21–24 | 暁鐘の聖堂 | 夜明け前 → 鐘守の宿舎 → 振り子の塔 → 暁鐘の祭壇 | 狙撃 | 3体 |

### 約2時間の見積もり

24区画を通した初回プレイを想定した。各区画の奥行きは448 m、南北の全長は10,752 m。実配置の壁と仕掛けを使った[経路検査](../../../Assets/Tests/EditMode/Integration_LongExpeditionRouteTests.cs)では、第1区画の南端から暁鐘まで、20 m 格子の通路中心をたどる必須経路が22,140 m、両レバーと全宝箱を回る経路が24,820 m。移動速度を毎秒4.5 m とすると移動だけで約82分と約92分になる。

全探索の約92分に、192組の敵に対して1組あたり平均7秒の足止めで約22分、番人6戦と仕掛け・記録の確認で計約6分を加えた。通常の出現地点は隊長18体を含む384体分。ボスには同じ番人を使い、攻撃と増援数を変えた。戦闘を避けたり角を近道したりすると短くなり、敗北や再探索で延びる。2時間の通し試遊による実測は未実施。

## 素材と配置を変更する

- [共通素材](../../../Assets/MyAsset/Data/LongExpedition/)の壁は順に `Waterway`、`Kiln`、`Geode`、`Wind`、`Archives`、`Belfry`。プレハブの参照と幅20 m の衝突判定を残して見た目を替える。床は `Reach01Floor.mat` から `Reach24Floor.mat` まで独立している。
- 敵は `PLACEHOLDER_LongBolt`、`LongBurst`、`LongCaptain`、`LongSentinel` の4種（いずれも `PLACEHOLDER_` 付き）。ルートの戦闘設定、当たり判定、参照先を保ち、`Visual/Body` の表示を差し替える。仕掛けと宝箱は `LongExpeditionRelay` と `LongExpeditionCache`、転移地点は `Waystone`。GUID を保つため .meta を維持する。
- 区画ごとの微調整は [Reach01〜24](../../../Assets/Scenes/LongExpedition/) を直接編集する。ミニマップを含めて経路を変えるときは [共有する経路データ](../../../Assets/MyAsset/Core/Map/LongExpeditionRoute.cs) も更新する。まとめて作り直す場合は [区画の生成](../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Routes.cs)、[記録と仕掛け](../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Events.cs)、[戦闘](../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Combat.cs) を編集し、Unity の `Tools > Long Expedition > Rebuild test scenes…` を実行する。**タイトル・野営地・全24区画への直接編集が上書きされる**。既存の共通プレハブと床材は再利用する。経路を変えた場合は経路検査の期待距離も見直す。

## 区画の登録を確認する

区画を追加・変更したら、リポジトリのルートで `python3 -B tools/check_expedition_scenes.py` を実行する。[登録検査](../../../tools/check_expedition_scenes.py)は Unity を起動せずに実行できる。シーンの再生成や配置の上書きは行わない。エラーに表示されたパスをもとに、[遠征のシーン一覧](../../../Assets/MyAsset/Runtime/Streaming/ExpeditionSceneLoading.cs)、Addressables のアドレスと `.unity.meta` の GUID、野営地の地図・転移先・自動保存・ステージ登録、各区画の転移地点を確認する。

## ストリーミングを試す

[Addressables の専用グループ](../../../Assets/AddressableAssetsData/AssetGroups/Stage_LongExpedition.asset) はシーン26件と床材24件を個別にパックする。野営地と騎士を常駐させ、区画間では境界の18 m 手前から次の区画を加算読み込みする。床の準備中は進路を止め、越えて約18.5 m で後ろの区画を解放する。野営地との境界はこれより短い。転移は移動先の足場を確認してから出発区画を解放する。

### 敵モデルの共有を確認する

[共通バンドル](../../../Assets/AddressableAssetsData/AssetGroups/Shared_Expedition.asset) には、[Galleries.minekit](../../../Assets/MyAsset/Data/FieldRoute/Galleries.minekit) と敵プレハブ4種を登録してある。シーンの参照 GUID を数えると Bolt と Burst は各24区画、Captain は18区画、Sentinel は6区画から参照される。増援の Warden は番人戦のシーンからメッシュを直接参照する。素材を差し替えたら、同じ設定で Player をビルドし、Build Layout で Invoker、Seer、Captain、Colossus、Warden の5メッシュが共通バンドルに各1件あり、各区画に複製されていないことを確認する。配布サイズは変更前後の同じ範囲の圧縮済みバンドルで比較する。

[往復時の表示確認](../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.cs) は第3区画 → 第4区画 → 第3区画と進み、前の区画を解放した後に敵のメッシュとマテリアルの参照が保たれることを検査する。実際のバンドルの再読み込みは、ビルドした Player で同じ区間を往復し、Profiler で共有バンドルのロードと解放を確認する。

### 区画と床材の解放を確認する

短時間で往復を試すには、野営地から最初の水路へ入り、入口の菱形まで進んでから引き返す。Hierarchy で野営地と区画の増減を確認する。全域を繰り返す場合は次の試験を使う。

```bash
UNITY_TEST_FILTER='Integration_LongExpedition;LevelStreaming' bash scripts/run-unity-tests.sh EditMode
UNITY_TEST_FILTER='LongExpedition' bash scripts/run-unity-tests.sh PlayMode
```

[往復試験](../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.cs)は実際の区画を 01 → 24 → 01 の順に計47回読み込み、前の区画と床材の解放、フラグ保持、野営地帰還時のキャラクター登録数を検査する。全域の切り替えには読み込み要求を直接使う。歩行による確認は野営地と第1区画、第1区画と第2区画の境界で行う。素材差し替え後は Addressables の Analyze にある Check Duplicate Bundle Dependencies と Build Layout で、各区画に含まれる共通プレハブや素材の重複を確認する。同じ往復で Unity Profiler のメインスレッドとメモリ使用量を比較できる。Editor での機能検査だけでは、ビルドした Player のフレーム時間や常駐メモリの上限は分からない。

### 野営地の再訪時に残るメモリを測る（任意）

[常駐メモリの計測](../../../Assets/Tests/PlayMode/LongExpeditionTitlePlayTests.Memory.cs)は、操作ごとに一時保存先を作り、タイトルで空き枠から開始する。通常の全件回帰では実行しない。リポジトリのルートから次のように実行する。

```bash
# 4ケースを一括で試す。各回10秒静止して次の10秒を測る
CAVE_MEMORY_SECONDS=10 UNITY_TEST_FILTER=CampMemory_ bash scripts/run-unity-tests.sh PlayMode

# 操作ごとに別の Editor プロセスで起動し、静止後30〜60秒を比較する
for action in Idle Revisit Retry WorldMap; do
  CAVE_MEMORY_SECONDS=30 UNITY_TEST_FILTER="CampMemory_${action}_" bash scripts/run-unity-tests.sh PlayMode || break
done
```

`CAVE_MEMORY_SECONDS` は1〜30の整数で、静止時間と計測時間の両方に適用する。試走で短縮した値は同じ秒数の結果同士で比較する。一括実行では、前のケースで Editor が予約したメモリが次の基準に残りうる。操作ごとの差を調べるときは個別起動を使う。

| フィルター | 基準を取った後に4回繰り返す操作 |
|---|---|
| `CampMemory_Idle_` | 野営地で待つ。時間経過と計測自体による変動を見る |
| `CampMemory_Revisit_` | 第1区画を読み込み、自動保存後に転移碑から横に0.8 mの位置へ騎士を置き、野営地へ転移して区画を解放する |
| `CampMemory_Retry_` | 同じ区画の隊長に倒され、敗北画面で再挑戦し、新しい野営地へ戻る |
| `CampMemory_WorldMap_` | 野営地で M を押し、第24区画まで地図が描画されたら Esc で閉じる |

各回とも野営地の再開地点にそろえ、装備、画面サイズ、カメラの画角と向き・位置、区画シーンと床材の解放を検査する。強制 GC や未使用アセットの一括解放は行わない。実行ごとの `editor.log` で `[CampMemory]` を探す。各ケースで `pass=0` が操作前の基準、1〜4 が反復後。メモリは静止後の31点の中央値（MiB）、件数は各計測終了時の値。

- `rssMiB` は Editor プロセスの常駐量、`deltaMiB` は同じケースの前回との差。Linux は `/proc/self/statm` の常駐ページ数から求める。
- `allocatedMiB` と `reservedMiB` は Unity 内部アロケーターの使用量と予約量、`monoUsedMiB` と `monoHeapMiB` は管理ヒープの使用量と予約量、`driverMiB` はグラフィックスドライバーの推定確保量。集計範囲が異なるので足し引きして RSS の内訳を推定しない。
- `scenes`、`actors`、`bundles` は読込済みシーン、登録キャラクター、読込済み AssetBundle の件数。`stageHandles` は現在の区画管理側が持つシーンハンドル数。`cachedOps` と `cachedRefs` は Addressables の ResourceManager のキャッシュにある操作数とその参照数合計。キャッシュ外の参照は含まない。

比較時はコミット、OS、Unity 版、描画デバイス、解像度、Addressables の Play Mode Script、秒数、一括・個別の別と全行を残す。初回だけ増えるか、2〜4回でも待機時を超えて増え続けるかを記す。参照数が増え続ける場合は同じ操作の前後で Memory Profiler のスナップショットを比較し、残るオブジェクトの参照元をたどる。参照数が安定しても RSS が増える場合は、Unity の予約量・管理ヒープ・ドライバーの推移と OS のメモリマップを照合する。

この計測の対象は Editor と第1区画。Asset Database を使う場合は実際のバンドルが読み込まれない。共通バンドル化の影響と GPU 環境については同じ版の Player をビルドし、同じ静止時間で各操作と24区画の通し往復を別途計測する。

#### 2026-12-29 の比較（#595）

Unity 6000.7.0f1、Linux、Mesa llvmpipe。野営地に戻るたびに10秒静止し、続く10秒間の中央値を比較した。以下の値はすべて MiB。

**Editor**　PlayMode、640×480。各行の基準はその操作を始める直前の値で、同じプロセスの前の操作の影響も受ける。統合版 `2a01d86e` で4ケースを一括実行したところ、Revisit で転移先の到着点から転移碑に手が届かなかった。この1件は操作位置を修正し、`739e53ac` の別プロセスで再計測した。実バンドルの読み込みは0件。

| 操作 | 基準RSS | 1回後 | 2回後 | 3回後 | 4回後 |
|---|---:|---:|---:|---:|---:|
| Idle | 2596.14 | 2602.82 | 2603.98 | 2603.96 | 2603.94 |
| Retry | 2623.86 | 2704.37 | 2706.44 | 2706.48 | 2715.15 |
| WorldMap | 2716.95 | 2717.63 | 2717.63 | 2717.64 | 2717.64 |
| Revisit | 2604.50 | 2696.98 | 2699.04 | 2707.50 | 2710.50 |

最初の操作後にRSSが大きく増えたのは再挑戦と往復だった。野営地での観測時には毎回シーン2件、キャラクター3体、区画のハンドル0件に戻った。地図を初めて開いた時点でキャッシュされた操作と参照数が1ずつ増え、以降は増えていない。

<details>
<summary>各回の使用量と予約量、シーンと参照の内訳</summary>

```csv
action,pass,rssMiB,deltaMiB,allocatedMiB,reservedMiB,monoUsedMiB,monoHeapMiB,driverMiB,scenes,actors,bundles,stageHandles,cachedOps,cachedRefs
Idle,0,2596.14,0.00,560.75,1301.54,96.91,111.00,253.89,2,3,0,0,16,16
Idle,1,2602.82,6.68,560.77,1303.54,100.55,111.00,253.89,2,3,0,0,16,16
Idle,2,2603.98,1.16,560.75,1303.54,95.63,111.00,253.89,2,3,0,0,16,16
Idle,3,2603.96,-0.02,560.75,1303.54,98.44,111.00,253.89,2,3,0,0,16,16
Idle,4,2603.94,-0.02,560.76,1303.54,101.36,111.00,253.89,2,3,0,0,16,16
Retry,0,2623.86,0.00,560.82,1303.54,98.33,249.11,253.89,2,3,0,0,16,16
Retry,1,2704.37,80.52,565.57,1303.54,99.39,249.11,263.30,2,3,0,0,16,16
Retry,2,2706.44,2.07,565.99,1303.54,100.35,249.11,263.30,2,3,0,0,16,16
Retry,3,2706.48,0.04,566.54,1303.54,110.09,249.11,263.83,2,3,0,0,16,16
Retry,4,2715.15,8.67,566.71,1303.54,108.21,249.11,263.83,2,3,0,0,16,16
WorldMap,0,2716.95,0.00,565.85,1303.54,115.98,249.11,263.03,2,3,0,0,16,16
WorldMap,1,2717.63,0.69,565.96,1303.54,106.29,249.11,263.04,2,3,0,0,17,17
WorldMap,2,2717.63,0.00,565.99,1303.54,107.48,249.11,263.04,2,3,0,0,17,17
WorldMap,3,2717.64,0.01,566.00,1303.54,109.68,249.11,263.04,2,3,0,0,17,17
WorldMap,4,2717.64,0.00,566.01,1303.54,112.02,249.11,263.04,2,3,0,0,17,17
Revisit,0,2604.50,0.00,561.57,1301.54,106.54,106.57,253.90,2,3,0,0,16,16
Revisit,1,2696.98,92.48,565.26,1303.54,113.10,129.42,262.04,2,3,0,0,16,16
Revisit,2,2699.04,2.06,565.49,1303.54,108.52,129.42,262.04,2,3,0,0,16,16
Revisit,3,2707.50,8.46,565.57,1303.54,112.59,129.42,262.04,2,3,0,0,16,16
Revisit,4,2710.50,3.00,565.64,1303.54,116.96,129.42,262.04,2,3,0,0,16,16
```

</details>

**Linux Player**　共有バンドルと自動保存画像の非同期化を含む `a66dd792`、非開発用の mock、640×360。新規枠から始め、同じプロセスで第1区画へ歩いて入り、保存完了後に野営地まで歩いて戻る。野営地の位置はミニマップで照合し、OS の `smaps_rollup` を毎秒5回読み取った。Editor の転移試験とは移動経路が違う。

- 単独で3往復したときのRSSは 744.39 → 762.19 → 776.27 → 783.90。
- Editor の計測と並行して別プロセスで開始した8往復のRSSは 740.56 → 771.86 → 779.35 → 787.46 → 789.08 → 789.49 → 783.92 → 791.39 → 792.28。8往復目の計測時には Editor の試験は終了していた。

8往復の各計測直後に `smaps` を記録した。最終回と開始時の Private Dirty の差は匿名領域が +47.01、ヒープが +0.67、描画関連ファイルが +0.00。8回目のRSSは開始時より51.72 MiB大きく、初回の増加は31.30 MiB、最後の増加は0.89 MiBだった。6回目には低下もあり、増加幅は一定ではない。匿名領域を確保したコードや、長時間の増加が続くかどうかは判別できない。全24区画を通した場合とGPU搭載機の挙動は未確認。

## 検証記録

Codex Cloud の Linux、Unity 6000.7.0f1、`/workspace/Cave-Dungeon`。開始時の `origin/main` は `981189830de429e924c8d5473a6037c40fcc6f10`。この版に今回の作業差分を適用して実行した。

| モード | テストフィルター | 結果 |
|---|---|---|
| EditMode | `Integration_LongExpedition;LevelStreaming` | 33件合格 |
| PlayMode | `LongExpedition;LevelStreaming3DPlayTests;AuthoredPassage;ExpeditionAutosave3DPlayTests;ExpeditionFastTravel3DPlayTests;AuthoredAddressables_;BossEncounter3DPlayTests;Title_NewGameAndContinue` | 79件合格 |
| PlayMode（地図の自動スクロール対応後） | `WorldMap_OpeningAtSouthernCamp;AuthoredMap_;PauseMenu_Map;LongExpeditionTitle;FourthReach_KnightSword;Streaming_TravelsThroughAllReaches;AuthoredHud_ShowsOnlyTheCurrentArenaAttemptAndPhase` | 9件合格。前回と重複する3件を除くと合計85件 |

79件の PlayMode 実行で、往復試験の47回の読み込みに対応する Editor ログの `Loaded scene` ごとの `Total Operation Time` は中央値50.1 ms、95パーセンタイル108.7 ms、最大134.4 ms。試験全体は11.13秒。ログの値はシーンのデシリアライズや統合にかかった時間で、Addressables の要求から床を使えるまでの全時間や画面の停止時間は含めて評価していない。

次回の通し試遊では、各番人の撃破時刻と暁鐘の到達時刻を記録し、戦闘・回復や分岐の探索が想定時間に収まるか確認する。実機での性能比較では同じ素材セットと同じビルド条件で、境界の前後に生じたフレーム時間の変化と帰還後に残るメモリを記録する。
