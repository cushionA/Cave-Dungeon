# SisterGame

骸骨騎士を操作し、相棒のシスターと魔物が暮らすダンジョンの奥を目指す3Dダンジョン探索アクションRPG。道中で助けたNPC魔物との縁が、シスターの呼べる援軍を増やしていく。

## 概要

| 項目 | 内容 |
|------|------|
| ジャンル | 3Dダンジョン探索アクションRPG |
| エンジン | Unity 6.7 LTS（6000.7.0f1） |
| プラットフォーム | PC・一人用（将来コンソール検討） |
| プレイ時間 | 本編約20時間を目安に試作で調整 |

### 長距離のテストシーン

[暁鐘遠征のタイトル](Assets/Scenes/LongExpeditionTitle.unity) を Unity で開き、Play で開始する。空きスロットでは訓練場で操作を試せる。左手の金のレバーから省略でき、再開は野営地から。野営地から暁鐘遠征・潮灯諸島・星渡り高原の18地域72区画を歩いて巡る。最初の水車の左は補給、右は堰のレバー。ミニマップは初期オフで、設定から表示できる。第24区画で暁鐘を鳴らしたら、同じ周回のまま北へ進める。[通し試遊と調整の手引き](docs/reports/experiments/long-expedition-chapters.md)に各地域の経路、補給、番人、素材の差し替え方をまとめた。

野営地で振り返り、南門を抜けると任意の[魔物溜まりの封印戦](designs/systems/TotalWarPurification.md#暁鐘遠征の南門)に入る。工兵長の依頼を報告してシスターに話しかけ、「探索編成を開く」でゴブリン工兵を第1〜4隊に振り分ける。編成を確定し、会話から「確定した編成を呼ぶ」を選ぶ。召喚コストは全隊で共有し、[シスターの加護](designs/systems/SisterProgression.md)に応じて16から40まで増える。

開戦ラインから7 m先の自陣に魔法陣がある。「ここを守れ」で工兵を残してシスターと進むか、「集合」で全員を連れて攻める。敵に陣を奪われても、奥の核を壊せば勝利する。西の坂から接近するか、東の高台で射手と撃ち合う。門を野営地側に戻れば撤退できる。

敵や核に部隊の攻撃を集中するには、**Q／マウス中ボタン／右スティック押し込み**でロックオンし、**F／十字キー上**で「集中攻撃」を出す。複数隊を呼んだら、**F／十字キー上を0.35秒長押し**したまま矢印キーか右スティックを使う。上下で隊、左右で号令を選び、離してから短押しで発令する。「全隊」は一回限り。第1隊に「ここを守れ」、第2隊に「集中攻撃」を出せば、魔法陣の守備を残して核を狙える。1隊のときは従来通り、長押しで号令を切り替え、短押しで発令する。

### コアループ

少人数で探索し、NPC魔物の依頼や物語を進める。シスターの召喚に応じる種類が増えたら、1体ごとのコストを見て次の編成を選ぶ。魔物溜まりや指定ボス戦では援軍を加えて戦い、道が開いたら普段の仲間と探索を再開する。

### 探索で出会った魔物と戦場を分け合う

たとえば、坑道の工兵長を助けるとシスターがゴブリン工兵を呼べるようになる。道中は1体を連れ、魔物溜まりでは同じ工兵を複数呼んで側道を任せる。その間に騎士が橋を渡って奥の術師に迫る。シスターの支援は連携ボタンから頼める。プレイヤーが行動ルールを細かく設定できるのはシスターだけ。召喚魔物は作者が用意した行動で戦い、プレイヤーは指揮官を通じて簡単な指示を出す。[ゲームデザイン](designs/game-design.md)・[召喚システム設計](designs/systems/SummonSystem.md)

## アーキテクチャ

独自設計の高パフォーマンスアーキテクチャを採用。

| 設計方針 | 内容 |
|----------|------|
| SoA + SourceGenerator | キャラクターデータをフィールド別配列で管理。属性付与で自動生成 |
| GameManager中央ハブ | 全システムへの唯一の参照点。散在シングルトン排除 |
| アクターキーによる O(1) アクセス | `GameManager.Data.GetFlags(actor.Hash)` などで登録済みの個体データを参照 |
| Ability拡張 | IAbilityインターフェースで行動を追加・組み合わせ |
| データ駆動 | 全バランス値をScriptableObjectで定義。ハードコーディング禁止 |
| R3リアクティブ | Subject<T> + Fire*() パターンでシステム間イベント通信 |

### Assembly構成

```
Game.Core  ←  GameCode(Game.Character/Combat/AI/World/Economy/UI)
                ├── Unity.InputSystem
                ├── UniTask
                ├── R3.Unity
                └── LitMotion
```

### レイヤー構成

```
[Input Layer]        — 入力受付、イベント発行
    ↓ events
[Game Logic Layer]   — メカニクス、ルール、状態管理（純粋C#クラス）
    ↓ data
[Presentation Layer] — MonoBehaviour統合、表示、アニメーション
```

## 既存プロトタイプの開発記録

以下は2Dプロトタイプの各セクション完了時点の記録。当時の次の目標は3Dの部屋で探索から援軍戦まで通して遊べることだった。

**104機能実装済み / 536テスト全Pass**

| Section | 名称 | 概要 | 機能数 | 状態 |
|---------|------|------|--------|------|
| 1 | MVP: 戦闘と探索の基盤 | DataContainer, Movement, Equipment, Damage, Save等 | 35 | 実装済み |
| 2 | AI・仲間・連携 | AIBrain, 仲間AI, 連携スキル, 魔法, 敵AI, ゲート | 38 | 実装済み |
| 3 | 世界の広がり | ボス戦, 召喚, 混乱魔術, 属性ゲート, バックトラック | 25 | 実装済み |
| 4 | エンドコンテンツ | チャレンジモード, リーダーボード, AIテンプレート | 11 | 実装済み |

## プロジェクト構造

```
SisterGame/
├── Assets/
│   ├── MyAsset/
│   │   ├── Core/           # ゲームロジック（MonoBehaviour非依存）
│   │   │   ├── AI/         # AIBrain, ConditionEvaluator, AITemplates
│   │   │   ├── Combat/     # コンボ, チャージ, ActionExecutor
│   │   │   ├── Common/     # 共通型, Enum, Struct, Interface
│   │   │   ├── Damage/     # ダメージ計算, 状態異常, パリィ
│   │   │   ├── Equipment/  # 装備, 重量, ステータス計算
│   │   │   ├── GameManager/# GameManager, GameEvents(R3)
│   │   │   ├── Save/       # ISaveable, SaveManager
│   │   │   └── World/      # Boss, Challenge, Gate, Summon
│   │   ├── Runtime/        # MonoBehaviour統合レイヤー
│   │   └── UI/             # HUD, ダメージポップアップ
│   └── Tests/
│       ├── EditMode/       # 単体・結合テスト
│       └── PlayMode/       # ゲームプレイテスト
├── Architect/              # アーキテクチャ設計文書
├── designs/
│   ├── game-design.md      # GDD
│   ├── systems/            # システム設計書
│   ├── sprints/            # スプリント計画
│   └── asset-spec.json     # 旧2D試作のタイル・スプライト寸法（履歴）
├── tools/                  # Python開発ツール
├── config/                 # 設定ファイル
└── instruction-formats/    # AI出力テンプレート
```

## 開発ワークフロー

[3D 制作ツール](docs/wiki/3D制作.md) では、仮素材の利用先から操作対象を絞り、マスタ・マップ・フラグ・UI を検索できます。`python3 -B tools/cave.py check` で PR と同じ制作検査を実行します。[素材管理](docs/wiki/アセット管理.md) と [Timeline 作成](docs/wiki/演出制作.md) は Unity Editor と Pipeline からも利用できます。

### TDD駆動開発

```
テスト作成(Red) → テストFail確認 → 実装(Green) → feature-db記録
```

### 3D遠征の設計と検証

Codex と Claude Code で [制作手順](.claude/skills/README.md) を共有しています。企画の選択肢を `game-design` で比べ、既存案の抜け道を `stress-testing-game-concepts` で検討します。マップと遭遇は `level-design` で設計し、複数の地形案を生成する場合は `procedural-gen` で経路を比べます。技や装備の数値を変える前に `edit-master-data` で参照元を確認します。`python3 -B tools/cave.py check` と対象テストを通した候補を `evaluate-gameplay` で比較します。

- [坑道と防衛橋の比較、工兵の試験交換](docs/reports/experiments/2027-01-01_skill-workflow.md)
- [新旧スキル対応表](docs/SKILL_LIFECYCLE.md) と [3D制作ガイド](docs/wiki/3D制作.md)
- 仕様変更は [既存機能の設計と実装](.claude/rules/sdd-workflow.md)、ビルドは [build-game](.claude/skills/build-game/SKILL.md) を参照してください。

### feature-db（機能管理）

```bash
python tools/feature-db.py summary    # 進捗サマリー
python tools/feature-db.py list       # 全機能一覧
python tools/feature-db.py get "名前"  # 個別確認
```

## セットアップ

### 必須環境

- Unity 6.7 LTS（6000.7.0f1）
- Python 3.x（tools/用）
- Git

### 手順

1. リポジトリをクローン
2. Unity Hubで `Assets/` と `ProjectSettings/` のあるリポジトリ直下を開く
3. パッケージの自動解決を待つ
4. `Assets/Scenes/` から任意のシーンを開く

配布用Playerは `python tools/build_player.py` で作成する。標準シーンのリリース検査と、仮素材を使った遠征モックの非Developmentビルドはモードで選べる。[プラットフォーム別の出力とビルド手順](.claude/skills/build-game/SKILL.md)

### Unity の共通スキル

Unity CLI を導入済みならルートで `bash scripts/setup-unity-skills.sh` を実行する。公式スキルはプロジェクト内の 1 か所に導入し、Codex と Claude Code が相対リンクで共有する。`bash scripts/setup-unity-skills.sh --check` で再確認できる。[共有対象と Windows の設定](.claude/skills/README.md#共通ファイルの管理)

### Codex CloudでのUnity実行

[最新 main の確認](AGENTS.md#クラウドでの作業開始時) を済ませ、[公式 CLI の手順](.claude/rules/unity-hooks.md) で対象の作業ツリーを指定する。

Codex Cloudの環境編集で、このリポジトリのルートを作業ディレクトリとして次を実行する。Editor版は`ProjectSettings/ProjectVersion.txt`から取得する。

```bash
bash scripts/setup-cave-session.sh
bash scripts/setup-codex-unity.sh
```

Install script には上の2行を設定する。最初のコマンドは `~/.local/bin/cave-sync-main` と起動時の案内をリポジトリの外に導入する。ログイン時は clean な `work` と `main` だけを fast-forward する。変更や独自コミットがあればそのまま残す。

Start skill には [cave-session-start](.claude/skills/cave-session-start/SKILL.md) を設定する。Unity 認証の確認後に `/workspace/.agents/skills/cave-session-start/scripts/check-main.sh` で現在の版を照合する。取得できないときや古いコピーを保護したときの手順は同スキルに従う。Unity のテストは対象を確かめてから `bash scripts/setup-codex-unity.sh --check` と [run-tests](.claude/skills/run-tests/SKILL.md) で行う。

保存後の再公開は利用者が行う。新しいタスクは公開済みのファイルシステムから開始し、既存タスクには環境の再公開が反映されない。[Codex Cloud公式手順](https://learn.chatgpt.com/docs/environments/cloud-environments)

#### Pixel Crushers の固定版

Unity 6000.7.0f1 で検証した Dialogue System 2.4.2、Quest Machine 1.2.80、Love/Hate 1.10.79 と同梱の Common を使う。[照合値](tools/pixel_packages.py) には配布物と配置後の SHA-256 を記録する。Unity が更新する画像の `.meta` はインポート前後の両方を許可し、実行日時を含む `Common/checked.txt` とその `.meta` は照合から除く。

Codex Cloud では認証と最新 main の確認後、作業開始時に `python3 -B tools/ensure_pixel_crushers.py --download` を実行する。テストと Player ビルドの前にも自動実行する。`--check` は読み取り専用。既に一致していれば取得も書き込みもしない。置換対象は旧環境の既知の4状態と未導入の作業ツリーだけ。未知の変更がある場合や対象の Editor が開いている場合は差し替えを中止する。

1. クラウドの非公開領域 `/workspace/.cave-dungeon/private-assets/pixel-2026-12-30/` に検証済みの `private-assets.tar.gz` または取得済みの `packages/` があれば使う。環境側で照合する旧アーカイブは保持する。別の非公開領域を使う場合は `CAVE_PRIVATE_ASSETS_DIR` で `pixel-2026-12-30` の親ディレクトリを指定できる。
2. 次に Unity のローカルキャッシュを照合する。使用できる原本がなく `--download` が指定された場合、認証済みの専用一時プロジェクトで Package Manager の My Assets から購入済みの3製品を取得する。購入・インポートは行わない。
3. 配布版や内容が変われば適用を止める。再配布が終了した場合は上記の非公開領域に検証済みアーカイブを配置して再実行する。版を変更するときは Unity の動作検証後に照合値を更新する。アセットや認証情報は Git に入れない。

クラウドでの通常セットアップでも Pixel Crushers の配置は固定版の処理に任せる。旧アーカイブを再投入しても他製品だけを展開し、既存の Pixel Crushers に重ねない。

#### 初回導入の準備

- Unity Editorの利用条件への同意を済ませる。スクリプトから同意する場合だけ`UNITY_ACCEPT_EDITOR_TERMS=1`を明示する。
- クラウド上のマシンでUnityライセンスを認証する。既存認証は`UNITY_LICENSE_MODE=existing`、正式なfloating設定済みなら`floating`、同じマシン用のライセンスファイルを読み込む場合は`file`と`UNITY_LICENSE_FILE`を指定する。Windowsの認証ファイルを別マシンへコピーして使わない。[Unityライセンス手順](https://github.com/Unity-Technologies/skills/blob/main/skills/unity-cli/references/auth-license-cloud.md)
- 許諾済みのOdin、Pixel CrushersのCommon・Dialogue System・Quest Machine・LoveHateをクラウドの非公開領域へ配置する。OdinにはAttributesに加えてInspector Editor・Validator EditorのDLLが必要。`Assets/`からの相対パスと`.meta`を保ったtarアーカイブを`UNITY_PRIVATE_ASSETS_ARCHIVE`で指定できる。復元時は AnyPortrait、ProCamera2D、SensorToolkit、2D デモとその専用素材を `.meta` ごと除外する。実体はGitへ追加しない。NuGet依存は`Assets/packages.config`から復元する。
- Unityのダウンロード・認証・UPM、GitHubとNuGetへのネットワークを許可する。HTTP secretはHTTPS先で代理置換される値なので、プロセスが直接読むライセンスファイルの内容として扱わない。

この3Dプロジェクトでは Pixel Crushers の `USE_PHYSICS2D`（および旧アーカイブに Master Audio が残る場合の `PHY2D_ENABLED`）を無効にする。セットアップ時には Physics 2D がない状態でこれらの定義が残っていないか確認する。Quest Machine の Demo は Physics 2D を要求するため、手動導入時も本体だけを導入する。以前の作業コピーには[旧2Dアセットの退避](#旧2dアセットの退避)が必要な場合がある。

`Assets/Editor Default Resources/` の下では、`Dialogue System/` 直下の `.uss` と `.png`、`Quest Machine/` 直下の `.png` を非公開アーカイブから復元できる。各ファイルと親フォルダーの `.meta` も含める。Editor 素材が `Quest Machine/questMachineLogo.png` だけの旧アーカイブも使える。これらの素材と `.meta` は Git の管理対象外とする。

各アセットはUnity 6.7 LTS（6000.7.0f1）に対応した版を使う。ローカルだけの互換修正はGitから復元されないため、投入する非公開アーカイブにも反映する。Dialogue System の旧形式のクリップは[会話アニメーションの更新](#会話アニメーションの更新)を参照する。セットアップは必要ファイルの有無を判定し、API互換性はEditorのコンパイルとテストで確認する。

範囲予告用の任意アセット「Skill & Attack Indicators」v1.4.0 は、Unity 6.6 の `EntityId` API に合わせて同梱の `TreeViewUtility.cs` と `EditorAnimationExtensions.cs` を更新した版を使う。復元用の非公開アーカイブには `Assets/DTT/` と `Assets/DTT.meta` を含める。

2026-11-06にはUnity 6000.6.8f1、Odin Inspector/Validator 4.1.0.0、AnyPortrait 1.7.0と正式UPM更新後の環境で、EditMode 2,097件・PlayMode 223件がすべて成功した。第三者アセットの実体はGitへ含めていない。

テストのXML・Editorログ・CLI結果は実行ごとに別ディレクトリへ保存する。`UNITY_TEST_FILTER`で対象を絞り、`UNITY_TEST_TIMEOUT_SECONDS`で制限時間、`UNITY_TEST_RESULTS_DIR`で保存先を指定できる。XML未生成・0件・失敗は成功として扱わない。ローカルのシェル検証だけでクラウド上のEditor起動成功とは扱わず、環境編集で認証とテストを確認してから再公開する。

#### 会話アニメーションの更新

Dialogue System の `Prefabs/Art/Animation/Canvas Group Animator/` にある `Hide.anim` と `Hidden.anim` は、Unity 6.7 で再保存した版を、元の `.meta` と一緒に非公開アーカイブに含める。AnimationClip の形式は6以上が必要で、6000.7.0f1 で再保存すると8になる。

- `UNITY_PRIVATE_ASSETS_ARCHIVE` から2本とその `.meta` をすべて復元し、旧形式が残っている場合、セットアップはEditorをバッチ起動して2本を再保存する。元のアーカイブは変わらない。
- `--check` は旧形式のパスを表示し、ファイルを書き換えない。既存の作業コピーではUnityの「Game → 更新 → 会話アニメーションを再保存」を使える。更新した2本だけを非公開アーカイブ内の同じ場所に戻す。アセットとアーカイブはGitに追加しない。
- 復元後は `UNITY_TEST_FILTER=ExpeditionQuest3DScenePlayTests bash scripts/run-unity-tests.sh PlayMode` で会話の表示と終了、操作の復帰を確認する。出力先の `editor.log` で上記2本に `below the supported minimum (6)` が出ていないことを確認する。

#### 旧2Dアセットの退避

通常のセットアップと `bash scripts/setup-codex-unity.sh --check` は、[アーカイブ復元時の除外一覧](scripts/setup-codex-unity.sh) と同じ条件で作業コピーを調べる。対象のフォルダー、ファイル、単独で残った `.meta` を検出すると、該当パスを表示して終了する。セットアップはこれらを自動で削除・移動しない。

1. Unity Editor を閉じ、プロジェクト外の非公開領域に空の退避先を用意する。
2. 表示された各パスを `Assets/` からの階層を保って移動する。例えば `Assets/Plugins/Pixel Crushers/Quest Machine/Demo` と `Demo.meta` が表示された場合は、この2つを退避し、Quest Machine 本体を残す。`.meta` だけが表示された場合はそのファイルを退避する。配布物や退避したファイルは Git に追加しない。
3. 初回のセットアップが途中で止まった場合は `bash scripts/setup-codex-unity.sh` を再実行する。対象の作業コピーで `bash scripts/setup-codex-unity.sh --check` が `Ready` を返すことを確認する。

### Unity の全件回帰

GitHub Actions の PR CI では、静的検査と補助ツールのテストを実行する。EditMode と PlayMode の全件回帰は、認証済みの Codex Cloud またはローカル環境で対象コミットを固定して実行する。Codex Cloud では上記の `bash scripts/run-unity-tests.sh All` を使う。PR の確認結果には、実行したコミットとモード別の合否を記載する。

ローカルでは `bash scripts/run-unity-regression.sh All` を使える。`UNITY_TEST_FILTER` で対象を絞り、`UNITY_TEST_TIMEOUT_SECONDS`（既定3600秒）でモードごとの制限時間、`UNITY_TEST_STALL_SECONDS`（既定600秒）でログが止まってから打ち切るまでの時間を指定する。打ち切った場合は、最後に始まったテスト名を結果の要約に出す。結果の XML と Editor ログは `Logs/unity-regression/` に保存される。

## 主要な外部パッケージ

| パッケージ | 用途 |
|-----------|------|
| R3 | リアクティブイベント（Subject<T>） |
| UniTask | async/await対応 |
| LitMotion | Tweenアニメーション |
| Addressables | アセット管理 |
| Input System | 入力管理 |

## ドキュメント

| ドキュメント | 場所 | 内容 |
|-------------|------|------|
| アーキテクチャ設計 | `Architect/` | SoA, GameManager, 戦闘, AI等の詳細設計 |
| システム設計書 | `designs/systems/` | 各システムのAPI・データフロー定義 |
| GDD | `designs/game-design.md` | ゲーム全体の設計 |
| コード規約 | `.claude/rules/` | 命名, テスト, Git, アセット管理の規約 |

素材の尺度とモデル交換の確認点は [3D素材の基準](.claude/rules/asset-workflow.md#3d素材の基準)、保存の呼び出しは [API早見表](docs/wiki/API早見表.md#savemanager) を参照。企画・履歴との区別と更新先は [開発ワークフロー](docs/wiki/開発ワークフロー.md#制作資料の読み分け) にまとめる。

## ライセンス

MIT

UI用フォントの Noto Sans JP（Copyright 2014–2021 Adobe）は [SIL Open Font License 1.1](Assets/StreamingAssets/NotoSansJP-OFL.txt) に従います。配布用ビルドにもライセンス文を同梱します。
