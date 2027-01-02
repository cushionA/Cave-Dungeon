# 入力を切り分ける

[出典とライセンス](../README.md) の 6.3 向け資料を遠征用に要約。`unity docs --package com.unity.inputsystem --content` と [入力設計](../../../../../designs/systems/InputSystem.md) を先に読む。

- [Input Actions](../../../../../Assets/InputSystem_Actions.inputactions) で Action Map、型、Interaction、Processor を照合する。押下フレーム、長押し成立、押し続けている状態は異なる。UI 開閉をまたぐ押下が二重発火しないか調べる。
- [PlayerCharacterInput3D](../../../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs) と実際の PlayerInput が参照するインスタンスで、マップの切替、ゲームパッドの再接続、表示中の操作ガイドを確認する。入力した機器、要求の発生、拒否・失効を分ける。
- 再割当の解除と保存・再読込の調査時だけ [元資料の例](references/rebinding-and-multiplayer.md) を参照する。複数人向けの構成は本編の前提に含めない。
