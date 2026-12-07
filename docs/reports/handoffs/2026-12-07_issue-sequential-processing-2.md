---
date: 2026-12-07
session_topic: イシューの順次処理の続き（環境のセットアップスクリプト修正、#349 の調査途中）
status: in-progress
branch: ccr-32da5206-ju2pdj
related_pr: null
last_commit: f4e9905
---

## 依頼と決定事項

- 前回のノート [2026-12-07_issue-sequential-processing.md](2026-12-07_issue-sequential-processing.md) の続き。依頼・ユーザーの決定（最後にPRを1本、✓ を先に処理、⚠/🔶 は後でまとめて質問）は前回のノートのとおり。
- ユーザーは環境を作り直してから再開する。

## 現在地

- **完了**:
  - 環境「ゲーム」のセットアップスクリプトを修正し、保存した（ユーザー承認済み）。
    - 原因: `cd /workspace/Cave-Dungeon` が固定パスで、クラウドのコンテナではリポジトリが別の場所（チェックアウトを置くディレクトリ直下の `Cave-Dungeon`）にあるため、8行目で終了コード1になっていた。
    - 修正1: スクリプトの開始ディレクトリから `Cave-Dungeon` を探す。無ければ何もせず終了する。
    - 修正2: 末尾の `bash scripts/setup-codex-unity.sh --check` を失敗しても止めないようにした。非公開アセット（Odin・AnyPortrait・SensorToolkit・MasterAudio・Pixel Crushers）とUnityライセンスは新しいコンテナに無いため、この確認は必ず失敗する。
    - このセッションで実行して確認したのは、Python ツールの部分（venv・pip・`feature-db`・`scripts/init.sh`、終了コード0）と、末尾の確認が失敗しても続行する分岐だけ。Unity CLI・Editor のインストールと .NET・NuGet 復元の部分は、自動モードの判定で実行を拒否されたため未確認。新しいセッションの開始時に初めて全体が流れる。
  - 作業ブランチ `ccr-32da5206-ju2pdj` を前回のブランチ `ccr-2f599e0a-nm5wph` に早送りで合わせた（`2df068c` #318 の修正、`f4e9905` 前回のノート）。このセッションでは他にコードを変えていない。
- **進行中**: #349 の調査。ファイルはまだ変更していない（下の「#349 の調査結果」を参照）。
- **未着手（✓、この順）**: #349 の書き直し → #347（着手前に方針を確認）→ #348 → #350 → #325

## 次セッションでやること

1. 新しいセッションの作業ブランチに、本ブランチを取り込む: `git fetch origin ccr-32da5206-ju2pdj && git merge --ff-only FETCH_HEAD`
2. セットアップスクリプトが通ったか確かめる。セッション開始時に「setup script failed」の通知が出たら `/root/.claude/environment-manager/setup-script-failed` を読む。通っていれば `ls /workspace/.cave-dungeon/unity/editors` と `bash scripts/setup-codex-unity.sh --check` でUnityの準備状況を見る（非公開アセットが無いので `--check` は失敗する見込み）。
3. **#349** を書き直す。対象は `instruction-formats/event-scene.md`（旧2Dの立ち絵・`EventSceneBuilder` 前提、149行）、`.claude/skills/create-event/SKILL.md`（存在しない `EventSceneData`・`GameMakePipeline/Import Event From Text`・`EventSceneBuilder` を使う手順、55行）、`CLAUDE.md` の「イベントシーン」の行（`event_zone` オブジェクト）。イシュー本文の仕様（登場キャラと `CharacterActor3D`、Dialogue System の会話、#347 のモーション名、カメラのショット、Timeline のトラック、入口の `eventScenePath`・`completionFlag` ときっかけ）に沿う。シーンや Timeline の自動構築はせず、人間がUnityで組み立てる作業一覧を添える形にする。
4. `designs/events/` を作り、「封印の門が開く」を新しいフォーマットで書き起こす（下の調査結果を使う）。書き直した文書に、存在しないツールと旧2Dの立ち絵への言及が残っていないことを `grep` で確かめる。
5. 以降は前回のノートの手順 4〜7（#347 の方針確認 → #348・#350・#325 → ⚠/🔶 の質問 → PR）に進む。PRには `Closes #318` と処理したイシューを並べ、#351 を関連として書く。

## #349 の調査結果（「封印の門が開く」の書き起こし材料）

- **入口**: `Assets/Scenes/ExpeditionMock3DScene.unity:7131` の `ExpeditionEventEntry3D`。`eventScenePath: Assets/Scenes/ExpeditionEvent3DScene.unity`、`completionFlag: expedition.mock.mine-seal-opened`。C# から `Play()` を呼ぶ箇所はゲームコードに無い（シーン内の接続は未確認）。call-paths の記述では「坑道の石碑」から始まる。
- **入口の動き**（`Assets/MyAsset/Runtime/World/ExpeditionEventEntry3D.cs`）: 騎士の `PlayerInput` が `Player` マップで有効なときだけ再生する。イベントシーンを加算ロードし、操作を止め、探索側のカメラを無効にする。通常終了で `completionFlag` を立て、完了済みなら同じ GameObject の `NpcInteraction3D` を無効にする。スキップや中断では完了にしない。
- **再生側**（`ExpeditionEventPlayback3D.cs`）: イベントシーンのルートに1つだけ置く。`director`（PlayableDirector）と `eventCamera` を持つ。`UIDocument` があればスキップボタンを実行時に作る。Director の停止か `Finish()` で探索に戻る。
- **イベントシーン**（`Assets/Scenes/ExpeditionEvent3DScene.unity`）: ルート `Expedition event playback`（位置 y=150）に `ExpeditionEventPlayback3D`・`PlayableDirector`・`SignalReceiver`（信号 `Return to exploration` → `Finish`）・`UIDocument`（並び順 25）。子に門の仕掛け（`Left gate`・`Right gate`・`Seal`・`Seal light`・`Lintel`・`Plinth`・左右の柱）と `Expedition event camera`（平行投影、サイズ 3.35、ローカル位置 (5.6, 4.2, -9)、`ExpeditionCameraEffects3D` 付き、初期は無効）。GameObject名から見て、登場キャラクターと会話は無い。
- **Timeline**（`Assets/MyAsset/Data/PLACEHOLDER_ExpeditionEvent3D.playable`）: 固定長 2.8 秒、60fps。Animation トラック `Open the mine seal` の無限クリップ `Mine seal opens`。
  - `Left gate` の x: -0.92（0〜0.58秒）→ -2.82（2.35秒）。`Right gate` の x: 0.92 → 2.82（同じ時刻）
  - `Seal` の y: 1.65 → 2.1（0.62秒）→ 3.02（2.35秒）。拡大率: 0.7 → 0.87（0.62秒）→ 0.025（2.3秒）
  - マーカー: 2.65 秒に信号 `Return to exploration`

## 注意点・ブロッカー

- Unity Editor・非公開アセット・Unity ライセンスがこのコンテナに無い。C# の変更はコンパイルもテストもできないので、変更ごとに #351 の「確認対象」へ追記する。
- Unity Editor のインストール（前回と今回）と、.NET・NuGet 復元を含むセットアップ部分の手動実行（今回）は、自動モードの判定で拒否された。回避はしていない。手動で入れる必要がある場合は、ユーザーに Bash の許可ルールを追加してもらう。
- Animation トラックのバインド先はシーン内の fileID 2071625162 で、GameObject ではなくコンポーネント。門の仕掛け（`Gate mechanism`）の Animator と推定しているが未確認。書き起こしの前に確かめる。
- `designs/` 内の `/workspace/.cave-dungeon/...` は、以前の別環境での検証の証跡。セットアップスクリプトは状態の置き場所として引き続き `/workspace/.cave-dungeon` を使う。
- 前回のノートの注意点（`Assets/Integration/` に asmdef が無い、`DialogueSystemBridge` の `Time.timeScale = 0` など）はそのまま有効。

## 関連ファイル

- `instruction-formats/event-scene.md` / `.claude/skills/create-event/SKILL.md` / `CLAUDE.md`（イベントシーンの行）— #349 の書き直し対象
- `Assets/MyAsset/Runtime/World/ExpeditionEventEntry3D.cs:22` — `eventScenePath`・`completionFlag`
- `Assets/MyAsset/Runtime/World/ExpeditionEventPlayback3D.cs:24` — `TryBegin`（再生とスキップボタン）
- `Assets/Scenes/ExpeditionEvent3DScene.unity` / `Assets/MyAsset/Data/PLACEHOLDER_ExpeditionEvent3D.playable` — 書き起こす既存イベント
- `Assets/Scenes/ExpeditionMock3DScene.unity:7131` — 石碑の入口の設定

## 関連リソース

- 関連イシュー: #349（作業中）、#347・#348（モーション）、#351（Unityでの確認対象）、#324（イベントのきっかけを置く場所）
- 処理済み: #318（コミット済み、PRで閉じる）、#80（クローズ済み）
