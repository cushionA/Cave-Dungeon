# System: AIRuleBuilder
Section: 2 — AI・仲間・連携

3D遠征では [シスターの戦術画面](../ui/CompanionAISettings.md) で条件と優先順位を編集する。画面の項目と保存した設定の反映は [設定の試験](../../Assets/Tests/PlayMode/CompanionAISettings3DPlayTests.cs) で確認する。後半の画面案とシステムプリセットの報酬案は初期の構想。

## 責務
プレイヤーがシスターの行動条件と優先順位をカスタマイズするシステム。召喚魔物は種ごとの行動と戦場の簡易指揮で運用する。
複数モードの作成、モード内ルール編集、モード間の自動切替条件設定、手動切替ショートカットを提供する。
ゲームのコアバリュー「仲間AIカスタム」の中心システム。

## 依存
- 入力: CompanionAI_Basic（適用先）、AICore（ConditionEvaluator, TargetSelector）、InputSystem（ショートカット入力）
- 出力: CompanionAIConfig → 仲間AIの動作定義

---

## 全体構造

[戦術の設定](../../Assets/MyAsset/Core/AI/RuleBuilder/RuleEditorLogic.cs)は `CompanionAIConfig` にまとめる。戦術は最大4モード。現在の戦術と保存したプリセットを[遠征スロット](../../Assets/MyAsset/Core/AI/RuleBuilder/ExpeditionCompanionAISettings.cs)ごとに保持する。

| 設定 | 使い方 |
|---|---|
| `modes` | [各モード](../../Assets/MyAsset/Core/AI/Core/AIMode.cs)は標的ルールと選択方法、行動ルールと行動候補を持つ。基本行動も `actions` の要素を `defaultActionIndex` で指す。条件がある場合だけ使える行動は基本行動にしない。 |
| `modeTransitionRules` | 遷移元、遷移先、条件を優先順に並べる。 |
| `shortcutModeBindings` | 移動方向に手動で選ぶモードを割り当てる。 |
| `manualOverrideTimeoutSeconds` | 手動指定を優先するゲーム内秒数。未指定時は5秒。 |

## 汎用行動データ（ActionSlot）

[シスターの行動選択](../../Assets/MyAsset/Runtime/UI/CompanionAISettingsController.Dialogs.ActionPicker.cs)には次の4タブがある。騎士の「ターゲット指示」などの号令は[遠征メニュー](UISystem_Basic.md#遠征メニュー)で設定する。

| タブ | ActionExecType | 保存する行動 |
|---|---|---|
| 攻撃 | Attack | 技カタログの `AttackInfo.PersistentId` を `actionDefinitionId` に、選択時の添字を `paramId` に設定する。 |
| 詠唱/発射 | Cast | 攻撃と同じカタログから詠唱・発射に分類した技を選び、同じ形式で参照する。 |
| 即時行動 | Instant | `InstantAction.Dodge`。旧戦術の爆発物への射撃・レバー操作・アイテム使用は次のルールへ進む。 |
| 継続行動 | Sustained | 追従、接近、ガード、待機などの種類と持続時間を指定する。待機の番号は加護にかかわらず `SustainedAction.Idle`。 |

### 行動の解放システム

[シスターの加護](SisterProgression.md)がLv.2になると、既存の「何もしない」が「祈る」に変わる。遠征で選べる攻撃と魔法はシスター自身の `AvailableAttacks` から読む。行動の[解放台帳](../../Assets/MyAsset/Runtime/UI/CompanionAISettingsController.Dialogs.cs)が設定されていれば、種類と `paramId` で解放済みかを判定する。

今後の「被弾時 → 敵の背後へ → ワープ」では、好感度・物語で条件と行き先、加護で移動方法の「ワープ」を解放する。各解放時期は未定。

---

## モード切替

### 自動切替（条件ベース）

[遷移ルール](../../Assets/MyAsset/Core/AI/Core/ModeController.cs)の `sourceModeIndex` は遷移元で、−1なら全モードから評価できる。[判定処理](../../Assets/MyAsset/Core/AI/Core/RuleModeDecider.cs)は対象になるルールを上から読み、条件がすべて成立した最初の行で止まる。遷移先が現在のモードか欠番なら後続行も調べない。切り替えの提案がなければ現在のモードを保つ。

### 手動切替（ショートカット）

現行3Dでは[号令の長押しを離したときの移動方向](../ui/CompanionAISettings.md)で、戦術に保存したモードを指定する。右スティックや矢印キーなどで隊・号令を選択中は、離すと指揮の選択だけを確定する。次の図は連携ボタンを使う初期案。

```
ショートカットキー割当（最大4つ）:
  方向キー上 + 連携ボタン → mode[0]
  方向キー右 + 連携ボタン → mode[1]
  方向キー下 + 連携ボタン → mode[2]
  方向キー左 + 連携ボタン → mode[3]
```

### 優先度

[モード変更の優先順](../../Assets/MyAsset/Core/AI/Core/ModeProposal.cs)は強制、手動、号令、自律の順。[シスターの戦術実行](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs)は切り替え可能な時点で反映する。手動指定の期限は入力を受け付けた時から数える。期限を過ぎると保留中の手動指定は失効する。すでに切り替えたモードは次の有効な提案まで維持する。[切り替えと中断の試験](../../Assets/Tests/PlayMode/CompanionController3DPlayTests.cs)

## ルール構築UI（概念）

下図は初期案。[現在の行動選択](../ui/CompanionAISettings.md#シスターが選べる行動)でシスターに設定できる即時行動は回避のみ。連携ワープは騎士が「装備」で選ぶ技で、戦術の行動候補には含めない。

```
┌─── 仲間AIカスタム ───────────────────────────┐
│                                               │
│ [モード1: 攻撃特化] [モード2: 回復] [+追加]    │
│ ──────────────────────────────────────────── │
│                                               │
│ ◆ ターゲットルール                             │
│  [ルール1] もし: [累積ダメージ] [100以上]      │
│    → ターゲット: [ダメージスコア最大の敵]       │
│  [ルール2] もし: [敵がいる]                    │
│    → ターゲット: [最寄りの敵]                   │
│                                               │
│ ◆ 行動ルール                                  │
│  [ルール1] もし: [距離3以内]                   │
│    → 行動: [通常攻撃]                          │
│  [ルール2] もし: [距離3〜8]                    │
│    → 行動: [ファイアボール] 🔮                  │
│  [デフォルト]: [ターゲットに接近]               │
│                                               │
│ ──────────────────────────────────────────── │
│ ◆ モード切替条件                               │
│  [条件1] 味方HP30%以下 → モード2: 回復         │
│  [ショートカット] ↑+連携 → モード1             │
│                                               │
│ [プリセット保存] [プリセット読込]               │
└───────────────────────────────────────────────┘
```

行動選択時:
```
┌─── 行動を選択 ──────────────┐
│ ◆ 基本                      │
│   待機                       │
│   プレイヤー追従              │
│   ターゲットに接近            │
│   距離を取る                  │
│   逃走                       │
│   ガード                     │
│   回避                       │
│   通常攻撃                   │
│                              │
│ ◆ 魔法                      │
│   🔮 ファイアボール          │
│   🔮 ヒール                  │
│   🔮 バリア                  │
│                              │
│ ◆ 拡張（入手済み）           │
│   📜 プレイヤーワープ        │
│   📜 挟撃移動               │
│   📜 盾展開            [NEW] │
│                              │
│ ◆ 連携スキル                 │
│   ⚡ ワープ連携              │
│   ⚡ 盾連携                  │
└──────────────────────────────┘
```

行動選択後、Sustained行動の場合は持続時間を設定できる:
```
┌─── 行動パラメータ設定 ─────────┐
│ 行動: ガード                    │
│                                 │
│ 持続時間: [===●====] 5.0秒     │
│  ※ 0にすると次の行動判定まで持続 │
│                                 │
│ [詳細設定]                      │
│  カウンター: [被弾時] → [敵の背後へ] → [ワープ] │
└─────────────────────────────────┘
```

- **持続時間 > 0**: 指定秒数で自動終了 → 次の行動判定へ
- **持続時間 = 0**: 行動ルールの再評価で別行動が選ばれるまで持続（無期限）
- Sustained以外（Attack, Cast, Instant, Broadcast）は持続時間設定なし

---

## プリセットシステム

3D遠征では[モード単体](../../Assets/MyAsset/Core/AI/RuleBuilder/ModePresetRegistry.cs)を40件、[戦術全体](../../Assets/MyAsset/Core/AI/RuleBuilder/TacticalPresetRegistry.cs)を20件まで保存できる。参照するモードを上書きすると戦術側にも反映される。[編集と反映](../ui/CompanionAISettings.md#遠征での編集と反映)

### 履歴｜システムプリセットを報酬にする案

```csharp
/// <summary>
/// 仲間AIカスタム設定の保存単位。
/// </summary>
public class CompanionAIPreset : ScriptableObject
{
    public string presetName;
    public string description;

    // モード定義
    public AIMode[] modes;
    public ModeTransitionRule[] transitions;
    public int defaultModeIndex;

    // メタ情報
    public bool isSystemPreset;  // システム提供かカスタムか
}
```

| 種別 | 入手方法 | 内容 |
|------|---------|------|
| **システムプリセット** | 探索・ボス撃破・NPC会話 | 完成済みの行動パターン + 新ActionType解放 |
| **カスタムプリセット** | プレイヤーが保存 | 自由編集したカスタム設定（最大20枠） |

システムプリセットは**二重の報酬**:
1. そのまま使える完成済みパターン（カジュアル層）
2. 新ActionTypeが解放されて自分のカスタムに組み込める（やり込み層）

---

## 履歴｜初期のコンポーネント構成

| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| RuleEditorLogic | モード/ルール/行動の追加・削除・並べ替え | No |
| ActionSlotBuilder | ActionSlot構築（行動タイプ選択→パラメータ設定） | No |
| ActionTypeRegistry | 解放済みActionTypeの管理 | No |
| ModeTransitionEditor | モード切替条件の編集 | No |
| ShortcutBindingEditor | ショートカット割当の編集 | No |
| PresetManager | プリセットの保存・読込・システムプリセット管理 | No |
| RuleValidator | ルールの妥当性チェック（到達不可能ルール警告等） | No |
| ConfigApplier | CompanionAIConfig → CompanionAIのAIModeに適用 | No |

---

## 行動実行の流れ

[CompanionController3D](../../Assets/MyAsset/Runtime/AI/CompanionController3D.cs) が [CompanionTactics3D](../../Assets/MyAsset/Runtime/AI/CompanionTactics3D.cs) に戦術の評価を渡す。モードが決まると、[JudgmentLoop](../../Assets/MyAsset/Core/AI/Core/JudgmentLoop.cs) が標的と行動をそれぞれの判定間隔で選ぶ。行動ルールは優先順に条件・発動確率・実行可否を調べる。選べる行動がなければ有効な基本行動を試す。実行時は `ActionSlot` を [ActionCommand](../../Assets/MyAsset/Core/Actions/ActionCommand.cs) に変換し、シスターが対応する行動だけを受け付ける。

## 履歴｜初期のインタフェース
- `CompanionAI_Basic.ApplyConfig(CompanionAIConfig)` → 設定適用
- `InputSystem` → ショートカット入力でモード手動切替
- `SaveSystem` → プリセット永続化
- `ActionTypeRegistry.Unlock(ActionType)` → 新行動解放
- `GameManager.Events.OnPresetAcquired` → システムプリセット入手通知

### 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| AIRule_ActionSlot | 汎用ActionSlotの構築・実行分岐 | EditMode | High |
| AIRule_ModeEditor | モード作成・ルール編集・行動配置 | EditMode | High |
| AIRule_ModeTransition | モード自動切替条件の評価 | EditMode | High |
| AIRule_ManualOverride | ショートカット手動切替・タイムアウト復帰 | EditMode | High |
| AIRule_ActionTypeRegistry | 行動タイプの解放管理 | EditMode | Medium |
| AIRule_Validation | ルール矛盾検出・到達不可能ルール警告 | EditMode | Medium |
| AIRule_PresetManager | プリセット保存・読込・システムプリセット管理 | EditMode | Medium |
| AIRule_ConfigApply | CompanionAIConfig → CompanionAIのAIModeに適用 | EditMode | Medium |

### 設計メモ
- ゲームのコアバリュー。行動タイプの汎用構造でカスタムの深さを確保
- 行動タイプ解放がメトロイドヴァニアの探索報酬と結合（新能力→新戦術）
- システムプリセットは二重報酬: そのまま使える + 新ActionType解放
- 条件はAIConditionType、ターゲットはAITargetSelect — AICore基盤を完全再利用
- モード最大4つ = ショートカットキー4方向と対応
- プリセットはカスタム最大20枠、セーブデータに含む
