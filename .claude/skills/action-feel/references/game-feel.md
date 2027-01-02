# 操作と結果をつなぐ

押したつもりの時点を選び、機器のイベント、ゲーム内の要求、受理・保留・破棄、行動開始、予備動作、有効化、接触、実ダメージ、効果音・表示、次に操作できた時点を順に追う。入力から最初に分岐した箇所を先に直す。受付を長くする前に、遅延、押しっぱなし、古い予約、出し切りの意図を分ける。

```bash
python3 -B tools/cave.py trace "$recording" --json
python3 -B tools/cave.py feel trace "$recording"
python3 -B tools/cave.py feel diff "$baseline" "$replay"
```

`recording` は戦闘診断のセッション JSON。`firstMs` は入力要求からの実時間、`tick` は記録された更新番号。`Input` は機器の押下時刻とは限らない。`Completed` と再入力可能な時刻は別に測る。時間停止や一括進行で実時間と行動時計がずれる。落ちた行、入力の欠落、未決着を先に見て、部分記録から率を出さない。`diff` は同じ初期状態、入力列、更新周期で再生したときのイベント順と相対 tick を照合する。映像や人間の反応速度の比較には使わない。

| 評価軸 | 記録する事実と反例 |
|---|---|
| 操作性 | 意図した要求のうち受理・期限切れ・中断・意図しない後発の件数、初動までの時間、狙った間合いでの空振り |
| 難易度 | 敵の予告から攻撃、回避可能時間、反撃機会、被弾、撃破時間、未撃破の打ち切り |
| 上達の余地 | 同じ能力で距離を測る戦法と連打を比べ、戦法を固定して認識・実行誤差を加える |
| 爽快感 | 接触と音・停止・姿勢の差、人が気持ちよいと答えた場面と逆の例 |
| 視認性 | 予告が見えた時間、遮蔽、ロックオンと再認識、攻撃方向を読めた人数と分母 |

一つの点数に合算しない。例えば受付率が上がっても、連打で反撃を無視できる、攻撃が終わってから意図せず転がる場合は保留する。

## 参考にした手順

[jeo-skills の Game Feel](https://github.com/akillness/jeo-skills/blob/main/.agent-skills/game-feel/SKILL.md) の因果関係の確認、[Agentic Gamedev Skills](https://github.com/abagames/agentic-gamedev-skills) の `maximizing-game-feel`、`implementing-gameplay-invariants`、`localizing-game-state-divergence` を参考に、本作の入力要求と戦闘イベントに合わせた。別作品の時間や成功率は本作の目標値に流用しない。
