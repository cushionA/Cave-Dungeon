# 3Dプレイテストのシーンとフィクスチャ

実際のシーンを読み込むテストは、対象のフィクスチャがロードと解放を管理する。手で確認するときは、検証したい機能に対応するシーンを選ぶ。

| 検証する挙動 | 既存のシーン | `UNITY_TEST_FILTER` に渡せるフィクスチャ |
|---|---|---|
| 騎士の入出力、坂と橋、剣、マルチロック、床予告・飛来警告 | `Assets/Scenes/CharacterMotor3DTestScene.unity` | `Game.Tests.PlayMode.CharacterMotor3DScenePlayTests` |
| 遠征の地点指定、補給・状態変化、戦闘の切替、専用セーブ。[cave コマンドの使い方](../../../../docs/wiki/遠征デバッグ.md) | `Assets/Scenes/ExpeditionDebug3DScene.unity` | `Game.Tests.PlayMode.ExpeditionDebug3DScenePlayTests` |
| 遠征のHUD・操作、仲間、探索中の号令、加算区画、保存 | `Assets/Scenes/ExpeditionMock3DScene.unity` | `Game.Tests.PlayMode.ExpeditionMock3DScenePlayTests` |
| 集団戦の配置、集合、集中攻撃 | `Assets/Scenes/GroupBattle3DTestScene.unity` | `Game.Tests.PlayMode.GroupBattle3DScenePlayTests` |
| 敵射手による爆発物の起爆と連鎖 | `Assets/Scenes/ExplosiveChain3DTestScene.unity` | `Game.Tests.PlayMode.ExplosiveChain3DScenePlayTests` |

シーンの地形に依存しない入力・戦闘の検証には、`PlayerCharacterInput3DPlayTests` と `SpatialCombat3DPlayTests` のように専用の物理空間を用意するフィクスチャもある。テストが読み込むシーンや生成するコンポーネントは、フィクスチャのセットアップで確認する。

遠征全体を手で確認するときは `Assets/Scenes/ExpeditionBootstrap.unity` から始める。現在の起動シーンと区画構成は [遠征の操作・検証記録](../../../../docs/reports/experiments/2026-11-25_expedition-mock-3d.md) を参照する。
