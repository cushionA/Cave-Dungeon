# 暁鐘の例　泥の船着場

「両方のレバーに寄る最短距離を保ち、宝箱を取ると少し遠回りになる回遊路を作る」を試す。これは一例で、別の区画の条件はその場で決める。第34区画では宝箱のそばを通っても最短距離は変わらず、そこで見張りを倒せば出口の隊長を避けられる。[攻略目的と距離の比較](../../../../docs/reports/experiments/2027-01-01_room-identity.md)。[現行と200案の比較図](../../../../docs/reports/experiments/2027-01-01_reach02.html) は手元のブラウザで開き、条件や経由地点を切り替えられる。

1. `python3 -B tools/cave.py world 泥の船着場` と [区画データ](../../../../Assets/MyAsset/Core/Map/LongExpeditionRoute.cs) を照合する。第2区画は入口 (0, 0)、レバー (−4, 4) と (5, 11)、宝箱 (−1, 7)、中継門 (0, 18)。列と行をワールド座標に直すときは X = 列 × Step、Z = (区画番号 − 1) × Length + 行 × Step。今回の Step は20 m、Length は448 m。
2. 元の曲がり角 A〜D と環状路を記録する。プロジェクト外の一時コピーで、その区画の A〜D と Loop だけを置き換え、既存の `ForEachRoad` へ渡す。実装や区画表を別管理しない。[生成側](../../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Routes.cs)はこの値で壁、矢印、敵集団の起点も変える。
3. 抽選の再現例では .NET 8 の `new Random(seed)` に0〜199を渡した。各列を −4〜4 の昇順から `Next(候補数)` で選ぶ。A は First、B は Cache と A、C は Second と B、D は C を除く。最後に `Next(4)` の0〜3を None、First、Second、Both に対応させる。
4. 道を隣接マスの双方向の辺に分割し、入口から (0, 1) を接続する。現在地、レバー2個、宝箱の状態で幅優先探索し、中継門までの距離を比べる。第2区画は両方のレバーが必須。一般には `EitherRelay` と実際の門の条件を確認する。門の先の戦闘や次区画への距離を含めない。

| 案 | A, B, C, D | Loop | 必須経路 | 宝箱経由 | 判断 |
|---|---|---|---:|---:|---|
| 現行 | −2, 1, 3, −1 | None | 760 m | 840 m | 戻る枝道 |
| seed 15 | 1, −3, −1, 3 | Both | 760 m | 760 m | 宝箱への追加距離が消える |
| seed 57 | 1, 0, 1, 2 | Both | 760 m | 800 m | 40 mの寄り道。次に敵の射線と帰路を比較 |
| seed 196 | −3, 0, 3, −1 | Second | 760 m | 800 m | 第1レバーから20 m引き返す。第2レバーは同じ距離で北へ抜けられる |

[既存の経路試験](../../../../Assets/Tests/EditMode/Integration_LongExpeditionRouteTests.cs) は保存済みの壁と通行方向、門の条件、章全体の距離を検査する。上の表は中継門までの中心線を比較した。[旅程図と試遊ノート](../../../../docs/reports/experiments/long-expedition-atlas.html) はこの区画の門から出口までの88 mも含み、現行は848 mと928 mになる。実配置に移した場合は `FirstReach_Minimap_` や `SecondReach_TwoInteractions_` など該当する [ミニマップ](../../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Hud.cs) と [再入場試験](../../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.cs) を選ぶ。
