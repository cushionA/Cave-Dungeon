# 3D戦闘の固定更新と衝突設定の計測

Unity 6000.6.8f1 Linux EditorのPlayModeで、3D遭遇と飛翔体の更新1回を計測した。時間は処理を呼んだスレッドの経過時間の中央値。GCは各サンプルの主スレッドの管理割り当て件数。比較の対象は #250、#251、#252、#254。[Unityの実行手順](../../../README.md#codex-cloudでのunity実行)

## 遭遇と飛翔体

| 負荷 | 1 tickの中央値 | GC件数（中央値／最大） |
|---|---:|---:|
| 味方4体 × 敵8体 | 0.358 ms | 0／0 |
| 味方16体 × 敵32体 | 1.533 ms | 0／0 |
| 弾16発 | 0.159 ms | 0／0 |
| 弾64発 | 0.369 ms | 0／0 |

各条件を5回暖機して20回計測した。遭遇は床上の既定位置に全員を留め、両陣営の全組み合わせが見える状態で、観測、作戦の実行判定、接地、号令応答の配送を通した。飛翔体は味方のコライダーと重なったまま直進し、対象判定で通過する。表は暖機済みのシーンと弾に固定更新を1回適用する区間の値。遭遇の目撃走査については、攻撃枠が埋まったときの代替標的選択と、味方からの報告確認も別の回帰試験で確認した。従来の列挙に戻すと8サンプルすべてで各3件、添字走査ではすべて0件だった（比較用実行ID `PlayMode.ZathrhNV`）。[性能試験](../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Performance.cs)・[目撃走査の回帰試験](../../../Assets/Tests/PlayMode/EncounterCombat3DPlayTests.cs)

Profilerでは `EncounterCombat3D.FixedUpdate` の中の `CaptureFrame`、`Drive`、`PublishOrderReceipts` と、`EncounterObservation3D.Capture`、`CompanionTactics3D.Capture`、`CharacterMotor3D.Simulate` を追える。飛翔体は `ProjectileManager3D.SimulationTick`、`Advance`、`FindFirstContact` で確認できる。分岐ごとのサンプル数は異なるため、個々のマーカーの平均を足して表のtick時間を算出していない。

レビュー後の再計測 `PlayMode.RzeE9nfQ` で、遭遇・飛翔体の4条件すべてにおいて、各20サンプルの割り当てが0件だった。装備の取り付け、接触の照会、取り外し、再照会を繰り返す試験も8サンプルすべて0件。登録済みの本体はコライダーから直接引き、その他の接触は現在の親 `Transform` を個体の対応表と照合する。未登録の地形も後者の経路を通るため、地形で親をたどるコストの削減は #254 に残る。[取り付けと照会の計測](../../../Assets/Tests/PlayMode/CharacterActor3DPlayTests.cs)

## 固定更新の上限

`GroupBattle3DTestScene` を既定の3D物理空間に加算ロードし、入力を止めた状態で旧設定と新設定を同じ実行内で比較した。両設定とも固定ステップは0.02秒。Maximum Allowed Timestepを0.333秒から0.1秒に下げ、3Dの衝突マトリクスでは旧2D専用層10〜14が関わる150組を無効にした。Default、Ground、Player、Enemy、Companionの相互衝突と2Dの衝突マトリクスは維持した。100 msを超えるフレームでは、実時間に対してシミュレーションの進みが小さくなる。AIと戦闘クールダウンは同じ固定ステップで進むため、負荷時も相互の順序を保つ。衝突マトリクスの変更は3D接触とトリガーに適用し、射線や範囲照会は各処理のレイヤーマスクを使う。[設定方針](../../../Assets/MyAsset/Editor/CollisionMatrixSetup.cs)

| 条件 | 固定更新回数の中央値 旧 → 新 | CPU PlayerLoopの中央値 旧 → 新 | 3D物理の中央値 旧 → 新 |
|---|---:|---:|---:|
| 通常90フレーム | 1 → 1 | 3.853 → 3.800 ms | 0.213 → 0.216 ms |
| 150 msの停止直後、8フレーム | 8 → 5 | 5.516 → 4.785 ms | 1.071 → 0.918 ms |

60 FPSを指定して12固定更新の暖機後に計測した。停止が明けた直後のフレームの `PlayerLoop` と `FixedUpdate.PhysicsFixedUpdate` のCPU時間。通常時の差は小さく、シーン内に旧2D専用層の3Dコライダーがないため、表の物理時間には主に固定更新回数の差が反映される。[設定と比較の試験](../../../Assets/Tests/PlayMode/Performance_GroupBattle3DFixedSteps.cs)

遭遇・弾の実行IDは `PlayMode.YUXl9tBi`、上限比較は `PlayMode.BmPhbXZl`。上限比較は `UNITY_TEST_FILTER=Game.Tests.PlayMode.Performance_GroupBattle3DFixedSteps.AuthoredGroupBattle_CompareFixedStepPolicies` を指定し、`scripts/run-unity-tests.sh PlayMode` で実行できる。
