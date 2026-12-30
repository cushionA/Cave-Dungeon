# 3D遠征の仕様と動作確認

[PR #653](https://github.com/cushionA/Cave-Dungeon/pull/653) の [全件実行時の版](https://github.com/cushionA/Cave-Dungeon/tree/386f5eebcab817e00ae1c974a1910ca3e9cde473) で、[GDD](../../../designs/game-design.md) の13項目、[システム設計](../../../designs/dependency-graph.md) 45本、[機能経路](../../../designs/call-paths.json) 442件を照合した。現在の3Dで引き継いだ仕組みを対象とした。結果のリンクはその条件を確かめる試験のソースを指す。

## 何を実行したか

Linux、Unity 6000.7.0f1、llvmpipe、作業ツリー `/workspace/Cave-Dungeon`。全件の基準は `386f5eeb`。テスト内の操作は仮想入力、ゲームのAPI、試験用の初期配置を併用した。

| 対象 | 成功 | 失敗 | 個別実行へ |
|---|---:|---:|---:|
| EditMode | 2,570 | 0 | 1 |
| PlayMode | 1,527 | 0 | 5 |
| 上記の個別指定が必要な計測 | 6 | 0 | 0 |
| Python | 203 | 0 | 0 |

Unityは計4,103件。うち1件はAddressablesのサンプル。`Assets/Tests` 内のテストメソッド3,267個をソースから抽出し、クラス名とメソッド名で結果XMLに照合した。パラメーター別のケースを含む4,102件がプロジェクト分。後述の追加試験や再実行はこの合計に足していない。

**長編の72区画**は、第1区画から第72区画まで進んで第1区画に戻る[ストリーミング試験](../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.cs)で、訪問フラグ、騎士の同一性、退出後の区画解放と個体数を確認した。これは区画の読込要求を使う試験。徒歩移動については[ロードが遅い境界や最初の関門](../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.cs)などを別途試した。PlayModeのログには、起動シーンから追加読込する82シーンすべてのパスが現れた。

## GDDの13項目

各リンクの条件で期待値に合った。実際の画面から操作するものと、戦闘やセーブの前提を試験内で作るものがある。

| 項目 | 確認した条件と試験 |
|---|---|
| 加入 | [通常撃破を除外し依頼完了だけを受理](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionAidUnlockPlayTests.cs#L21)、[重複を防止](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ExpeditionAidUnlockTests.cs#L14)、[目標地点・報告・同行](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionQuest3DScenePlayTests.cs#L50) |
| 編成 | [同種で両上限ちょうど](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ExpeditionSquadTests.cs#L18)、[コスト超過時に元の編成を維持](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ExpeditionSquadTests.cs#L41)、[人数超過](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ExpeditionSquadTests.cs#L56) |
| 召喚 | [個別に登録](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs#L97)、[標的を分ける](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs#L131)、[配置不可でも一部だけ残さない](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs#L418)、[占有済みの枠](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs#L641) |
| 再開 | [体数と旧セーブ](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionSquadPlayTests.cs#L61)、[周回復元](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ExpeditionPlaythroughTests.cs#L32)、[前回の召喚を退場](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionEncounterBudget3DPlayTests.cs#L114) |
| 増援 | [達成・撤退で解除](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionEncounterBudget3DPlayTests.cs#L51)、[ボスとの併用](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionEncounterBudget3DPlayTests.cs#L204)、[別試行の影響を分離](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionEncounterBudget3DPlayTests.cs#L184)、[上限内で出撃](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionEncounterBudget3DPlayTests.cs#L250) |
| 号令 | [両軍の集合](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/GroupBattle3DScenePlayTests.cs#L581)、[敵専用の挑発を装備不可](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/PlayerCombatLoadoutSelectionTests.cs#L11)、[発令者を検証](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/FieldOrderDispatchTests.cs#L35)、[パッド入力](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerFieldOrderInput3DPlayTests.cs#L176) |
| 8方向の印 | [画面方向を8分割](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ScreenDirectionTests.cs#L9)、[最後の印から選択、候補なし、発射](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerMultiLockInput3DPlayTests.cs#L127)、[カメラのロールに追従](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerMultiLockInput3DPlayTests.cs#L604) |
| AIの飛翔体 | [主標的を含む3体](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/SpatialCombat3DPlayTests.cs#L795)、[発射前に1体失効、残り2体に各1発](https://github.com/cushionA/Cave-Dungeon/blob/a47b4c90020149614d6b1a8df1a753db8a995523/Assets/Tests/PlayMode/SpatialCombat3DPlayTests.cs#L795)、[中断時に警告を消去](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ProjectileLockWarning3DPlayTests.cs#L240) |
| 攻撃予告 | [シスターへの着弾点](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ProjectileLockWarning3DPlayTests.cs#L188)、[騎士への方向表示と対象外の弾](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ProjectileLockWarning3DPlayTests.cs#L158)、[危険近接の音源](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/CharacterMotor3DScenePlayTests.cs#L286) |
| 集団戦 | [盾役の分担と騎士の到達](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/GroupBattle3DScenePlayTests.cs#L147)、[遮蔽と階層](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerFieldOrderInput3DPlayTests.cs#L126)、[任務後の追従](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.FieldOrders.cs#L131) |
| ボス戦 | [フェーズ移行・撃破](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/BossArena3DScenePlayTests.cs#L31)、[増援を解除して通常編成を維持](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/BossEncounter3DPlayTests.cs#L168) |
| 次周開始 | [確認後に同じスロットへ保存・遷移](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionNextPlaythroughScenePlayTests.cs#L46)、[書込み失敗時の再試行](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ExpeditionNextPlaythroughTests.cs#L68) |
| ボス加入 | [初周・対象外の撃破・前提条件](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ExpeditionPlaythroughTests.cs#L134)、[試行外と世代違い](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/BossEncounter3DPlayTests.cs#L124)、[ボスを解放・編成・召喚](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.SentinelAid.cs#L22) |

## タイトル・探索・画面

| 項目 | 確認した条件と試験 |
|---|---|
| タイトルと敗北 | [新規・再開](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.cs#L157)、[初回保存前の敗北と復帰](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.cs#L319)、[長編の訓練と再開](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionTitlePlayTests.cs#L375) |
| 長編の進行 | [封印を開けて往復](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.cs#L364)、[章の切替](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.Chapters.cs#L15)、[最終区画の鐘とクリア](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.cs#L445)、[書込み失敗から復帰](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.CompletionRetry.cs#L85) |
| イベント | [門の演出と操作復帰](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionEvent3DScenePlayTests.cs#L222)、[スキップと再生済み判定](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionEvent3DScenePlayTests.cs#L228)、[読込失敗](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionEvent3DScenePlayTests.cs#L271) |
| 表示と入力 | [戦術プリセットの連動](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/AIRuleBuilder_TacticalPresetRegistryTests.cs#L157)、[タブ画像と選択状態](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionMenuSkinPlayTests.cs#L119)、[壁際のカメラ](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.FieldRoute.cs#L72)、[地図を開いた時の現在地](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.cs#L254) |
| 戦闘の表示と操作 | [使用モーションの発生と中断](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.cs#L363)、[連携の演出・中断](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.cs#L1200)、[ガードの受付時間](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/SpatialCombat3DPlayTests.cs#L193)、[戦術編集](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs#L47) |
| その他の確認 | [日誌を使った別ルート](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.Tactics.cs#L15)、[連鎖起爆](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.Tactics.cs#L58)、[地域別の在庫](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.Trade.cs#L16)、[別区画での仲間の合流](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.cs#L300) |

シスターにレバー操作や爆発物への射撃をさせるには、対応する仕掛けと戦術の設定が必要。[初期配置と試験用の設定](../../../designs/CallPathVerification.md#試験で追加する仕掛け)を区別した。通常遠征と暁鐘遠征の初期状態ではシスター用の対象が空。戦術の候補からレバー操作は外れ、「爆発物を撃つ」は[理由付きで無効になる](../../../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs)。配置済みの騎士用レバーとは別に確認した。

## システム設計45本との対応

各資料から、今回試した挙動を一つずつ挙げた。EditModeでは判定や保存データ、PlayModeではシーンや実行中の個体を使う。共通設計や監査資料は、現在の動作に対応する部分を選んだ。初期案・調整案を含む全段落の実装を保証する表ではない。

| 設計書 | 代表試験 | 確認した挙動 |
|---|---|---|
| [AICore](../../../designs/systems/AICore.md) | PlayMode | [両軍の集合命令が別々に解除される](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/GroupBattle3DScenePlayTests.cs#L581) |
| [AIDataFlow3D](../../../designs/systems/AIDataFlow3D.md) | PlayMode | [集合の発令元が現役の間だけ指揮を引き継ぐ](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/EncounterCombat3DPlayTests.cs#L2881) |
| [AIDataRefactor3D](../../../designs/systems/AIDataRefactor3D.md) | PlayMode | [登録時の足元・中心・所属シーンの同期](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/CharacterSpatialSync3DPlayTests.cs#L47) |
| [AIRuleBuilder](../../../designs/systems/AIRuleBuilder.md) | PlayMode | [編集した戦術の保存と現在のシスターへの反映](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs#L47) |
| [AdvancedAITemplates](../../../designs/systems/AdvancedAITemplates.md) | EditMode | [旧ロジック単体で設定の復元。テンプレートの適用・復元・推薦は3D未接続](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/AITemplates_ApplyRevertTests.cs#L75) |
| [AssetBinding](../../../designs/systems/AssetBinding.md) | EditMode | [対象のモーションだけに選択したクリップを反映](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/Integration_PlaceholderBindingTests.cs#L66) |
| [BacktrackReward](../../../designs/systems/BacktrackReward.md) | EditMode | [旧ロジック単体で取得済み判定。報酬の自動表示は3D未接続・任意](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/BacktrackReward_MapIntegrationTests.cs#L26) |
| [BossSystem](../../../designs/systems/BossSystem.md) | PlayMode | [配置したボスのフェーズ移行と撃破判定](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/BossArena3DScenePlayTests.cs#L31) |
| [ChallengeMode](../../../designs/systems/ChallengeMode.md) | PlayMode | [対戦相手・目標の選択とタイムアタック結果の保存](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.Challenge.cs#L224) |
| [Common_Section1](../../../designs/systems/Common_Section1.md) | PlayMode | [個体を解除したときのデータの破棄](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/GameManagerIntegrationTests.cs#L61) |
| [Common_Section2](../../../designs/systems/Common_Section2.md) | PlayMode | [十字キー右で騎士への支援を発動](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerCooperationInput3DPlayTests.cs#L102) |
| [Common_Section3](../../../designs/systems/Common_Section3.md) | PlayMode | [ボス撃破と周回条件による召喚解放](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/BossEncounter3DPlayTests.cs#L79) |
| [Common_Section4](../../../designs/systems/Common_Section4.md) | EditMode | [記録のないスロットへ替えたときのリセット](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/Integration_ChallengeSaveSlotTests.cs#L30) |
| [CompanionAI_Basic](../../../designs/systems/CompanionAI_Basic.md) | PlayMode | [戦術に従ってレバーまで歩き敵のそばで起爆](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/CompanionController3DPlayTests.Levers.cs#L15) |
| [ConfusionMagic](../../../designs/systems/ConfusionMagic.md) | PlayMode | [混乱で所属が変わる前に確定した弾の陣営](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Confusion.cs#L64) |
| [CooldownReward](../../../designs/systems/CooldownReward.md) | EditMode | [待機時間の満了後は再び無料で連携可能](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/CoopAction_CooldownTrackerTests.cs#L43) |
| [CoopAction](../../../designs/systems/CoopAction.md) | PlayMode | [通路の壁に遮られる支援と通る支援の区別](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.cs#L1166) |
| [CurrencySystem](../../../designs/systems/CurrencySystem.md) | PlayMode | [売却後の所持金と敗北後の再挑戦・保存値](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionTitle3DPlayTests.cs#L455) |
| [DamageSystem](../../../designs/systems/DamageSystem.md) | PlayMode | [正面と背後でのガード判定](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/DamageReceiver3DPlayTests.cs#L122) |
| [DataContainer](../../../designs/systems/DataContainer.md) | EditMode | [末尾との入れ替えによる削除と要素数](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/DataContainerSoACoreTests.cs#L164) |
| [DecisionAuthoring](../../../designs/systems/DecisionAuthoring.md) | EditMode | [並べ替え後も同一IDの攻撃を編集](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/DecisionAuthoringTests.cs#L33) |
| [ElementalGate](../../../designs/systems/ElementalGate.md) | EditMode | [旧ロジック単体で異なる属性の攻撃を除外。属性扉は3D未接続・任意](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/ElementalGate_MultiHitTests.cs#L19) |
| [EnemySystem](../../../designs/systems/EnemySystem.md) | PlayMode | [距離と上限に応じた敵の再生成と世代の更新](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/OrdinaryEnemySpawner3DPlayTests.cs#L87) |
| [EquipmentSystem](../../../designs/systems/EquipmentSystem.md) | PlayMode | [武器・コアの交換を次の射撃から反映](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerCombatLoadout3DPlayTests.cs#L144) |
| [ExpeditionClassAudit](../../../designs/systems/ExpeditionClassAudit.md) | PlayMode | [回転した関門内で能力を外しても身体が抜けるまで待つ](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/AbilityGate3DPlayTests.cs#L85) |
| [ExpeditionCombatMeasurements](../../../designs/systems/ExpeditionCombatMeasurements.md) | PlayMode | [盾構え中の自然回復と解除後の回復](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.CombatNumbers.cs#L21) |
| [ExpeditionCombatVerification](../../../designs/systems/ExpeditionCombatVerification.md) | PlayMode | [パッド長押しで疾走し、解除時の回避を抑制](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Movement.cs#L15) |
| [ExpeditionCustomizationAudit](../../../designs/systems/ExpeditionCustomizationAudit.md) | PlayMode | [重弩の筋力・持ち方・回避重量への反映](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Loot.cs#L15) |
| [GameManager](../../../designs/systems/GameManager.md) | PlayMode | [個体登録後に共通データへアクセスできる](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/GameManagerIntegrationTests.cs#L48) |
| [GateSystem](../../../designs/systems/GateSystem.md) | PlayMode | [装備・解除・能力取得後の通行を再訪時も確認](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/AbilityGate3DPlayTests.cs#L47) |
| [InputSystem](../../../designs/systems/InputSystem.md) | PlayMode | [カメラ基準の移動と操作マップ無効時の停止](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerCharacterInput3DPlayTests.cs#L79) |
| [InventorySystem](../../../designs/systems/InventorySystem.md) | PlayMode | [ベルトの循環選択とパッド左ボタンでの使用](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerItemInput3DPlayTests.cs#L146) |
| [ItemIdentity3D](../../../designs/systems/ItemIdentity3D.md) | PlayMode | [回復薬の定義移行後も宝箱の受取履歴を保持](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.cs#L678) |
| [Leaderboard](../../../designs/systems/Leaderboard.md) | EditMode | [自己記録を下回る結果は試行回数だけ加算](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/EditMode/Leaderboard_RecordUpdateTests.cs#L95) |
| [LevelStreaming](../../../designs/systems/LevelStreaming.md) | PlayMode | [全72区画を往復し、進行保持と離れた区画の解放を確認](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/LongExpeditionPlayTests.cs#L95) |
| [LevelUpSystem](../../../designs/systems/LevelUpSystem.md) | PlayMode | [発見報酬は再訪・再読込後も一度だけ](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerProgression3DPlayTests.cs#L64) |
| [MagicSystem](../../../designs/systems/MagicSystem.md) | PlayMode | [魔導書の溜め攻撃と短押しでの消費の違い](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.Catalyst.cs#L232) |
| [MapSystem](../../../designs/systems/MapSystem.md) | PlayMode | [地図上の手動ピンをミニマップと再読込に反映](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.NavigationHud.cs#L203) |
| [ParryGuardSystem](../../../designs/systems/ParryGuardSystem.md) | PlayMode | [ジャストガードで回復。攻撃者を崩すパリィは未決定](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.Defense.cs#L158) |
| [PlayerMovement](../../../designs/systems/PlayerMovement.md) | PlayMode | [ちょうど必要量のスタミナで跳んだ高さと消費](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/PlayerJumpInput3DPlayTests.cs#L103) |
| [SaveSystem](../../../designs/systems/SaveSystem.md) | PlayMode | [区画読込時に現在の体力等をそのまま自動保存](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionAutosave3DPlayTests.cs#L114) |
| [ShopSystem](../../../designs/systems/ShopSystem.md) | PlayMode | [商人との取引後、同じスロットで残高と品物を復元](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionShop3DPlayTests.cs#L167) |
| [SummonSystem](../../../designs/systems/SummonSystem.md) | PlayMode | [同種2体の別々の標的選択](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs#L131) |
| [UISystem_Basic](../../../designs/systems/UISystem_Basic.md) | PlayMode | [ポーズから地図を開閉し、停止を保って元の画面へ戻る](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.NavigationHud.cs#L274) |
| [WeaponSystem](../../../designs/systems/WeaponSystem.md) | PlayMode | [剣の最大溜めと壁による停止](https://github.com/cushionA/Cave-Dungeon/blob/386f5eebcab817e00ae1c974a1910ca3e9cde473/Assets/Tests/PlayMode/ExpeditionActionAnimationMockPlayTests.cs#L589) |

## 機能経路と試験の対応

- 54機能、442経路。登録上は接続済みが441件（実行時の検証389件、ロジックの検証52件）。未接続の `read-current-resources-job` はEditModeで検証する集計用ジョブ。実際の判断処理は同期実行のまま。
- 試験ファイルで分類すると、PlayModeを含む経路378件、EditModeだけの経路50件、ツールだけの経路14件。補助用C#ファイル2本は同じ経路の試験と合わせて扱った。複数の経路が同じ試験を参照するため、試験ファイルの実行から個々の経路の全分岐通過までは判定できない。
- 132経路で、備考に含まれる英数字とアンダースコアの連なりが、参照ファイルのテストメソッド名に一致した。ファイルにあるクラス名・メソッド名で結果XMLを照合した。延べ313組、重複を除くと257メソッド、277ケースが成功した。号令、シスターの同行、戦術の3経路で備考の試験が参照一覧から抜けていたため、該当ファイルを補った。残る310経路は上記のファイル単位の集計に含めた。
- 文書と実装の参照検査は確定エラー0、未判定0。前回記録との差は `SaveManager`（35経路）と `AttackMotionData`（4経路）に残る。未復元スロットの保護や攻撃情報の変更を含む状態で関連試験を実行した。過去の検証ハッシュは保持した。

## マルチロックと地図の追加試験

`386f5eeb` での全件実行後、発射前の1体失効の条件を直接試すケースを[追加した](https://github.com/cushionA/Cave-Dungeon/commit/53d3f506)。AIの候補が3体ある状態から、発射前に1体を退場・再登録した。主標的を維持し、旧世代を追わず、残った2体に別の弾で一度ずつダメージを与えた。再登録した個体は無傷だった。

遠征モックでMキーを押し、表示中の地図で進行度1/6・現在地・未探索区画を確認した。Escで閉じた後は地図の要素が消え、入力は `Player` に戻った。シーンのアクション設定でも、パッドの弱攻撃はRB、消耗品の使用はX、十字キーの上は号令、下は消耗品切替、左は連携切替、右は連携発動だった。

この撮影直後の試験で、[パッドの8方向選択](../../../Assets/Tests/PlayMode/PlayerMultiLockInput3DPlayTests.cs)が一度失敗した（初回追加試験9件中8件成功）。Gameビューを開いた後、表示が640×480から321×531に変わり、試験カメラの有効幅は321、3体目の投影位置は横352.5だった。試験カメラに640×480の描画先を割り当て、シーン撮影を含め同じ縦長の状態で27件成功。ゲーム本体の画面外判定は維持した。撮影用の一時コードを外した `a47b4c90` で下記のPlayMode絞り込みも35件成功した。

## 個別の計測

- `Capture_16Vs32` のセル寸法と頻度を変えた6条件で、暖機後のGC割り当ては0 B。集団戦の固定更新の追いつき方は `AuthoredGroupBattle_CompareFixedStepPolicies` で確認した。
- 野営地では[計測手順](long-expedition-3d.md)の10秒設定を用いた。各操作を初回計測後に5回繰り返した。最終回と初回の常駐メモリの差は、待機 +15.25 MiB、敗北後の再挑戦 +10.99 MiB、再訪 −29.80 MiB、地図の開閉 −36.87 MiB。いずれもシーン2件、個体3体、区画ハンドル0件に戻った。同一Editor内の短時間の測定で、長時間プレイのメモリ傾向や実機の性能判定には使えない。

## 画面試験で見つかった問題と追試

- Linux Playerの通常遠征で、全体マップの「未探索」が重なっていた。各ラベルの表示範囲を比較する試験を足すと、通常遠征で区画2と1、暁鐘遠征で区画1と野営地がそれぞれ重なった。区画の図形とピンの座標を保ち、地名だけに間隔を設けた。修正後は[通常の6区画](../../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.NavigationHud.cs)と[野営地を含む73区画](../../../Assets/Tests/PlayMode/LongExpeditionPlayTests.cs)の両方で、全ラベルの組み合わせについて重なりが消えた。
- [戦術切替](../../../Assets/Tests/PlayMode/PlayerCooperationInput3DPlayTests.cs)では、Wを入れたままFを0.42秒押して離す操作を割当の有無それぞれで実行した。移動と号令の組み合わせでモードが切り替わり、未割当では切り替わらないことを確認した。[レバーと射撃の候補](../../../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs)は、非表示と無効表示を個別に確認した。
- 修正前の4件で地図の2件が失敗し、戦術・仕掛けの2件は成功した。修正後は77件成功。フィルターの `WorldMap_` に個別計測も該当し、計測時間未指定で1件が除外されたため、`2a623820` で `CAVE_MEMORY_SECONDS=10` を指定して再試験し、戦術と入力の関連分を含めた83件すべてが成功した。
- レビューで地名と床の位置ずれを指摘された。各地名の中心が対応する床の縦範囲にあることを確認すると、通常遠征では区画1、暁鐘遠征では野営地で失敗した。北側と南側からそれぞれ地名の間隔を確保した上で2通りの位置の中点に表示するようにした。`16b09245` の [地図](../../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.cs) と試験で、PlayMode 13件、EditMode 4件がすべて成功した。通常6区画・暁鐘73区画で、地名が重ならず、地名の中心のY座標が対応する床の縦範囲に収まった。
- 全件実行後に行った個別計測と追加のUnity試験は再実行を含め288件。完全修飾テスト名でまとめると126件あり、いずれも最後の実行で成功した。

## Linux Playerでの確認

`16b09245` の通常遠征（334,393,547バイト）と暁鐘遠征（334,394,133バイト）を `StandaloneLinux64` の `mock` モードでビルドした。仮素材を使い、Development Buildをオフにした。Xvfbとllvmpipe、1280×720、OpenGL Coreで、遠征ごとに隔離した保存先と仮想キーボード・マウスを使った。

同時にビルドした際はメモリ不足で暁鐘遠征の処理が停止した。単独で再実行したところ、Unityのビルド結果とCLIの記録はともに成功、終了コードは0だった。終了ログに `write EPIPE` が残ったため、生成されたPlayerを3回起動し、下記の操作を確認した。

- 通常遠征のタイトルで「はじめから」を選び、Mで全体マップを開いた。「坑道入口 現在地」と5行の「未探索」が重ならず、進行度は1/6。右と決定でピンが0/10から1/10に増え、もう一度決定して0/10に戻った。Escで閉じてWで移動し、Eで工兵長と話した。決定すると操作画面に戻った。
- 暁鐘遠征を新規開始して稽古の移動案内を確認した。左の金の印でEを押し、稽古を省略して野営地へ移動した。全体マップには探索数1/73と「野営地 現在地」が表示された。離れた床をクリックしてピンを置き、同じ位置を再度クリックして外した。開き直すと0/10だった。
- 再起動後、スロット1に野営地の画像が表示された。「つづきから」を選ぶと野営地に戻った。回復薬3個を拾い、ポーズ画面からベルトの1枠目に登録した。再び離れた床にピンを置いて野営地で休息・セーブした。次の起動で同じスロットを選ぶと、ベルトの回復薬3個と同じ位置のピン1個が復元された。
- `16b09245` では野営地の回復薬を受け取って保存した後、再起動して同じ場所から再び拾えた。所持数は3個から6個になった。当時の[補給品](https://github.com/cushionA/Cave-Dungeon/blob/16b0924517f57c5cb1b31cd0a3879b0fb35d7724/Assets/MyAsset/Runtime/Character/ConsumablePickup3D.cs)はシーンを開くたびに配置数を初期化していた。下記の再検証でこの不具合を扱う。
- `16b09245` までの地図の修正では既存のUI Toolkitの地名列を調整した。[通常遠征](../../../Assets/Scenes/ExpeditionMock3DScene.unity)と[暁鐘遠征](../../../Assets/Scenes/LongExpedition3D.unity)のシーンファイル、パッケージ構成は維持した。

## 野営地の補給品を再取得できる不具合の修正

`3b506077` で通常遠征と暁鐘遠征の[床の補給品](../../../Assets/MyAsset/Runtime/Character/ConsumablePickup3D.cs)を[配置ごとの受取記録](../../../designs/systems/InventorySystem.md#3dの床置きと宝箱)につないだ。回復薬3個と火炎瓶2個を別々に記録する。補給宝箱の回復薬2個は別枠で、[店での購入](../../../designs/systems/ShopSystem.md)も従来どおり。

- 修正前に[通常遠征の保存枠切替](../../../Assets/Tests/PlayMode/ExpeditionMock3DScenePlayTests.cs)と[暁鐘遠征の再開](../../../Assets/Tests/PlayMode/LongExpeditionTitlePlayTests.cs)の2件で失敗を再現した。修正後は関連PlayMode 33件が成功した。1個だけ受け取って保存した場合は残り2個を取得できた。別枠の在庫は独立し、全量取得後に消費または売却して保存しても床の補給品は復活しなかった。
- `632f0b1b` までの[両シーンの設定検査](../../../Assets/Tests/EditMode/Integration_LongExpeditionTests.cs)で配置ID、アイテム定義、個数、必須コンポーネント、騎士の操作対象と取得イベントの接続を照合した。プレビューの読み取り用データから通常遠征の火炎瓶と暁鐘遠征の回復薬の登録を1件ずつ外したところ、両方で該当のシーン名・配置名と `interactionTargets` を表示して失敗した。元の設定で関連EditMode 14件が成功した。

### 暁鐘遠征のLinux Playerでの再検証

`3b506077` を `StandaloneLinux64` の `mock` モードで単独ビルドした（334,394,336バイト、Development Buildオフ）。終了時に `write EPIPE` が出た。ビルド結果は成功、終了コードは0だった。上記と同じ画面条件で新規データと旧データの保存先を分け、計6回起動した。ベルト表示と保存ファイルの所持数・受取記録を照合した。

| 保存データ | 操作 | 所持数 | 床からの受取記録 |
| --- | --- | --- | --- |
| 新規 | 訓練を省いて野営地へ移動し、自動保存 | 0個 | なし |
| 新規 | 「つづきから」で再開して拾い、ベルトに登録して保存 | 3個 | 3個 |
| 新規 | ゲームを終了して再開し、同じ位置で休息・保存。これを2回実行 | いずれも3個 | いずれも3個 |
| 旧版 | `16b09245` で回復薬を3個持ったセーブのコピーを読み込む | 3個 | なし |
| 旧版 | 更新後に初めて床の補給品を拾って保存 | 6個 | 3個 |
| 旧版 | ゲームを終了して再開し、同じ位置で休息・保存 | 6個 | 3個 |

受取記録のある枠で再開すると、同じ位置に「休息してセーブ」が表示された。旧版では入手元を記録していないため、更新時の所持品はそのまま保持し、受取記録がない置き場は未受取として扱う。

## 制作画面での差し替え

`16b09245` のコピーで [仮素材の差し替え](../../../Assets/MyAsset/Editor/PlaceholderBindingWindow.cs) を開き、試験用の `MotionDefinition.info.activeClip` を操作した。ゲームと共有する元の一覧や素材には手を加えていない。

1. 試験用の素材にある3クリップのうち、`Active` を選択欄に設定した。変更予定の画面で対象の欄、交換前後のクリップとGUID、64ビットのローカルIDを確認して保存した。
2. 画面を閉じて開き直すと、再差し替えの一覧で同じIDを確認できた。次に同じ素材の `Recovery` に変更した。GUIDは同一で、ローカルIDが `8041038728435681692` から `8490900661977469451` に変わった。
3. それぞれの保存後に、非同期の検査が終わるのを待ち、Unityが参照するクリップ、保存先のファイル、共有一覧、SQLiteの登録が一致することを確認した。2回目も再表示でIDが維持された。

Unity Pipelineで実際のウィンドウにマウスイベントを送り、クリップの割り当てのみ試験用スクリプトで指定した。オブジェクト選択ダイアログから探す手順は未確認。操作前からPackage Managerのオンライン検索に認証エラーが1件あり、操作による追加のコンソールエラーは0件だった。起動ログには外部DLLの更新時に `UnityEngine.CoreModule` の解決失敗があり、終了時にOdinのオブジェクト解放に関する警告が出た。コンパイルは成功し、終了コードは0だった。

## 確認範囲の境界

- 旧2Dの属性攻撃で開く扉と、能力取得後に未回収報酬を自動表示する機能は今回の必須条件から外した。旧ロジックの試験は残し、3Dの能力ゲートと手動の地図ピンは確認した。
- 起動シーンから参照される素材と追加シーンを静的に照合した。スクリプト参照2,426件で空のfileID・未解決のスクリプトは0件。参照先を解決できなかったGUIDは外部プラグインのエディター用アイコン3件。
- ビルド前検査は、仮素材の残るシーンや依存ファイル223件を検出した。開発用は通過し、製品用はここで停止。製品素材に差し替えた画面と音の品質、実機パッドの感触、全区画を徒歩で通した所要時間や難易度は未判定。警告音は音源の再生条件と表示を確認した。出力デバイスでの聞こえ方は未確認。

## 再実行

```bash
source scripts/unity-session.sh
bash scripts/setup-codex-unity.sh --check "$PWD"
UNITY_TEST_TIMEOUT_SECONDS=7200 bash scripts/run-unity-tests.sh All
UNITY_TEST_RECORD_PERFORMANCE=1 UNITY_TEST_FILTER=Capture_16Vs32_MeasuresCellCountsTimeAndWarmAllocations bash scripts/run-unity-tests.sh EditMode
CAVE_MEMORY_SECONDS=10 UNITY_TEST_RECORD_PERFORMANCE=1 UNITY_TEST_FILTER='AuthoredGroupBattle_CompareFixedStepPolicies;CampMemory_' bash scripts/run-unity-tests.sh PlayMode
UNITY_TEST_FILTER='MultiLockProjectile3D_;ProjectileLockWarning3DPlayTests;GamepadCooperation_DpadRight;Gamepad_SelectionWraps;GamepadFieldOrder_MapChange;PlayerMultiLockInput3DPlayTests;AuthoredScene_RegularAndDangerousMelee' bash scripts/run-unity-tests.sh PlayMode
CAVE_MEMORY_SECONDS=10 UNITY_TEST_FILTER='AuthoredMap_;WorldMap_;PauseMenu_Map;PlayerCooperationInput3DPlayTests;PlayerFieldOrderInput3DPlayTests;AuthoredTactics_GuardAndDpadChangeTheSisterPresetAndHudWithoutMovingTheBelt;CompanionAISettings3DPlayTests;PlayerCharacterInput3DPlayTests;FirstReach_Minimap_;FourthReach_BossHud_;FinalReach_BossHud_' bash scripts/run-unity-tests.sh PlayMode
UNITY_TEST_FILTER='AuthoredMap_;WorldMap_OpeningAtSouthernCamp;WorldMap_DistantPin;PauseMenu_Map;PlayerCharacterInput3DPlayTests;FirstReach_Minimap_;FourthReach_BossHud_;FinalReach_BossHud_' bash scripts/run-unity-tests.sh PlayMode
UNITY_TEST_FILTER=MapSystemMinimapTests bash scripts/run-unity-tests.sh EditMode
python3 -B -m unittest discover -s tools -p 'test_*.py'
bash tools/test_pre_build_validation.sh
bash scripts/test-unity-performance.sh
python3 -B tools/feature-db.py check-call-path-references
python3 -B tools/check_reference_links.py --json
bash .claude/hooks/pre-build-validate.sh --dev --scene Assets/Scenes/ExpeditionBootstrap.unity
# 保存先を作業ツリー外の新しいフォルダーにして、順番にビルドする
out="$(mktemp -d)"
for scene in expedition long-expedition; do
  xvfb-run -a python3 -B tools/build_player.py --target StandaloneLinux64 --mode mock --scenes "$scene" --output "$out/$scene/SisterGame.x86_64" --report "$out/$scene.json"
done
# 仮素材が残る間は終了コード1を期待する
bash .claude/hooks/pre-build-validate.sh --release --scene Assets/Scenes/ExpeditionBootstrap.unity
```
