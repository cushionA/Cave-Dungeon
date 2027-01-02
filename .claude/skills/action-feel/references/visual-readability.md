# 画面から分かる間合い

`python3 -B tools/cave.py feel run "$out/search" --capture` でパッドの命中時に `contact.png` を撮る。描画可能な Editor を使う。診断用の真横の正投影で、命中後に他の描画を一時的に隠し、標的の CharacterController と同寸の表示用カプセルを置く。試遊者視点の見え方は別途確認する。

- 現行の初段は予備動作から回復直前まで `Sword/Blade` と `Sword/Point` の姿勢を固定刻みで記録。`forwardEdge` は両方の立方体の頂点の最大前方座標。開始位置をゼロとする。モデルを差し替えたら頂点かソケットに合わせて取り直す。
- `activeSeparation` は正面・同じ高さで標的の手前端から有効中の刃の最大前端を引いた値。正なら少なくとも採取した時点では前後に隙間がある。負でも斜めや上下の接触は証明できない。`gap` は中心線・先端と標的表面の標本距離。連続した剣の面積、残像、エフェクトや画面に出る時刻の測定には使えない。
- ヒットしたのに届かない例と、見た目が重なって空振る例を保存する。補助範囲を縮める案と、姿勢や軌跡で距離を伝える案を別々に比べる。操作復帰、ヒット音、打撃感、敵の予告を消していないか確認する。
- 実戦映像は同じ視点・解像度・ロック対象で前後を揃え、予告開始、画面内で向きが分かる最初の絵、接触、姿勢復帰を時刻付きで抜き出す。[混戦と音](../../evaluate-gameplay/references/presentation.md) の手順で、情報が隠れる秒数と、人が予想した攻撃方向・距離・対象の正誤を分ける。

[Agentic Gamedev Skills](https://github.com/abagames/agentic-gamedev-skills) の `auditing-game-screen-readability` と `gating-intent-legibility`、[Claude Game Skills のアクション戦闘](https://github.com/Xyloforge/claude-game-skills/blob/main/skills/game-detail-bar/genres/action-combat.md) を参考にした。
