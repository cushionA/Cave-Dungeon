# System: TotalWarPurification（総力戦・魔物溜まりの浄化戦）
Section: 3 — 世界の広がり（#705）

## 責務
最大 12〜16 体の召喚部隊 vs 敵 20〜32 体規模の総力戦（魔物溜まり）において、単なる「敵全滅戦」を廃止し、**重要目標の達成（発生源破壊／浄化完了／敵指揮官撃破）と同時に敵軍の統率崩壊（残党の自動霧散・撤退、掃討時間 原則 0 秒）** で決着する 3D 遭遇進行とバランス検証基準を定義する。

## コア設計方針（アクションと部隊指揮の黄金律）

- **全滅戦の廃止**: 敵 32 体の残党掃除は終盤の作業化と騎士アクションの希薄化を招くため、重要目標の達成で即座に勝利を確定し、残存する一般敵を統率崩壊で自動霧散させる。
- **骸骨騎士（決定打を打つ）**: 部隊が作った隙や突破口に対し、ジャストガード・崩し・高火力連携で敵精鋭・敵指揮官・奥の発生源を仕留める。
- **召喚部隊（7 ロールで状況を作る）**:
  - `Vanguard`（盾・足止め）: 狭い通路（チョークポイント）の封鎖・戦線維持
  - `Marksman`（遠距離・対高台）: 高台の敵弓兵・飛行敵の排除
  - `Disruptor`（崩し・状態異常）: 敵精鋭・大型敵のアーマー破壊と隙作り
  - `Trickster`（撹乱・陽動）: 敵増援やターゲットを分散させ、戦線の圧力を下げる
  - `Support`（支援・補助）: 劣勢・危機戦線の延命とバフ
  - `Exploration`（探索・ギミック）: 封鎖門の開放、罠の起動、ショートカット開通
  - `Apex`（切り札）: 崩壊寸前の戦線立て直し、または発生源への強行突破口形成
- **シスター（戦局の軸）**: プレイヤーの AI 設定に応じて「前線維持（回復・バフ）」または「中央広場の浄化ギミック担当」として機能する。

## 勝利条件と 4 フェーズ進行

### 勝利条件（`TotalWarVictoryKind`）

| 勝利条件 | 達成条件 | 達成時の処理 |
|---|---|---|
| `SourceDestroyed` | 奥の発生源（`sourceActor`）の破壊 | 即座に勝利確定＋敵軍統率崩壊（残党全霧散） |
| `PurificationCompleted` | 浄化進捗が 100% に到達（敵侵入時は一時停止） | 即座に勝利確定＋敵軍統率崩壊（残党全霧散） |
| `CommanderDefeated` | 敵指揮官（`commanderActor`）の撃破 | 即座に勝利確定＋敵軍統率崩壊（残党全霧散） |
| `SourceOrPurification` | 発生源破壊または浄化完了のいずれか（浄化戦の標準） | 先に達成した方で勝利確定＋敵軍統率崩壊 |

### 4 フェーズ進行（`TotalWarPhase`）

```mermaid
flowchart LR
    Formation["1. Formation（戦線形成）"] --> Pressure["2. Pressure（圧力増加）"]
    Pressure --> Breakthrough["3. Breakthrough（反撃と突破）"]
    Breakthrough --> Routed["4. Routed（統率崩壊決着・掃討0秒）"]
    Formation -. "発生源破壊／指揮官撃破" .-> Routed
    Pressure -. "発生源破壊／指揮官撃破" .-> Routed
```

1. **Formation（戦線形成）**: 2〜3 本の狭路へ「ここを守れ」で盾・遠距離を配置し、シスターが中央広場で浄化を開始する。
2. **Pressure（圧力増加）**: 経過時間（既定 8 秒）または浄化率（既定 35%）到達で突入。敵の精鋭・指揮官が前衛を崩しにかかるため、騎士が急行してジャストガード等で迎撃する。
3. **Breakthrough（反撃と突破）**: 敵精鋭の撃破または浄化率（既定 65%）到達で突入。進路を開き「集中攻撃」で奥の発生源へ畳み掛ける。
4. **Routed（統率崩壊決着）**: 目標達成と同時に敵軍の統率が崩壊し、`EncounterCombat3D.RoutEnemiesOfFaction(CharacterBelong.Enemy)` および `routableEnemiesRoot` 配下の残党が即時霧散する。

## 最初のプロトタイプ「魔物溜まりの浄化戦」の構造要件

`TotalWarStageBlueprint` で以下のレイアウト要件を検証する（単調な四角いアリーナを禁止）：
- 狭い通路（チョークポイント）: **2〜3 本**
- **中央広場**（浄化地点 `purificationAnchor`）
- **高台**（遠距離・対高台ロールの活躍場）
- **奥の発生源**（`sourceActor`）
- 推奨規模: 味方最大 **16 体**、敵最大 **32 体**

## コンポーネント構成とデータフロー

| コンポーネント | 層 | 責務 |
|---|---|---|
| [`TotalWarPurificationLogic`](../../Assets/MyAsset/Core/World/Challenge/TotalWarPurificationModel.cs) | `Game.Core` | 4 フェーズ進行、浄化妨害一時停止、4 種の勝利条件判定、統率崩壊トリガ |
| [`TotalWarStageBlueprint`](../../Assets/MyAsset/Core/World/Challenge/TotalWarPurificationModel.cs) | `Game.Core` | プロトタイプステージの構造要件検証 |
| [`TotalWarBalanceEvaluator`](../../Assets/MyAsset/Core/World/Challenge/TotalWarPurificationModel.cs) | `Game.Core` | 3 条件テストの決定論的バランス評価 |
| [`TotalWarPurificationEncounter3D`](../../Assets/MyAsset/Runtime/World/TotalWarPurificationEncounter3D.cs) | `Game.Runtime` | `EncounterSession3D` 派生。3D 目標監視・浄化圏判定・勝利時の残党即時霧散・再挑戦時の配置復元 |
| [`EncounterCombat3D`](../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) | `Game.Runtime` | `RoutEnemiesOfFaction`（敵陣営の命令解除＋残党即時霧散）と `HasLiveEnemyWithin`（浄化圏侵入判定） |

## ゲームバランス「3 条件テスト」と検証

以下の 3 条件で勝率・損耗数・掃討時間を比較し、騎士アクションと部隊指揮の双方が必須であることを保証する：

| 条件 | 期待結果 | 確認内容 |
|---|---|---|
| 号令なし（`ActionOnly`） | **敗北** | 複数狭路を守りきれず戦線が崩壊し、部隊指揮が必須であることを確認 |
| アクションなし（`OrdersOnly`） | **敗北** | 圧力フェーズの敵精鋭を止められず崩壊し、騎士アクションが必須であることを確認 |
| 両方使用（`Combined`） | **勝利** | 戦線を維持しつつ目標を達成し、統率崩壊により残党掃討時間 `0 秒` で決着することを確認 |

- EditMode テスト: [`TotalWarPurificationModelTests.cs`](../../Assets/Tests/EditMode/TotalWarPurificationModelTests.cs)
- PlayMode テスト: [`TotalWarPurificationEncounter3DPlayTests.cs`](../../Assets/Tests/PlayMode/TotalWarPurificationEncounter3DPlayTests.cs)
- 関連仕様: [召喚 7 ロール体系](SummonSystem.md)・[3D の戦闘・個体 AI・指揮のデータフロー](AIDataFlow3D.md)・[GDD](../game-design.md)
