# System: EnemySystem
Section: 2 — AI・仲間・連携

3Dでは [観測から行動まで](AIDataFlow3D.md#観測から提案受理まで) と [通常敵の出現・再利用](../../Assets/MyAsset/Runtime/AI/OrdinaryEnemySpawner3D.cs) を使う。下の `AIBrain` による判定例は初期設計。敵を倒すと経験値・通貨・品物を得る流れは [撃破時の処理](#撃破時の処理) に引き継いだ。

## 責務
雑魚敵の配置、スポーン、AI行動、ドロップ管理。AICore基盤の3層判定の上で敵固有のロジックを実装。

## 履歴｜初期の出現制御と行動判定

### 依存
- 入力: AICore（AIBrain基盤・3層判定）、DataContainer、DamageSystem
- 出力: 敵の行動実行、撃破時のドロップ・経験値・通貨配布

### アーキテクチャ準拠
- AICore の3層判定ループ上で動作
- 敵の行動パターンはAIInfo（ScriptableObject）のAIMode配列で定義
- DamageScoreTrackerにより「最もダメージを与えてくる相手」をターゲットに選択

### コンポーネント構成
| コンポーネント | 責務 | MonoBehaviour? |
|--------------|------|---------------|
| EnemyController | 敵固有AI補助（巡回ルート等） | Yes |
| EnemySpawner | スポーンポイント管理・リスポーン | Yes |
| DropTable | 撃破時のドロップアイテム定義 | No (ScriptableObject) |
| LootDropper | ドロップアイテムのワールド生成 | Yes |
| OrdinaryEnemySpawner3D | プレハブ別に敵実体を再利用し、出現ごとに世代を更新 | Yes |

### スポーンシステム
```
EnemySpawner (シーン配置)
    ├── spawnPoints[]       : スポーン位置
    ├── enemyPrefab         : 敵プレハブ参照（Addressable）
    ├── maxActive           : 同時存在数上限
    ├── respawnDelay        : リスポーン間隔
    └── activateRange       : プレイヤーからの有効化距離
```

- プレイヤーがactivateRange外の場合は非アクティブ（処理節約）
- エリア再入場時にリスポーン（SavePoint休息でリセット）

### 敵AIの3層判定例
```
AIMode "通常":
  targetRules:
    [0] conditions: [DamageScore > 100]
        → targetSelects[0] = DamageScore降順 → 最もダメージを与えてくる相手
    [1] conditions: [Count(敵陣営) >= 1]
        → targetSelects[1] = Distance昇順 → 最寄りの敵を攻撃

  actionRules:
    [0] conditions: [Distance InRange(0, 3)]   → actions[0] = "近距離攻撃"
    [1] conditions: [Distance InRange(3, 8)]   → actions[1] = "接近"
    [2] conditions: [SelfHpRatio < 20]         → actions[2] = "逃走"

  defaultActionIndex: 3 → actions[3] = "巡回"
```

## 撃破時の処理

3Dの敵では `DefeatExperience3D` に経験値と通貨の下限・上限を設定する。通貨は上下限を含む整数から抽選する。下限は0以上とし、上限が下限以下なら下限の固定報酬になる。騎士・同行者・遠征召喚による敵の撃破を登録世代ごとに一度だけ処理し、通貨は騎士の死亡状況や経験値上限によらず共有残高に加える。撃破の処理中にセーブスロットを読み込んだ場合は復元された残高を使い、読み込み前の撃破分の通貨通知を省く。[敵の報酬設定](../../Assets/MyAsset/Runtime/World/DefeatExperience3D.cs)・[3Dの撃破処理](../../Assets/MyAsset/Runtime/Character/PlayerProgression3D.cs)

同じコンポーネントの `Item Drops` に、品目ID、カテゴリ、スタック上限、出現率（0〜1）、正の個数範囲を行ごとに設定する。出現抽選に当たった行は、上下限を含む整数の個数を別に抽選する。当たった品は敵の足元にまとめて置く。騎士が拾うと所持品に入った数だけ移り、入り切らなかった品は区画に残る。未取得の品は区画のアンロードやスロットの再読込で消え、拾った品と加算済みの通貨は遠征の保存対象になる。[ドロップ抽選](../../Assets/MyAsset/Core/AI/Enemy/DropTable.cs)・[3D拾得](../../Assets/MyAsset/Runtime/Character/WorldItemPickup3D.cs)

遠征モックの坑道の番人は、撃破すると足元に回復薬を1個落とす。既存の補給宝箱や消耗品ベルトと同じ品目IDを使う。[遠征モック](../../Assets/Scenes/ExpeditionMock3DScene.unity)

```
敵HP <= 0 → GameManager.Events.OnCharacterDeath
    ↓
1. 経験値配布 → OnExpGained(killerHash, expAmount)
2. 通貨ドロップ → OnCurrencyChanged(amount)
3. アイテムドロップ → DropTableEvaluator.RollItem() → WorldItemPickup3D.Spawn()
4. 死亡演出（フィードバック）
5. 一般敵は生成元の OrdinaryEnemySpawner3D に戻す。区画解放時はプールも破棄する。
6. SoAコンテナから Remove(hash)
```

## ドロップテーブル
```csharp
// ScriptableObject
public class DropTable : ScriptableObject
{
    public int expReward;
    public int currencyMin;
    public int currencyMax;
    public DropEntry[] drops;
}

public struct DropEntry
{
    public ItemId itemId;
    public float dropRate;    // 0.0-1.0
    public int minCount;
    public int maxCount;
}
```

### 乱数列を渡す抽選処理

`DropTableEvaluator.Evaluate` は先頭の乱数を通貨に使い、残りを品目行に順に対応させる。各品目行は、対応する `[0, 1)` の乱数がその行の当選率を下回ったときに当選する。行ごとに当落を判定するため、1回の撃破で複数行が当選することがある。当選範囲を指定個数の数だけ等分し、最小・最大の両方を含む個数に変換する。乱数がない品目行は抽選を省略し、通貨の乱数がない場合は設定された下限を使う。 [抽選処理](../../Assets/MyAsset/Core/AI/Enemy/DropTable.cs)

## インタフェース
- `GameManager.Events.OnCharacterDeath` → 撃破処理トリガー
- `GameManager.Events.OnExpGained` → LevelUpSystem が受信
- `GameManager.Events.OnCurrencyChanged` → CurrencySystem が受信
- `GameManager.Events.OnItemAcquired` → InventorySystem が受信
- `SaveSystem.OnRest` → EnemySpawner がリスポーン実行

## 3Dの討伐クエスト

Quest Machineの条件ノードに `ExpeditionDefeatQuestCondition` を追加し、作者が決める対象IDを設定する。同じ区画の `ExpeditionQuestDefeatSubject3D` に、クエスト・ジャーナル・ノードID・対象IDと、倒す3D敵の実体・分類を指定する。条件が有効になった試行で敵の登録世代を確定し、同じ世代の実際の死亡だけで条件が成立する。

討伐条件は先行ノードの完了で有効になった場合も、同じクエストのノード状態通知で対象を取得する。現在の実配置に汎用 `EnemyDefeated` を条件にする3D討伐クエストはなく、3Dでは個体の登録世代を照合する専用条件を使う。試行開始時に登録済みの対象が既に死亡していると確認した場合は、後続の別世代をその試行の討伐として扱わない。

ジャーナルは成立済みの条件をスロットに保存する。未決着の条件を読み直すと、その区画で生きている対象の登録世代を取得する。保存前の個体や別区画の敵から届いた死亡通知で、再開した試行の進捗は変わらない。[対象の照合](../../Assets/Integration/ExpeditionQuestDefeatSubject3D.cs)・[クエスト条件](../../Assets/Integration/ExpeditionDefeatQuestCondition.cs)

## 機能分解
| 機能名 | 説明 | テスト種別 | 優先度 |
|--------|------|-----------|--------|
| Enemy_AIBehavior | AICore上の敵固有3層判定実行 | EditMode | High |
| Enemy_SpawnManagement | 配置・リスポーン・有効化距離判定 | EditMode | High |
| Enemy_DropSystem | ドロップテーブルに基づくアイテム・通貨・経験値生成 | EditMode | High |
| Enemy_RewardDistribution | 撃破時のリワード配布（経験値・通貨・アイテム） | EditMode | Medium |
| Enemy_PatrolBehavior | Patrol用の巡回ルート移動 | EditMode | Medium |
| OrdinaryEnemySpawner3DPlayTests | 敵の世代とプールの解放 | PlayMode | Medium |

## 設計メモ
- 雑魚敵数種のみ。ボスAIはSection3のBossSystem
- 敵のAIMode定義はAIInfo（ScriptableObject）で設定
- SavePoint休息でリスポーンするが、ボスは除外（Section3）
- 撃破者の照合・経験値・通貨・実際のドロップは PlayerProgression3D に集約する。旧整数プールと個別の報酬通知は #677 で撤去した。
