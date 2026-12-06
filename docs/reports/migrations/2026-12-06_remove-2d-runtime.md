# 旧2D実行経路の撤去

調査基準は #270 取り込み後の `b81ebfde`。実行・Editor・テストのソースは型名と参照元を照合した。`CharacterVitals.position` はUnityのコンパイル設定でRoslynを用い、読み取りと書き込み100箇所を記録した。アセットは保存されたコンポーネントとスクリプトのGUID、Addressablesからの参照を照合した。 [調査明細](2026-12-06_remove-2d-runtime.tsv) [#271](https://github.com/cushionA/Cave-Dungeon/issues/271)

## 取り込み順

1. #279 が旧2D AIの観測、射線、判断キュー、号令配送を撤去済み。3Dから使う条件・対象選択・モード調停は引き続き使う。 [#279](https://github.com/cushionA/Cave-Dungeon/pull/279)
2. 3Dのロック選択・画面投影・警告描画と、状態異常アイコンを現行の入力、戦闘、HUDへ移す。共有の飛翔体PrefabをUnityで保存し、既存のAddressablesアドレスとSpriteを保つ。
3. 旧キャラクター、2D物理・戦闘・入力・カメラ、試作シーンとEditorの生成コマンドを撤去する。固定更新はアクター登録の確認、空間表の同期、共通行動・飛翔体・回復処理の順に実行する。
4. `CharacterVitals.position` を削除する。位置を使う判断とテストは3Dの空間表、または足元のXZを明示した観測を使う。モード関連テストは提案を調停してから結果を読み、ルールの先勝ち、設定スナップショット、切り替え通知を検証する。

手順2〜4を同じPRで取り込む。3Dに必要なアセットとコードを一緒に差し替え、取り込み時点で両者を読み込める状態にする。

## 共有処理とアセット

| 撤去前の依存 | 3Dの実行経路 |
|---|---|
| `GameActionRuntime` の旧攻撃、弾、移動出力 | 3Dの技は `Execute3D` と `HandleSpatialExecution` へ渡す。近接、弾、爆風の被弾は物理ワールドと世代を照合して `DamageReceiver` で解決する。 |
| 旧入力・HUDのマルチロック用ヘルパー | `PlayerCharacterInput3D` が画面投影と8方向入力を処理し、`MultiLockTargeting3D` が射程、世代、陣営、射線を照合する。マーカーと方向警告は3DのHUDが描画する。 |
| 2Dと3Dに共通だった弾の見た目 | `PLACEHOLDER_ProjectileDot` の既存Prefabは `SpriteRenderer` とSpriteを使う表示用アセットに変更した。`PLACEHOLDER_GroundBurst` と `PLACEHOLDER_MultiLockShot` から使うアドレスとGUIDを維持する。 |
| 旧2Dのキャラクター検索 | 会話と関係値の参照はGameManagerに登録された3Dキャラクターから解決する。 |
| `CoreTestScene`、`PrototypeScene`、2Dシーンテンプレート | 3D遠征の起動シーンは `ExpeditionBootstrap`。両試作シーンと作成ツールを撤去する。旧正投影カメラとProCamera2Dアダプターも削除し、起動要件を更新する。 |

3Dの水平距離、ガード角度、画面座標には `Vector2` を使う。Spriteは飛翔体と床上の表示に使う。セーブのHP・MPなどは既存の保存項目で、今回外した位置列は実行中のSoAにだけあった。

## 検証結果

- Unity 6000.6.8f1で、PlayMode全体の729件と最終差分の関連PlayMode 70件が成功した。遠征と戦闘のシーン、ロックオン、飛翔体、警告、連携、世代付き空間同期を検証した。表示用の弾Prefabは既存アドレスで読み込め、Spriteが取得できた。
- 最終差分のEditMode全体は2,249件成功した。失敗は両モードとも0件で、全体テストの明示実行用の比較テストは各1件スキップされた。
- 既存のシーン、Prefab、ScriptableObject、シーンテンプレートを削除GUIDと照合し、旧コンポーネントと削除済み参照は0件だった。接続済み呼び出し経路332件の参照検査とPythonテスト54件も通過した。
