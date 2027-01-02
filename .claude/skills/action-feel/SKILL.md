---
name: action-feel
description: アクションの手触り、操作性、先行入力や回避、攻撃リーチ、刃と判定のずれ、武器・スキル・魔法・敵・味方の性能差を、攻撃の時間や角度、実効DPS、移動、防御、アーマーなどから検証し調整するときに使う。
argument-hint: "シーン・装備・行動、入力と間合いの仮説、守る反例"
---

# いつ、どこから操作すれば狙った結果になるか

[evaluate-gameplay](../evaluate-gameplay/SKILL.md) の戦闘評価を担当する。新しい技の登録や派生は [技の制作](../create-combat-action/SKILL.md) から始める。手触りが悪いという相談だけでも、再現可能な一手と反例を選び、計画から実測まで進める。

1. 版と未保存の変更、Unity 版、シーン、利き手・装備・構え・段、相手と地形、入力経路を控える。[edit-master-data](../edit-master-data/SKILL.md) で参照先を解決する。操作中の装備技とフォールバックを混ぜない。
2. [操作と結果](references/game-feel.md) の仮説を一つ決める。正しく選んだ間合いでの空振り、遠すぎる命中、反撃を受ける余地など、改善と引き換えに失いたくない条件を先に書く。仕様がなければ境界と反例を報告し、仮の目標を採用値にしない。
3. [時刻と空間の試験](references/combat-frame-data.md) でマスタ値を抽出し、Unity 上で境界の両側を測る。[画面と判定](references/visual-readability.md) を同じ行動で照合する。単発の原因を確かめてから[操作能力と戦法](references/human-player-model.md)を別々に変える。
4. [対応比較](references/statistical-protocol.md) で変えた値、成功・失敗の分母、欠測、不一致、独立検証、悪化した条件を記録する。調整後は [playtest](../playtest/SKILL.md) で実地の遭遇と連戦を確認し、攻略への影響を総合評価に戻す。

## 武器・魔法・敵・味方の個性と釣り合いを比べる

性能差やバランス調整は [複数の条件を組み合わせた評価](references/combat-balance.md) から始める。`feel traits` でモーションごとの威力、発生・後隙、スキル、重量、ガード、アーマー、使い手の移動性能を照合し、どの状況で何が強くなるべきかを決める。

間合いと戦法には [役割別の試験](references/combat-roles.md) を使う。短い射程と踏み込みゼロは両立する。短剣なら技を合わせて回避し反撃できること、拳なら密着時の手数など、仮説ごとに調べる。命中率を上げるために弱点を自動で埋めない。

`feel roles` で得意距離と共通距離を測り、接近・空振り込みの実効 DPS、被弾、消費、技の回避成功を確認する。実測で役割の差が出ない場合は仮説と反例を残す。判定の形や初段の移動の切り分けには以下の剣の試験を使う。

## 片手剣の初段を測る

[run-tests](../run-tests/SKILL.md) の Unity 実行条件を確認し、対象プロジェクトのルートで実行する。`run` は PlayMode を起動する。以下の `plan` は模擬戦の騎士が装備する剣の静止弱初段用。

```bash
out=$(mktemp -d)
python3 -B tools/cave.py feel profile > "$out/frames.json"
python3 -B tools/cave.py feel plan "$out/search" --reach -0.5 0 --step 0 0.75 1
python3 -B tools/cave.py feel run "$out/search" > "$out/search.json"
python3 -B tools/cave.py feel refine "$out/search" "$out/finer"
python3 -B tools/cave.py feel run "$out/finer" > "$out/finer.json"
python3 -B tools/cave.py feel plan "$out/validation" --holdout --reach -0.5 0 --step 0 0.75 1
python3 -B tools/cave.py feel run "$out/validation" > "$out/validation.json"
```

野営地の実例は [剣の間合いと先行回避の測定](../../../docs/reports/experiments/2027-01-02_action-feel.md) を参照。装備やマスタを変えたら測り直す。

## 完了と取り消し

計画、実測 JSONL、入力経路と対照、テスト結果、再実行手順、判定を変える反例を残す。数値に `research`（研究）、`reference`（仕様・事例）、`hypothesis`（仮説）、`calibrated`（人の記録で校正）、`measured`（今回の計測）を付ける。人の感想と自動結果を分ける。

比較はテスト中だけの複製を使う。失敗した出力は保存して新しい一時パスでやり直す。実データへの適用は依頼範囲と共有先を確認したうえでマスタ編集の手順に従う。悪化したら今回触れた値だけを退避時の値へ戻し、同じ条件を再測定する。
