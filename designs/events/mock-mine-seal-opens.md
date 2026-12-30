# Event: mock-mine-seal-opens

遠征モックの「封印の門が開く」イベントを、[イベントの指示フォーマット](../../instruction-formats/event-scene.md)で書き起こしたもの。組み立て済みのシーンから読み取った内容で、騎士が祈り、台詞はない。[新規 Timeline 用の指示](mock-mine-seal-opens.timeline.json) と [制作手順](../../docs/wiki/演出制作.md) も参照。

## Meta
- name: 封印の門が開く
- scene: Assets/Scenes/ExpeditionEvent3DScene.unity
- registration: catalog
- completion_flag: expedition.mock.mine-seal-opened
- skippable: true
- duration: 2.8
- end: signal:2.65
- status: built

## Trigger
- type: interact
- entrance: Expedition event entrance
- scene: Assets/Scenes/ExpeditionMock3DScene.unity
- prompt: 坑道の記憶を見る
- radius: 1.8
- markers: Interaction sign（入口の子。再生済みになると消える）
- requires: none

## Cast

- knight:
  - source: exploration
  - mark: Knight prayer mark
  - end_mark: none
  - absent: continue
  - note: 探索中の騎士を立ち位置に移し、終了時に元の位置へ戻す。

## Props
- Gate mechanism: 門の一式の親。`Animator` を持ち、Timeline の Animation トラックのバインド先になる
- Left gate / Right gate: 0.58秒から2.35秒にかけて左右に開く（x を ±0.92 から ±2.82 へ）
- Seal: 封印。0.62秒までに少し浮き上がって膨らみ（y 1.65 → 2.1、拡大率 0.7 → 0.87）、2.35秒までに上へ抜けながら縮んで消える（y 3.02、拡大率 0.025）
- Left pillar / Right pillar / Lintel / Plinth: 門の柱・まぐさ・台座。動かない
- Seal light: 封印を照らす点光源（範囲 12、強さ 7）。動かない

## Shots

### 1
- time: 0-2.8
- target: Gate mechanism
- framing: wide
- move: stay
- note: Expedition event camera（画角 60）。再生オブジェクトの原点から (5.6, 4.2, -9) の位置で門の正面を写す

## Timeline

Timeline アセットは `Assets/MyAsset/Data/PLACEHOLDER_ExpeditionEvent3D.playable`。固定長 2.8 秒で、時間の進みは `PlayableDirector` の Unscaled Game Time。

| トラック | 種類 | 対象 | 内容 |
|---|---|---|---|
| Open the mine seal | animation | Gate mechanism（Animator） | 「Mine seal opens」で門と封印を動かす（0〜2.35秒） |
| Prayer at the seal | motion | knight | 0〜2.65秒まで `pray_loop` を再生する |
| Markers | signal | Expedition event playback（SignalReceiver） | 2.65秒の「Return to exploration」で `ExpeditionEventPlayback3D.Finish` を呼ぶ |

## Dialogue
- conversation: none

## Build Checklist
- [x] `ExpeditionEvent3DScene` を作り、遠征のシーンカタログ（`s_CatalogPaths` と Addressables の `Expedition_Scenes` グループ）に登録する
- [x] ルートに `Expedition event playback` を置き、`ExpeditionEventPlayback3D`・`PlayableDirector`・`UIDocument`（スキップボタン）・`SignalReceiver` を付ける。探索の範囲と重ならないよう高さ 150 に置く
- [x] 子に `Gate mechanism`・`Expedition event camera`（無効の状態）・`Seal light` を置き、`ExpeditionEventPlayback3D` の `director` と `eventCamera` を割り当てる
- [x] 騎士を `knight` に割り当て、立ち位置 `Knight prayer mark` と `pray_loop` を設定する
- [x] Timeline を作り、Animation トラックを `Gate mechanism` の Animator にバインドする。シグナル「Return to exploration」を 2.65 秒に置き、`SignalReceiver` から `Finish` を呼ぶ
- [x] 遠征モックに `Expedition event entrance` を置き、`NpcInteraction3D`（表示「坑道の記憶を見る」、半径 1.8、`onInteracted` → `ExpeditionEventEntry3D.Play`）、`ExpeditionEventEntry3D`（`eventScenePath` と `completionFlag`）、`ExpeditionFlagState3D`（フラグが立つ前だけ `Interaction sign` を出す）を付ける
- [x] 動作確認: 最後まで再生して探索に戻る、スキップで戻って再生し直さない、読み込み中の中断・読み込み失敗で操作が戻る（[イベントの PlayMode テスト](../../Assets/Tests/PlayMode/ExpeditionEvent3DScenePlayTests.cs)）

## メモ
- Timeline アセット（中のアニメーションクリップを含む）は仮素材（`PLACEHOLDER_` の接頭辞）。差し替えるまで、リリース前の仮素材検査で検出される。
