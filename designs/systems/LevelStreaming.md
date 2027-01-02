# System: LevelStreaming
Section: 1 — MVP

## 3Dの区画境界

隣接区画を加算ロードし、通り過ぎた区画を解放する考え方を引き継ぐ。騎士と同行者が境界を行き来できるよう、読み込みが終わるまでの通行と、引き返したときの扱いを分ける。

1. [AreaBoundaryTrigger3D](../../Assets/MyAsset/Runtime/Streaming/AreaBoundaryTrigger3D.cs) の `BoxCollider` で騎士の `CharacterController` を検出する。進入方向を指定する場合、2成分は地面のXとZを表す。
2. [LevelStreamingController](../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.cs) に到着先の読込と離脱元の解放を要求する。通行を止める `passageBarrier` を指定した境界では、到着先が利用可能になってから開く。
3. 先読み中の区画と実際に立ち入った区画を区別する。[地図の訪問記録](MapSystem.md#3d遠征の全体マップ) は床に着いた時点で付く。[会話・依頼・遭遇](#3d遠征の会話依頼遭遇) も区画の利用状態を確認する。

[境界を出る前に引き返す試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.cs) は `AuthoredReturnBoundary_ReversingInsideOverlapRestoresThePassage`。境界内で待つ場合は [滞在中の再試行](../../Assets/Tests/PlayMode/LevelStreaming3DPlayTests.BoundaryStay.cs) で確認する。

[坑道の往復試験](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.PassageSafety.cs) ではシスターを同行させ、坑道Bの中央で左スティックを上から下へ切り替える。横入力なしで鉱山へ戻れ、坑道AとBが解放されることを確認する。壁際と足場の端でシスターが通れる側へよけることは[追従の試験](../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs)で確認する。

## 履歴｜旧2Dの境界と先読みの設計

### 責務
エリア境界のトリガーによるAdditive Scene Loadingでシームレスなエリア遷移を実現する。

### 依存
- 入力: MapSystem（AreaBoundary）、プレイヤー位置
- 出力: シーンのロード/アンロード、OnAreaTransitionイベント

### コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| LevelStreamingManager | シーンロード/アンロードの統括 | No (GameManager保持) |
| AreaTrigger | エリア境界のTrigger検知 | Yes |
| SceneRegistry | エリアID→シーン名のマッピング | No (ScriptableObject) |

### シームレス遷移フロー
```
1. プレイヤーがAreaTrigger (Collider2D, IsTrigger=true) に進入
2. AreaTrigger → LevelStreamingManager.RequestLoad(nextAreaId)
3. SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive)
4. ロード完了 → 新エリアのルートオブジェクトを有効化
5. プレイヤーが前エリアのTriggerから十分離れたら
6. SceneManager.UnloadSceneAsync(previousAreaId)
7. OnAreaTransition発火
```

### エリア配置
```
[エリアA (Scene)] ─── [AreaTrigger] ─── [エリアB (Scene)]
                       ↕ overlap zone
                  両方のシーンが同時にロードされている領域
```

- オーバーラップゾーン: 境界前後のチャンクが両方表示される
- アンロード条件: プレイヤーがオーバーラップゾーンを完全に抜けたら

### SceneRegistry
```csharp
[CreateAssetMenu]
public class SceneRegistry : ScriptableObject
{
    [Serializable]
    public struct AreaEntry
    {
        public string areaId;
        public string sceneName;        // Addressable or Build Settings name
        public string[] adjacentAreaIds; // 隣接エリア（先行ロード候補）
    }

    public AreaEntry[] areas;
}
```

### 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Additiveシーンロード | 非同期シーンロード | PlayMode | High |
| シーンアンロード | 離脱エリアの非同期アンロード | PlayMode | High |
| AreaTrigger検知 | Collider2Dトリガーによるエリア検出 | PlayMode | High |
| オーバーラップ管理 | 両エリア同時存在の制御 | PlayMode | Medium |
| 先行ロード | 隣接エリアのバックグラウンドプリロード | PlayMode | Low |

### 設計メモ
- 各エリアは独立したUnityシーン（.unity）
- GameScene（永続シーン）+ エリアシーン（Additive）の構成
- プレイヤー・仲間・UIは永続シーンに属する（DontDestroyOnLoad不要）
- ロード中のフリーズ回避: 非同期ロード + allowSceneActivation制御

## 3D遠征の区画素材

坑道A・Bに入るときは、区画のローカル素材を取得してから加算シーンを読み込む。床にその区画のマテリアルを適用した時点で通行を開く。隣の区画が同時に開いている場合は、各区画の素材をその区画の退場まで保持する。外部から同じシーンを開いた場合も、遠征が取得したシーンの実体を基準に解放する。次周への切り替え後に旧遠征の加算ロードが完了した場合も、そのシーンを解放する。全体マップのテンプレートは遠征の起動時に取得する。[区画の取得・解放](../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.StageAssets.cs)・[アドレスと差し替え手順](../../docs/wiki/アセット管理.md)

## 同一区画のエレベーター

[Elevator3D](../../Assets/MyAsset/Runtime/World/Elevator3D.cs) は2つの [ElevatorStop3D](../../Assets/MyAsset/Runtime/World/ElevatorStop3D.cs) の位置を直線で往復する。水平、垂直、斜めのどの方向でも経路に沿った速度は一定。停留所の[レバー](../../Assets/MyAsset/Runtime/World/Lever3D.cs)はそこに台を呼び、台上のレバーは反対側へ出発させる。移動中はレバーの操作を無効にして両端の柵を閉じ、到着側の柵だけを開く。騎士、シスター、出撃中の召喚兵、敵のうち台に接地している個体へ同じ移動量を加える。歩行やジャンプは通常どおり受け付ける。区画を読み直すと始点に戻る。

### 配置と連動

1. [往復台のPrefab](../../Assets/MyAsset/Data/PLACEHOLDER_ElevatorShuttle3D.prefab) を置き、`Start stop` と `End stop` を台の上面の中心に合わせる。2点を台の子にしない。高低差は2点の Y 座標で決まり、ギミック固有の上限はない。レバーは乗り場に合わせて個別に動かせる。固定床を台の縁にそろえ、経路全体に台・柵・乗員が通る空間を確保する。移動中は台の下や進路に入れない構造にする。
2. 出発する停留所の `On Departure` か、到着する停留所の `On Arrival` に連動先の台を登録し、`MoveToStart` または `MoveToEnd` を選ぶ。複数登録すればまとめて動かせる。移動中、無効な台、指定先にいる台は指示を無視する。初期配置では到着イベントは発火しない。
3. [遠征デバッグの配置例](../../Assets/MyAsset/Data/PLACEHOLDER_Elevator3D.prefab) では水平移動台の終点で壁を消し、隠し通路を有効にして、奥にある台を中継地点へ呼ぶ。乗り継いで戻るときも操作できる。[試遊手順](../../docs/wiki/遠征デバッグ.md#エレベーターの試遊)

## 3D遠征の会話・依頼・遭遇

騎士とその依頼ジャーナルは永続シーンに置く。隣接区画のNPC、依頼目標、遭遇は同じ物理世界で、かつ `LevelStreamingController` が利用中の区画として管理している間に利用できる。先読みのみの区画は通常移動または転移で利用を開始してから対象になり、アンロード要求が受理された区画は解放完了を待たず対象から外れる。

区画に配置した会話・店のNPCは近くにいれば操作の候補に加わる。操作を押し始めたときの相手と騎士の登録世代を確認し、完了時にも範囲と利用状態を調べる。セーブが復元されたら、以前の押下と処理待ちの操作は失効する。区画の依頼人はシーン間参照なしで永続シーンの騎士と依頼ジャーナルを使う。目標の到達と報告はそのジャーナルの節を一度ずつ進める。

加算区画の遭遇は騎士がその区画の床に着いてから自動開始する。同じシーンの騎士を直接指定した場合は、騎士と目標を利用できる時点で自動開始する。セーブ復元中や目標の有効化前などに開始できなかった場合は、条件がそろうまで待つ。進行中は開始時の登録世代とセーブの復元状態を照合し続ける。世代の変更、セーブの復元、区画の解放で試行を中止する。終了通知は試行ごとに一度だけ送り、区画にいる間に自動開始を繰り返さない。

集団戦は同じ区画の遭遇試行が確認した騎士を使う。騎士は所属シーンを保ったまま区画の目撃・攻撃の対象になり、区画の敵への標的指定も発令できる。遭遇試行が終了したら、騎士の集団戦号令の受付も終了する。

通常移動でも、解放を始めた区画に引き返した場合は解放完了後に一度だけ読み直す。方向付きの境界は、騎士が中に留まって逆方向へ向きを変えた場合も検出する。 同じ境界で到着先のロードと離脱元の解放を指定した場合は、各要求の受理を個別に記録する。方向の指定にかかわらず、騎士が境界内に留まっていれば、別区画の解放や活動区画の切替を待っていた操作だけを再試行する。重複要求と読込失敗は、その通過中に繰り返さない。 騎士の死亡・登録解除でその世代の通過記録を破棄し、転移などで身体が境界に入り直した場合は新しい通過として扱う。

ビルドに登録した区画の重複判定とUnityの読み込みには完全なシーンパスを使う。永続区画の公開名は設定値を保ち、加算区画の通知にはそのロードを最初に要求した名前を使う。フラグの保存キーは従来どおり活動区画に設定されたマップIDを使う。短いシーン名は登録先が一意なら同じ区画を指し、同名の区画を区別するには完全パスを指定する。ロード失敗時のフォールバックにも同じロードと所有管理を使い、到着後は通常の区画と同じ条件で解放する。フォールバック自体をロードできなかった場合はそこで停止する。

エディターや他のシステムがすでに読み込みを開始した区画には、遠征からの通常ロード・先読み・解放要求を受け付けない。待機列に入れた後に外部が先に同じ区画を確保した場合も、活動マップ・到達通知・フォールバックを変更せず待機を解除する。外部が区画を解放すれば改めて要求できる。遠征のロード後に他の所有者が同一シーンを追加で開いても、遠征が解放するのは自身の加算ロードが生成した個体だけ。プールの後始末はその解放が完了したときに行う。

鉱山から徒歩で坑道A、Bへ進むときは、ロード要求の境界を先に通る。次の区画が遠征で利用可能になるまで、手前の床端のコライダーが通路を塞ぐ。読み込みが遅れても入力を保持したまま床上で待てる。失敗時は手前に戻り、境界に入り直して再試行できる。BからAに引き返す床端にも同じ制御を置く。

復路は、Aへ戻って重複区間を抜けたところでBを解放する。鉱山に入ると永続区画を再び活動区画にしてローカルフラグの参照先を鉱山へ戻し、Aも解放する。往路の区画がまだ読み込み中に引き返した場合は、その完了後に復路の活動区画を確定する。

往路の読込完了を待たずに復路の方向付きトリガーを抜けた場合、復路が現在地のままなら、残った往路の要求を破棄予定の先読みに切り替える。これにより、後から読み込まれても活動区画は変わらず、訪問や自動保存を発生させずに解放できる。解放開始前に同じ区画へ再進入したら進行中のロードを再利用する。最後の滞在判定から退出判定までの間に往路が活動化した場合は、退出時に復路を再び活動化して往路を解放する。[単体試験](../../Assets/Tests/EditMode/LevelStreamingRuntimeTests.cs)

## 暁鐘遠征の連続試験

[暁鐘遠征](../../docs/reports/experiments/long-expedition-3d.md) では `LongExpedition3D` に騎士・シスター・HUD を常駐させ、北へ448 m ごとに `Reach01` から `Reach72` を接続する。暁鐘遠征・潮灯諸島・星渡り高原の各章に24区画ずつある。第24・48区画は章末の仕掛けを使って門を開き、境界手前の8 mに入ると次章を読み込む。通常区画では境界手前18 mから読み込む。各区画の床材は `stage-reach-NN` のラベルで取得し、離脱するとシーンと一緒に解放する。地域の壁と敵は共通プレハブを使用する。番人戦の間だけ、常駐側の HUD は騎士が参加中の加算区画の遭遇と戦闘床を参照する。

[訓練場](../../Assets/Scenes/LongExpeditionTutorial.unity) は野営地を永続シーンとする `training` 区画。タイトルで空き枠を選ぶと、[出発処理](../../Assets/MyAsset/Runtime/World/ExpeditionTutorial3D.cs) が通常の加算ロードを要求する。床の準備中は騎士の操作を止め、準備が整ってから騎士を配置する。訓練中は実際の入力割り当てを示し、通常攻撃で破壊できる的と、出発・省略用のレバーを置く。どちらのレバーでも野営地を活動中に戻し、騎士を元の位置に配置してから訓練場を解放する。訓練場を読み込めない場合は野営地で操作を再開する。訓練場を経由しても通常の72区画の訪問数、転移先、地図の範囲は変わらない。

遠征モックと暁鐘遠征の共通素材は、シーンからの参照に応じて読み込む。工兵と騎士のモデル（`Engineer`、`EngineerPackFit`、`GhostKnight`）と共通の会話UIは [Shared_ExpeditionWorld](../../Assets/AddressableAssetsData/AssetGroups/Shared_ExpeditionWorld.asset) にまとめる。`Galleries.shader` は `Shared_Rendering` に置く。[共有化の実測](AssetImport.md#両遠征の依存を共有した結果)・[登録と梱包の試験](../../Assets/Tests/EditMode/Integration_LongExpeditionTests.cs)

[Shared_Expedition](../../Assets/AddressableAssetsData/AssetGroups/Shared_Expedition.asset) は `Galleries.minekit` と4種類の敵プレハブをまとめてパックする。5種類の敵メッシュは同じファイルのサブアセットで、増援の Warden には区画シーンからも参照がある。共有素材の取得と解放は Addressables の依存関係に任せる。各区画のシーンと床材は [Stage_LongExpedition](../../Assets/AddressableAssetsData/AssetGroups/Stage_LongExpedition.asset) で個別にパックする。[区画の再構築](../../Assets/MyAsset/Editor/LongExpeditionBuilder.cs) でもこの分け方を維持する。

[野営地](../../Assets/Scenes/LongExpedition3D.unity)の出撃地点は42か所。加護Lv.5で工兵40体を呼べるようにし、予備を2か所設けている。`ExpeditionSummonDeployment3D.encounters` に登録するのは[南門の封印戦](TotalWarPurification.md#暁鐘遠征の南門)の1件。訓練場や北の区画はこの登録に含めない。[出撃地点の重複と接続先の検査](../../Assets/Tests/EditMode/Integration_LongExpeditionTests.cs)・[4隊での守備と進軍](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Purification.cs)

暁鐘遠征ではシスターと通常編成の召喚個体が騎士から36 mを超えて離れたとき、または足場を失って騎士の足元より3 mを超えて落下したときに合流する。騎士の接地を待ち、[連携ワープの着地判定](../../Assets/MyAsset/Runtime/AI/CoopWarpLanding3D.cs)で周囲の床、壁と他の個体との重なりを確認し、空きがなければ次の固定更新で再試行する。ほかのシーンでは `regroupDistance` の初期値0で補正を無効にしている。

第4・12・20区画の番人は、地面攻撃の半径（1.15 m）に入ると、[実際の接地面で届くか](DamageSystem.md#3d床攻撃の予告)を確認する。騎士が広間（Court）から坑道（Galleries）へ少し戻った場合、番人も歩いて床の継ぎ目を越えてから攻撃する。[入口で静止する試験](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Combat.cs)では、騎士が広間に留まる場合も確認する。第8・16・24区画の狙撃には射程7 mを使う。

遠征のシーン一覧の各パスには、ビルド対象の Addressables に同名のアドレスが1件あり、対応するシーンの `.meta` と GUID が一致する。暁鐘の区画 `ReachNN.unity` は、野営地の自動保存対象に1件だけ登録し、地図の区画 ID、転移先と現地の地点 ID、ステージ ID を `reach-NN` に揃える。PR の [登録検査](../../tools/check_expedition_scenes.py) でこれらの対応を確認する。

[経路検査](../../Assets/Tests/EditMode/Integration_LongExpeditionRouteTests.cs) では壁、床、門と枝道の実配置を確認する。[連続試験](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.cs) は第1区画から第72区画まで往復して野営地に戻り、不要な区画と床材が残らず、騎士の個体、進行フラグ、帰還時の登録数が保たれることを確認する。

### 暁鐘遠征の入場時間を調べる（#518）

Standalone では起動時に環境変数 `CAVE_ENTRY_TIMING=1` を指定すると、[計測用コンポーネント](../../Assets/MyAsset/Runtime/Streaming/ExpeditionEntryTiming.cs)が区画の読み込みごとに記録する。通常起動ではコンポーネントを追加せず、カメラの購読もフレームごとの計測も行わない。計測中は時刻を配列に記録し、開通したフレームと続く5フレームの `LateUpdate`、および到着の自動保存を観測してから `[EntryTiming]` のログをまとめて出力する。

| 記録 | 読み方 |
|---|---|
| `request` → `material-ready` | 待機列から実際のロードを始めてから床材を取得するまで |
| `scene-loaded` → `floor-ready` → `notify` | 加算シーンの有効化通知、床材適用、飛翔体の準備後に開通通知を始める時刻 |
| `active` / `preloaded` | 通知が戻った時点で区画が利用可能か、先読みのみか。到着の保存予約は通知中に行う |
| `camera-begin` → `camera-end` | 加算シーンの有効化後に画面に描画するメインカメラの URP コールバック間隔。GPU 完了や個々の床の可視性を測る値ではない |
| `save-queued` → `save-begin` → `save-writing` → `save-ok` / `save-failed` | 到着の保存予約、次フレームでの取得開始、ワーカーへの引き渡し、メインスレッドでの確定結果。ワーカーの待ち時間はフレーム停止時間と区別する |
| `preview-begin` → `preview-submitted`、`readback-begin` → `readback-end` | [保存用カメラの再描画と読み戻し](../../Assets/MyAsset/Runtime/World/ExpeditionScreenshot3D.cs)。非同期読み出しでは完了までに複数のフレームが進む。停止時間は各 `late` の `dt` と照合する。描画しないテスト実行では出ない |
| `late` | フレーム番号、要求からの経過ミリ秒、前回の LateUpdate からの実時間 `dt`。初回描画で待った時間は次の `dt` に現れ得る |

同じ非 Development の Player を同一解像度で起動し、新規スロットで野営地から北へ歩く。区画を解放するまで野営地へ戻り、同じ経路で再入場する。初回と再入場について、実 GPU とソフトウェア描画でそれぞれ環境変数を設定した場合と外した場合を比較する。両方で外部からフレーム提示間隔を記録し、描画デバイス、キャッシュの状態、最長フレーム、境界での移動継続、保存した枠からの再開を照合する。`superseded`（次の要求で打切り）、`sample-limit`（記録上限）、`save-timeout`（300フレーム以内に確定を観測できず）は完走に数えない。

## 本番ステージのデータ駆動カタログと運用境界（#673）

本制作で手作業のステージを追加する際は、C# 配列（`ExpeditionSceneLoading.s_CatalogPaths` や `LongExpeditionRoute`）を編集せず、[ExpeditionWorldCatalog](../../Assets/MyAsset/Core/Map/ExpeditionWorldCatalog.cs) の ScriptableObject アセットを正本とする。

- 1 つの `ExpeditionWorldCatalog` エントリに、`scenePath`、`stageId`、`isPersistentHub`、`includeInMap`、`area`、`fastTravelPointId` / `fastTravelDisplayName`、`autosaveOnArrive`、`minimapCorridors` をまとめて記述する。
- タイトルの `ExpeditionTitle3D` にも同じカタログを割り当てる。永続ハブ（`isPersistentHub`）だけが開始・再開先として自動認識され、`supportedScenePaths` への重複登録は不要。単独で起動できる他のシーンは `supportedScenePaths` で明示的に許可する。加算専用の区画は指定しない。
- 永続ハブシーンの `LevelStreamingController`・`ExpeditionWorldMap3D`・`ExpeditionFastTravel3D`・`ExpeditionAutosave3D` に同じカタログを割り当てると、各コンポーネントのローカル配列が空の場合に自動で展開され、`ExpeditionSceneLoading` への動的登録とミニマップの任意通路描画も行われる（既存の通常遠征・暁鐘遠征の Inspector 配列はそのまま後方互換を維持する）。
- 静的検査（[check_build_placeholders.py](../../tools/check_build_placeholders.py) / [check_expedition_scenes.py](../../tools/check_expedition_scenes.py)）も `ExpeditionWorldCatalog` アセットに登録されたシーンパスをカタログ対象として認識する。
- **運用境界**: `Assets/Scenes/LongExpedition/` 配下は `LongExpeditionBuilder` の再生成対象（試験・検証盤面）であり、再構築すると直接編集が上書きされる。本番の手作業ステージは別フォルダ（例: `Assets/Scenes/Production/`）と専用の `ExpeditionWorldCatalog`・Addressables グループに分離して運用する。

