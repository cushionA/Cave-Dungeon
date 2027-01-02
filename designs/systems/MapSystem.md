# System: MapSystem
Section: 1 — MVP

現行3Dは [遠征の全体マップ](#3d遠征の全体マップ) と [移動](PlayerMovement.md) を参照する。旧2Dのカメラ・タイル寸法は引き継がない。

## 履歴｜旧2D試作の責務
2Dタイルマップ管理、カメラ追従、ミニマップ、全体マップの表示と更新。

### 依存
- 入力: タイルマップデータ、プレイヤー位置、LevelStreaming（エリア情報）
- 出力: カメラ位置更新、マップUI更新、OnAreaTransitionイベント

### コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| CameraController | プレイヤー追従・カメラ境界 | Yes |
| MinimapRenderer | ミニマップUIの描画 | Yes |
| WorldMapUI | 全体マップの表示・操作 | Yes |
| MapDataManager | 訪問済みエリアの記録 | No |
| AreaBoundary | エリア境界定義（Collider Trigger） | Yes |

### カメラ追従
```csharp
// スムーズ追従 + デッドゾーン
Vector2 target = player.position + lookAhead * moveDirection;
camera.position = Vector2.SmoothDamp(camera.position, target, ref velocity, smoothTime);
camera.position = ClampToBounds(camera.position, currentAreaBounds);
```

### ミニマップ
- RenderTextureベースのリアルタイムミニマップ
- 訪問済み/未訪問の霧表示
- プレイヤー・仲間・敵のアイコン表示

### 全体マップ
- ポーズ中に表示
- エリア一覧 + 探索率表示
- ファストトラベル先の選択（SaveSystemと連携）

### 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| カメラ追従 | スムーズ追従+デッドゾーン+境界クランプ | PlayMode | High |
| ミニマップ描画 | RenderTextureベースのリアルタイム表示 | PlayMode | High |
| 全体マップ表示 | ポーズ時の全体マップUI | PlayMode | Medium |
| 訪問記録 | エリアの探索率管理 | EditMode | Medium |
| エリア境界 | Triggerによるエリア検出 | PlayMode | Medium |

### 設計メモ
- カメラのorthographicSize=7（asset-spec.json準拠）
- エリア境界はLevelStreamingのトリガーと兼用
- 全体マップデータはSaveSystemで永続化

## 3D遠征の訪問地点表示

3D遠征では、ファストトラベル地点を操作すると開いた地点の名前を「現在地」として表示する。移動先には同じセーブスロットで訪問済みの他の地点を表示する。訪問フラグは配置された地点IDで保存する。 [転移画面](../../Assets/MyAsset/Runtime/World/ExpeditionFastTravel3D.Menu.cs)・[訪問記録](SaveSystem.md)

## 3D遠征の転移地点

転移画面に現在地と、遠征の地点一覧に設定された発見済みの転移地点数を表示する。現在地も数に含め、未発見地点の名前は表示しない。先読みだけでは地点を発見せず、数値はスロットの訪問記録から求める。

## 3D遠征の全体マップ

M／View（Select）短押しで北を上にした平面図を開く。鉱山、坑道A・B、番人の闘技場、東橋、残響の洞穴の床の位置と幅を各区画のXZ範囲で描画し、騎士の足元の位置を印で示す。各区画の接地で訪問をスロットのフラグに記録し、現在地・訪問済み・未探索を色と文字で区別する。未探索の名前は伏せ、設定された区画数（通常遠征では6）を分母に探索数を表示する。先読みは探索数に含めない。地名は区画の中心に合わせて北から順に並べ、近い場合は文字が重ならないよう表示位置をずらす。床、騎士、ピンは元の座標を使う。[通常遠征の6区画](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.NavigationHud.cs)と[野営地を含む暁鐘遠征の73区画](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.cs)で、地名が重ならず、各地名の中心が対応する床の縦範囲に収まることを確認する。画面を開いている間は入力をUIに切り替え、「閉じる」またはキャンセルで騎士の操作に戻る。転移先の選択は引き続き転移地点で行う。[全体マップ](../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.cs)

## 3D遠征のマップピン

全体マップを開くと、平面図にカーソルが出る（初期位置は騎士の足元）。十字キーで1mずつ動かし、決定でピンを置く。暁鐘の縦方向のように1mが地図上の1単位に満たないときは、1回で地図上の6単位分動かす。カーソルを追ってスクロールし、ピンの編集後も操作位置を表示する。ピンのひし形にカーソルが重なると、中心でも縁でもそのピンを外す。マウスでは平面図を左クリックした位置で同じ操作をする。ピンは最大10個で、上限では「ピンは10個まで置けます」と表示する。閉じるボタンへは Tab で移り、キャンセルで閉じる。ピンはスロットごとにセーブに残り、旧セーブではピンなしで始まる。不正な項目を含むスロットはロード前の検証で止める。[ピン](../../Assets/MyAsset/Core/Map/MapPins.cs)・[操作](../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.Pins.cs)

クリックとピンの選択は同じ描画領域を基準に変換する。通常遠征と暁鐘のどちらも、`ExpeditionWorldMap3D.FindVisiblePin` が画面の印との重なりを調べ、`TogglePinAtCursor` が `MapPins.TryAdd` または `RemoveAt` で位置の一覧を更新する。騎士・カーソル・ピンの中心は、画面の縮尺に合わせて寸法が決まった後に各印の幅と高さの半分だけ移して揃える。[全体マップの表示設定](../../Assets/MyAsset/UI/ExpeditionWorldMap.uss)

## 3D遠征のミニマップ

通常遠征ではミニマップを表示する。暁鐘遠征では初期オフで、「設定」→「画面・描画」→「暁鐘遠征のミニマップ」で切り替える。選択は[端末設定](../../Assets/MyAsset/Runtime/ExpeditionDeviceSettings.cs)に保存する。オフでも全体マップとピンは使える。[暁鐘遠征の表示試験](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Hud.cs)

表示中は画面右上に、全体マップと同じ区画の平面図を北を上にして描く。騎士を中心に一辺30mの範囲を一辺160pxで映し、騎士の印は向きを示す突起ごと回る。シスターとピンも同じ縮尺で表示する。未探索の区画は描かない。騎士の操作中（Player の入力）だけ表示し、全体マップ・メニュー・店・会話の間は隠す。[ミニマップ](../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.Minimap.cs)

[区画カタログ](LevelStreaming.md#本番ステージのデータ駆動カタログと運用境界673)から地図を展開する場合、`minimapCorridors` があればその矩形を優先して描く。通路指定がない通常の区画では床の矩形を使う。

既存の暁鐘遠征の `Reach` 区画では、[シーン生成](../../Assets/MyAsset/Editor/LongExpeditionBuilder.Routes.cs) と同じ [経路データ](../../Assets/MyAsset/Core/Map/LongExpeditionRoute.cs) を使う。20 m 格子の本路と枝道に外幅20 m の縁を描き、その上に幅18 m の道を重ねる。交差点を縁でふさがず、行き止まりや並行する道の間に壁を残す。入口、戦闘床、次の区画への渡り廊下も表示する。門の開閉状態は地図に含めない。

現在の区画と、訪問済みの隣の区画で表示範囲に入る出入口だけを描く。移動中は地図全体を平行移動し、退出済みシーンの参照や再読み込みは不要。経路を差し替える際は [各章24区画の経路検査](../../Assets/Tests/EditMode/Integration_LongExpeditionRouteTests.cs) でシーン上の壁と各曲がり角の通行可否を照合する。

## ポーズ画面からの全体マップ

[遠征メニュー](../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.Preparation.cs)の「全体マップ」は、Esc／Start から開いた場合は時間を止めたまま、Tab／View 長押しから開いた場合は時間を進めたまま表示する。どちらもピンを編集でき、閉じると呼び出したメニューの「全体マップ」にフォーカスが戻る。メニューが終了すると地図も閉じる。探索中の [M／View 短押し](../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.cs) は時間を止めず、閉じると騎士の操作に戻る。
