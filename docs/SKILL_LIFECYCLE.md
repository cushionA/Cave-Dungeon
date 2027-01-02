# 制作スキルの棚卸し

[現行の入口と共有方法](../.claude/skills/README.md) ・ [#690 の試遊と交換の記録](reports/experiments/2027-01-01_skill-workflow.md) ・ [旧手順の復元](../.claude/skills/_archive/README.md)

## 2027-01-02 までの判断

2027-01-02 の点検では、Codex の対象はプロジェクト共通28件と Unity 公式9件。Claude Code 固有の任意集計2件は含めない。

1. #690 着手時は main `700ba8bd`。独自28件から20件へ整理した。企画、区画、攻略評価の3件を設け、遭遇の検討は地形と同じ図、外見の検品は登録素材の交換手順を使う構成にした。
2. [外部候補の比較](reports/experiments/2027-01-01_external-skills.md)で企画の反証を1件採用した。この時点では共通18件、Claude Code 固有3件。
3. `e262cda3` で[制作全体を点検](reports/experiments/2027-01-01_skill-coverage.md)。マップ生成とマスタの参照調査・数値変更を加え、棚卸しも両環境で共有した。音量と出力先の確認は遠征用ミキサーに合わせた。
4. [剣の操作と判定](reports/experiments/2027-01-02_action-feel.md) と [短剣・拳の戦い方](reports/experiments/2027-01-02_combat-roles.md) を別条件で測定できるようにした。戦闘の詳細は action-feel、攻略への影響は evaluate-gameplay で扱う。
5. 新しく作るときの手順を6件追加した。[比較済みの候補から選んだ資料](../.claude/rules/_attribution.md#制作スキルの出典)を各手順に付け、既存データの調整と完成後の評価に接続した。戦闘中の台詞や演出は [create-event の資料](../.claude/skills/create-event/references/encounter-cues.md) にまとめた。

### 新旧の対応と判断根拠

| 変更前 | 現在 | 理由と引き継ぐ機能 |
|---|---|---|
| cave-session-start | 維持 | クラウドの認証、版確認、依存復元。AGENTS と環境側の入口を維持 |
| design-game | game-design | GDD 初期化を外し、既存の遊びの選択、反例、比較と試作に絞った |
| 企画案の反証 | [stress-testing-game-concepts](../.claude/skills/stress-testing-game-concepts/SKILL.md) | 決まった案に対する単調な攻略や抜け道を探す |
| design-systems | [設計手順](../.claude/rules/sdd-workflow.md) に統合 | 既存の要件、依存方向、asmdef、保存、機能分割と受入条件を差分で確認 |
| build-pipeline | 保管 | 初回のセクション生成と旧状態機械が前提。既存 Issue は設計手順と create-feature で進む |
| ralph-loop | 夜間実行規約とともに保管 | 無人反復の実績は未確認。対象を限定した複数 Issue は consume-future-tasks で扱う |
| create-feature | 更新・共有 | 機能経路、失敗テスト、作業ツリーと登録・検証の範囲を一つの手順にした |
| consume-future-tasks | 更新・共有 | 未完 Issue の確定度と依存で分け、各作業先と統合後を検証。公開は依頼時のみ |
| create-map-reference | level-design | 旧ギミック台帳への依存を外し、シーン、区画カタログと実測図を照合。集団戦は [同梱資料](../.claude/skills/level-design/references/encounter.md) |
| create-balance-sheet | evaluate-gameplay | 対応マスタの CSV と変更予定を既存 CLI で調べ、攻略の変化を反復測定。未対応の表は設計資料 |
| 操作感と戦闘の釣り合い | [action-feel](../.claude/skills/action-feel/SKILL.md) | 入力から命中・復帰までを記録し、武器・魔法・敵・味方の得意条件と弱点を比較 |
| 新しい技と装備 | [create-combat-action](../.claude/skills/create-combat-action/SKILL.md) ・ [create-equipment](../.claude/skills/create-equipment/SKILL.md) | 入力から派生・消費・中断と、入手から装備・持ち替え・再開を分けて検証 |
| 登場人物と戦術 | [create-character](../.claude/skills/create-character/SKILL.md) ・ [create-tactics](../.claude/skills/create-tactics/SKILL.md) | 本体の登録と、判断条件・標的・連携の制作を分ける |
| 成長・報酬 | [game-economy](../.claude/skills/game-economy/SKILL.md) | 攻略経路ごとに獲得・支出・更新時期を確認 |
| 攻撃の視覚効果 | [create-vfx](../.claude/skills/create-vfx/SKILL.md) | 予告・発射・接触と表示を合わせ、中断・区画解放時の後始末を検証 |
| validate-scene | 維持 | 保存内容と実行時の接地・境界を確認。stage-builder から照合箇所を受け取る |
| run-tests | 維持 | Editor 接続時と終了時の対象テスト、実行結果と件数を照合 |
| playtest | 更新 | 操作の再現と障害調査を担当し、方針ごとの評価を evaluate-gameplay に渡す |
| build-game | 維持 | 配布対象とモックを区別し、仮素材・依存・ビルド検査を保持 |
| bind-assets | 更新 | モデル検品、骨格・クリップ、外見組立、試験交換、復元と本適用予定をつないだ |
| generate-assets | 更新・共有 | Notebook と依頼の既定表記を FLUX.2 [klein] 4B に統一。画像の再利用・取込と音声索引・検索を維持 |
| generate-char-designs | [原案の資料](../.claude/skills/generate-assets/references/character-design.md) | キャラ別の比較観点を残し、存在しない Notebook や固定の外部環境を外した |
| drawio | [図の資料](../.claude/refs/drawio/README.md) | 図が必要なときだけ参照。形式、テンプレートとアイコン検索を同居 |
| create-event | 維持 | Timeline とイベントの接続。区画と条件の調査から参照 |
| manage-flags | 維持 | 既存 ID と接頭辞、セーブとフラグの照合 |
| adversarial-review | 更新・共有 | 規模に応じて再利用・故障条件を確認し、一致、単独指摘、矛盾を分ける |
| review-parallel | adversarial-review full | 同じ差分に対する四観点、独立した再検証、偽陽性と保留の記録を統合 |
| security-review-local | 更新・共有 | PR 入力の事前検査を維持。外部レビューが使えない場合も未確認のまま承認しない |
| registry-check | handoff list | 分類別索引と直近3件の表示。SessionStart は案内のみ |
| resume-handoff | handoff resume | 日付・slug・状態による選択、版と未解決項目の照合 |
| handoff-note | handoff write | ノートの書式と索引追記を保持。Stop は案内のみ |
| cost-report | 任意 | 既存ログを指定期間で集計。全セッションでの収集は外した |
| compound-learn | 任意 | 手動起草、下書きの選択、レビューと昇格を維持 |
| writing-skills | 更新・共有 | Codex でも登録先を点検する。索引とセットアップ、リンクの一致をテストする |
| マップ候補の生成 | [procedural-gen](../.claude/skills/procedural-gen/SKILL.md) | 複数案のシード再現と経路の比較。手描きや実シーンの照合は level-design |
| マスタの調査・調整 | [edit-master-data](../.claude/skills/edit-master-data/SKILL.md) | 同名の技、個体AIと共有先を区別して数値変更の予定を確認 |

旧入口は [保管場所](../.claude/skills/_archive/README.md) に記録した。既存の保管分を含めて `SKILL.md` を置かず、共有リンクも作らない。改訂前の原文は基準コミットから参照できる。

### 実装との接続

| 用途 | 確認した呼び出しと境界 |
|---|---|
| 公式 | [セットアップ](../scripts/setup-unity-skills.sh) の official と project が正本。公式は `.agents/skills` の実体のみを CLI が管理。追加点検時に CLI 1.4.0 が提示した37件のうち、導入済み9件を両方で確認。公式ファイルの改変なし |
| Editor | Unity 6000.7.0f1、Pipeline 1.0.1。対象パスで `unity status`、`unity command --query cave` の18操作を確認。テストは [run-tests](../.claude/skills/run-tests/SKILL.md) を使用 |
| 区画 | `python3 -B tools/cave.py world 防衛橋`、`layout`、`check layout world flags scenes`。実シーンの地形と [カタログ](wiki/区画とフラグ.md) を照合。#650 の隔離生成は提供済みと仮定しない |
| 戦闘と評価 | `master ai`、`master list`、`master patch` の予定と `trace`。#644〜#646 の利用可能な診断を使い、#658 の学習型試遊や #483 の新しい編集機能を仮定しない |
| 素材 | `assets`、`combat` と Editor の `inspect / compare / rig / clip / visual` 系、`rehearse / promote`。#647・#648 の既存経路を再利用。新規取込は [#691](https://github.com/cushionA/Cave-Dungeon/issues/691) 側に残す |
| 移行先 | Unity 7 は未検証。採用版で認証と接続、パッケージ、公式一覧、コマンド検出と引数、同名サブアセットの GUID・64ビット localId、試験交換と復元、EditMode・PlayMode を再確認する |

### 参照元と実行履歴

- 変更前の `python3 -B tools/skill-usage.py --since 90d` で独自28件中 active 27、candidate-archive 1（cost-report）。履歴1,605コミット中、期間内1,221件。独自名の言及は create-event、registry-check、resume-handoff が各1件（`a6a717c4` と `8c885f3b`）、残り25件は0。更新だけでも active になる。コミット本文には文書の変更も含まれる。実行回数、使った人、効果はこの方法では不明。
- [旧状態](../designs/pipeline-state.json) は idle、lastUpdated は null。履歴2件、最後の変更は `bfc1b74d`（2026-04-25）。初期化を前提にする依頼元を現行の設計手順へ移し、[スキーマと読取元](../.claude/rules/effective-harnesses.md) は保持した。既存の状態がある場合だけ参照する。
- [担当14件](../.claude/rules/agent-separation.md) は要件と取りまとめ2、実装・TDD・回帰5、素材・シーン・区画・UI 4、試遊1、レビュー2。stage-builder は読み取り専用の候補設計に絞り、検査を validate-scene に集約した。各担当の過去の起動回数は未確認。
- [規約の索引](../.claude/rules/README.md)、AGENTS、CLAUDE、ワークフロー、制作 wiki、索引、フックの表示と `scripts/init.sh` を突き合わせた。[設定](../.claude/settings.json) の SessionStart、Stop の引き継ぎ案内、PostToolUse の C# lint・テスト案内・旧状態のチェックポイントは保持。手動の Console、ビルド前検査、容量検査とビルド後テストも残す。
- [Nice Wolf Studio の帰属](../.claude/rules/_attribution.md) と [MIT ライセンス](../.claude/refs/external/nice-wolf-studio/LICENSE) を確認。6.3 当時の入力・非同期の自動選択を外し、入力の寿命、区画再入場とハンドル解放の確認に絞った。6.7 以降は対象版の公式資料と実装を優先する。初回の手順あり／なしの比較は自作手順を対象とした。

### 外部スキルの試用と採否

初回の[固定版・比較条件・6課題の結果](reports/experiments/2027-01-01_external-skills.md)を参照。4配布元の8件を隔離環境に導入し、うち6件を独自手順と対にして試した。採用の基準は本作で再現できる判断と既存の入口との使い分け。

| 配布元 | 本作で残すもの |
|---|---|
| Awesome Gamedev Agent Skills | [level-design](../.claude/skills/level-design/SKILL.md) に鍵の取得と帰路を保存状態ごとに追う確認を追加。Godot の計測コードや別の区画台帳は導入しない。[procedural-gen](../.claude/skills/procedural-gen/SKILL.md) は本作の通路生成に合わせて改編し共有。[200案の検証](reports/experiments/2027-01-01_skill-coverage.md) |
| Agentic Gamedev Skills | [stress-testing-game-concepts](../.claude/skills/stress-testing-game-concepts/SKILL.md) を共有。企画の主張ごとに反例・不明点・次の試験を記録する。[MIT と変更範囲](../.claude/rules/_attribution.md)。企画探索と数値評価の知見は game-design と evaluate-gameplay に反映 |
| Game Design Architect | [設計手順](../.claude/rules/sdd-workflow.md) に保存成功・失敗と再試行の受入条件を追加。現行の機能仕様を利用 |
| Claude Game Skills | [混戦の視認性](../.claude/skills/evaluate-gameplay/references/presentation.md) で攻撃前の認識と安全な階での誤回避を別々に測る。[部屋の個性の比較](reports/experiments/2027-01-01_room-identity.md)から、形と攻略目的、案内の位置、仕掛けを使う順の確認を level-design と procedural-gen に反映 |

## 任意のローカル記録

この環境で `.claude/cost-log.jsonl` は存在せず、`docs/compound/_drafts/*.md` は0件。両方とも Git 管理外。共有済みの知見は2件あったが、手元の集計や抽出の利用実績は未確認。全利用者に会話処理が必要という根拠を確認できなかったので、Stop から費用記録と下書き抽出を外した。既存ログ・下書き・集計機能は削除しない。

- 既存の集計は [cost-report](../.claude/skills/cost-report/SKILL.md)、知見の起草は [compound-learn](../.claude/skills/compound-learn/SKILL.md) を明示実行する。
- 手元で継続収集する場合のみ、所有者の許可のもと `.claude/settings.local.json` の Stop に必要な command だけを登録できる。[費用記録](../.claude/hooks/stop-cost-log.sh) と [下書き抽出](../.claude/hooks/stop-compound-extract.sh) は標準入力から session_id と transcript_path を受け、ローカルの会話を処理する。原文・一時URL・個人情報・下書きはリポジトリに含めない。

## 四半期ごとの手順

次回目安は 2027-04-01。[writing-skills](../.claude/skills/writing-skills/SKILL.md) の quarterly-audit で実施する。

1. 対象版、直下の実体・相対リンク、参照元、環境側の認証手順、導入済みの公式一覧を確認する。`python3 -B tools/skill-usage.py --since 90d` の判定は確認順の目安。言及ありか更新90日未満は active、言及なしで90日以上は stale、180日以上は candidate-archive。公式リンクは managed。廃止宣言と更新日不明は個別確認する。
2. 利用者の記録と照合し、同じ版・課題・予算で手順あり／なしを試す。残すのは必要な場合の対象、条件、検査、修正数、所要時間、未測定点の要約に限る。低頻度の安全策は保護する。
3. 保管・削除は人に意向を確認する。統合時は呼出元・索引・リンクと復元方法を同時に更新し、`bash scripts/setup-unity-skills.sh --check`、参照検査、対象のテストと実例で検証する。

| 日付 | 対象 | 記録 |
|---|---|---|
| 2026-04-25 | 24 | 制定 |
| 2026-12-08 | 31 | #344 で design-stage、adjust-stage、tdd-guard-setup の3件を保管 |
| 2027-01-01 | 28 | #690 で独自20件へ整理。旧手順は復元可能 |
| 2027-01-01 | 外部8件 | #690 で外部由来1件を共通手順に追加 |
| 2027-01-01 | 追加点検 | マップ生成とマスタ調整を追加、保守1件を共有し共通21件へ |
| 2027-01-02 | Codex の入口 | `1768e443` 上の作業ツリーで action-feel を含む共通22件と公式9件を `skills/list` で確認。読込エラー0件。環境にもある cave-session-start は1件と数えた。[AGENTS.md](../AGENTS.md) から共通索引と各手順へのリンク、[3D制作ガイド](wiki/3D制作.md#実装とテストの対応) と [Unity 規約](../.claude/rules/unity-hooks.md) に移した参照も検査対象に含めた。 |
| 2027-01-02 | 制作手順の追加後 | `skills/list` で共通28件と公式9件を確認。未登録・読込エラー・旧手順の自動選択は各0件。6件すべてで Unity 上の新規制作を一巡する検証は未実施。 |
