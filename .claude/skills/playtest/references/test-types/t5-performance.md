# T5 パフォーマンス回帰テスト

同じシナリオを変更前後で計測し、遅いフレーム、GC割り当て、シーン遷移後のメモリ増加を調べる。対象のシーン、開始状態、操作順、計測区間を先に決める。

## 比較条件

SisterGameのPC向け3Dダンジョンを対象にする。現在のEditorは `6000.6.8f1`、URPは `17.6.0`。Graphics Settingsの既定パイプラインは未指定だが、各Quality Levelが `UniversalRP` を割り当てており、登録レンダラーは `Renderer2D`。描画の調査では実行時のQuality Levelと対象カメラのパスも確認する。 [Unityバージョン](../../../../../ProjectSettings/ProjectVersion.txt) [パッケージ](../../../../../Packages/packages-lock.json) [Graphics Settings](../../../../../ProjectSettings/GraphicsSettings.asset) [Quality Settings](../../../../../ProjectSettings/QualitySettings.asset) [URPアセット](../../../../../Assets/Settings/UniversalRP.asset) [Renderer2D](../../../../../Assets/Settings/Renderer2D.asset)

変更前後のコミット、EditorまたはPlayer、CPU・GPU、OS、Graphics API、解像度、Quality Level、VSync・フレーム上限を記録する。通常プレイと高負荷では、同じセーブや敵・弾の数、ウォームアップ、入力順、計測時間をそれぞれ揃える。各条件は複数回計測し、中央値、p95、p99、GC Alloc、スパイク件数と分母、変化の再現性を記録する。60 fpsを目安にする区間のフレーム予算は約16.7 ms。

## 計測シナリオ

| シナリオ | 測るもの | 確認箇所 |
|---|---|---|
| 集団戦・飛翔体 | 固定ステップのCPU時間、GC Alloc、戦闘中のフレーム時間p95/p99。通常負荷と人数・弾数を増やした条件を比較する。 | `EncounterCombat3D.FixedUpdate`、`EncounterCombat3D.CaptureFrame`、`EncounterCombat3D.Drive`、`ProjectileManager3D.SimulationTick`。固定ステップがフレーム内に集中する場合は `FixedUpdate.PhysicsFixedUpdate` とステップ数も見る。 [橋の集団戦](../../../../../Assets/Scenes/GroupBattle3DTestScene.unity) [3D戦闘ベンチマーク](../../../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Performance.cs) [固定ステップの診断テスト](../../../../../Assets/Tests/PlayMode/Performance_GroupBattle3DFixedSteps.cs) |
| HUD・描画 | 遠征モックでロックや被弾表示を切り替えた区間のフレーム時間p95/p99とGC Alloc。CPUとGPUを切り分け、描画側はProfilerとFrame Debuggerで対象パスを見る。 | `ExpeditionHud3D` と `MultiLockMarkerHud3D` の `LateUpdate`。UI Toolkitのツリー再構築や、値が同じフレームのスタイル・テキスト更新を確認する。 [遠征モックの操作](../../../../../docs/reports/experiments/2026-11-25_expedition-mock-3d.md) [遠征HUD](../../../../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) [ロック表示](../../../../../Assets/MyAsset/Runtime/UI/MultiLockMarkerHud3D.cs) |
| 区画遷移・転移 | 遷移のフレームスパイクと、往復後に開始地点へ戻ってロードと解放が落ち着いた時点のメモリ。毎回残るオブジェクトと保持元を確認する。 | 遠征モックの `SENTINEL PASSAGE` または転移地点を往復する。Addressablesのロードと解放を対応づけ、スナップショットはフレーム計測とは別の実行で撮る。 [ストリーミング実装](../../../../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.cs) [転移テスト](../../../../../Assets/Tests/PlayMode/ExpeditionFastTravel3DPlayTests.cs) |

## UniCLIで計測する

対象の作業ツリーを開いたEditorでPlayModeに入り、ウォームアップ後に記録を開始する。各シナリオの操作を揃えるために、利用できる場合はT2のAutoInputやT7の手順を使う。

```bash
unicli exec Profiler.StartRecording
# 対象の操作を行う
unicli exec Profiler.StopRecording
unicli exec Profiler.AnalyzeFrames --json
unicli exec Profiler.FindSpikes --frameTimeThresholdMs 33.3 --json
unicli exec Profiler.SaveProfile --path Temp/performance/scenario.data
```

`AnalyzeFrames` の `frameTime.p95Ms`、`frameTime.p99Ms`、`gcAlloc.avgBytesPerFrame` を読み、`FindSpikes` の `totalSpikeCount` を `searchedFrameCount` と一緒に記録する。33.3 msは長いフレームを抽出するための例。描画や体感の判断には、同じ手順を対象PCのPlayerでも確認する。

メモリを調べる回はフレーム記録を止め、操作前と往復後の安定時点で採取する。Memory Profilerパッケージを利用できる場合は `MemorySnapshot.Diff` でも比較できる。スナップショット採取に伴う停止時間は遷移時間に含めない。

```bash
unicli exec Profiler.TakeSnapshot --path Temp/performance/before.snap
# 区画を往復し、ロードと解放が落ち着くまで待つ
unicli exec Profiler.TakeSnapshot --path Temp/performance/after.snap
unicli exec MemorySnapshot.Diff --basePath Temp/performance/before.snap --targetPath Temp/performance/after.snap --json
```

## 既存ベンチマークを採取する

```bash
bash scripts/run-unity-performance.sh All
```

EditModeのSoA・判断・イベント・キャラクター登録系5件と、PlayModeの3D集団戦（味方4・敵8／味方16・敵32）と飛翔体（16／64）の4件を実行する。`EditMode` または `PlayMode` で個別に選べる。既存テストが記録する処理時間と、反復あたりの割り当て回数 `GC()` を同じ実行条件で比較する。描画を含むフレーム時間やシーン遷移のメモリは、上のProfiler手順で確認する。 [EditModeベンチマーク](../../../../../Assets/Tests/EditMode/Performance_BaselineBenchmarks.cs) [PlayModeベンチマーク](../../../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Performance.cs)

UnityをセットアップしたLinux環境で実行する。コマンドが表示する結果ディレクトリに集計 `performance-summary.md` と、Unityのログ、NUnit XML、未加工の計測結果が残る。結果の保存先は `UNITY_TEST_RESULTS_DIR` で指定できる。既存テストのアサーションで失敗を判定し、時間の分布は比較に使う。 [LinuxでのUnityセットアップ](../../../../../README.md#codex-cloudでのunity実行) [実行スクリプト](../../../../../scripts/run-unity-performance.sh)

GitHub ActionsでUnityの実測をする場合は、Cave-Dungeonと同じ所有者の非公開リポジトリのデフォルトブランチから `workflow_dispatch` で再利用ワークフローを呼ぶ。ワークフロー自体はレビュー済みのコミットに固定し、計測対象のCave-DungeonコミットのSHAを `source_sha` に渡す。呼び出し元に `unity-performance` ラベルのLinux x64ランナーを用意し、Unityの認証とランナー内の `UNITY_PRIVATE_ASSETS_ARCHIVE` を設定する。Actionsには集計Markdownが残る。公開リポジトリのPR CIでは、Unity CLIを模した入力でハーネスの結果処理を検証する。 [再利用ワークフロー](../../../../../.github/workflows/unity-performance.yml) [GitHubのランナー要件](https://docs.github.com/en/actions/reference/workflows-and-actions/reusing-workflow-configurations#self-hosted-runners)

## PRで確認する静的チェック

PRで追加したコードの配列を返す物理キャスト・重なり検索（`CS-PERF-NONALLOC-001`／`002`）と、シーン全体を検索する `GameObject.Find`・`FindObjectsByType`（`CS-PERF-SCENE-SEARCH-001`）が警告対象。Core・Runtime・Integrationのファーストパーティコードを対象とし、Editor・Debug・Testsは除く。固定ステップやループで呼ぶ箇所では呼び出し頻度と割り当てを確認する。バッファを使う場合は飽和時の扱いまで確認し、シーン検索では既存のキャッシュや登録経路を先に確認する。 [ルール定義](../../../../rules/lint-patterns.json) [上流の物理ルール PH04–05](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/skills/unity-perf-review/references/rules-physics.md#L31) [上流のシーン検索ルール US03](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/skills/unity-perf-review/references/rules-unity-script.md#L23)

## 外部資料

CyberAgentの『Unity Performance Tips 2026』v1.0.2から、症状で調査箇所を引く方法と、同じ条件で計測を繰り返す方法を参照した。書籍はモバイル向けで、実測値は章ごとのUnity・機材・設定に依存する。Render GraphやFinal Blitは対象カメラのパスを確認してから参照し、iOS・Android固有の設定にはプラットフォーム別に適用条件を確認する。 [v1.0.2リリース](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/releases/tag/v1.0.2) [症状別ガイド](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/articles/editorial/editorial-reader-guide.re) [計測の自動化](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/articles/text_jp/kim-minhyuk-3.md)

書籍側はライセンス未適用と明記され、同梱の `unity-perf-review` には個別にMITが明記されている。このページと静的チェックは出典を参照し、SisterGame向けに手順と検出条件を記述している。 [書籍の利用条件](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/README.md#L37-L42) [同梱スキルのMIT表記](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/skills/unity-perf-review/README.md#L64-L67)
