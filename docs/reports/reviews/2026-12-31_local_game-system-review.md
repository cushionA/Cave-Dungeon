# ゲームシステム全体レビュー（ローカル監査）

- 実施日: 2026-12-31
- 対象コミット: `4f4946d9d4441af38eb1d50ea196d39a384c3dd1`（`origin/main` 一致）
- 対象範囲: Core 265 / Runtime 180 / Editor 32 / Tests 421 `.cs`、主要 ScriptableObject アセット全件、全 89 シーン、[call-paths.json](../../../designs/call-paths.json)（454 経路）、`python3 -B tools/cave.py check`（全 10 検査エラー 0 件）
- 検証前提: Unity CLI 未配置環境での静的コード・アセット・シーン監査および既存実測記録（[ExpeditionCombatMeasurements.md](../../../designs/systems/ExpeditionCombatMeasurements.md) 等）に基づく評価

---

## 総評

基盤エンジニアリング品質（SoA・世代安全・セーブ耐障害性・レベルストリーミング・静的検査パイプライン）は極めて高い水準にある一方、ゲームとしての手触り・システム間の実プレイ接続・本編データ密度に深刻な断絶と空洞が集中している。

モックシーン（[ExpeditionMock3DScene.unity](../../../Assets/Scenes/ExpeditionMock3DScene.unity)）や単体テストでは成立している仕組みが、本編相当の 72 区画（[LongExpedition3D.unity](../../../Assets/Scenes/LongExpedition3D.unity)）や実戦バランス上では以下の致命的な破綻を起こしている。

1. 3D 近接攻撃が 1 振りで最近接 1 体にしか命中しない
2. 一度ジャストガードすると 6 秒間ガード維持で無限ジャストガード無敵ループになる
3. `LongExpedition3D`（72 区画）で永続シーンのシスター・召喚に号令が届かず戦闘にも参加できない
4. シスター自律戦術からの味方回復・バフ魔法がコード上ブロックされている
5. ボスのフェーズ遷移で行動・技が一切変化しない（72 区画の全 18 ボスが HP 180・攻撃 1 種固定）
6. `MissionAttackSlots3D` の 1 標的 1 枠制限によりボス戦・集中攻撃で味方が順番待ちになる

---

## 1. 実装済み機能の網羅一覧

### 1-A. 3D Runtime に接続・稼働中の機能

| 領域 | 主な実装ファイル | 機能の実体・規模 |
|---|---|---|
| 基盤・SoA・ループ | [GameManager.cs](../../../Assets/MyAsset/Runtime/GameManager.cs), [GameLoop.cs](../../../Assets/MyAsset/Runtime/GameLoop.cs), [SoACharaDataDic.cs](../../../Assets/MyAsset/Core/DataContainer/SoACharaDataDic.cs), [CharacterSpatialTable.cs](../../../Assets/MyAsset/Core/Spatial/CharacterSpatialTable.cs), [ActorRegistry.cs](../../../Assets/MyAsset/Core/GameManager/ActorRegistry.cs) | 14 種の unmanaged struct 列（初期容量 256）＋世代付き `ActorRef`＋`PlayerLoop` 3 フェーズ注入＋空間表 `NativeArray` 化。 |
| 戦闘・ダメージ・防御 | [DamageCalculator.cs](../../../Assets/MyAsset/Core/Damage/DamageCalculator.cs), [HitResolver.cs](../../../Assets/MyAsset/Core/Damage/HitResolver.cs), [GuardJudgmentLogic.cs](../../../Assets/MyAsset/Core/Guard/GuardJudgmentLogic.cs), [DamageReceiver.cs](../../../Assets/MyAsset/Runtime/Combat/DamageReceiver.cs), [GameActionRuntime.cs](../../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs) | 7 属性別除算ダメージ式、状況ボーナス（Counter/Backstab/Stagger）、行動アーマー＋基礎アーマー、3D 水平ガード角、JG、ガードポイント / `GuardAttack` / `SuperArmor`。 |
| 装備・武器・魔法・飛翔体 | [EquipmentDefinition.cs](../../../Assets/MyAsset/Core/ScriptableObjects/EquipmentDefinition.cs), [PlayerCombatLoadout3D.cs](../../../Assets/MyAsset/Runtime/Character/PlayerCombatLoadout3D.cs), [ProjectileManager3D.cs](../../../Assets/MyAsset/Runtime/Combat/Projectile/ProjectileManager3D.cs), [MultiLockTargeting3D.cs](../../../Assets/MyAsset/Runtime/Combat/MultiLockTargeting3D.cs) | 武器 2 枠＋盾＋コア、片手/両手持ち（STR 1.5 倍）、4 層技上書き（基本→両手→コア→コア×両手）、構え派生、溜め随伴弾、直進/追尾/貫通/爆発/回復弾、触媒知力スケーリング、地上赤円予告、ロック弾画面端赤弧。 |
| 移動・操作・状態異常・成長 | [CharacterMotor3D.cs](../../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs), [PlayerCharacterInput3D.cs](../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.cs), [StatusEffectSystem.cs](../../../Assets/MyAsset/Core/Damage/StatusEffectSystem.cs), [LevelUpLogic.cs](../../../Assets/MyAsset/Core/LevelUp/LevelUpLogic.cs), [PlayerProgression3D.cs](../../../Assets/MyAsset/Runtime/Character/PlayerProgression3D.cs) | 移動/回避/疾走/助走ジャンプ/空中弱・落下強、弱 3 段・強 2 段溜め、状態異常蓄積/DoT/沈黙/凍結/混乱（最大 3 体・誤爆解除）、撃破/探索 EXP、6 能力値配分、消耗品ベルト（4 枠）。 |
| シスター（相棒）AI・連携 | [CompanionController3D.cs](../../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs), [CompanionTactics3D.cs](../../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs), [CompanionMpManager.cs](../../../Assets/MyAsset/Core/AI/Companion/CompanionMpManager.cs), [CoopCooldownTracker.cs](../../../Assets/MyAsset/Core/AI/Coop/CoopCooldownTracker.cs), [CoopWarpLanding3D.cs](../../../Assets/MyAsset/Runtime/AI/CoopWarpLanding3D.cs) | 常時全方向 MP バリア＋二重 MP（共有 50 / 予備 175）＋消滅復帰、3 層自律判定（標的→行動→既定）、出来事ログ 16 件・ダメージスコア、最大 4 モード×20 戦術プリセット、連携バフ/反射盾/ワープ（8 秒 CT 無料・未消化 MP 消費・3 段コンボ）。 |
| 召喚・号令・集団戦・ボス | [ExpeditionSquadManager.cs](../../../Assets/MyAsset/Runtime/AI/ExpeditionSquadManager.cs), [ExpeditionSummonDeployment3D.cs](../../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.cs), [EncounterCombat3D.cs](../../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs), [MissionAttackSlots3D.cs](../../../Assets/MyAsset/Runtime/AI/MissionAttackSlots3D.cs), [BossEncounter3D.cs](../../../Assets/MyAsset/Runtime/World/BossEncounter3D.cs) | NPC 依頼解放・コスト/体数編成（上限 2 体 / コスト 2）・デッキ 3 枠・臨時増援予算、共通号令（集合/集中攻撃/地点防衛/標的指定/おまかせ/モード同期）と受理応答、陣営観測・攻撃枠調停・跳躍リンク/爆発物/レバー連携、ボスフェーズ遷移・NG+ 解放。 |
| ワールド・ストリーミング・経済・セーブ | [LevelStreamingController.cs](../../../Assets/MyAsset/Runtime/Streaming/LevelStreamingController.cs), [SaveDataStore.cs](../../../Assets/MyAsset/Core/Save/SaveDataStore.cs), [CurrencyManager.cs](../../../Assets/MyAsset/Core/Economy/CurrencyManager.cs), [ExpeditionShop3D.cs](../../../Assets/MyAsset/Runtime/World/ExpeditionShop3D.cs), [ExpeditionFastTravel3D.cs](../../../Assets/MyAsset/Runtime/World/ExpeditionFastTravel3D.cs), [ExpeditionReinforcementDrill3D.cs](../../../Assets/MyAsset/Runtime/World/ExpeditionReinforcementDrill3D.cs) | Additive / Addressables 逐次ロード（81 シーン登録、うち 72 区画の `LongExpedition`）、3 スロット原子保存＋`.bak`＋SHA-256 検証＋サムネイル、敗北時未保存売買ロールバック＋20% 通貨ロスト、ショップ（在庫/買い戻し/お気に入り保護）、Pixel Crushers クエスト/会話統合、Timeline イベント、ファストトラベル、タイムアタック 1 種。 |
| UI・カメラ・音声・デバッグ・ツール | [ExpeditionHud3D.cs](../../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs), [ExpeditionLoadoutPanel3D.cs](../../../Assets/MyAsset/Runtime/UI/ExpeditionLoadoutPanel3D.cs), [CompanionAISettingsController.cs](../../../Assets/MyAsset/Runtime/UI/CompanionAISettingsController.cs), [ExpeditionWorldMap3D.cs](../../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.cs), [CameraFollow3D.cs](../../../Assets/MyAsset/Runtime/Camera/CameraFollow3D.cs), [ExpeditionDebug3D.cs](../../../Assets/MyAsset/Runtime/Debug/ExpeditionDebug3D.cs), [cave.py](../../../tools/cave.py) | UI Toolkit による全画面群（HUD・戦闘準備・戦術エディタ 5,664 行・編成・ショップ・全体/ミニマップ・設定・タイトル・敗北・周回）、オービット/ロックオン/壁リフトカメラ、音量 3 系統（仮 WAV 8 本）、デバッグシーン＆コマンド 17 種、静的検証 CLI 10 系統。 |

### 1-B. Core のみ実装（3D Runtime 未接続・保留・廃止候補・未配置）

| 区分 | 対象機能・クラス | 状況 |
|---|---|---|
| 未実装・断線 | パリィ（攻撃者崩し）、状態異常 3 種（`Paralyze`/`Blind`/`Curse`）の中身、号令 3 種（`Scatter`/`Disengage`/`Taunt`）、シスターの 4 スタンス、探索移動アビリティ（`DoubleJump`/`AirDash`/`Swim`/`GlideFloat`）、ジャンプ入力バッファ | 定義や設定枠はあるが 3D ランタイムから未接続・未実装。 |
| Core のみ（保留・Runtime 参照 0） | [BacktrackRewardManager.cs](../../../Assets/MyAsset/Core/World/Backtrack/BacktrackRewardManager.cs) 系 5 クラス、[ElementalGateLogic.cs](../../../Assets/MyAsset/Core/World/Gate/ElementalGateLogic.cs) 系 3 クラス、[GateRegistry.cs](../../../Assets/MyAsset/Core/World/Gate/GateRegistry.cs) 系 3 クラス、[BossArenaLogic.cs](../../../Assets/MyAsset/Core/AI/Boss/BossArenaLogic.cs)、[BossRushLogic.cs](../../../Assets/MyAsset/Core/World/Challenge/BossRushLogic.cs)、[SurvivalLogic.cs](../../../Assets/MyAsset/Core/World/Challenge/SurvivalLogic.cs)、[AITemplateManager.cs](../../../Assets/MyAsset/Core/AI/Templates/AITemplateManager.cs) / [AITemplateSuggester.cs](../../../Assets/MyAsset/Core/AI/Templates/AITemplateSuggester.cs)、[MenuStackManager.cs](../../../Assets/MyAsset/Core/UI/MenuStackManager.cs)、[GuardFeedbackData.cs](../../../Assets/MyAsset/Core/Guard/GuardFeedbackData.cs)、[SummonManager.cs](../../../Assets/MyAsset/Core/AI/Summon/SummonManager.cs) 系、[WorldMapData.cs](../../../Assets/MyAsset/Core/Map/WorldMapData.cs)、[DeliberationBuffer.cs](../../../Assets/MyAsset/Core/AI/Core/DeliberationBuffer.cs) | EditMode テストと一部 `ISaveable` 互換のみ維持。 |
| 廃止候補（現行 3D と重複・仕様統一により不要） | [ConfusionEffectProcessor.cs](../../../Assets/MyAsset/Core/AI/Confusion/ConfusionEffectProcessor.cs), [ConfusionAIOverride.cs](../../../Assets/MyAsset/Core/AI/Confusion/ConfusionAIOverride.cs), [CooldownRewardFeedback.cs](../../../Assets/MyAsset/Core/AI/Cooldown/CooldownRewardFeedback.cs), [BossRewardLogic.cs](../../../Assets/MyAsset/Core/AI/Boss/BossRewardLogic.cs), [EnemyPool.cs](../../../Assets/MyAsset/Core/AI/Enemy/EnemyPool.cs), [LootRewardDistributor.cs](../../../Assets/MyAsset/Core/AI/Enemy/LootRewardDistributor.cs), [PresetManager.cs](../../../Assets/MyAsset/Core/AI/RuleBuilder/PresetManager.cs), [RuleEditorLogic.cs](../../../Assets/MyAsset/Core/AI/RuleBuilder/RuleEditorLogic.cs)（同居する `CompanionAIConfig` のみ現役）、プレイヤーの独立選択呪文スロット（[PlayerCombatLoadout3D.cs](../../../Assets/MyAsset/Runtime/Character/PlayerCombatLoadout3D.cs) の `SpellOption` / `ResolveSpellAttack`） | 3D 側で別クラスに一本化済み、または要素過多対策でプレイヤーの魔法を触媒武器の技へ統一した方針により不要になった残骸。 |
| 実装済・本編未配置 | [Elevator3D.cs](../../../Assets/MyAsset/Runtime/World/Elevator3D.cs)（全シーン配置 0 件）、[AbilityGate3D.cs](../../../Assets/MyAsset/Runtime/World/AbilityGate3D.cs) / [PermanentAbilityReward3D.cs](../../../Assets/MyAsset/Runtime/World/PermanentAbilityReward3D.cs)（テストシーン各 1 件のみ）、[GoblinReputationTrial.cs](../../../Assets/Integration/GoblinReputationTrial.cs)（`#if UNITY_EDITOR` 検証専用） | 単体動作確認のみ、遠征本編には未投入。 |

---

## 2. 領域別の品質評価

| 領域 | 評価 | 所見 |
|---|---|---|
| 基盤（SoA / GameManager / Spatial） | A | 世代付き `ActorRef`、借用中構造変更禁止、固定 5 段 tick、構造体サイズ削減（`AIActorObservation` 368B→72B 等）まで徹底。ただし `GameManager` が静的プロパティ約 30 個のサービスロケータ化している。 |
| 検証・制作パイプライン | A | [cave.py](../../../tools/cave.py) が 10 系統（UXML 要素 129 件・Addressables・フラグ 160 件・シーン 89 件・マスタ）を Unity 起動前に一括検査。ただしゲームプレイ成立レベル（複数命中、号令到達等）は担保できない。 |
| ストリーミング・セーブ・リトライ | A- | アトミック保存・`.bak` 保護・SHA-256 指紋・未保存売買ロールバック付きの 20% ロスト・引き返しキャンセル可能な先読みが堅牢。NG+ リセット漏れと 32km 座標系が課題。 |
| 戦闘・装備・成長 | C+ | 4 層装備派生・構え・ガードポイント・除算ダメージ式など土台は秀逸だが、単体近接命中・6 秒無限 JG・実アセットの死にステ/10 倍スケール破綻が致命的。 |
| AI・シスター・召喚・ボス | C | シスターの戦術ビルダーと二重 MP 経済は独創的で堅実だが、自律回復ブロック・72 区画号令断絶・1 標的 1 枠制限・ボスフェーズ不変・敵指揮官の空洞化（開幕 `Rally` のみ）が足を引っ張っている。 |
| ワールド・経済・コアループ | C- | モック 1 部屋では一周繋がるが、本編 72 区画は 4 種の敵・18 体同一 HP180 ボス・クエスト 0・新規召喚 0・NG+ 解放 0・野営地残骸でショップ破壊という状態。 |
| UI・入力・カメラ | C- | 装備詳細の動的連成計算とゼロアロケーション HUD は優秀だが、モーダル管理 5 分裂、KB&M マルチロック不能、移動中号令切替不能、HUD 情報不足、戦術 UI 5,664 行＋入力 2,293 行の肥大化が重い。 |
| オーディオ・フィードバック演出 | D | 仮 WAV 8 本のみ、`AudioMixer` なし、UI SE ゼロ、`OnGuardEvent` 購読者ゼロ、ヒットストップ/カメラシェイクなし、壁透過なし。 |

---

## 3. システム間のシナジー分析

### うまく噛み合っているシナジー

1. **武器 × コア × 片手/両手 × 構え派生**: `EquipmentDefinition` の 4 層上書きと `ExpeditionEquipmentDescription` のリアルタイム連成表示により、組み合わせによる技変化と数値差がショップ・準備画面で一貫して伝わる。
2. **シスターの二重 MP 経済（バリア × 攻撃 × 連携 CT 無料 × MP 回復専念）**: `CompanionMpManager` と `CoopCooldownTracker` が単一 MP プールを共有するため、8 秒 CT を待って無料で連携し、MP をバリアと追尾弾へ温存する明確なトレードオフが成立している。
3. **騎士のロックオン × シスター戦術 × 連携ワープ**: 騎士の標的指定がシスターの攻撃先とワープ転移先（`CoopWarpLanding3D`）に直結し、アクション操作と仲間指揮が一体化する。
4. **騎士の位置取り × ヘイト保護**: `knightCoverDistance` により騎士が前衛を張るとシスターの被弾が減り、シスターの攻撃・連携用 MP が温存される。
5. **ガード攻撃の 3 重保護**: `GuardPoint` + `GuardAttack` + `SuperArmor` の同時付与により、スタミナが尽きかけても盾を構えたまま押し切れる攻防一体の手触りを実現している。

### 干渉・食い合い・断絶している箇所

1. **永続シーン（シスター/召喚） × 加算区画（`Reach01..72`）の号令・参戦断絶**: [EncounterCombat3D.cs](../../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) と [ExpeditionSummonDeployment3D.cs](../../../Assets/MyAsset/Runtime/AI/ExpeditionSummonDeployment3D.cs) が同一シーン縛りのため、加算区画の戦闘にシスターも召喚も参加登録されない。さらに [PlayerCharacterInput3D.FieldOrders.cs](../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.FieldOrders.cs) L79-80 が加算区画側の `EncounterCombat3D` に号令を優先配送するため、味方 0 人の戦闘管理者に号令が吸われ、シスターにも召喚にも指示が届かない。
2. **移動操作 × 号令切替 × シスター戦術ショートカットの入力衝突**: [PlayerCharacterInput3D.FieldOrders.cs](../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.FieldOrders.cs) L101-111 で F / 十字キー上を長押しした際、移動入力が入っていると未割当の戦術ショートカットを呼び出して即 `return` するため、歩きながら号令スロットを切り替えられない。
3. **シスター手動戦術ショートカット × 集団戦号令の競合**: `EncounterCombat3D` L789-791 が号令中に `CompanionTactics3D` の評価をスキップする一方、手動モードの 5 秒タイマーは進み続けるため、号令中に手動ショートカットを押しても無視されたまま期限切れになる。
4. **集中攻撃 / ボス戦 × `MissionAttackSlots3D` の 1 標的 1 枠制限**: 陣営も近接/遠隔も区別せず 1 標的につき 1 体しか攻撃できないため、召喚を増やしてもボス単体戦や `FocusFire` で味方が順番待ちになり、多人数共闘のコンセプトと衝突している。
5. **経済・ショップ解禁 × 野営地のモックコピー残骸**: `LongExpedition3D` 野営地にモックの宝箱（重弩・熾火のコア）や店（連携ワープ）が残留し、Reach04 ボス撃破解禁品や Reach54 商店の主力品が開始 0 秒で入手できてしまい、探索報酬カーブを破壊している。
6. **両手持ち × 装備重量＆ガードペナルティの矛盾**: [EquipmentHolder.cs](../../../Assets/MyAsset/Core/Equipment/EquipmentHolder.cs) L260 が両手持ち時に盾重量を 0 とするため重い盾を背負うと逆に軽くなり、ガード中スタミナ回復 0.8 倍ペナルティも片手盾時限定のため両手ガードだけ優遇される。

---

## 4. ゲームシステムとしての長所

1. **独自性の高い「アクション×戦術プログラミング×援軍指揮」の骨格**: 騎士の直接アクション、シスターの詳細条件ビルダー＋二重 MP バリア、召喚魔物の種別自律＋共通号令という 3 層の役割分担は、煩雑さを抑えつつ戦術の奥行きを出す優れた設計思想。
2. **世代安全（`ActorRef`）とゼロアロケーション設計の徹底**: 死亡・リスポーン・弾の遅延命中・ロード中断・誤爆解除といったアクション RPG で最頻発するクラッシュ・二重報酬・ゴースト参照バグを構造レベルで防いでいる。
3. **極めて堅牢なセーブ / リトライ / ストリーミング基盤**: アトミック書込、`.bak` 保護、SHA-256 指紋、未保存売買ロールバック付きの 20% デスペナルティ、引き返しキャンセル可能な先読みストリーミングは商用水準。
4. **4 層装備派生と説明文の自動同期**: 武器×コア×持ち方でモーション・技・属性が動的に組み替わり、その計算結果が UI 説明文へ自動反映されるためビルド構築の拡張性が高い。
5. **Unity 起動前に全体整合を保証する静的検査基盤**: `tools/cave.py check` による 10 系統の自動検証、仮素材台帳・リハーサル交換、`call-paths.json` の追跡体制により大規模化しても壊れにくい土台がある。

---

## 5. ゲームシステムとしての欠陥（優先度別）

### [Critical] 致命的（コアの遊びを直接破壊している）

1. **3D 近接攻撃が 1 振りで「最近接 1 体」にしか当たらない**
   - 根拠: [GameActionRuntime.SpatialCombat.cs](../../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.SpatialCombat.cs) L660-718（`ResolveMelee3D` が `multiLock == false` 時に `nearest` 1 体のみへ `ApplySpatialHit` を呼ぶ。爆発物が敵より近いと敵への命中自体が消える）
   - 影響: 集団戦を売りにする 3D アクションで大振りの薙ぎ払い技すら 1 体にしか当たらず、群戦の爽快感・突破力が成立しない。
2. **連続ジャストガード 6.0 秒＋ガード維持での無限無敵ループ**
   - 根拠: [GuardJudgmentLogic.cs](../../../Assets/MyAsset/Core/Guard/GuardJudgmentLogic.cs) L20-24, L124-131（`k_ContinuousJustGuardWindow = 6.0f`）および [HitResolver.cs](../../../Assets/MyAsset/Core/Damage/HitResolver.cs) L73-87
   - 影響: 1 回だけタイミングよく JG すると、以後 6 秒以内に次の攻撃が来る限りガードボタンを押しっぱなしにするだけで全攻撃（`Unguardable` 含む）をノーダメ＋ST+15・アーマー+10 回復＋6 秒再延長で永遠に JG 成立する。通常ガード・盾の受け値・カット率の価値が崩壊する。
3. **`LongExpedition3D`（72 区画）でのシスター・召喚の戦闘不参加＆号令断絶**
   - 根拠: [EncounterCombat3D.cs](../../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) L263-265 の同一シーン制約＋[PlayerCharacterInput3D.FieldOrders.cs](../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.FieldOrders.cs) L79-80
   - 影響: 本編 72 区画の集団戦・ボス戦で号令が味方不在の加算シーン側へ吸い取られ、召喚やシスターに一切届かない。
4. **シスター自律戦術からの味方回復・バフ魔法がコード上完全に実行不能**
   - 根拠: [CompanionTactics3D.cs](../../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs) L735-746（`ActionCommandKind.Attack or Cast` に `AttackTargetRelation.Hostile` をハードコード要求）。さらに初期戦術が空ルール（追従のみ）で回復魔法アセットも未装備。
   - 影響: 戦術エディタで「騎士 HP 低下時に回復魔法」を組んでも必ず `InvalidTarget` で失敗する。
5. **ボス戦のフェーズ遷移で行動・技が一切変化しない**
   - 根拠: [EncounterCombatant3D.cs](../../../Assets/MyAsset/Runtime/AI/EncounterCombatant3D.cs) L28 は攻撃 1 スロット固定、`BossControllerLogic.GetCurrentPhaseModes` は Runtime 呼出 0 件、[BossPhaseManager.cs](../../../Assets/MyAsset/Core/AI/Boss/BossPhaseManager.cs) L67-93 に空ブロックと未実装条件（`AllAddsDefeated`/`Custom`）。72 区画の全 18 ボスが単一 `LongSentinelInfo`（HP 180 固定）を共有。
   - 影響: フェーズ切替は「0.6 秒無敵＋雑魚増援」のみでボス本体の攻略変化が生まれない。アリーナ入口封鎖も未接続。
6. **`MissionAttackSlots3D` の「1 標的＝1 枠固定」によるボス戦・集中攻撃の順番待ち**
   - 根拠: [MissionAttackSlots3D.cs](../../../Assets/MyAsset/Runtime/AI/MissionAttackSlots3D.cs) L62-124
   - 影響: ボス単体戦や集中攻撃時に召喚部隊とシスターが 1 体ずつ順番待ちし、多人数共闘の火力が機能しない。

### [Major] 高（遊びの循環・操作・バランスを大きく損なう）

7. **実アセットの「死にシステム・死にステ」と能力補正 10 倍インフレリスク**
   - 根拠: 全 14 `CharacterInfo` で `maxArmor = 0`, `knockbackResistance = 0`, `physicalDefensePerVit = 0`, `elementalDefensePerMnd = 0`, `staminaRecoveryRatePerEnd = 0`、防御はほぼ `slash = 5` のみ（他 6 属性全 0）。全 48 `AttackInfo` で `hasKnockback = 0 件`, `statusEffects = 0 件`, `Unguardable = 0 件`。剣武器 3 種は `scaling = 0` で STR/DEX を振っても剣ダメージ不変。逆に `Bow(dexScl=9)` / `HeavyCrossbow(strScl=10)` / `CloseCircle(int=10)` は [EquipmentStatCalculator.cs](../../../Assets/MyAsset/Core/Equipment/EquipmentStatCalculator.cs) L24 の `0.0〜1.0` 想定に対し 10 倍の値が入り、ステ 99 で約 10 倍にインフレする。
8. **モーダル管理の 5 分裂と時間停止ポリシーの不整合**
   - 根拠: [MenuStackManager.cs](../../../Assets/MyAsset/Core/UI/MenuStackManager.cs) 未使用、`SuspendGameplayForMenu` は戦術画面のみ使用。他 5 画面が `SwitchCurrentActionMap("UI")` を直叩きしており、同じ設定画面（[ExpeditionConfigPanel.cs](../../../Assets/MyAsset/Runtime/UI/ExpeditionConfigPanel.cs)）がポーズ経由は時間停止・Tab 経由は敵に殴られながら操作になる。[ConsumableBeltPanel3D.cs](../../../Assets/MyAsset/Runtime/UI/ConsumableBeltPanel3D.cs) L143-166 は会話中チェックも欠落。
9. **入力設計のデバイス格差・遅延・誤爆**
   - KB&M でマルチロック 2 体目以降を選択不能（[PlayerCharacterInput3D.MultiLock.cs](../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.MultiLock.cs) L124-139 が Gamepad 専用）
   - Gamepad に `Previous` 割当なし（[InputSystem_Actions.inputactions](../../../Assets/InputSystem_Actions.inputactions) L528-548）
   - 回避の離し発火遅延（[PlayerCharacterInput3D.Dodge.cs](../../../Assets/MyAsset/Runtime/Input/PlayerCharacterInput3D.Dodge.cs) L61-78）＋全フレーム完全無敵（[GameActionRuntime.cs](../../../Assets/MyAsset/Runtime/Combat/GameActionRuntime.cs) L560、0.25〜0.30s 全体無敵・硬直 0）
   - F / 十字キー上の 3 重詰め込み＆移動中長押しでの号令切替不能、KB&M で `F` 押下中だけマウスロック解除する不自然な挙動
10. **NG+（二周目）リセット漏れと報酬空洞**
    - [ShopStock.cs](../../../Assets/MyAsset/Core/Shop/ShopStock.cs) が NG+ でリセットされず有限在庫が永遠に売り切れのまま
    - [WorldItemCollection.cs](../../../Assets/MyAsset/Core/Inventory/WorldItemCollection.cs) が鍵以外の宝箱をリセットせず 2 周目も空のまま
    - [MapPins.cs](../../../Assets/MyAsset/Core/Map/MapPins.cs) がリセットされず未探索マップに前周のピンが残る
    - `LongExpedition` の全 18 ボスに `aidRules` 未設定（NG+ ボス召喚解放ゼロ）、かつ 1 章末（24/72 区画）でクリア扱いになり周回移行ボタンが出てしまう
11. **加算シーン非対応ギミック群と `LongExpedition` 野営地の残骸**
    - [PermanentAbilityReward3D.cs](../../../Assets/MyAsset/Runtime/World/PermanentAbilityReward3D.cs) L18、[AbilityGate3D.cs](../../../Assets/MyAsset/Runtime/World/AbilityGate3D.cs) L14、[ExpeditionEventEntry3D.cs](../../../Assets/MyAsset/Runtime/World/ExpeditionEventEntry3D.cs) L64 が同一シーン制約・直接参照のため、ストリーミング加算区画で動作しない。
    - `LongExpedition` 野営地にモックの重弩・熾火のコア・連携ワープ・測量点が残留。また `storeId` 未設定でモック/野営地商店の在庫管理が機能しない。
12. **召喚体の運用設計の穴（回復不能・補充不能・番人棒立ち）**
    - 召喚体の HP 回復手段が皆無。死亡補充（`refillCasualties`）も主要 2 シーンで無効（かつ遭遇参照ありだとコード上拒否）。
    - NG+ 報酬の番人召喚（`PLACEHOLDER_CaveSentinelAid3D.prefab`）は `prefersFrontStation = 1` により自律追撃から除外され（[EncounterCombat3D.cs](../../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) L926-933）、正面拠点がない遭遇では射程 1.1m まで棒立ち。コスト 2 で工兵 2 体（計 HP 100・遠距離 6m・ギミック解除可）より弱い。

### [Moderate] 中（手触り・認知・エッジケース・技術的負債）

13. **戦闘フィードバック・オーディオ層の極端な薄さ**: `OnGuardEvent` 購読者 0 件、ヒットストップ/カメラシェイク未実装、UI SE ゼロ、全音声 8 本が仮 WAV、ポーズ中 `AudioListener.pause` 未連動、複数敵の同時危険予告音が上書きで途切れる。
14. **HUD の重要情報欠落＆ UI 設計の 3 系統分裂**: [ExpeditionHud3D.cs](../../../Assets/MyAsset/Runtime/UI/ExpeditionHud3D.cs) に現在の武器/枠/片手・両手/コア/有効スキル/通常敵 HP・体勢/溜め・詠唱ゲージ/召喚体数/現在戦術モード名が表示されない。UXML と C# 直組み UI、およびスタイル定義 3 系統が混在し、`CompanionAISettingsController`（5,664 行）と `PlayerCharacterInput3D`（2,293 行）が肥大化。
15. **`Rally` 号令の地形無視による未完了ロックリスク**: [EncounterCombat3D.cs](../../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) L1651-1656 が床・壁・崖を検証せず集合座標を算出するため、狭い橋や壁際で到達不能→全味方が攻撃禁止のまま立ち往生しうる。
16. **計算・仕様の細かなバグ**:
    - [LevelUpLogic.cs](../../../Assets/MyAsset/Core/LevelUp/LevelUpLogic.cs) L238 の `RefundAllStatusPoints()` が `(level - 1) * 3` ではなく `level * 3` を返し、振り直すだけで +3 ポイント増殖する。
    - [DamageCalculator.cs](../../../Assets/MyAsset/Core/Damage/DamageCalculator.cs) L103 が 100% カット盾でも最低 1 ダメージを貫通させる。
    - [PlayerInfo.asset](../../../Assets/MyAsset/Data/PlayerInfo.asset) の重量容量設定漏れにより、重量によるスタミナ回復ペナルティが常に無効。
    - [CharacterMotor3D.cs](../../../Assets/MyAsset/Runtime/Character/CharacterMotor3D.cs) が `CharacterInfo.moveSpeed` を無視して独自 `4.5f` を使用。
17. **32.3 km 座標系とチェックポイント設計**: `Reach72` は `z = 32,256m` でフローティングオリジン未導入（`float` 精度劣化リスク）、ミニマップは高さ `172,160px` の巨大 `VisualElement` を生成。72 区画側にセーブポイントがないため、オートセーブ後の再開・敗北復帰が毎回野営地に強制帰還する。
18. **仕様整理後の旧コード残骸（独立魔法スロット等）**: 要素過多対策としてプレイヤーの魔法を「触媒武器の技」へ統一した方針に対し、[PlayerCombatLoadout3D.cs](../../../Assets/MyAsset/Runtime/Character/PlayerCombatLoadout3D.cs) に旧選択呪文スロット（`SpellOption` / `ResolveSpellAttack`）が残存している。不要なスロット定義・保存項目は整理対象。

---

## 6. 考慮漏れの領域

1. **オンボーディングと段階的学習の欠落**: [ExpeditionTutorial3D.cs](../../../Assets/MyAsset/Runtime/World/ExpeditionTutorial3D.cs) は基礎 5 課題のみで、本作固有の核（片手/両手・武器×コア・構え派生・マルチロック・号令・連携ワープ・シスター戦術・召喚編成・臨時増援）を学ぶ導線が皆無。
2. **基本オプション・アクセシビリティの未整備**: カメラ感度・Y/X 軸反転・FOV・振動・解像度/フルスクリーン・画質・UI スケール/文字サイズ・色覚多様性対応・トグルガードや長押し時間調整がすべて未実装。`LeftAlt` のマウス解放が隠し操作化している。
3. **メトロイドヴァニア探索循環の空洞**: GDD が掲げる「新しい移動能力で以前の道を開く・ショートカット・再訪報酬」は Core にクラスがあるだけで 3D 本編（72 区画）では一本道＋未接続のため体験として不在。
4. **経済シンク・ドロップ・コンテンツ曲線の設計不足**: 消耗品 3 種・装備 11 種・状態異常アセット 1 種・召喚 2 種・クエスト 1 件・カットシーン 1 本（2.8 秒）に対し 72 区画という器だけが大きく先行。ドロップテーブル（全敵空）、素材/換金品、ステータス振り直し手段、状態異常回復薬、周回敵スケーリング、敵指揮官の戦闘中戦術（現状は開幕 `Rally` のみ）が欠落。
5. **カメラの視界確保（遮蔽ディザ透過）**: 洞窟ダンジョン＋多人数集団戦に対して壁・柱・召喚獣の半透明ディザ透過がなく、シスターのみ突然消滅（`forceRenderingOff`）する。
6. **「静的検査・モックテスト全通過 vs 本編プレイ破綻」のプロセス死角**: `call-paths.json`（454 件中 453 件 `connected`）や `cave.py check`（エラー 0）はモック前提・個別ユニット単位の接続検証に留まり、本編 `LongExpedition` での号令到達、近接複数命中、野営地と商店進行の整合、NG+ での在庫・宝箱挙動といった統合プレイ体験レベルの自動検証が抜け落ちている。

---

## 7. 推奨改善アクション（優先度順）

### P0：今すぐ修正すべき致命傷（ゲーム成立ライン）

1. **近接の複数体同時命中化**: `ResolveMelee3D` で範囲内かつ射線の通る全敵（または技別 `maxTargets`）へ命中するよう改修する。
2. **連続ジャストガード仕様の是正**: `k_ContinuousJustGuardWindow` を短窓（例: 0.25〜0.4 秒）に短縮するか、再ガード入力時／同一連撃内に制限して押しっぱなし無敵ループを塞ぐ。
3. **`LongExpedition3D` の永続パーティ×加算区画の戦闘・号令接続**: シスター・召喚部隊が滞在中の加算区画 `EncounterCombat3D` に自動参加/離脱し、号令が届くように統一する。
4. **シスター自律戦術の回復/支援魔法解禁**: `CompanionTactics3D` L742 の `Hostile` 固定を `AttackInfo.targetPolicy` 準拠に変更し、初期戦術にも最小限の自律行動を設定する。
5. **`MissionAttackSlots3D` の標的枠見直し**: 1 標的 1 枠固定を陣営別・近接/遠隔別・標的サイズ別上限（例: ボス近接 3〜4 枠＋遠隔無制限等）へ拡張する。

### P1：コアループ・操作・バランスを成立させる改修

6. **ボスのフェーズ別行動切替と複数技対応**: `EncounterCombatant3D` の複数攻撃対応＋`BossEncounter3D` から `BossPhaseData.modes` を実駆動する。
7. **入力・モーダル管理の一本化**: `MenuStackManager`（または `SuspendGameplayForMenu`）へ全画面を統合して時間停止ポリシーを統一。KB&M マルチロック選択、移動中の号令切替修正、回避の発火タイミング・無敵フレーム見直し、Gamepad `Previous` 追加を行う。
8. **実アセットの数値・スケール再設計**: 剣の能力補正・7 属性防御・ノックバック・状態異常アセット・`scaling` 単位の整合を見直す。
9. **NG+ と `LongExpedition` 野営地/経済の整合修正**: `ShopStock`・宝箱・`MapPins` の NG+ リセット方針確定、野営地のモック残骸撤去、18 ボスへの `aidRules` 設定、加算シーン対応（`PermanentAbilityReward3D` / `AbilityGate3D` / `ExpeditionEventEntry3D`）、召喚体の回復/補充手段および番人召喚の `prefersFrontStation` 見直し。
10. **HUD の必須情報補完**: 現在の武器/持ち方/コア/有効スキル/通常敵 HP・体勢/召喚数/現在戦術モード名の表示を追加する。

### P2：体験の完成度を引き上げる中期課題

11. **ゲームフィール＆オーディオ整備**: `OnGuardEvent` 購読による JG/ガードブレイクのヒットストップ・シェイク・SE・エフェクト、UI SE、`AudioMixer`＋BGM 遷移、壁・遮蔽のディザ透過。
12. **オンボーディングと基本設定の拡充**: 段階的チュートリアル（持ち替え→連携→号令→召喚編成）、カメラ感度・軸反転・解像度・アクセシビリティ設定。
13. **コンテンツ密度の選択と集中＋負債整理**: 72 区画の量より先に数区画で濃い探索ループ（新規 NPC・召喚種・能力ゲート・再訪・変化あるボス）を成立させ、廃止候補 Core クラス群・旧選択呪文スロット残骸（`SpellOption` / `ResolveSpellAttack`）および肥大化した戦術 UI（5,664 行）・入力クラス（2,293 行）を整理する。

---

## 8. 追補レビュー：手書き 2D 原典実装（`fb6b8685`）× 2D 試作（`5dc9fc85`）× 現行 3D（`4f4946d`）突き合わせ

ユーザー方針（「AI が勝手に書いた文書もあるため、文書より実実装を優先して突き合わせる」）に従い、初回コミット `fb6b8685` に残るユーザー手書き 2D 原典コード 19 ファイル（`Architect/参考コード/`、計 527KB）、2D 試作末期 `5dc9fc85` の実コード（279 ファイル、うち 3D 移行で 81 ファイル削除）、および現行 3D 実装（`4f4946d`）を直接コードベースで照合した。

### 8-1. まず整理する「由来と実装実態の切り分け」（※善悪ではなく採用判断の前提整理）

本セクションでは「手書きだから採用・AI だから除外」ではなく、**「3D のゲーム性に適合し、現行の大空洞（手触り・探索循環・オンボーディング・やり込み）を埋められるか」**を基準に判断する。ただし、ゲーム全体のまとまり（背骨）はユーザー手書きの中核思想に据えた方が一貫性が高いため、まず実コードに存在した要素と AI 文書のみの案を事実ベースで切り分ける。

| 要素 | 実コード照合結果 | 3D 統合での採否判断 |
|---|---|---|
| 1D 格ゲー型 `FeintCancel` ＆フレーム有利不利 | どの版にも未実装（`AnimationStateData` 型のみ）。手書き原典にあったのは「溜め/詠唱中の回避キャンセル」。 | **不採用**（3D 背後カメラ集団戦では視認性・操作過密の悪化が勝る） |
| 装備 3 点セットシナジー（`EquipmentComboData`） | どの版にもクラス・アセット完全不在。 | **見送り**（現行 4 層「武器×コア×持ち方」＋軽量トリガーパッシブで十分表現可能） |
| エンチャント 3 枠スロット（`EnchantSlot`）＆アクセサリ枠 | AI 文書の創作。手書き原典は魔法/効果による一時的な右手/左手エンチャント。 | **スロット式は不採用**／手書きの「一時エンチャント」を採用 |
| パリィ＝1 発で即攻撃者 1.5 秒スタン＋次撃 1.5 倍 | AI の別解釈。手書き原典は「JG で敵アーマーを割り切った瞬間だけパリィ昇格」。 | **即スタン式は不採用**／手書きの「二段階 JG→パリィ昇格」を採用 |
| 10 次元性格ベクトル（`PersonalityData`）・LLM 性格 | 完全未実装（紙上案）。 | **不採用**（コストに対してプレイヤーから挙動差が読み取りにくい） |
| 自由飛行・二段ジャンプ・空中ダッシュ・泳ぎ・滑空 | `5dc9fc85` でも enum のみ未実装（2D 試作は壁蹴り・すり抜け床のみ）。 | **2D 挙動そのままは不採用**／3D 地形に合う探索アクションへ再定義 |
| `BulletFeature.Platform`（弾丸足場）＆ `Wave` 軌道 | どの版にも実処理なし。 | **不採用**（3D 物理・カメラ・AI 経路の破綻要因） |
| **AI 設計・Core 死蔵資産のうち有望なもの**（`BacktrackRewardManager`, `ElementalGateLogic`, `AITemplateSuggester`, `CooldownRewardFeedback`, `BossRushLogic`, `SurvivalLogic`, `GuardFeedbackData`, `RefundAllStatusPoints`, 弱→強分岐コンボ、号令×シスター連動） | 大半は **Core に実装・テスト済み（Runtime 未接続）**、一部は文書案。 | **積極採用**（手書き中核の背骨に載せ、探索・演出・オンボーディング・やり込みの大空洞を埋める） |

---

### 8-2. 手書き 2D 原典実装から「バグ化・喪失」した本物の核（コード根拠付き）

#### (1) 防御・パリィの二段階構造が「2 大逆転バグ」に変質

- **原典実装**（`fb6b8685`: `ParryAbility.cs` L112-250 / `MyDamageOntouch.cs` L135-174 / `Equip.cs` L371-385）:
  1. **装備別ジャスガ性能＋おねパリ禁止（`noGuard`）**: 片手は `equipShield`、両手は `equipWeapon` の `parryStart`（発生遅延）・`parryTime`（受付幅）・`parryRecover` を参照。受付超過または通常ガード被弾で `noGuard = true` となり、ガードを一度離すまで再受付しない。
  2. **ブロッキング（`blocking`、3 秒・押し直し 1 回消費）**: ジャスガ成功時に `blocking = true`・その場で `ParryJudgeEnd()`。非ガード中の 3 秒間に再度ガードを押し直したときだけ `parryStart`（発生遅延）をスキップして通常の `parryTime` 窓を 1 回開き即消費する（押しっぱなし不可）。
  3. **JG → 敵アーマー破壊でパリィ昇格**: 近接ジャスガ成功時、**攻撃側**のアーマーを削り（`_parryResist` で抵抗）、攻撃側アーマーが割れた瞬間だけ `ParryStart(true)`＝パリィ崩し（攻撃側 `Parried` スタン）へ昇格する。
- **現行 3D での変質**:
  1. [GuardJudgmentLogic.cs](../../../Assets/MyAsset/Core/Guard/GuardJudgmentLogic.cs) L23, L124-125 / [HitResolver.cs](../../../Assets/MyAsset/Core/Damage/HitResolver.cs) L76, L86 で `parryStart`・`noGuard`・消費フラグが抜け落ち、**「6 秒間ガード押しっぱなし無限自動 JG バグ」**へ変質。
  2. [HitResolver.cs](../../../Assets/MyAsset/Core/Damage/HitResolver.cs) L101-110 で `justGuardResistance`（旧 `_parryResist`）の適用対象が真逆になり、**防御側自身のアーマーを自傷削り**している（攻撃側へはアーマー削りもスタンも返らない）。

#### (2) 騎士のアクション × シスター支援を直結する「6 トリガー連鎖パッシブ」の喪失

- **原典実装**（`fb6b8685`: `ConditionAndEffectControllAbility.cs` L211-217, L416-428, L881-997）:
  - 6 トリガー（攻撃ヒット / ジャストガード / 瀕死 / 体力マックス / 敵撃破 / 被弾。※「回避時イベントは強すぎ」と本人コメントで除外）から、HP/MP/ST 回復・与被ダメ倍率・移動速度に加え、**「シスターさんの MP 割合回復」「シスターさんの特殊アクション CT 割合減少」**を発火可能だった。
  - さらに 1 効果に複数終了条件（時間・**使用回数**・付与回数・装備変更等）を合成でき、「次の攻撃 3 回だけ強化」「1 回だけ被弾を無効化する聖バリア」が作れた。
- **現行 3D**: コア装備はステ加算と技差替えのみでパッシブトリガーが皆無。`AttackFeature.HitRecover` / `SelfRecover` も未接続。

#### (3) 状態異常の「蓄積自然減衰」・効果差別化・一時エンチャントの喪失

- **原典実装**（`fb6b8685`: `ConditionAndEffectControllAbility.cs` L22-27, L1562-1632, L2987-3039 / `Equip.cs` L184-222 / `Magic.cs` L333-380）:
  - 未発症蓄積値が一定間隔で `-10` ずつ時間減衰する駆け引き（`EffectValueDecrease`）。
  - 戦闘上の役割が明確な複合効果（猛毒＝大ダメ＋ST 回復低下、虚弱＝被ダメ増＋ST/アーマー回復低下＋減衰鈍化、活性＝被ダメ減＋回復加速、ふんばり、スタミナ＆アーマー即リセット、状態異常解除、リジェネ）。
  - 武器（右手）への一時属性＋状態蓄積エンチャント、盾（左手）へのガード強化・状態異常遮断エンチャント。
- **現行 3D**: [StatusEffectStore.cs](../../../Assets/MyAsset/Core/Damage/StatusEffectStore.cs) L333, L368 で未発症蓄積値が時間経過で一切減らない。リジェネ・解除・回数制バリア・エンチャントも未実装。

#### (4) 手書き AI の「全キャラ共通脳」「対象基準認識・間接選定」「緊急割り込み」「遠慮（お控え）」の喪失

- **原典実装**（`fb6b8685`: `BrainStatus.cs` 97KB 全般）:
  - 敵・味方・シスター全員が共通の `CharacterModeData`（モード配列）で駆動し、シスターのみ編集用に独立配列を確保。
  - 17 種の戦術ロール（`射手`/`騎士(盾持ち)`/`ヒーラー`/`サポーター`/`指揮官`/`高速`/`罠系` 等）、対象の `ActState`（防御中・回復中・逃走中）、使用属性でフィルタ可能。
  - 「陣営別密集人数」「対象にとって最高ヘイト／最終攻撃者（味方を殴っている敵を逆引き）」「高度」「対象周囲への飛翔体接近（騎士に飛ぶ弾への反応）」を条件にできた。
  - `CoolTimeData.skipCondition` と `isCoolTimeIgnore` により、緊急時だけ CT を無視して即応可能。
  - 味方被弾 0.5x ヘイト＋`CharacterRank`×`targetingLimit` による「雑魚は囲みすぎると遠慮して別標的へ分散するが、殴られたら殴り返す／ボスと指揮官は遠慮無視」という自然な乱戦設計。
- **現行 3D**: `JudgmentLoop` はシスターのみで、通常敵は棒立ち 1 技（`ProximityAttack3D`）、遭遇敵・召喚は単一 `AttackInfo`（`EncounterCombatant3D`）、ボスはフェーズ遷移で `AIMode[]` 未切替。`TargetFilter` からロール・`ActState`・使用属性が欠落し、周囲条件もシスター自身基準固定。`MissionAttackSlots3D` も「一律 1 標的 1 枠」へ退化。

#### (5) 連携（`CombinationAbility.cs`）の操作幅・チェイン猶予と、アクション手触り・弾丸表現の縮小

- **連携**（`fb6b8685`: `CombinationAbility.cs` L157-283, L365-456）:
  - 「CT 消化で無料／CT 中は 1 秒以降 MP 消費（CT 非リセット）」「2 段目以降 MP 無料」「段ごとの主/副ターゲット」は現行 3D に好継承された一方、**チェイン猶予が `3.5f` 秒 → `0.8f` 秒**へ大幅短縮され（ワープ→数撃→帰還ワープが窮屈）、**長押し待機→離して発動（`longPress`/`castAndPress`）**と、シスターの詠唱/攻撃中断からの復帰構造が落ちた。
- **アクション手触り**（`fb6b8685`: `WeaponAbillity.cs` / `MyAttackMove.cs` / `Equip.cs`）:
  - `waitableCharge`（溜め完了後ホールド待機）、回避押下即フェイントキャンセル（空中含む）、後隙キャンセル（現行 3D は `cancelPoint` が全アセット `-1` で未使用）、ロック敵手前の踏み込み自動停止（`lockAttack`）、ガード中の敵すり抜け阻止（前衛の壁）、当身派生（`StartNextMove`）、強化ガード（受け値 1.3 倍）。
- **弾丸表現**（`fb6b8685`: `Magic.cs` / `BulletController.cs` / `FireBullet.cs` / `BulletDamageOntouch.cs`）＋ **2D 試作実稼働資産**（`5dc9fc85`）:
  - 5 種タイミングの子弾（特に空振りでは出ない `hitLost`）、`STOP` 設置型持続エリア（0.3 秒多段ヒット／3 秒継続ヒール陣）、`RAIN`、負速度ブーメラン、時間膨張衝撃波、サテライト追従攻撃。
  - 2D 試作 `5dc9fc85` で実際に稼働していた `DamagePopupController`（ダメージ数値）、`ProCamera2DShakeAdapter`（揺れ）、`ChildBulletHelper`（1 段子弾）も 3D 移行時に未接続・削除された。

---

### 8-3. 手書き 2D のうち「3D にそぐわない思想」（そのまま持ち込まないもの）

手書き 2D 原典には強い手触りと設計の一貫性がある一方、**「2D 横スクロール（固定俯瞰カメラ・1 軸の距離と高さ・少人数戦闘）」を前提にしていたため、3D 背後カメラ＋集団戦へそのまま持ち込むと破綻・過負荷になりやすい思想**も含まれる。以下は意識的に捨てる・3D 向けに作り替えるべき領域である（なお、**敵運搬**と**空中攻撃中の無重力滞空**は 3D でも有効と判断し Layer 2 採用側へ配置した）。

| 手書き 2D の思想 | 3D にそぐわない理由 | 3D での代替アプローチ |
|---|---|---|
| 1 軸の通り抜け禁止ロック（`MoveThroughLock`） | 2D 横 1 軸の左右ロックをそのまま 3D へ持ち込むと回り込みや段差で引っかかりやすい。 | 前衛の壁感は「ロック敵手前での踏み込み停止」「ガード中の軽い押し返し」「ヘイト＋橋幅の物理占有」で表現する。 |
| `waitableCharge` の最大 20 秒ホールド待機・連携の地上限定＆長押し選択 | 3D 背後カメラ＋集団戦では死角からの横槍が多いため、長時間の溜め保持や長押し待機は操作遅延・被弾ストレスになりやすい。 | 溜め保持は「最大溜め後 0.6〜1.0 秒程度の短いタイミングずらし」に留め、連携長押しも選択式のオプション扱いとする。 |
| 二段ジャンプ・空中ワープ回避・壁蹴り・すり抜け床などの 2D プラットフォーマー移動 | 3D ダンジョンの橋・段差・床赤円予告（支持コライダー判定）と衝突し、地形ギミックの形骸化や落下事故を招く。 | 3D は地上戦・踏み込み・位置取り＋シスターの連携ワープ（空中敵へのワープ含む）を主軸とする。 |
| 武器 Lv 別「個別カーブ」手作成（全武器×全強化段ごとの `AnimationCurve[]`） | 武器強化自体は重要だが、全武器×全強化段ごとにカーブを手作りすると武器追加時の制作・調整コストが跳ね上がる。 | **武器強化システム自体は採用（Layer 2/3）**。ただし計算は「武器の基礎値＋強化段階の共通倍率/係数式（＋必要時のみ個別補正）」で軽量・量産可能にし、序盤武器の終盤現役化と素材・通貨シンクを両立する。 |
| 全武器に必須の 9 系統フルモーション表（通常/溜め全埋め） | 3D では全武器に「片手/両手×地上/空中×通常/溜め」の全枠を毎回埋めるのは量産負荷が重い。 | 現行 3D の `EquipmentDefinition`（武器ごとに固有の `_weaponActions` を持ち、両手・コアでは変えたい技だけ任意上書き）を土台にし、**任意上書き枠として `airLight` / `airHeavy` を 2 枠追加**する（未指定はフォールバック）。 |
| 25 種汎用 `Dictionary` モディファイア基盤（`ConditionAndEffectControllAbility` 102KB） | 何でも動的書き換えできる万能箱は、現行 3D の SoA（固定配列・GC ゼロ）・型安全・デバッグ性と正面衝突する。 | 使う要素だけ（6 トリガー連鎖・蓄積減衰・回数制バフ/バリア・一時エンチャント）を抽出し、SoA 構造体＆軽量 struct で実装する。 |
| 複雑な 2D 弾道（`ANGLE`/`HOMING_Z`/負速度ブーメラン/膨張/5 段再帰子弾）や 29 種ソートの超詳細 AI 分岐 | 背後カメラの混戦では視界外からの折り返し弾や多段分裂・細かすぎる AI 分岐が「何が起きたか読めない理不尽」になりやすい。 | 予告と因果がカメラ内から読める範囲（床赤円・画面端弧・1 段子弾・設置持続エリア・明快な戦術ロール行動）に絞る。 |

---

### 8-4. 統合方針：手書きを中核に据えつつ、現行 3D 基盤と AI 資産で「大空洞」を埋める

由来（手書き／現行 3D／AI 設計＆Core 資産）を問わず、**「手書き 2D のまとまりのある中核（戦闘の手触り・二人三脚の芯）」を背骨に置き、「現行 3D の堅牢な土台」の上で、「AI が設計・実装済みの資産」を使って探索・演出・オンボーディング・やり込みの大空洞を埋める** 4 層統合を推奨する。

#### Layer 1：維持・強化する土台（現行 3D の優れた進化資産）
- SoA + 世代安全 `ActorRef` + 決定論的 `ActionExecutionSystem`（Corgi Engine / Animator 依存からの脱却）
- 4 層 `EquipmentDefinition`（武器ごとの固有モーション＋両手・コアの差分上書き）＋プレイヤー独立魔法の廃止＆触媒武器統一
- 3D 空間ガード角・`GuardPoint` 方向合成・`CoopWarpLanding3D`・3D 床赤円予告・画面端飛翔体弧・8 方向マルチロック
- `ModeArbiter`・`AIEventLog`・戦術卓 UI・`FieldOrder` 共通号令・堅牢なセーブ/リトライ/ストリーミング・`cave.py check` 静的検査

#### Layer 2：ゲームの背骨として取り戻す核（手書き 2D の 3D 適合版）
1. **二段階防御「ブロッキング → パリィ昇格」の正統修正**: `GuardJudgmentLogic` / `HitResolver` の「6 秒押しっぱなし無限 JG」と「`justGuardResistance` 自傷削り」を同時に直し、装備別 `justGuardStartup`/`Window`/`parryArmorDamage` ＋おねパリ禁止＋「3 秒間の押し直し 1 回限り発生遅延スキップ」＋「攻撃側アーマー破壊で `GuardResult.Parry`（攻撃側 `Parried` スタン）へ昇格」を復元する。
2. **騎士アクション ⇄ シスター支援の軽量トリガーパッシブ**: `EquipmentDefinition`（主にコア・盾）へ限定 struct（6 トリガー × 効果）を導入し、特に **「騎士の JG／撃破 → シスター MP 回復・連携 CT 短縮」** を実装する。
3. **状態異常の蓄積減衰・回数消費バフ・一時エンチャント**: `StatusEffectStore` へ未発症蓄積の時間減衰と回数消費終了（1 回被弾無効バリア・次撃強化等）を追加し、シスター連携へ「武器/盾の一時エンチャント」「デバフ解除＋ST/アーマー即リセット」を取り込む。
4. **アクション手触りと AI 戦術性の核**:
   - **突進運搬（ダクソ風の敵押し運び）**: 突進技や両手強攻撃等で敵を前方に押し運び、柱・壁などの障害物に当たったら安全に停止する（壁衝突時の追撃怯み等にも発展可能）。
   - **空中攻撃中の無重力滞空（ワープ→空中戦対応）**: シスターの連携ワープで空中の敵へ飛んだ直後にそのまま叩き込めるよう、空中攻撃中の無重力滞空（1 滞空の回数上限付き）を採用する。`WeaponActions` に任意の `airLight` / `airHeavy` 上書き枠を追加し、必要な武器だけ専用空中モーションを持てるようにする。なお **空中溜め攻撃は原則不要**とし、「無重力滞空の空中弱（1〜2 段）→ 空中強（落下叩きつけ）」または「地上溜めを引き継いでワープ直後に解放」でテンポ・被弾安全性・モーション負荷を両立する。
   - 溜め/詠唱中の回避押下即キャンセル、全武器アセットへの `cancelPoint` 実設定、ロック敵手前停止、短い溜め保持（0.6〜1.0 秒）、ワープ連携チェイン猶予の適正延長（2.5〜3.5 秒）。
   - `CharacterFeature` の戦術ロール拡張、`TargetFilter` の対象 `ActState`/使用属性対応、騎士基準の飛翔体接近検知、死蔵 `ReactionTrigger` の緊急割り込み復活。また、シスター側の待機役割は現行の `MpRecover`（魔力回復専念）を維持しつつ、敵・集団戦側の `MissionAttackSlots3D` を **`targetingLimit`×`CharacterRank` のお控え／遠慮（様子見・回り込み・別標的分散・殴り返し・ボス/指揮官優先）**へ刷新する。
   - 弾丸は 3D 視認性に合う **1 段子弾（特に `OnHit`/`OnHitDestroy`＝`hitLost`）・設置型持続エリア（`STOP`＝火柱/継続ヒール陣）・`RAIN`** に絞って解禁。

#### Layer 3：「大空洞」を埋める即戦力ピース（AI 設計・Core 死蔵資産＋経済シンクの整備）
1. **探索・再訪の空洞を埋める**:
   - Core 実装済みの [`BacktrackRewardManager`](../../../Assets/MyAsset/Core/World/Backtrack/BacktrackRewardManager.cs) / [`BacktrackMapMarker`](../../../Assets/MyAsset/Core/World/Backtrack/BacktrackMapMarker.cs) を [`ExpeditionWorldMap3D`](../../../Assets/MyAsset/Runtime/UI/ExpeditionWorldMap3D.cs) に接続し、新能力・新属性・新召喚獲得時に過去区画の未回収を自動再評価＆地図表示する。
   - Core 実装済みの [`ElementalGateLogic`](../../../Assets/MyAsset/Core/World/Gate/ElementalGateLogic.cs) を 3D 環境ヒットへ接続し、火炎瓶・炎コア・シスター魔法で開く属性パズル扉を導入する。
   - 実装済み未配置の [`Elevator3D`](../../../Assets/MyAsset/Runtime/World/Elevator3D.cs) を本編区画へ配置し、4 区画地域の立体ショートカット循環を作る。さらに召喚魔物の種族特性（工兵の爆破・架橋等）を探索キーへ結びつける。
2. **戦闘手触り・フィードバックの空洞を埋める**:
   - 発火済みの `OnGuardEvent` に Core 実装済みの [`GuardFeedbackData`](../../../Assets/MyAsset/Core/Guard/GuardFeedbackData.cs)（短ヒットストップ・シェイク・SE・VFX）を接続。
   - 2D 試作（`5dc9fc85`）にあった `DamagePopup` を `ExpeditionHud3D._reactionLayer` で軽量復活し、`SituationalBonus`（Counter 1.3x / Backstab 1.25x / Stagger 1.2x）も可視化。
   - Core 実装済みの [`CooldownRewardFeedback`](../../../Assets/MyAsset/Core/AI/Cooldown/CooldownRewardFeedback.cs) 相当（FREE フラッシュ＆完了チャイム）を連携 HUD/SE に繋ぐ。
3. **シスター戦術×集団戦の断絶とオンボーディング空洞を埋める**:
   - Core 実装済みの [`AITemplateManager`](../../../Assets/MyAsset/Core/AI/Templates/AITemplateManager.cs)（1 手 `Revert` 付き）と [`AITemplateSuggester`](../../../Assets/MyAsset/Core/AI/Templates/AITemplateSuggester.cs)（状況別推薦）、およびワンボタン基本プリセット 4 種（旧スタンス相当）を戦術卓へ接続し、初心者の敷居を下げる。
   - [CompanionTactics3D.cs](../../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs) L742 の味方回復/支援解禁＋連携の召喚対象対応に加え、AI 設計由来の **「号令をトリガーにしたシスターの自動モード遷移」「シスターからの低優先度副官 `Broadcast` 号令」「カスタムルール成立時の連携 CT 短縮」** で 2 本の柱（シスター AI × 召喚集団戦）を 1 つのループに束ねる。
4. **成長・経済・やり込みの空洞を埋める**:
   - **武器強化（軽量式＋強化素材＆通貨シンク）を導入**: 武器 ID ごとの強化段階をセーブ保存し、共通の段階倍率式（触媒は既存の `_catalystScaling[]` も活用）で攻撃力・受け値等を伸ばす。これにより「序盤の個性的な武器も終盤まで使える」自由度を確保しつつ、現在空洞の「通貨の使い道」と「敵ドロップ／宝箱の `Material` 素材」の循環を一気に成立させる。
   - Core 実装済みの [`LevelUpLogic.RefundAllStatusPoints`](../../../Assets/MyAsset/Core/LevelUp/LevelUpLogic.cs)（+3 増殖バグ修正後）を戦闘準備/野営地 UI へ接続し、ビルド実験を回しやすくする。
   - Core 実装済みの [`BossRushLogic`](../../../Assets/MyAsset/Core/World/Challenge/BossRushLogic.cs) / [`SurvivalLogic`](../../../Assets/MyAsset/Core/World/Challenge/SurvivalLogic.cs) / [`BossArenaLogic`](../../../Assets/MyAsset/Core/AI/Boss/BossArenaLogic.cs) を野営地の遠征試練へ接続し、NG+ ボス召喚とシスター戦術を試すエンドコンテンツの受け皿を作る。
   - 現行 `ActionExecutionSystem` 遷移で低コストに実現できる「弱→強」の簡易分岐コンボを追加し、近接連撃の単調さを解消する。

#### Layer 4：由来を問わず「今は持ち込まない」境界線（要素過多の防波堤）
- プレイヤー独立魔法スロット・詠唱 9 種、2D プラットフォーム移動（壁蹴り・すり抜け床・二段ジャンプ・自由飛行）、全武器×全強化段の個別カーブ手作成、25 種汎用 `Dictionary` モディファイア基盤、全武器標準の空中溜め攻撃、無限再帰子弾・足場弾・20 秒溜め保持、1D 格ゲー型フェイントキャンセル、エンチャント 3 枠、10D 性格ベクトルは持ち込まず、**「騎士の武器×コア×強化×二段階防御」「シスターの戦術×連携×MP 経済」「NPC 縁結び召喚×号令」「探索→再訪→NG+ 試練」**のまとまりを守る。

---

## 9. システム改修の区切りとコンテンツ制作への移行方針

今回の監査で判明した通り、本プロジェクトはすでに基盤エンジニアリング・テスト・制作パイプラインが商用水準に達しており、システム数も大作級の規模を備えている。これ以上システムを増やし続けてもゲーム総合評価は伸びにくく、本当のボトルネックは「敵・ボス・NPC・地形・音・VFX・モーション」というコンテンツ＆プレイフィール層にある。

したがって、**本レビューで特定したシステム改修（致命的バグの是正・手書き 2D 中核の復元・Core 死蔵資産の接続）を一区切りとして完了させた後は、システム拡張を凍結し、本編コンテンツ（濃い第 1 章・敵バリエーション・NPC 縁結び・ボス・音/演出）の制作フェーズへ移行する**ことを方針とする。
