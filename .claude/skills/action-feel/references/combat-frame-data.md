# 時間と空間の境界を測る

## 装備から判定まで

```bash
python3 -B tools/cave.py master refs PLACEHOLDER_ExpeditionSwordLight1
python3 -B tools/cave.py feel profile --attack PLACEHOLDER_ExpeditionSwordLight1
```

[入力の解決](../../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) → 装備アクションと段 → AttackInfo → MotionDefinition → [登録時の値](../../../../Assets/MyAsset/Runtime/Combat/ActionCatalog.cs) → [空間判定](../../../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialCombat.cs) と [移動中の再判定](../../../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialRepeat.cs) を照合。`profile` は近接技のデータと境界の試験候補を出す。実行時の倍率、派生、装備の差し替えは [PlayMode](../../../../Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Feel.cs) で再確認する。

- ローカルの前端は `localCenter.z + halfExtents.z`。敵の中心までの距離、敵の表面までの距離、横幅と高さ、実移動を別列にする。AI の `effectiveRangeMax` は攻撃ボックスの寸法ではない。
- 同じ向きと開始位置で前端だけを短縮、初段の踏み込み速度だけを低減、両方、現行を測る。移動中の入力を解く条件や走り込みも対照にする。接触時の前進と最終移動は分ける。半径や公称移動を足した値は試験点を置く目安に限る。
- 初段の実行は装備技を解決して行動と移動を手動で進める。パッド対照は静止から実際の入力を通す。`plan.json` の id で `observations.jsonl` と結合し、`activeTick`、`contactTick`（未接触は −1）、`damage`、`advance`、`contactAdvance`、`blade` を確認する。接触は対象へのダメージイベント。HP 損失、ガードや被弾演出は別。
- 隣接した命中と空振りの全区間を `refine` で狭める。逆転や近距離の穴も記録する。切替なしは上限不明。例として `python3 -B tools/cave.py feel report "$out/search" --hit-through 2.5 --miss-from 3` は「2.5 m 以内、3 m 以上」という仮説の違反件数を返す。`eligible` の判定対象は測った正面と壁だけ。壁と同じ位置で遮蔽なしなら届くかも確認する。
- 左右角とロック補正、上下差、壁、段差、坂を分離。標的だけ上下させた測定から坂での移動は判定できない。次に敵の接近・攻撃開始距離、ノックバック後の次段、空振り後の反撃、スタミナ当たりの結果を実敵で記録する。武器間では入力時間と相手を揃え、長い武器に懐や回復の不利があるかも比べる。

## 暁鐘遠征との照合

`run` に `--camp` を足すと、野営地でも隔離した保存先を使い、同寸の静止標的に仮想パッドで弱攻撃を出す。[野営地の対照](../../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Feel.cs) はゲーム側の通常更新を使う。`--capture` 併用時は `camp.png` も保存する。`report` の `controls` に装備と更新周期を照合した各対照をまとめる。有効になった最初の観測と HP が減った観測を分ける。模擬戦と野営地の tick の起点や描画順が一致するとは限らない。実敵や連戦への一般化は別に確認する。

## 受付の両端

`inputWindow` は連撃用。回避は [入力の保留と破棄](../../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.Dodge.cs) と [回避移行](../../../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialDodge.cs) で確認する。通常の近接技で有効時間の残りが `dodgeBufferBeforeRecovery` 以下になったら予約できる。`cancelPoint` が未設定でも回復中の専用移行がある。押下と解放を両方残す。

```bash
python3 -B tools/cave.py feel dodge --cancel 400 --buffer 120 --impact 550 --startup 80 --invulnerable 200
UNITY_TEST_FILTER='LightDodge_;InputTrace_;SwordLight_Releasing;ActionFeel_' bash scripts/run-unity-tests.sh PlayMode
```

上は仮想例。整数 ms で発動は解禁時刻と入力時刻の遅い方。入力は解禁のバッファ幅前から有効、無敵は開始を含み終了を含まない。着弾を覆う入力範囲を返す。受付・消費の順序や空間判定は別途確認する。

`boundaryTicks` は公称秒数を固定刻みに切り上げた前後の候補。`probes` は未実行の一覧。実測は `run` の初段・回避境界と選択した回帰試験だけ。ヒットストップ、被弾中断、スタミナ切れ、同時押し、ロック変更、描画遅延、壁と斜面は個別に再現する。ゲームの固定更新、行動時間、描画フレーム、実時間は分ける。
