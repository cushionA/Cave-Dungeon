# 遠征の3D経路と、テストで使う25クラス

調査対象の版 は main の `14f5a3e7`。25クラスすべてに EditMode の参照がある。本編で直接呼ぶクラスは0件だった。下表の「現行」は同じ目的で実際に使う処理、「保留」は採用条件が未確定の機能、「廃止候補」は現行処理と重なるクラスを指す。今回はクラスを削除していない。

## ボス、敵、報酬

| 対象 | 扱い | 現行経路と判断の根拠 |
|---|---|---|
| [`BossArenaLogic`](../../Assets/MyAsset/Core/AI/Boss/BossArenaLogic.cs) | 保留 | `BossEncounter3D` は挑戦ごとにボスの世代を確認する。戦闘開始時の封鎖と勝利時の永久開放を採用するなら、敗北・離脱時に閉じ込めない条件を決める。 |
| [`BossRewardLogic`](../../Assets/MyAsset/Core/AI/Boss/BossRewardLogic.cs) | 廃止候補 | 経験値と通貨を固定値で渡す。現行の撃破報酬は下記の共通経路。周回ごとの援軍解放は `ExpeditionAid.ObserveBossDefeats` が担当する。 |
| [`EnemyPool`](../../Assets/MyAsset/Core/AI/Enemy/EnemyPool.cs) | 廃止候補 | 整数IDを貸し出す。現行の `OrdinaryEnemySpawner3D.Rent/Return` はプレハブ別に実体を保持し、有効化後の `ActorRef` を出現地点に結び直す。 |
| [`LootRewardDistributor`](../../Assets/MyAsset/Core/AI/Enemy/LootRewardDistributor.cs) | 廃止候補 | 抽選結果を個別のイベントに流す。現行は `PlayerProgression3D` が撃破者を照合し、通貨・経験値と実際のドロップを扱う。併用すると二重報酬になりうる。 |
| [`CooldownRewardFeedback`](../../Assets/MyAsset/Core/AI/Cooldown/CooldownRewardFeedback.cs) | 廃止候補 | 無料発動と再使用可の通知を生成する。現行の `ExpeditionHud3D` はシスターの `CooperationCooldownRemaining` を読む。通知演出を追加するなら技の切替と再登録で誤通知しないことを試す。 |
| [`GuardFeedbackLogic`](../../Assets/MyAsset/Core/Guard/GuardFeedbackData.cs) | 保留 | `DamageReceiver` はガード結果を通知する。揺れやヒットストップの強度を採用するときに、通常・ジャスト・崩れと実際の演出を突き合わせる。 |

[撃破報酬の処理](../../Assets/MyAsset/Runtime/Character/PlayerProgression3D.cs) は `DefeatExperience3D.TryClaim` で同じ個体の再配布を防ぐ。[召喚者側の撃破試験](../../Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs)、[ボスの世代・周回試験](../../Assets/Tests/PlayMode/BossEncounter3DPlayTests.cs)、[再利用の試験](../../Assets/Tests/PlayMode/OrdinaryEnemySpawner3DPlayTests.cs) が比較の基準になる。

## 混乱、戦術、召喚

| 対象 | 扱い | 現行経路と追加で確認する条件 |
|---|---|---|
| [`ConfusionAIOverride`](../../Assets/MyAsset/Core/AI/Confusion/ConfusionAIOverride.cs) | 廃止候補 | `StatusEffectSystem` が雑兵の一時所属を切り替える。評判の試験で、攻撃と噂を挟んでも味方のまま、期限後には敵に戻ることを確認する。 |
| [`ConfusionEffectProcessor`](../../Assets/MyAsset/Core/AI/Confusion/ConfusionEffectProcessor.cs) | 廃止候補 | 同じ状態を別の辞書で管理する。現行の上限・死亡・再登録・延長は [3D被弾試験](../../Assets/Tests/PlayMode/SpatialCombat3DPlayTests.Confusion.cs) を使い、評判と加入解放の独立性も同じ状態で試す。 |
| [`DeliberationBuffer`](../../Assets/MyAsset/Core/AI/Core/DeliberationBuffer.cs) | 保留 | 現行は `CompanionTactics3D` のモード時計を使う。難易度別に判断を遅らせるなら、待機中の号令・対象死亡・世代交代で予約を失効させる試験が必要。 |
| [`PresetManager`](../../Assets/MyAsset/Core/AI/RuleBuilder/PresetManager.cs) | 廃止候補 | 現行の `TacticalPresetRegistry` と `CompanionAISettingsLogic` が編集用コピーと確定を分離する。未保存の切替を取り消した後に別スロットへ移り、古い編集中の値が混ざらないか確認する。 |
| [`RuleEditorLogic`](../../Assets/MyAsset/Core/AI/RuleBuilder/RuleEditorLogic.cs) | 廃止候補 | 現行の編集画面と `CompanionTactics3D` の間で、規則の削除・並替え後も保存した遷移先で行動するか試す。同居する **`CompanionAIConfig` は現役**。ファイルごと消さない。 |
| [`AITemplateManager`](../../Assets/MyAsset/Core/AI/Templates/AITemplateManager.cs) | 保留 | テンプレート適用と復元が必要になれば、旧保存の `List<AITemplateData>` を復元し、解除しても確定済みの戦術が変わらないか試す。 |
| [`AITemplateSuggester`](../../Assets/MyAsset/Core/AI/Templates/AITemplateSuggester.cs) | 保留 | 推薦画面は未接続。採用時にボス・敵数・低HPの競合、未解放技の除外、候補を閉じた時の戦術維持を試す。 |
| [`SummonMagicBridge`](../../Assets/MyAsset/Core/AI/Summon/SummonMagicBridge.cs) | 保留 | 現行の `ExpeditionSummonDeployment3D` は通常隊と増援を分ける。召喚魔法で最古の1体を入れ替えるなら、満員での失敗時も既存隊員と消費資源を維持する試験が必要。 |
| [`SummonedCharacterLogic`](../../Assets/MyAsset/Core/AI/Summon/SummonedCharacterLogic.cs) | 保留 | 現行は編成と遭遇単位で召喚体を退場させる。個別の制限時間を採用するなら、期限と再出撃が重なっても新世代を消さないか試す。 |

[評判の PlayMode 試験](../../Assets/Tests/PlayMode/GoblinReputationPlayTests.cs) は、この調査で旧混乱2クラスを直接生成する方法から、登録済みの3D雑兵と `GameManager.StatusEffects` を使う方法へ移した。戦術の現行試験は [CompanionAISettings3DPlayTests](../../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs) を参照。未採用の機能に関する試験案は実行結果に含めない。

## 探索、挑戦、ゲート

以下の10クラスは保留。再利用する場合に確認する条件を記す。

| 対象 | 現行経路と再利用条件 |
|---|---|
| [`WorldMapData`](../../Assets/MyAsset/Core/Map/WorldMapData.cs) | `ExpeditionWorldMap3D` がシーン別の訪問フラグを読む。探索率を集計する場合は分母と区画ID、周回リセットを揃える。 |
| [`MenuStackManager`](../../Assets/MyAsset/Core/UI/MenuStackManager.cs) | 画面ごとに表示と入力復帰を管理中。共通履歴を導入するなら会話・地図・設定の入れ子から元の入力先へ戻れること。 |
| [`BacktrackMapMarker`](../../Assets/MyAsset/Core/World/Backtrack/BacktrackMapMarker.cs) | 現行の地図は訪問済み区画とピンを表示する。能力取得後の再訪先を表示するなら、取得済み報酬を新たに案内しないこと。 |
| [`BacktrackPickupLogic`](../../Assets/MyAsset/Core/World/Backtrack/BacktrackPickupLogic.cs) | `WorldItemPickup3D` が配置ごとの残数を管理する。能力を要する再訪報酬を追加するなら、所持上限と再読込を挟んでも1回だけ取得できること。 |
| [`BossRushLogic`](../../Assets/MyAsset/Core/World/Challenge/BossRushLogic.cs) | 1戦単位の `BossEncounter3D` を連戦へ拡張するとき、途中棄権・再挑戦時の対戦順と報酬を定義する。 |
| [`SurvivalLogic`](../../Assets/MyAsset/Core/World/Challenge/SurvivalLogic.cs) | 増援訓練・タイムアタックと別の波状戦を導入するとき、残数に別区画や旧世代の撃破を含めないこと。 |
| [`ElementalGateHintProvider`](../../Assets/MyAsset/Core/World/Gate/ElementalGateHintProvider.cs) | 属性扉を配置する段階で、実際の必要属性・開放状態とヒント文を照合する。 |
| [`ElementalGateLogic`](../../Assets/MyAsset/Core/World/Gate/ElementalGateLogic.cs) | 現行の `AbilityGate3D` は騎士の現在の移動能力を判定する。属性攻撃で開く扉には別途、3D命中と属性・最低ダメージ・連続回数の接続が必要。 |
| [`GateHintDisplay`](../../Assets/MyAsset/Core/World/Gate/GateHintDisplay.cs) | 属性扉のヒントを表示するなら、開放や区画の解放後に古いアイコン・説明を残さないこと。 |
| [`GateRegistry`](../../Assets/MyAsset/Core/World/Gate/GateRegistry.cs) | 永続的な開放IDが必要なら、既存のフラグ保存との優先順位を決め、旧 `Dictionary<string, bool>` の復元を試す。 |

## 調査範囲と削除前の確認

リポジトリの C# で宣言、テスト、コメント、型名による参照を区別し、シーン・プレハブ・アセット・同梱DLLの型名とスクリプトGUIDも照合した。文字列を組み立てる反射や外部配布物はこの調査で判定できない。削除前にはそれらの利用元と、同じファイルにある別の型への依存を確認する。

`AITemplateManager` と `GateRegistry` は `ISaveable`。登録状況と保存データの型は別に扱う。[復元できる型の一覧](../../Assets/MyAsset/Core/Save/SaveTypeRegistry.cs) と [保存・復元の結合試験](../../Assets/Tests/EditMode/Integration_SaveSystemTests.cs) を維持する。廃止する場合は旧データの読込・再保存・再読込、および旧テストが保証していた条件を現行経路で先に確認する。
