# System: GateSystem
Section: 2 — AI・仲間・連携

3Dで通行条件を設定するときは [一時能力ゲート](#3d遠征の一時能力ゲート) を使う。装備や恒久能力で以前の通路を開ける。以下のゲートの分類と保存例は初期設計で、[属性扉](ElementalGate.md) と [再訪先の自動表示](BacktrackReward.md) は個別に接続を検討する。

`CharacterMotor3DTestScene` の任意通路では、既存の `GlideFloat` を開通条件の例に使う。装備と恒久報酬のどちらからでも開通し、習得後は装備を外しても開通する。この試験は移動アクションを追加しない。

## 責務
エリア間の進行を制御するゲートの管理。エリアクリアゲート、能力ゲート、アイテムゲートの開閉を統括する。

## 依存
- 入力: MapSystem（エリア情報）、SaveSystem（ゲート状態永続化）、InventorySystem（アイテム所持確認）
- 出力: ゲート開閉状態、エリア通行可否

## コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| GateController | 個別ゲートの開閉制御 | Yes |
| GateRegistry | 全ゲート状態の一元管理 | No |
| GateConditionChecker | ゲート開放条件の判定 | No |

## ゲートの種類

| 種類 | 開放条件 | 例 |
|------|---------|-----|
| **ClearGate** | エリアのボスやイベントクリア | ボス撃破でエリア2へ |
| **AbilityGate** | 特定能力の獲得 | 試験用の通行能力を得ると通路が開く |
| **KeyGate** | 特定アイテム所持 | 鍵で扉を開ける |

## ゲートデータ
```csharp
public enum GateType : byte
{
    Clear,      // エリアクリア必要
    Ability,    // 特定能力必要
    Key,        // 特定アイテム必要
}

// ScriptableObject
public class GateDefinition : ScriptableObject
{
    public string gateId;           // 一意識別子
    public GateType gateType;
    public AbilityFlag requiredAbility; // AbilityGateの場合
    public string requiredItemId;   // KeyGateの場合
    public string requiredClearFlag; // ClearGateの場合
    public bool isPermanent;        // 一度開けたら永続か
}
```

## GateController（シーン配置）
```
GateController (シーン配置)
    ├── gateDefinition : GateDefinition (ScriptableObject)
    ├── closedCollider : 通行を塞ぐコライダー
    ├── openedVisual   : 開放後のビジュアル
    ├── closedVisual   : 閉鎖中のビジュアル
    └── gateHint       : 「○○が必要」ヒント表示
```

### 開閉フロー
```
GateController.CheckOpen()
    ↓
GateConditionChecker.Evaluate(gateDefinition)
    ├── ClearGate: グローバルフラグ確認
    ├── AbilityGate: プレイヤーのAbilityFlag確認
    └── KeyGate: InventorySystem にアイテム確認
    ↓
条件成立:
    → closedCollider 無効化
    → closedVisual → openedVisual 切替
    → GateRegistry に開放記録
    → isPermanent ならセーブデータに永続化
    ↓
未成立:
    → gateHint 表示（「通行能力が必要」等）
```

## 3D遠征の一時能力ゲート

`AbilityGate3D` に騎士、このシーンの通路を塞ぐ非Triggerの `BoxCollider`、単一の `AbilityFlag` を指定する。起動時と固定更新で、同じ3D物理シーンにいる登録済みの騎士の現在能力を `GateConditionChecker` へ渡す。装備と恒久能力を合成した現在値が条件を満たす間はコライダーを無効にし、条件が失われたときに騎士が通過中であれば、カプセルが箱と重ならなくなるまで開いたままにする。エリア再訪時も現在の個体と能力から評価し、ゲートの無効化時は閉鎖状態に戻す。

装備中に同じ能力が騎士の素体へ付与された場合、装備を外してもその登録世代では能力が残る。騎士が同じ登録世代で区画を再訪すると、ゲートはその能力で再評価する。

一時能力ゲートでは開通状態を記録しない。恒久能力の取得元・保存、移動技、永続ゲート、表示とヒントはそれぞれ別の接続で扱う。

## GateRegistry
```csharp
public class GateRegistry
{
    // グローバルフラグとして管理
    private Dictionary<string, bool> _gateStates;

    public bool IsOpen(string gateId);
    public void Open(string gateId);
    public void SaveState(ISaveWriter writer);
    public void LoadState(ISaveReader reader);
}
```

- マップローカルフラグとグローバルフラグの分離はフラグ管理システムに従う
- 永続ゲート（ボスクリア等）はグローバルフラグ
- 一時ゲート（スイッチ操作等）はマップローカルフラグ

## バックトラック設計
ゲートは**メトロイドヴァニアのバックトラック**の中心要素:
- 初訪問時: AbilityGateが閉じている → 新能力入手後に再訪
- 再訪時: ゲートが開けられる → 隠しアイテム・ショートカット発見
- マップ上にゲート位置をアイコン表示（未開放: 赤、開放: 緑）

## インタフェース
- `GameManager.Events.OnBossDefeated` → ClearGate 開放チェック
- `GameManager.Events.OnAbilityAcquired` → AbilityGate 再チェック
- `SaveSystem` → GateRegistry の永続化
- `MapSystem` → ゲート位置のミニマップ表示

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Gate_ConditionCheck | ゲートタイプ別の開放条件判定 | EditMode | High |
| Gate_OpenClose | ゲートの開閉処理（コライダー・ビジュアル切替） | EditMode | High |
| Gate_Registry | 全ゲート状態の管理・永続化 | EditMode | High |
| Gate_HintDisplay | 未開放ゲートのヒント表示 | EditMode | Medium |
| Gate_MapIntegration | ミニマップ・全体マップへのゲート表示 | EditMode | Medium |

## 設計メモ
- GateControllerはシーン配置。ステージデザインでゲート位置を決定
- Section3のElementalGateはGateTypeに属性条件を追加する形で拡張可能
- ゲートヒントはメトロイドヴァニアの探索誘導として重要（「ここは後で来る場所」を示唆）
- ISaveable実装でセーブシステムと連携
