# T2 3D入力シナリオ

## 設計

1. [Input Actions](../../../../../Assets/InputSystem_Actions.inputactions) と `PlayerCharacterInput3D` を読み、対象の入力・アクションマップ・タイミングを特定する。
2. 機能に合わせて、単一入力、複合入力、保持時間の境界、キャンセル、無効な状態での入力から必要なケースを選ぶ。
3. Input Systemのテストデバイスで入力状態を送り、フレームまたは固定更新を待つ。操作の結果は、行動実行や命中、移動、UI状態などで確認する。[入力パターン](../auto-input-patterns.md)

## 実行

対象の [3Dシーンとフィクスチャ](../test-scene-architecture.md) を選び、Unity Test Frameworkで実行する。例は実シーンでQの押下・保持・解放を送り、マルチロックした標的への着弾まで確かめる。

```bash
UNITY_TEST_FILTER=Game.Tests.PlayMode.CharacterMotor3DScenePlayTests.AuthoredScene_SkillHoldsASwordTargetMarkAndFiresOnRelease \
  bash scripts/run-unity-tests.sh PlayMode
```

出力先の `results.xml` でケースと合否を、`editor.log` で入力、アセット、シーンのエラーを確認する。結果が生成されなかった場合、フィルタに該当するケースがなかった場合、失敗した場合は成功として数えない。
