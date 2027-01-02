# 探索と独立検証

1. 決定論的な境界を先に調べる。同じ距離や同じ入力の繰り返しで独立標本の数を増やさない。前端と踏み込みの格子は条件表として扱う。
2. 操作のばらつきを加えるときだけ、対象となる遭遇、意図、成功条件、改善と悪化の許容幅、上限時間と打ち切り、主指標を先に書く。探索の初期予算を仮に各 20〜50 組とし、順序を交替する。無作為に変えるものと固定するものを区別する。
3. 同じ seed で一組の比較を行い、改善・悪化の不一致率から再試験の必要数を見積もる。敵 AI と入力誤差の乱数を分ける。主要な比較を先に一つ固定し、多数の仮説の検定は補正するか探索として報告する。
4. 探索に使っていない seed・敵・地形で固定した案を再試験。`plan --holdout` は別の距離・角度・上下差を試す同じ標的の確認に限る。一度見た検証条件を次の採否に使い回さない。人が複数回試す場合は人単位でまとめる。

## 一組の形式と実行

```json
{"scenario":"counter","enemy":"guard","terrain":"flat","ability":"precise","policy":"attack","split":"holdout","seed":9,"variant":"old","success":false}
{"scenario":"counter","enemy":"guard","terrain":"flat","ability":"precise","policy":"attack","split":"holdout","seed":9,"variant":"new","success":true}
```

一行は独立した試行の一案。測れなかった場合は `success` を `null` として `missingReason` を付ける。比較する二案だけを含む一条件の JSONL を作る。失敗例や死亡を勝手に欠測にしない。シーン、版、入力経路、条件、装備、判定定義を元ログと一緒に保管する。

```bash
python3 -m venv "$out/stats"
"$out/stats/bin/python" -m pip install -r tools/gameplay_evaluation/requirements.txt
"$out/stats/bin/python" -B tools/cave.py feel budget --gain 0.15 --loss 0.05
"$out/stats/bin/python" -B tools/cave.py feel compare "$pairs" old new --intervals
```

- `budget` は改善・悪化の同時確率の仮説から、不一致数で条件付けした両側正確検定の検出力を SciPy で計算する。例の有意水準は 5%、検出力は 80%。予算を段階的に増やすため十分な組数の候補を返す。上限以内で達しなければ `adequatePairs` は空。試行数を一律には決めない。
- `compare` は有効組数、片側欠測、各成功割合、差（新 − 旧）、改善数・悪化数と両側 McNemar 正確検定を出す。`--intervals` は Statsmodels で照合し、改善・悪化の各 97.5% 二項正確区間から差の保守的な同時 95% 区間を作る。不一致数 1000 以上は通常比較にも SciPy が必要。
- 有意差が出なくても同等とは限らない。採用には事前の許容幅と差の区間、同一条件の再生一致、反例と悪化した軸も見る。命中・視認・反撃可能性を別々に示し、一つだけ最大化しない。

## 手順自身の確認

同一の未変更ログと、入力消失・有効化が 1 tick 遅い・接触の欠落を一つずつ加えたコピーを用意する。`trace` 単独の件数と `feel diff` の最初の差を比較し、誤検知と見逃しを両方報告する。観測の欠損をゲーム本体の不具合と断定しない。
