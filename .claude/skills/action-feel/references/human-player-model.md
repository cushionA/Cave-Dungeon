# 操作能力と戦法を別々に変える

同じ遭遇、開始距離、装備、地形で一軸ずつ入れ替える。[Agentic Gamedev Skills のバランス評価](https://github.com/abagames/agentic-gamedev-skills/blob/main/.agents/skills/evaluating-gameplay-balance/SKILL.md) と [simulation harness](https://github.com/abagames/agentic-gamedev-skills/blob/main/.agents/skills/evaluating-gameplay-balance/references/simulation-harness.md) の情報制限、操作誤差、単純戦法との対照を本作に合わせた。

## 狙った間合いでの一振りを実行する

```bash
python3 -B tools/cave.py feel plan "$out/error" --ability human --aim 2.5 3 --seeds 42000 40
python3 -B tools/cave.py feel run "$out/error" > "$out/error.json"
python3 -B tools/cave.py feel spacing "$out/error"
```

`--aim` を指定すると正面の境界探索から誤差付きの空間試験に替わる。例は 2.5 m と 3 m を意図した場合に、42000 から 40 個の seed で距離と角度の誤差を加え、同じ標的に剣を振る。`human` は標準偏差 0.16 m と 5 度、`novice` は 0.28 m と 10 度の独立した正規誤差を仮定する。どちらも未校正。入力すると決めた静止単発に条件付け、見落とし、遅れ、移動、敵の回避は加えない。Unity で命中と空振りを測る。遠方で当たるほど有利とは限らない。

`spacing` は各距離内で同じ seed ごとに現行と比較。狙いをまたいで合算しない。追加の統計ライブラリがあれば `--intervals` を使う。[独立検証](statistical-protocol.md) は `--holdout` と未使用の seed 範囲を明示する。`--holdout` だけでは seed は変わらない。

## 観測と入力候補

```json
{"timeMs":100,"session":"B","visible":true,"mark":"front","distance":2.4,"angle":-10,"cue":"windup","visibleCount":2,"switched":true}
{"timeMs":350,"session":"B","visible":false}
{"timeMs":520,"session":"B","visible":true,"mark":"front","distance":2.1,"angle":0,"cue":"swing"}
```

```bash
python3 -B tools/cave.py feel replay "$cues" --ability human --policy attack --seed 41 --preferred 2.5
python3 -B tools/cave.py feel replay "$cues" --ability precise --policy predict --seed 41
```

- `cues` は観測機会ごとに一行の JSONL。`timeMs` は開始からの ms、`distance` は見積もれる距離 m、`angle` は相対角度。画面内投影、遮蔽、識別できる予告を映像側で判定し、見えない行の秘密情報を通常列に置かない。実行前の攻撃予定や正解ラベルを渡さない。
- `oracle` だけが画面外や `internal` の観測を使用できる。最適行動の証明にはならない。`precise` は見える範囲で誤差なし。`human` と `novice` は仮説の遅延、揺らぎ、距離・角度の誤差、見落とし、保持時間、連続操作間隔、対象変更や視認が途切れた後の再認識を加える。位置を透視し続けない。`calibrated` は校正標本から同時に抽出する。
- `attack` は間合い内で攻撃、`space` は近すぎると後退、`guard` と `dodge` は振りに反応、`predict` は予備動作を見て先行、`spam` は毎回の観測機会で回避を要求する。連打の比較では一定周期の観測列を与える。予測と反応を別にする。
- `commands` は押下・解放時刻、狙いと推定距離の入力候補。実際のゲーム入力や勝敗の記録とは区別する。ボタンを押した結果で次の状態が変わる場面は、Unity の仮想パッドへ渡して逐次観測し直すまでは評価保留。

## 人の記録で校正する

```json
{"series":"human","participant":"p01","device":"pad","session":"A","split":"calibration","missed":false,"delayMs":280,"angleError":-5,"distanceError":0.12,"reacquireMs":80,"holdMs":95,"intervalMs":180}
{"series":"human","participant":"p01","device":"pad","session":"A","split":"calibration","missed":true}
```

上は書式の例で、架空の値を校正に使わない。合図を知覚できた最初の時刻と、その意図で実際に押して離した記録を照合する。先読み、意図的な無視、見落とし、入力機器の遅延を分ける。距離と角度は推定値から実値を引く。参加者は匿名 ID とし、同一人物・機器の記録だけで作る。校正に使ったセッションを除き、別の敵・地形で見落とし率、誤差分布、戦法ごとの成績を実測と比較する。生ログは共有しない。

```bash
python3 -B tools/cave.py feel calibrate "$events" > "$out/model.json"
python3 -B tools/cave.py feel replay "$cues" --ability calibrated --model "$out/model.json" --policy dodge --seed 41
```
