# T5 パフォーマンス回帰テスト

同じシナリオを変更前後で計測し、遅いフレーム、GC割り当て、シーン遷移後のメモリ増加を調べる。対象のシーン、開始状態、操作順、計測区間を先に決める。

## 比較条件

SisterGameのPC向け3Dダンジョンを対象にする。EditorとURPのバージョンは対象ブランチの設定ファイルで確認する。 [Editorバージョン](../../../../../ProjectSettings/ProjectVersion.txt) [URPの解決済みバージョン](../../../../../Packages/packages-lock.json)

Graphics Settingsの既定パイプラインは未指定で、各Quality Levelが `UniversalRP` を割り当てており、登録レンダラーは `Renderer2D`。描画の調査では実行時のQuality Levelと対象カメラのパスも確認する。 [Graphics Settings](../../../../../ProjectSettings/GraphicsSettings.asset) [Quality Settings](../../../../../ProjectSettings/QualitySettings.asset) [URPアセット](../../../../../Assets/Settings/UniversalRP.asset) [Renderer2D](../../../../../Assets/Settings/Renderer2D.asset)

変更前後のコミット、EditorまたはPlayer、CPU・GPU、OS、Graphics API、解像度、Quality Level、VSync・フレーム上限を記録する。通常プレイと高負荷では、同じセーブや敵・弾の数、ウォームアップ、入力順、計測時間をそれぞれ揃える。各条件は複数回計測し、中央値、p95、p99、GC Alloc、スパイク件数と分母、変化の再現性を記録する。60 fpsを目安にする区間のフレーム予算は約16.7 ms。

## 計測シナリオ

| シナリオ | 測るもの | 確認箇所 |
|---|---|---|
| 集団戦・飛翔体 | 固定ステップのCPU時間、GC Alloc、戦闘中のフレーム時間p95/p99。通常負荷と人数・弾数を増やした条件を比較する。 | `EncounterCombat3D.FixedUpdate`、`EncounterCombat3D.CaptureFrame`、`EncounterCombat3D.Drive`、`ProjectileManager3D.SimulationTick`。固定ステップがフレーム内に集中する場合は `FixedUpdate.PhysicsFixedUpdate` とステップ数も見る。 [橋の集団戦](../../../../../Assets/Scenes/GroupBattle3DTestScene.unity) [3D戦闘ベンチマーク](../../../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Performance.cs) [固定ステップの診断テスト](../../../../../Assets/Tests/PlayMode/Performance_GroupBattle3DFixedSteps.cs) |
| HUD・描画 | 遠征モックでロックや被弾表示を切り替えた区間のフレーム時間p95/p99とGC Alloc。CPUとGPUを切り分け、描画側はProfilerとFrame Debuggerで対象パスを見る。 | `ExpeditionHud3D` と `MultiLockMarkerHud3D` の `LateUpdate`。UI Toolkitのツリー再構築や、値が同じフレームのスタイル・テキスト更新を確認する。 [遠征モックの操作](../../../../../docs/reports/experiments/2026-11-25_expedition-mock-3d.md) [遠征HUD](../../../../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) [ロック表示](../../../../../Assets/MyAsset/Runtime/UI/MultiLockMarkerHud3D.cs) |
| 区画遷移・転移 | 遷移のフレームスパイクと、往復後に開始地点へ戻ってロードと解放が落ち着いた時点のメモリ。毎回残るオブジェクトと保持元を確認する。 | 遠征モックの `SENTINEL PASSAGE` または転移地点を往復する。Addressablesのロードと解放を対応づけ、スナップショットはフレーム計測とは別の実行で撮る。 [ストリーミング実装](../../../../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.cs) [転移テスト](../../../../../Assets/Tests/PlayMode/ExpeditionFastTravel3DPlayTests.cs) |

## UniCLIで計測する

UniCliと同梱のUniCli Serverを使う。対象の作業ツリーをEditorで開き、プロジェクトルートで `unicli status` と `unicli commands` を実行して、対象のEditorと `Profiler.*` コマンドを確認する。EditorでPlayModeに入り、対象シナリオをウォームアップしてから記録を開始する。操作の再現には、利用できる場合はT2の3D入力シナリオやT7の手順を使う。 [UniCliのセットアップ](../../../unicli/SKILL.md#setup)

```bash
unicli exec Profiler.StartRecording
# 対象の操作を行う
unicli exec Profiler.StopRecording
unicli exec Profiler.AnalyzeFrames --json
unicli exec Profiler.FindSpikes --frameTimeThresholdMs 33 --json
unicli exec Profiler.SaveProfile --path Temp/performance/scenario.data
```

`StopRecording` に表示されるキャプチャ件数を確認する。区間を絞る場合は `AnalyzeFrames` と `FindSpikes` の両方に同じ `--startFrame` と `--endFrame` を渡す。JSONでは `data.frameTime.avgMs`、`data.frameTime.p95Ms`、`data.frameTime.p99Ms` と、Profilerのメインスレッドから集計した `data.gcAlloc.avgBytesPerFrame` を読む。スパイク率は `FindSpikes` の `data.totalSpikeCount ÷ data.searchedFrameCount × 100` で求める。上の例は33 msを超えたフレームを数える。実際の描画や体感は、対象PCのPlayerにUnity Profilerを接続して確認する。 [フレーム集計の引数と応答](../../../../../Packages/com.yucchiy.unicli-server/Editor/Handlers/Profiler/ProfilerAnalyzeFramesHandler.cs) [スパイク集計の引数と応答](../../../../../Packages/com.yucchiy.unicli-server/Editor/Handlers/Profiler/ProfilerFindSpikesHandler.cs)

メモリを調べる回はフレーム記録を止め、操作前と往復後の安定時点で採取する。スナップショット採取に伴う停止時間は遷移時間から除く。

```bash
unicli exec Profiler.TakeSnapshot --path Temp/performance/before.snap
# 区画を往復し、ロードと解放が落ち着くまで待つ
unicli exec Profiler.TakeSnapshot --path Temp/performance/after.snap
```

スナップショットの比較には、Memory Profilerパッケージを利用できるEditorで `.snap` を開く。 [採取コマンド](../../../../../Packages/com.yucchiy.unicli-server/Editor/Handlers/Profiler/ProfilerTakeSnapshotHandler.cs) [Unity Memory Profiler](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/index.html)

## T5の判定

機能固有の閾値を事前に決めた場合は、同じ条件と閾値を変更前後で使う。それ以外は以下の既定値で判定する。GC Allocの1 KBは1,024 bytesとして扱う。

| 指標 | Passの範囲 | Warningの範囲 | Failの範囲 |
|---|---:|---:|---:|
| 平均フレーム時間 | 16.6 ms未満 | 16.6 ms以上、33 ms以下 | 33 ms超 |
| 33 msを超えたフレームの割合 | 1%未満 | 1%以上、5%以下 | 5%超 |
| 平均GC Alloc/フレーム | 1 KB未満 | 1 KB以上、10 KB以下 | 10 KB超 |

三指標すべてがPassの範囲ならT5はPass。いずれかがFailの範囲ならFailとし、結果と対応案をレポートに記す。Failに該当せず一つ以上がWarningの範囲ならWarningとし、計測結果をレポートに記してfeature-dbの状態を維持する。必要な計測値が欠けたときは判定保留として不足を記録する。p95、p99と変更前後の差は原因調査と回帰の判断材料にする。

## 既存ベンチマークを採取する

```bash
bash scripts/run-unity-performance.sh All
```

EditModeのSoA・判断・イベント・キャラクター登録系5件と、PlayModeの3D集団戦（味方4・敵8／味方16・敵32）と飛翔体（16／64）の4件を実行する。`EditMode` または `PlayMode` で個別に選べる。既存テストが記録する処理時間と、反復あたりの割り当て回数 `GC()` を同じ実行条件で比較する。描画を含むフレーム時間やシーン遷移のメモリは、上のProfiler手順で確認する。 [EditModeベンチマーク](../../../../../Assets/Tests/EditMode/Performance_BaselineBenchmarks.cs) [PlayModeベンチマーク](../../../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Performance.cs)

UnityをセットアップしたLinux環境で実行する。コマンドが表示する結果ディレクトリに集計 `performance-summary.md` と、Unityのログ、NUnit XML、未加工の計測結果が残る。結果の保存先は `UNITY_TEST_RESULTS_DIR` で指定できる。既存テストのアサーションで失敗を判定し、時間の分布は比較に使う。 [LinuxでのUnityセットアップ](../../../../../README.md#codex-cloudでのunity実行) [実行スクリプト](../../../../../scripts/run-unity-performance.sh)

GitHub ActionsでUnityの実測をする場合は、Cave-Dungeonと同じ所有者の非公開リポジトリのデフォルトブランチから `workflow_dispatch` で再利用ワークフローを呼ぶ。ワークフロー自体はレビュー済みのコミットに固定する。`source_sha` には、ハーネスを含み、Cave-Dungeonの `main` の履歴に入った計測対象コミットの完全なSHAを渡す。呼び出し元に `unity-performance` ラベルのLinux x64ランナーを用意し、Unityの認証とランナー内の `UNITY_PRIVATE_ASSETS_ARCHIVE` を設定する。Actionsには集計Markdownが残る。公開リポジトリのPR CIでは、Unity CLIを模した入力でハーネスの結果処理を検証する。 [再利用ワークフロー](../../../../../.github/workflows/unity-performance.yml) [GitHubのランナー要件](https://docs.github.com/en/actions/reference/workflows-and-actions/reusing-workflow-configurations#self-hosted-runners)

## PRで確認する静的チェック

PRで追加したコードの配列を返す物理キャスト・重なり検索（`CS-PERF-NONALLOC-001`／`002`）と、シーン全体を検索する `GameObject.Find`・`FindObjectsByType`（`CS-PERF-SCENE-SEARCH-001`）が警告対象。Core・Runtime・Integrationのファーストパーティコードを対象とし、Editor・Debug・Testsは除く。固定ステップやループで呼ぶ箇所では呼び出し頻度と割り当てを確認する。バッファを使う場合は飽和時の扱いまで確認し、シーン検索では既存のキャッシュや登録経路を先に確認する。 [ルール定義](../../../../rules/lint-patterns.json) [上流の物理ルール PH04–05](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/skills/unity-perf-review/references/rules-physics.md#L31) [上流のシーン検索ルール US03](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/skills/unity-perf-review/references/rules-unity-script.md#L23)

## 外部資料

CyberAgentの『Unity Performance Tips 2026』v1.0.2から、症状で調査箇所を引く方法と、同じ条件で計測を繰り返す方法を参照した。書籍はモバイル向けで、実測値は章ごとのUnity・機材・設定に依存する。Render GraphやFinal Blitは対象カメラのパスを確認してから参照し、iOS・Android固有の設定にはプラットフォーム別に適用条件を確認する。 [v1.0.2リリース](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/releases/tag/v1.0.2) [症状別ガイド](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/articles/editorial/editorial-reader-guide.re) [計測の自動化](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/articles/text_jp/kim-minhyuk-3.md)

書籍側はライセンス未適用と明記され、同梱の `unity-perf-review` には個別にMITが明記されている。このページと静的チェックは出典を参照し、SisterGame向けに手順と検出条件を記述している。 [書籍の利用条件](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/README.md#L37-L42) [同梱スキルのMIT表記](https://github.com/CyberAgentGameEntertainment/UnityPerformanceTuningTips2026/blob/v1.0.2/skills/unity-perf-review/README.md#L64-L67)
