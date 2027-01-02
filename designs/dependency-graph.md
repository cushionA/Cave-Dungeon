# System Dependency Graph

## 3D遠征の設計案内

[GDDで引き継ぐ遊び](game-design.md#引き継ぐメカニクス) ごとに、仕様と検証の参照先をまとめた。例えば、能力を手に入れて同じ通路へ戻る場面では、装備で得た能力と恒久能力の両方を調べ、再訪したときに通れるかを確認する。地図に未回収報酬を自動表示する案は、通路開放と分けて扱う。

| 調べたいこと | 3Dで使う設計 | 旧設計との対応・検証 |
|---|---|---|
| 入力から橋の上での移動まで | [入力](systems/InputSystem.md) → [移動・回避・跳躍](systems/PlayerMovement.md) → [区画の出入り](systems/LevelStreaming.md#3dの区画境界) | [地図](systems/MapSystem.md#3d遠征の全体マップ) は区画のXZ範囲、移動は高さと接地面も扱う。 |
| 装備を替えて攻撃を当てる | [装備](systems/EquipmentSystem.md) → [武器と連撃](systems/WeaponSystem.md)・[魔法](systems/MagicSystem.md) → [命中と被弾](systems/DamageSystem.md)・[防御](systems/ParryGuardSystem.md) | [2Dからの移行調査](systems/ExpeditionCustomizationAudit.md) と [東橋での確認手順](systems/ExpeditionCombatVerification.md)・[測定条件](systems/ExpeditionCombatMeasurements.md) を区別する。 |
| シスターの戦術と支援 | [加護と解放](systems/SisterProgression.md) → [行動条件](systems/AIRuleBuilder.md) → [戦術の編集](ui/CompanionAISettings.md) → [追従とMP](systems/CompanionAI_Basic.md) → [連携](systems/CoopAction.md)・[戦況視認性と副官報告](systems/BattlefieldVisibility.md) | [無料発動の条件](systems/CooldownReward.md) を引き継ぐ。[テンプレート推薦](systems/AdvancedAITemplates.md) は検討対象。 |
| 魔物を呼び、号令を出す | [編成と出撃](systems/SummonSystem.md) → [3Dの観測・指揮・行動](systems/AIDataFlow3D.md) → [総力戦・浄化戦](systems/TotalWarPurification.md) → [敵と報酬](systems/EnemySystem.md)・[ボス](systems/BossSystem.md#3d遭遇での設定) | [共通ルール](systems/AICore.md) と [行動の設定](systems/DecisionAuthoring.md) を参照。[混乱による一時的な陣営変更](systems/ConfusionMagic.md) と召喚解放を区別する。 |
| 新しい力で以前の道を開く | [成長](systems/LevelUpSystem.md) → [能力ゲート](systems/GateSystem.md#3d遠征の一時能力ゲート) → [保存と復元](systems/SaveSystem.md) | [属性ゲート](systems/ElementalGate.md)・[再訪報酬](systems/BacktrackReward.md) には共通の判定と3Dへの接続案がある。 |
| 拾得・購入・装備・再挑戦 | [品目の識別](systems/ItemIdentity3D.md) → [所持品](systems/InventorySystem.md)・[店](systems/ShopSystem.md)・[通貨](systems/CurrencySystem.md) → [再挑戦](systems/SaveSystem.md#3d遠征の敗北からの再挑戦) | [基本画面](systems/UISystem_Basic.md)・[部隊戦況HUD](systems/BattlefieldVisibility.md) と [画面の見本](ui/DESIGN.md)・[共通スキン](ui/ExpeditionMenuSkin.md) から表示を確認する。 |
| 同じ課題で腕試しする | [工兵訓練](systems/ChallengeMode.md) → [自己記録](systems/Leaderboard.md) | [旧クラスの利用調査](systems/ExpeditionClassAudit.md) は調査時点の記録。ボス連戦・耐久戦の案も残す。 |
| データや素材を変更する | [管理と初期化](systems/GameManager.md)・[共通データ](systems/DataContainer.md)・[素材の取り込み](systems/AssetImport.md)・[素材交換](systems/AssetBinding.md) | [3Dへのデータ移行](systems/AIDataRefactor3D.md) と [現行のアセンブリ](#現行のアセンブリ) を照合する。 |

[遠征の変更と確認箇所](CallPathVerification.md#遠征の変更と確認箇所)から、仕様を変更した PR と、シーン別の試験をたどれる。

### 初期設計を読み返すとき

下の Section 1〜4 は2D試作時の実装順を記録している。[戦闘と探索](systems/Common_Section1.md)、[仲間と連携](systems/Common_Section2.md)、[世界の広がり](systems/Common_Section3.md)、[やり込み](systems/Common_Section4.md) は当時の共通型や判断理由を調べる資料。番号は [GDDの4段階](game-design.md#セクション一覧) と対応しない。現在の接続を調べるときは [実装とテストの経路](call-paths.json) から対象シーンと呼び出し元までたどる。

## 3D遠征への接続状況（#677）

`23b371f1` の追跡ファイルで、定義名の C# 参照と、シーン・Prefab・asset・UXML 内の GUID を照合した。テストからだけ呼ぶ型もある。文字列を実行時に組み立てる参照や私有素材の利用は別途確認が必要。

| 判定 | 対象と根拠 |
|---|---|
| 接続済み・維持 | [AbilityGate3D](../Assets/MyAsset/Runtime/World/AbilityGate3D.cs) は GateDefinition と GateConditionChecker を使う。[EncounterSession3D](../Assets/MyAsset/Runtime/World/EncounterSession3D.cs)（および派生の [TotalWarPurificationEncounter3D](../Assets/MyAsset/Runtime/World/TotalWarPurificationEncounter3D.cs)）は ChallengeDefinition・ChallengeScoreCalculator・TotalWarPurificationLogic を使い、援軍訓練や総力戦の目標進行を扱う。Gate や Challenge ディレクトリ全体を削除しない。 |
| 移行先を確認して維持 | [SoACharaDataDic.Compat](../Assets/MyAsset/Core/DataContainer/SoACharaDataDic.Compat.cs) は空間テーブルを含み、既存の機能経路から参照される。仲間 AI は [JudgmentLoop](../Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs) に観測を渡す。TargetSelector と ConditionEvaluator の Compat は Core 内部と従来の試験に限定した。遠征 UI と保存は現在値・上限値を列ごとに読み、Runtime からの GetVitals 呼び出しは解消した。現行の判断経路は [AIDataFlow3D](systems/AIDataFlow3D.md) を参照。 |
| 将来候補として保留 | Backtrack、ElementalGate 系、BossRushLogic、SurvivalLogic、AI の Templates・Confusion、MenuStackManager、WorldMapData、BossArenaLogic。3D ランタイムからの直接利用を確認できず、関連する Core ロジックと試験が残る。実装済みの本編仕様には数えない。 |
| 削除済み | 旧 HUD.uxml と LoveHateBridge は、復元した非公開素材を含む Assets、Packages、ProjectSettings に GUID・型名・パスの利用がないことを確認して撤去。現行の [ExpeditionHud.uxml](../Assets/MyAsset/UI/HUD/ExpeditionHud.uxml) は HUD.uss を参照する。派閥連携の [GoblinReputationTrial](../Assets/Integration/GoblinReputationTrial.cs) は維持した。 |

`43fdef54` で #677 の Core 6ディレクトリと個別に挙げた6ファイル（計35ファイル）を再確認した。コメントを除いた C# の型名照合で、49型のうち Runtime に15型、Editor に2型、Integration に0型、Tests に49型が現れた。たとえば [援軍訓練](../Assets/MyAsset/Runtime/World/ExpeditionReinforcementDrill3D.cs) は LeaderboardManager を使う。型名の一致だけでは実行時の利用も削除の可否も確定しない。[旧クラスと現行経路](systems/ExpeditionClassAudit.md) の廃止候補は上表では保留に含める。互換入口を外す前に既存テストの移行先と保存データの読込を確認する。

`feddb1c5` で呼び出しとシリアライズ参照を再確認し、整数 ID だけの EnemyPool、LootRewardDistributor、BossRewardLogic と結果型、CooldownRewardFeedback を撤去した。これらには保存型の登録がない。代替経路は [敵の再利用と区画解放](../Assets/Tests/PlayMode/OrdinaryEnemySpawner3DPlayTests.cs)、[撃破報酬・世代・スロット](../Assets/Tests/PlayMode/PlayerProgression3DPlayTests.cs)、[召喚者への帰属](../Assets/Tests/PlayMode/ExpeditionSummonDeployment3DPlayTests.cs) で確認する。連携の残り時間は ExpeditionHud3D が参照する。未使用だった TryGetVitals、GetCombatStatsByIndex、常に0を返す GetMaxDamageScore を除去し、空間参照・登録・保存復元の既存入口を維持した。混乱の旧処理は現行の上書き・解除条件と異なるため、比較用の試験とともに保留する。

AddressableInitializer、ExpeditionTitle3D、ExpeditionLoadoutPanel3D の Start と ExpeditionWorldMap3D の地図表示は、非同期処理を UniTask で返し入口で Forget する。地図では読込前の入力切替から例外を捕捉し、自分が開いた画面だけを閉じて入力を戻す。各テンプレートは読込に失敗しても個別に扱う。[非同期入口の検査](../Assets/Tests/EditMode/ExpeditionAsyncTests.cs)と地図・準備・タイトルの PlayMode 試験で確認する。

## Section 1: MVP — 戦闘と探索の基盤

### 実装順序（レイヤー順）

```
Layer 0 (依存なし):
  DataContainer, InputSystem, MapSystem

Layer 1 (← Layer 0):
  GameManager         ← DataContainer
  PlayerMovement      ← InputSystem

Layer 2 (← Layer 0-1):
  EquipmentSystem     ← DataContainer, GameManager
  LevelStreaming      ← MapSystem
  CurrencySystem      ← DataContainer, GameManager
  InventorySystem     ← DataContainer, GameManager
  LevelUpSystem       ← DataContainer, GameManager

Layer 3 (← Layer 0-2):
  WeaponSystem        ← InputSystem, EquipmentSystem, DataContainer
  DamageSystem        ← DataContainer, EquipmentSystem

Layer 4 (← Layer 0-3):
  ParryGuardSystem    ← DamageSystem, EquipmentSystem
  ShopSystem          ← CurrencySystem, InventorySystem
  SaveSystem          ← MapSystem, (全ISaveable実装)
  UISystem_Basic      ← DataContainer, CurrencySystem, MapSystem
```

### 依存関係図

```
                    InputSystem ─────────────────┐
                        │                        │
                        ▼                        ▼
DataContainer ──► GameManager           PlayerMovement
    │                │
    │                ▼
    ├──────► EquipmentSystem ──────┐
    │                │             │
    │                ▼             ▼
    │          WeaponSystem   DamageSystem
    │                              │
    │                              ▼
    │                       ParryGuardSystem
    │
    ├──────► CurrencySystem ──► ShopSystem
    │                            ▲
    ├──────► InventorySystem ────┘
    │
    ├──────► LevelUpSystem
    │
    │         MapSystem ──► LevelStreaming
    │             │
    │             ▼
    └───► UISystem_Basic    SaveSystem (← 全ISaveable)
```

### システム間通信（Section 1）

| 発信 | → | 受信 | 方式 | 内容 |
|------|---|------|------|------|
| WeaponSystem | → | DamageSystem | DamageData構造体 | ヒット時のダメージ情報 |
| DamageSystem | → | ParryGuardSystem | メソッド呼び出し | ガード判定要求 |
| DamageSystem | → | UISystem_Basic | C# event (OnDamageDealt) | ダメージ数字表示 |
| DamageSystem | → | GameManager.Events | C# event (OnCharacterDeath) | 死亡通知 |
| EquipmentSystem | → | PlayerMovement | C# event (OnAbilityFlagsChanged) | 移動能力変更 |
| EquipmentSystem | → | WeaponSystem | C# event (OnEquipmentChanged) | 武器データ+アニメーション更新 |
| LevelUpSystem | → | EquipmentSystem | 再計算トリガー | ステータス変更→装備再計算 |
| MapSystem | → | LevelStreaming | AreaBoundary | エリア遷移トリガー |
| ParryGuardSystem | → | UISystem_Basic | C# event (OnGuardEvent) | JG成功/ガードブレイク表示 |

## 現行のアセンブリ

- [Game.Core](../Assets/MyAsset/Core/Game.Core.asmdef) は共有データ、戦闘・AIの純ロジックを担当する。
- [GameCode](../Assets/MyAsset/GameCode.asmdef) は3Dのランタイム、シーン連携、UIを担当する。[GameCode.Editor](../Assets/MyAsset/Editor/GameCode.Editor.asmdef) はEditor拡張を担当する。
- テストは `Assets/Tests/EditMode` と `Assets/Tests/PlayMode` にある。3Dのシーンを使うケースは [プレイテストの一覧](../.claude/skills/playtest/references/test-scene-architecture.md) を参照する。

## Assembly Definition 設計（旧2D試作時の案）

| asmdef | パス | 参照先 | 用途 |
|--------|------|--------|------|
| Game.Core | Assets/MyAsset/Core/ | Unity.Collections, Unity.InputSystem | SoAコンテナ, 共通型, GameManager |
| Game.Character | Assets/MyAsset/Character/ | Game.Core | BaseCharacter, Ability, Movement |
| Game.Combat | Assets/MyAsset/Combat/ | Game.Core, Game.Character | Weapon, Damage, Guard, Equipment |
| Game.AI | Assets/MyAsset/AI/ | Game.Core, Game.Character | AIBrain, Sensor, Companion, Enemy (Section 2) |
| Game.World | Assets/MyAsset/World/ | Game.Core | Map, LevelStreaming, SaveSystem |
| Game.Economy | Assets/MyAsset/Economy/ | Game.Core | Currency, Shop, Inventory, LevelUp |
| Game.UI | Assets/MyAsset/UI/ | Game.Core, Game.Combat, Game.Economy | HUD, Menu, Screen |
| Game.Editor | Assets/MyAsset/Editor/ | Game.Core, (全Runtime) | Editor拡張 |
| Game.Tests.EditMode | Assets/Tests/EditMode/ | Game.Core, Game.Combat, Game.Economy | EditModeテスト |
| Game.Tests.PlayMode | Assets/Tests/PlayMode/ | Game.Core, Game.Character, Game.Combat | PlayModeテスト |

### asmdef設計の原則
- **循環参照禁止**: Core ← Character ← Combat / AI / World / Economy ← UI
- Game.Coreは全asmdefから参照される基盤
- Game.AIはSection 2で実装開始。asmdef自体はSection 1で作成しておく（空）
- Game.UIは他のRuntime asmdefを参照可能（表示のみ、ロジックなし）
- テスト用asmdefはテスト対象のRuntime asmdefを参照

## Section 2: AI・仲間・連携

### 実装順序（レイヤー順）
```
Layer 0 (Section 1の上に構築):
  AICore              ← DataContainer, GameManager

Layer 1:
  CompanionAI_Basic   ← AICore, PlayerMovement, InputSystem
  EnemySystem         ← AICore, DamageSystem

Layer 2:
  MagicSystem         ← DataContainer, DamageSystem
  AIRuleBuilder       ← CompanionAI_Basic
  CoopAction          ← CompanionAI_Basic, InputSystem, AICore(TargetSelector), MagicSystem
  GateSystem          ← MapSystem, SaveSystem, InventorySystem

Layer 3:
  CooldownReward      ← AIRuleBuilder, CompanionAI_Basic
```

### 依存関係図（Section 2 追加分）
```
Section 1 基盤
    │
    ▼
DataContainer ──► AICore ──────────┐
GameManager ──────┘                 │
                                    ▼
InputSystem ──► CompanionAI_Basic ──┬──► AIRuleBuilder ──► CooldownReward
PlayerMovement ──┘    │             │
                      │             └──► CoopAction（連携ボタンスキル）
DamageSystem ──► EnemySystem

                   MapSystem ──────► GateSystem
                   SaveSystem ─────────┘
                   InventorySystem ─────┘
```

### システム間通信（Section 2）

この表は旧設計の接続案。現在の撃破報酬、戦術変更、連携と消滅・復帰については[イベント一覧](../docs/wiki/イベントシステム.md)を参照。

| 発信 | → | 受信 | 方式 | 内容 |
|------|---|------|------|------|
| EnemySystem | → | CurrencySystem | C# event (OnEnemyDefeated) | 通貨ドロップ |
| EnemySystem | → | LevelUpSystem | C# event (OnEnemyDefeated) | 経験値配布 |
| EnemySystem | → | InventorySystem | C# event (OnEnemyDefeated) | アイテムドロップ |
| InputSystem | → | CompanionAI_Basic | cooperationPressed | 連携ボタン |
| SaveSystem | → | EnemySystem | 休息通知 (OnRest) | 敵リスポーン |
| DamageSystem | → | AICore.DamageScoreTracker | OnDamageDealt | 累積ダメージスコア加算 |
| AIRuleBuilder | → | CompanionAI_Basic | OnCustomRulesChanged | ルール更新通知 |
| AIRuleBuilder | → | CooldownReward | OnCustomRulesChanged | ルールキャッシュ更新 |
| CoopAction | → | UISystem | OnCoopActivated | 連携演出トリガー |
| GateSystem | → | MapSystem | OnGateOpened | ミニマップ更新 |
| GateSystem | → | SaveSystem | OnGateOpened | ゲート状態永続化 |
| CooldownReward | → | UISystem | OnCooldownReady | クールタイム完了表示 |
| CooldownReward | → | UISystem | OnFreeCoopActivated | MP無料演出 |
| CompanionAI_Basic | → | CooldownReward | CooperationButton.Activate | MP無料判定要求 |

### asmdef 配置（Section 2）

```
Game.AI (Assets/MyAsset/AI/) — Section 2で実装開始
    ├── Core/           AIBrain, ConditionEvaluator, TargetSelector, DamageScoreTracker
    ├── Companion/      CompanionController, FollowBehavior, StanceManager, CooperationButton
    ├── Enemy/          EnemyController, EnemySpawner, DropTable, LootDropper
    ├── RuleBuilder/    RuleEditorLogic, ConditionBuilder, RulePresetManager
    ├── Cooldown/       CooldownRewardEvaluator, CooldownTracker
    └── Data/           AIInfo, CompanionBehaviorSetting, AIRulePreset (ScriptableObjects)

Game.World (Assets/MyAsset/World/) — 既存に追加
    ├── Gate/           GateController, GateRegistry, GateConditionChecker
    └── Coop/           CoopActionManager, CoopTrigger, CoopExecutor

Game.Core (Assets/MyAsset/Core/Common/) — 既存に追加
    └── Enums.cs        CoopActionType, GateType 追加

Game.Tests.EditMode — テスト参照追加
    └── Game.AI 参照追加
```

## Section 3: 世界の広がり

### 実装順序（レイヤー順）
```
Layer 0 (Section 1-2の上に構築):
  Common_Section3Types   ← Common_SharedTypes（共通Enum/Struct追加）

Layer 1 (← Layer 0):
  BossSystem_PhaseManager     ← AICore, DamageSystem
  ConfusionMagic_Accumulation ← DamageSystem(StatusEffectManager)
  BacktrackReward_Manager     ← MapSystem, EquipmentSystem, SaveSystem

Layer 2 (← Layer 0-1):
  BossSystem_Controller       ← BossSystem_PhaseManager, AICore(AIBrain)
  BossSystem_Arena            ← BossSystem_Controller, GateSystem(GateRegistry)
  ConfusionMagic_FactionSwitch ← ConfusionMagic_Accumulation, AICore(CharacterFlags)
  ConfusionMagic_AIOverride   ← ConfusionMagic_FactionSwitch, AICore(TargetSelector)
  ElementalGate_Interaction   ← GateSystem, DamageSystem(Element)
  BacktrackReward_Checker     ← BacktrackReward_Manager, EquipmentSystem(AbilityFlag)

Layer 3 (← Layer 0-2):
  SummonSystem_Manager        ← MagicSystem(MagicCaster), CompanionAI(FollowBehavior)
  SummonSystem_Controller     ← SummonSystem_Manager, AICore(AIBrain)
  BossSystem_AddSpawn         ← BossSystem_Controller, EnemySystem(EnemySpawner)
  BossSystem_Rewards          ← BossSystem_Controller, EnemySystem(DropTable)
  ElementalGate_Integration   ← ElementalGate_Interaction, GateSystem(GateRegistry)
  ConfusionMagic_Duration     ← ConfusionMagic_FactionSwitch
  ConfusionMagic_Limits       ← ConfusionMagic_FactionSwitch
  BacktrackReward_Reevaluation ← BacktrackReward_Checker
  BacktrackReward_MapIntegration ← BacktrackReward_Manager, MapSystem

Layer 4 (← Layer 0-3):
  SummonSystem_Lifetime       ← SummonSystem_Manager
  SummonSystem_MagicIntegration ← SummonSystem_Manager, MagicSystem
  SummonSystem_PartyLimit     ← SummonSystem_Manager
  ElementalGate_MultiHit      ← ElementalGate_Interaction
  ElementalGate_HintDisplay   ← ElementalGate_Integration, MapSystem
  BacktrackReward_Pickup      ← BacktrackReward_Checker
```

### 依存関係図（Section 3 追加分）
```
Section 1-2 基盤
    │
    ▼
AICore ──────────► BossSystem
DamageSystem ────────┘    │
                          ├──► BossArena ──► GateSystem(ClearGate)
                          └──► BossAddSpawn ──► EnemySystem(Spawner)

DamageSystem ──────► ConfusionMagic
(StatusEffect)           │
AICore ──────────────────┘ (CharacterFlags反転)

MagicSystem ─────► SummonSystem
CompanionAI ─────────┘ (FollowBehavior再利用)
AICore ──────────────┘ (AIBrain)

GateSystem ──────► ElementalGate
DamageSystem ────────┘ (Element属性検知)

MapSystem ───────► BacktrackReward
EquipmentSystem ─────┘ (AbilityFlag)
SaveSystem ──────────┘ (永続化)
```

### システム間通信（Section 3）

| 発信 | → | 受信 | 方式 | 内容 |
|------|---|------|------|------|
| BossController | → | BossArenaManager | メソッド呼び出し | アリーナロック/解除 |
| BossController | → | GameManager.Events | OnBossPhaseChanged | フェーズ遷移通知 |
| BossController | → | GameManager.Events | OnBossDefeated | 撃破通知→ClearGate開放 |
| BossArenaManager | → | GateRegistry | Open(clearGateId) | 永続ゲート開放 |
| StatusEffectManager | → | ConfusionEffectProcessor | ApplyConfusion | 蓄積閾値到達時 |
| ConfusionEffectProcessor | → | CharacterFlags | SetFaction/SetState | 陣営反転 |
| ConfusionEffectProcessor | → | GameManager.Events | OnEnemyConfused | 混乱開始通知 |
| MagicCaster | → | SummonManager | TrySummon | MagicType.Summon発動時 |
| SummonManager | → | GameManager.Events | OnSummonCreated/Dismissed | 召喚生成/解除 |
| ElementalGateInteractor | → | GateController | TryOpen | 属性条件達成時 |
| OnAbilityAcquired | → | BacktrackRewardManager | ReevaluateAll | 新能力獲得時 |
| BacktrackRewardManager | → | MapSystem | マーカー更新 | 報酬アクセス可能化 |

### asmdef 配置（Section 3）

```
Game.AI (既存拡張)
    ├── Boss/              BossController, BossPhaseManager, BossArenaManager
    ├── Summon/            SummonManager, SummonedCharacterController, SummonSpawner
    └── Confusion/         ConfusionEffectProcessor, ConfusionAIOverride

Game.World (既存拡張)
    ├── Gate/              (既存) + ElementalGateInteractor
    └── Backtrack/         BacktrackRewardManager, BacktrackRewardChecker, BacktrackRewardPickup

Game.Core (既存拡張)
    └── Common/            Section 3共通Enum/Struct、PartyManager（Section3Utilities.cs）

Game.Core/ScriptableObjects (既存拡張)
    ├── BossDefinition.cs
    ├── SummonDefinition.cs
    ├── ElementalGateDefinition.cs
    └── BacktrackRewardTable.cs
```

## Section 4: エンドコンテンツ

以下は将来案を含む旧設計。サバイバルの撃破判定と戦術テンプレート用に記した GameEvents の通知は削除済み。現行の 3D 遠征には接続していない。

### 実装順序（レイヤー順）
```
Layer 0 (Section 1-3の上に構築):
  Common_Section4Types   ← Common_SharedTypes（共通Enum/Struct追加）

Layer 1 (← Layer 0):
  ChallengeMode_Runner   ← Common_Section4Types, GameEvents(OnCharacterDeath/OnDamageDealt)
  ChallengeMode_Score    ← Common_Section4Types
  AITemplates_Manager    ← Common_Section4Types, PresetManager, CompanionAIConfig, SaveManager(ISaveable)

Layer 2 (← Layer 0-1):
  ChallengeMode_Manager  ← ChallengeMode_Runner, ChallengeMode_Score, SaveManager(ISaveable)
  ChallengeMode_BossRush ← ChallengeMode_Runner, BossControllerLogic(StartEncounter/OnBossDefeated)
  ChallengeMode_Survival ← ChallengeMode_Runner, GameEvents(OnEnemyDefeated)
  AITemplates_ApplyRevert ← AITemplates_Manager, GameEvents(FireCustomRulesChanged)
  Leaderboard_RecordUpdate ← ChallengeMode_Score, GameEvents(FireNewRecord), SaveManager(ISaveable)

Layer 3 (← Layer 0-2):
  Leaderboard_Statistics ← Leaderboard_RecordUpdate
  AITemplates_Suggester  ← AITemplates_Manager
```

### 依存関係図（Section 4 追加分）
```
Section 1-3 基盤
    │
    ▼
BossControllerLogic ──► ChallengeMode_BossRush ──┐
  (.StartEncounter()     (BossRushLogic)          │
   .OnBossDefeated)                               │
                                                  ▼
GameEvents ─────────► ChallengeMode_Runner ──► ChallengeMode_Manager (ISaveable)
  (.OnCharacterDeath     (状態管理/タイマー)       │
   .OnDamageDealt                                  │
   .OnEnemyDefeated) ──► ChallengeMode_Survival    │
                          (SurvivalLogic)          │
                                                   ▼
Common_Section4Types ──► ChallengeMode_Score ──► Leaderboard_RecordUpdate ──► Leaderboard_Statistics
                          (static計算)           (ISaveable, FireNewRecord)

PresetManager ──────► AITemplates_Manager ──► AITemplates_ApplyRevert
CompanionAIConfig ──────┘  (ISaveable)         (FireCustomRulesChanged)
                              └──► AITemplates_Suggester (static)
```

### システム間通信（Section 4）

| 発信 | → | 受信 | 方式 | 内容 |
|------|---|------|------|------|
| ChallengeManager | → | GameEvents | FireChallengeStarted | チャレンジ開始通知 |
| ChallengeManager | → | GameEvents | FireChallengeCompleted | チャレンジ完了通知 |
| ChallengeManager | → | GameEvents | FireChallengeFailed | チャレンジ失敗通知 |
| GameEvents.OnCharacterDeath | → | ChallengeRunner | Observable購読 | 死亡回数カウント |
| GameEvents.OnDamageDealt | → | ChallengeRunner | Observable購読 | ダメージ集計 |
| GameEvents.OnEnemyDefeated | → | SurvivalLogic | Observable購読 | Wave進行 |
| BossControllerLogic | → | BossRushLogic | C# event購読 | ボス撃破→次ボスへ |
| LeaderboardManager | → | GameEvents | FireNewRecord | 新記録UI通知 |
| AITemplateManager | → | GameEvents | FireCustomRulesChanged | テンプレート適用通知 |

### asmdef 配置（Section 4）

```
Game.AI (既存拡張)
    └── Templates/         AITemplateManager, AITemplateSuggester

Game.World (既存拡張)
    └── Challenge/         ChallengeRunner, ChallengeScoreCalculator, ChallengeManager,
                           BossRushLogic, SurvivalLogic, LeaderboardManager

Game.Core (既存拡張)
    ├── Common/Enums.cs    Section 4共通Enum追記
    ├── AI/Templates/     AITemplateData.cs
    └── World/Challenge/  ChallengeResult.cs, LeaderboardEntry.cs
```

共有Structは型別ファイルへ移動した。型名・`Game.Core` namespace・データ定義は維持する。
