# 隣の部屋と遊びを変える

初めて描く部屋、同じ景色が続く区画、候補を絞るときに使う。隣の部屋か、今ある案を一つ選んで比較する。部屋は一度に進路や戦い方を判断できる範囲でよい。シーンを分ける必要はない。

## まず二つの図を並べる

地名や色を隠し、同じ入口条件で「何に気づくと、どこで何を選べて、その後どう変わるか」を各案一文で書く。休息や練習の反復を狙う部屋は、何から回復するか、次に何を試せるかで比べる。

| 図に載せるもの | 見るところ |
|---|---|
| 分岐と目印 | 最後に引き返せる位置から見える地形、敵、音、案内。初めて意味が分かる地点と、操作後に結果が分かる地点を分ける |
| 形と人の動き | 角、柱、橋、段差のどれが射線や隊列を変えるか。前衛と後衛の位置、敵の出現範囲、味方が合流できる場所、扉を塞がずに戻れる幅を重ねる |
| 目的と代償 | 必須行動、別解、任意報酬を分ける。追加距離がゼロでも、誰を倒すか、何を消費するか、次の区画で何が使えるかを比べる |
| 結果と失敗 | 操作直後に変わる門・案内・敵、まだ閉じている門、取り逃した時の往復、再訪・敗北後の状態を示す |

テーマを戻し、景観がその判断を助けるかを試す。例えば、水路の曲がり角から赤い枝道が見えると、広場に着く前に別の敵を狙えるか。見た目だけを入れ替えても同じ操作が続くなら、狙いに合わせて分岐の位置、守る対象、案内のどれか一つを変えて比べる。

## 景色から道を選べるか

[ミニマップなしの設計](../SKILL.md#ミニマップなしで道を伝える)では、図の経路線や地名を隠して操作視点に戻す。例えば座礁船の区画案では、南の分岐から船の傾いた帆柱を目印にする。正面の橋には刺さった矢、西へ続く桟橋には滑車を描いた旗を置く。西で角を曲がったら同じ船の側面と巻上機を見せ、横から乗れることを伝える。

**見通しの確認例**　南口を原点とする XZ 平面（m）で、東の巻上機 (42, 72) と南の鎖 (16, 20) を結ぶ線は、中心 (23, 32)、幅 2 m、奥行き 3 m の荷箱に重なる。操作直後は鎖の音と桟橋の灯りで帰路を示す。南へ進んだ角 (42, 36) から鎖までの線には荷箱がないので、そこで開通を見せる案を試す。実際の見え方は荷箱の高さやカメラで変わる。初見で帰れたか、再訪時に南から開いた道を見つけられたかを別に確かめる。

## 攻略の選択から仕掛けを選ぶ

採用した仕掛けから、その区画の選択に必要なものを選ぶ。Issue で仕様を確認し、対象版のコード、配置、テストで使えるかを調べる。未実装や未確認のものには図でその旨を記し、仮の通り方も添える。

| プレイヤーが考えること | 使う仕掛け | 現地で確かめること |
|---|---|---|
| 下りた先から戻れるか | [落下・落水からの復帰 #693](https://github.com/cushionA/Cave-Dungeon/issues/693)、[はしご・縄ばしご #695](https://github.com/cushionA/Cave-Dungeon/issues/695) | 降りられる足場と危険な水面を見分け、上から近道の行き先を確認できるか |
| どこを通り、いつ渡るか | [侵入判定 #694](https://github.com/cushionA/Cave-Dungeon/issues/694)、[ダメージ床・周期罠 #699](https://github.com/cushionA/Cave-Dungeon/issues/699)、[時限スイッチ #702](https://github.com/cushionA/Cave-Dungeon/issues/702) | 手前で危険と退避先を予測し、失敗後に再挑戦できるか |
| 仲間を残すか、荷物を運ぶか | [感圧床 #696](https://github.com/cushionA/Cave-Dungeon/issues/696)、[押せる箱 #701](https://github.com/cushionA/Cave-Dungeon/issues/701) | 何が門を開け続けているか、どこで仲間を呼び戻せるか |
| 道を変えるとどこへ抜けられるか | [跳ね橋・回転橋 #697](https://github.com/cushionA/Cave-Dungeon/issues/697)、[崩れる床・壊せる壁 #698](https://github.com/cushionA/Cave-Dungeon/issues/698)、[水位変更 #700](https://github.com/cushionA/Cave-Dungeon/issues/700) | 変化の前後で同じ目印を探し、新たに通れる道と失った帰路に気付けるか |

## 仕掛けを使う順で検査する

1. **予告と操作**　入口、分岐手前、操作範囲の端、使用直後で表示を記録する。[周辺案内](../../../../Assets/MyAsset/Runtime/World/ExpeditionFlagState3D.cs)は距離で競合し、[操作対象](../../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.Interaction.cs)によって表示が変わる。[HUD](../../../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs)と操作視点で確かめる。案内を早めて結果の表示を失うなら移設を見送る。
2. **対象の出現**　[出現地点](../../../../Assets/MyAsset/Runtime/AI/OrdinaryEnemySpawner3D.cs)と[操作半径](../../../../Assets/MyAsset/Runtime/Character/NpcInteraction3D.cs)を同じ縮尺で描く。最初に届く位置と、対象を出現させて戻った位置で試す。出現、消滅、攻撃の射程は別に測る。範囲内でも走査待ち、上限、撃破履歴で出ない場合がある。
3. **効果と残る道**　[レバー](../../../../Assets/MyAsset/Runtime/World/Lever3D.cs)と[火薬](../../../../Assets/MyAsset/Runtime/Combat/ExplosiveProp3D.cs)では操作できる陣営、爆風が届く対象、遮蔽、消費、連鎖を確認する。使い切りなら空振り後にも突破できるか試す。新しい罠、破壊報酬、増援を止める巣、落下後の復帰を使う案は、対象シーンで裏付けられるまで仮定と書く。

## 暁鐘の実例

[二つの門](../../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Routes.cs)は `Relay gate` と `Warden seal`。保存シーンの `Seal` と `Victory gate` で、条件の全一致・いずれか、フラグの範囲、閉じる対象を確認する。[日誌の出現](../../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Events.cs)と[読んだ効果](../../../../Assets/MyAsset/Editor/LongExpeditionBuilder.Tactics.cs)も別々に追う。

- 第33区画は片方の操作で中継門が開く。両方操作して日誌を読むと隊長を避けられる。第34区画は両方の操作が必須。宝箱側の見張りか広場の隊長を倒せば出口の柵が開く。第35区画では日誌も見張りも隊長の代わりにならない。
- 第38区画ではレバーの中心だけで試すと、手前から引いたときに対象がいない移設案を見逃した。[比較記録](../../../../docs/reports/experiments/2027-01-01_room-identity.md)の数値はこの区画の例に限る。

**返すもの**は比較図、各案の一文、残す違い、変更する一項目、棄却する観測結果と未確認点。実配置は[手配置の保護](../SKILL.md#生成と手配置を守る)、実測は[攻略評価](../../evaluate-gameplay/SKILL.md)へ進む。

[Claude Game Skills の Rooms with identity](https://github.com/Xyloforge/claude-game-skills/blob/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6/skills/game-detail-bar/genres/roguelite-runs.md#2-rooms-with-identity) などを参考にした本作用の手順。
