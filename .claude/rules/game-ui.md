---
paths:
  - "Assets/MyAsset/UI/**"
  - "Assets/MyAsset/Runtime/**/UI/**"
  - "Assets/MyAsset/Runtime/Input/**"
  - "Assets/Tests/PlayMode/Expedition*Tests*.cs"
---

# 3D ゲームの画面と操作

公式 create-ui が未導入でもこの規約を使う。画面ごとに開く操作、状態の所有者、戻り先、ゲーム進行を止める範囲を決める。

- [遠征メニューの採用見本と検証手順](../../designs/ui/DESIGN.md) で表示の優先順位、素材の交換場所、画面比率ごとの確認項目を参照する。
- [UI 素材](../../Assets/MyAsset/UI) の既存 UXML、USS、共通スキンを優先する。要素名と C# の取得先を合わせる。表示はゲームの状態から再構築し、編集途中の値は保存時だけ反映する。キャンセル時に破棄する。
- [入力設定](../../Assets/InputSystem_Actions.inputactions) と PlayerCharacterInput3D を確認する。モーダル中は移動・攻撃・フィールド操作を抑止し、UI 側で操作を受ける。会話中に必要な進行や非モーダル HUD を一律に停止しない。
- 初期フォーカスとキーボード・ゲームパッドの移動順を設定する。再割り当て待機中はキャンセルを先に消費する。子画面を閉じたら親の選択位置へ戻す。タイトルの設定からはスロット画面へ戻し、遠征では最後のモーダルを閉じてから Player 入力を復帰させる。
- 保存、戻る、無効化、シーン遷移で購読・入力捕捉を解除する。開閉に使った決定入力やクリックが同じフレームで攻撃や再表示を起こさないようにする。再表示後も 1 操作で 1 回だけ処理する。
- [設定画面テスト](../../Assets/Tests/PlayMode/ExpeditionConfigPanel3DPlayTests.cs) と [モーダル入力テスト](../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.ModalInput.cs) を参照し、保存とキャンセル、再表示、フィールド操作への復帰を PlayMode で検証する。表示変更時は長い日本語、解像度差、選択状態を画面で確認し、未確認のデバイスや条件を記録する。
