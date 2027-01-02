# 外部のゲーム制作スキルを本作の6課題で比較する

2027-01-01 ・ [#690](https://github.com/cushionA/Cave-Dungeon/issues/690) ・ [構成と旧名の対応](../../SKILL_LIFECYCLE.md) ・ [先行した手順あり／なしの比較と試遊](2027-01-01_skill-workflow.md)

初回比較後の追加調査は[制作用途とマップ生成の確認](2027-01-01_skill-coverage.md)と[Claude Game Skills の部屋ごとの個性の検証](2027-01-01_room-identity.md)に記録した。

**この比較での常設は [stress-testing-game-concepts](../../../.claude/skills/stress-testing-game-concepts/SKILL.md) の1件。** 企画全体を一度に採否判定せず、主張ごとに「反例がある」「材料が足りない」を区別できた。重弩の例では、工兵が必須という主張を崩せても、購入後にどの隊を連れ歩くかは未確認のまま残せる。他の手順で有用だった観点は既存の企画・設計・区画・評価に加えた。

## 何を導入したか

| 配布元と固定版 | 隔離して読み込んだ入口 | このリポジトリでの扱い |
|---|---|---|
| [Awesome Gamedev Agent Skills](https://github.com/gamedev-skills/awesome-gamedev-agent-skills/tree/1963ef1e45628f2e7ade9acf23ef5f2cb09c0c74) ・ Apache-2.0、NOTICE | `level-design` | 同名の[本作の入口](../../../.claude/skills/level-design/SKILL.md)を維持。鍵と扉を状態別に追う。Godot のサンプル、別の地図データは持ち込まない |
| [Agentic Gamedev Skills](https://github.com/abagames/agentic-gamedev-skills/tree/2c1ea34e58470b7da72bf515230f54b9b9824958) ・ MIT | `stress-testing-game-concepts`、`evaluating-gameplay-balance`、`exploring-game-design-space` | 反証の入口を日本語に要約し、判定資料4点と MIT 全文を原文で同梱。[出典と変更点](../../../.claude/rules/_attribution.md)。他2件は企画と評価に統合 |
| [Game Design Architect](https://github.com/staskozin/game-design-architect/tree/a1fb6ff1c30d5316e5227dcbf8e81cd64738a924) ・ MIT | `mechanic-specification`、`mechanic-analyzer`、`mechanic-designer` | 仕様化で比較。成功・失敗時にも一緒に変わる値を[設計手順](../../../.claude/rules/sdd-workflow.md)に追加。分析と発案は下記の補足確認のみ |
| [Claude Game Skills](https://github.com/Xyloforge/claude-game-skills/tree/e5ef9c2359c6b04d28d4f4e09933169a6f249cf6) ・ MIT | `game-detail-bar` と付属資料 | [混戦の視認性](../../../.claude/skills/evaluate-gameplay/references/presentation.md)に無音時と安全な階での誤回避を追加。素材取得用の `game-asset-pipeline` は対象外 |

Game Design Architect の README 末尾にはライセンス未選定とあるが、同じ版の [LICENSE](https://github.com/staskozin/game-design-architect/blob/a1fb6ff1c30d5316e5227dcbf8e81cd64738a924/LICENSE) は MIT、Copyright (c) 2026 Stanislav Kozin。同パッケージの文章や雛形は転載していない。この比較では Claude Game Skills と Awesome の原文・コードを取り込んでいない。

## 比較の条件

- 基準は `700ba8bde8208a5ded6bfd24b0af00f2962806bf`。外部4配布元から入口、付属 Markdown、ライセンス等の計44ファイルを取得し、Git の blob ID と照合した。プロジェクト外に原版用3組と独自手順用1組を設け、`.claude/skills` と `.agents/skills` の相対リンクで個別に導入。共通の親にある資料も元の相対パスを維持した。Codex CLI 0.172.0-alpha.2 の `skills/list` で外部8件と独自3件が有効、読込エラー0。外部スクリプトは実行していない。比較後に隔離した4組をすべて自動選択の対象から外し、各組のプロジェクト一覧が0件に戻ることを再確認した。
- 同じモデルの読み取り専用エージェント2件が同じ順序で解答した。原版と変更前の独自手順の担当は課題ごとに割り振り、各自が両方を3回ずつ試した。個別に指定した入口と付属資料の該当節、同じ版の設計・実装・保存シーン・試験定義、E の集計 CSV を参照。相手の回答、比較記録、Editor、外部検索は使用しない。シェル呼び出しは各6回以内、読み取り目安各12,000トークン、日本語各800字以内を依頼した。L〜G で約8分、M・P で約4分を上限の目安とした。
- 各組の開始前に確認項目を4つ決め、回答後に根拠と照合した。固有の判断と再利用できる成果物があり、既存の入口と使い分けられる場合に限り別に残す。○は確認、△は一部、×は不足。左から表の①〜④に対応する。回数は申告したシェル呼び出し数。
- 各条件1回答。同じ2件を継続利用したため先行課題の影響は除けない。採点者は出典を知っており、独立した盲検ではない。実行1の読取時間は順に約37、31、32、27、30、32秒。実行2は時間未計測。消費トークン、修正にかかった人手、初見者の試遊は未計測。導入時の自動選択精度や速度の優劣は判断しない。

| 課題と確認項目 | 外部の原版 | 本作の独自手順 |
|---|---|---|
| L 扉の奥の箱へ鍵を移す。①座標と鍵の数 ②詰まる範囲 ③手配置を守る代案 ④開扉前後と再読込 | Awesome `level-design` ○○○○、実行1・6回 | `level-design` ○○○○、実行2・6回 |
| S 工兵同行を重弩の購入条件にする。①今周の条件と残金 ②同行の意味と条件の追加・置換 ③周回での反例 ④採否を変える試験 | `stress-testing-game-concepts` △○○○、実行2・6回 | `game-design` △○○○、実行1・6回 |
| E 防衛橋の調整を選ぶ。①探索と戦闘の分母 ②経路別の時間・被弾・HP・入力 ③別経路の敵への波及 ④自動操作の限界と追試 | `evaluating-gameplay-balance` ○△○○、実行2・6回 | `evaluate-gameplay` ○○○○、実行1・5回 |
| G 訓練をもう一度遊びたくなる3案。①通常と計時の違い ②異なる判断 ③各案の反例 ④小さな比較と棄却条件 | `exploring-game-design-space` ○○○△、実行1・6回 | `game-design` ○○○○、実行2・6回 |
| M 敗北後も未保存の売却代金だけを残す。①所持数と丸め ②繰り返せる利得 ③保存の成否と再試行 ④表示と受入条件 | `mechanic-specification` ○○○○、実行1・6回 | `game-design` ○○○○、実行2・6回 |
| P 橋の床予告を濃くし命中時の揺れを増す。①攻撃と予告の範囲・時刻 ②回避前に効く代案 ③上下・横切り・中断 ④初見の分母と対照 | `game-detail-bar` △○○△、実行2・6回 | `evaluate-gameplay` ○○○○、実行1・6回 |

## 判断が変わったところ

### L　鍵の位置と帰路

両方とも[保存シーン](../../../Assets/Scenes/ExpeditionMock3DScene.unity)で騎士 (0, −12.70)、唯一の配置鍵9130 (1.02, −13.62)、扉 (3.68, −15.45)、箱 (3.68, −19.30) を確認。単位は m、ワールド XZ。扉から箱まで3.85 m、操作半径は1.42 m。鍵を箱に移すと、新規枠では開けるのに必要な鍵を取りに行けない。北と東の通路は残る。鍵は手前に置き、案内だけを試す。

原版は場所・所持・開扉の組を追跡し、独自手順は壁と操作半径、区画・フラグ・シーンまで照合した。配置済みの扉については[開扉と別枠復元](../../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.FieldRoute.cs)、跳躍、同行者の転移で確認。移設後の状態は経路上の推論。

### S　買えることと同行を続けること

[店の条件](../../../designs/systems/ShopSystem.md)は今周の測量報告、番人撃破、35円、未所持、空き枠。工兵の解放、編成の確定、出撃中は別。両回答とも価格を確認したが、購入前後の残金まで対にしていなかった。[周回試験](../../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.SentinelAid.cs)では開店前残高を b とすると、未報告は b、報告後は b−35、重複購入操作後も b−35。

- 独自手順はコスト2を工兵2体と番人1体で使い分ける戦場での代案を出した。外部版は現案のまま、次の3件を別々に判定した。この違いを残す。
- S1「毎周の出撃に迷う」は `weak / core`。拾得済みの周は購入判断がない。未所持の周に編成をどう変えるかは調べる余地がある。
- S2「入手には工兵が必須」は `fails / major`。店の条件だけを変えても、床の `expedition.mock.weapon-cache` (3.1, −7.1) で同じ4203を拾える。[装備の取得](../../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.cs)と[次周の装備持越し](../../../Assets/Tests/EditMode/ExpeditionNextPlaythroughTests.cs)は個別に確認した。常に拾うほうが早いかは未測定。
- S3「購入後も同行させる」は `unknown`。店の直前だけ工兵に替えられるかを先に確認し、未所持・35円以上と持越し済みの枠で、次の戦闘に連れて行く隊を比べる。購入に必要でも戦場で継続する理由になるとは限らない。

### E　選ばなかった道への影響

[35試行の CSV](2027-01-01_bridge.csv) を両方が再集計した。探索の折り返し到達5件を分離し、戦闘は3条件×2経路×5 seed（6901〜6905）の30件すべて制圧。A は現行、B は西の敵1体を移動、C は弱攻撃の入力間隔を0.24秒から0.48秒にした。両方とも A を維持。B では中央を進んでも西の敵が5/5で11秒に動き、A では0/5だった。

西の終了秒／残HPは A 20.00／70、B 20.12／58、C 21.96／30。C で弱攻撃の開始は50/105から60/75に上がったが、平均被弾は2から5に増えた。原版の回答は中央の全条件の被弾とHPの内訳を省いた。独自手順は遭遇開始後の時間を使ったため、比較時は CSV の終了秒から開始の1.76秒を引いて一致を確認。原版から同じ seed の差とばらつきを点検する観点を残した。画面外の情報を使い、同じ結果を繰り返した標本から初見の難しさを推定しない。

### G　再挑戦する理由

[工兵訓練](../../../designs/systems/ChallengeMode.md)は通常なら到着だけでよい。計時は60秒に達する前に新しい相手を倒し、騎士がゴールに入る。仲間の撃破も有効。原版は増援時の加算秒、二地点への戦力配分、防御後の連携を提案した。判断の種類は明瞭だが、新ルールが多く、自発的な再挑戦を測る条件が弱かった。独自側は先回り、増援有無の別記録、臨時工兵の護衛を提案。最初は既存操作で単独と工兵への委任を比べ、次に自発的に選び直すかを見る。企画探索で得た「何を見ていつ何を決めるか」を[企画の比較](../../../.claude/skills/game-design/SKILL.md)に残した。

### M　保存を挟んだときの薬と代金

[取引](../../../designs/systems/ShopSystem.md)・[保存](../../../designs/systems/SaveSystem.md)・[再挑戦](../../../Assets/MyAsset/Core/Save/ExpeditionRetry.cs)を照合した。薬3個・0円を保存し、探索で67円得て、1個を1円で売る。死亡時点では薬2個・68円。[罰金](../../../Assets/MyAsset/Core/Economy/CurrencyManager.cs)は基準額を5で割り、端数を切り捨てて一度だけ差し引く。

| 再挑戦の条件 | 薬 | 残金 | 確認の種類 |
|---|---:|---:|---|
| 現行、売却後の保存なし | 3 | 54円 | [実店舗からの再挑戦試験](../../../Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.cs) |
| 売却後の保存成功 | 2 | 55円 | 保存した残高から計算 |
| 保存失敗、旧状態を採用 | 3 | 54円 | [保存境界の試験](../../../Assets/Tests/EditMode/ExpeditionLaunchTests.cs)と上の金額から計算 |
| 提案、罰金の計算前に入金だけ加算 | 3 | 55円 | 仮のルールを計算。売った薬まで戻る |

Game Design Architect は保存失敗、枠の差し替え、再試行で何をしないかまで示した。独自側は0円から毎回1個売って敗北する場合に0→1→2→3→4→4円で止まる点を示した。どちらも現在の巻戻しを維持し、未確定の取引が取り消されることを店で伝える案になった。既存の機能仕様にこの表を添えられるため、別形式の仕様書は増やさない。

**採用した反証手順の追試**　同じ薬を1円で売ってすぐ1円で買い戻す。これを n 回行い、閉店後に敗北する。[買い戻しの単体試験](../../../Assets/Tests/EditMode/ShopSystemCoreTests.cs)で売価と支払額が等しいことを確認した。所持数と手元の残金は変わらない。基準額 b に対する復帰額を `b − floor(b / 5)` とし、初期残高0円と67円、n = 1、3、5、10 を計算した。

- M1「売却入金だけを保持しても同じ品で稼げない」は `fails / core`。買い戻し支出を取り消して入金を全て残す解釈では、67円から5回繰り返すと基準額72円、復帰額58円。操作しなければ54円。現行の基準額は両方67円。
- M2「買い戻しを相殺すれば解消する」はこの反復に限れば `survives / major`。相殺後は54円に戻るが、買い戻さない場合の二重取得は上表のとおり残る。次は買い戻した分と未回収分が混在する場合を比べる。試算は提案の解釈に依存する。現行版の障害として扱わない。

### P　橋の上で避け、下では誤って避けない

[床範囲攻撃の試験](../../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.cs)では、上の支持床に出る予告が発動前に消されれば命中せず、発動したときは橋の上だけに当たる。[投影の試験](../../../Assets/Tests/PlayMode/GroundAttack3DPlayTests.WarningProjection.cs)では足場の切れ目にも円が続く。円の描画範囲と接地判定を分けて見る必要がある。これは上下に床を作るテストで、E の敵配置とは別。

Claude Game Skills は `game-detail-bar` 本文約6万字から関連節と `action-combat`、`3d-scenes`、`reference` を参照。手前の味方に隠れても読める記号と音を提案した。ただし着弾する弾の例に寄り、直接発動する床範囲攻撃との違い、誤回避の分母が曖昧だった。独自側は既存の円周に刻みを加え、時刻・半径・音を固定する案。味方が完全に隠す場合は課題が残る。

プレイヤーが命中前に認識できるかを先に試す。明暗や味方の横断条件を揃え、初見者を現行と候補に分ける。上では発動前に範囲外に出た人数、下では不要な回避をした人数を各群の人数で割る。無音でも試し、下の誤回避が増えたら見送る。初見者による評価は `review_pending`。

### 補足　Game Design Architect の分析・発案

対比較後にG の訓練を `mechanic-analyzer` で分解した。プレイヤーの開始操作、計時対象の交代、撃破・騎士到着の検出、時間判定、結果表示を追うと、通常訓練で到着できたことだけでは突破戦での他者任せの有効性は分からない。[計時試験](../../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.Challenge.cs)は撃破せずゴールだけ通る場合を区別している。

`mechanic-designer` でこの一点を再設計すると、増援の呼出時刻と到達順を紙に記録する案と、援軍込みの記録を別枠に保存する案になる。後者は記録の区分と保存互換が増える。先に前者で自発的な再挑戦と作戦変更を観察できる。既存の企画と試遊の範囲で試せるため、両方とも常設を見送った。この補足は先の回答を見た担当者による適用例で、独立比較には含めていない。

## 導入後の確認

- `bash scripts/setup-unity-skills.sh --check` は Unity 公式9件と共通18件を確認。採用後の Codex のプロジェクト一覧は27件が有効で読込エラー0件。同名の `level-design` は本作の1件のみ。Claude Code はファイルと共有リンクを検査した。実際のクライアントでの自動選択は未確認。
- Unity 6000.7.0f1、CLI 1.4.0、Linux。`scripts/run-unity-tests.sh` から下記の `UNITY_TEST_FILTER` で実行し、6個の結果 XML を照合。EditMode 69件、PlayMode 39件が通過。重複・失敗・除外0件。比較の根拠となる現行の挙動を確認した。企画案、UIの変更、全件回帰、Unity 7 は実行対象外。音声出力の初期化に失敗しており、聞き取りは未確認。
- `python3 -B tools/cave.py check` の10検査、機能経路476件の参照、ビルド前検査のテスト、Python 418件が通過。`python3 -B tools/check_reference_links.py` は確定エラー0件。既存の `SOURCE_CHANGED` 2件（SaveManager、AttackMotionData）は要確認のまま。ゲームの配置・仕様・データ・実装に変更なし。

<details>
<summary>対象テストの再実行用フィルター</summary>

| モード | 通過 | UNITY_TEST_FILTER |
|---|---:|---|
| EditMode | 47 | `ShopSystemCoreTests;ChallengeMode_ScoreTests;Integration_ChallengeSaveSlotTests;GateSystem_ConditionCheckTests` |
| PlayMode | 22 | `FieldRoute_VaultKey;AuthoredWarp_FollowingSister;HeavyCrossbow_;AuthoredMockMerchant_UnlocksHeavyCrossbow;AuthoredReinforcementDrill_;DrillChallenge_` |
| EditMode | 14 | `ExpeditionLaunchTests.Retry_` |
| PlayMode | 7 | `Defeat_MerchantDraughtSaleRestoresThreeAndExcludesOneCoinFromRetryAndDisk;Defeat_ExplicitRetryReopensTheSameSlotWithANewKnightAndOneCurrencyPenalty;GroundArea3D_;SprintJump_CannotCrossTheLockedVaultDoor` |
| EditMode | 8 | `ExpeditionNextPlaythroughTests` |
| PlayMode | 10 | `AuthoredWorldLoot_ExpeditionMockMakesPreviouslyUnownedEquipmentSelectable;FieldRoute_EastBridge_;GroundAttack_WhenBridgeIsAboveAnotherFloor;GroundImpactProjectile3D_UsesTheWarnedFloor;WarningProjection_` |

</details>
