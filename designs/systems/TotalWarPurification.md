# System: TotalWarPurification（総力戦・魔物溜まりの浄化戦）
Section: 3 — 世界の広がり（#705）

## 責務
総力戦（魔物溜まり）で、**重要目標の達成（発生源破壊／浄化完了／敵指揮官撃破）と同時に敵軍の統率崩壊（残党の自動霧散・撤退、掃討時間 原則 0 秒）** で決着する 3D 遭遇進行とバランス検証基準を定義する。

## 暁鐘遠征の南門

[野営地](../../Assets/Scenes/LongExpedition3D.unity)の南側にある任意の遭遇。北側の72区画の進行、セーブの前提フラグ、遠征モックの編成枠は変更しない。暁鐘専用の[編成ルール](../../Assets/MyAsset/Data/LongExpedition/DawnSquadRules.asset)は[加護](SisterProgression.md)で総コスト16〜40。工兵は1、坑道の番人は2。魔法陣の守備と核への集中攻撃を別の隊に指示できる。ロックオンだけで守備を解除しない。

| 位置（ワールド X, Z、単位 m） | 選択と結果 |
|---|---|
| 南門 (0, −25) | 開戦。門を北へ抜けて Z が −24 を超えると撤退。再入場で敵と魔法陣を初期化する。 |
| 自陣奥 (0, −32) | 半径4 mの魔法陣は最初から有効。開戦ラインから陣の手前まで3 m、中心まで7 m。「ここを守れ」で工兵を先に配置できる。 |
| 中央広場 | 敵の別働隊が自陣へ向かう。迎え撃つか、「集合」で部隊を連れて側面から核を急襲する。 |
| 東の坂から高台 (10, −56) | 床高2.4 m。核を射撃できる。対岸 (10, −65) の射手からも狙われる。 |
| 西の坂から核 (0, −63) | 正面の防壁を回り込み近接攻撃に持ち込む。破壊と同時に生き残った敵は霧散する。 |

部隊の[集中攻撃](AIDataFlow3D.md)は、ロックオンした敵や核に対して発令できる。ロックしていないときは照準で選ぶ。高台から核を指定した場合、射程内で射線の通る味方はその場から攻撃し、届かない味方は西の坂を目指す。「ここを守れ」に続けて発令すれば、同じ部隊の守備任務も解除される。ロックオンだけでは任務は変わらない。

[南門の制御](../../Assets/MyAsset/Runtime/World/DawnPurificationCourt3D.cs)が魔法陣と増援を管理する。敵だけが陣内にいる時間が連続8秒に達すると封印が破れ、最初の2体が出る。以降4秒ごとに2体ずつ、1試行で最大14体。初期の突撃隊5体と射手1体を合わせて最大20体と核になる。陣内で味方が持ちこたえれば崩壊までの計時は戻る。崩壊後は敵を排除して味方が陣内に立つと再封印される。既に出た敵は残り、増援枠は回復しない。秒数と人数は試遊用の初期設定。

勝利条件は `SourceDestroyed`。魔法陣は無人でも敵に占拠されるまで機能し、封印が破れたままでも核の破壊で勝利できる。共通部品の浄化完了ルートはこのシーンでは使わない。シスターは騎士を追従先とし、戦闘中は設定済みの個別戦術を優先する。初期設定では集団戦の射撃を使い、騎士との距離が4.5 mを超えたら射撃より合流を優先する。連携の射程、射線、消費MP、再使用条件は探索中と同じ。部隊への地点防衛の指示でシスターを拘束しない。

[配置の生成箇所](../../Assets/MyAsset/Editor/LongExpeditionBuilder.Purification.cs) ・ [封印戦の試遊](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Purification.cs) ・ [編成と号令](../../Assets/Tests/PlayMode/LongExpeditionPlayTests.Hud.cs)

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
- **シスター** は騎士への追従・個別戦術・連携を続ける。別の遭遇で浄化完了を目的にする場合だけ担当者を明示的に割り当てる。

## 勝利条件と 4 フェーズ進行

### 勝利条件（`TotalWarVictoryKind`）

| 勝利条件 | 達成条件 | 達成時の処理 |
|---|---|---|
| `SourceDestroyed` | 奥の発生源（`sourceActor`）の破壊 | 即座に勝利確定＋敵軍統率崩壊（残党全霧散） |
| `PurificationCompleted` | 浄化進捗が 100% に到達（敵侵入時は一時停止） | 即座に勝利確定＋敵軍統率崩壊（残党全霧散） |
| `CommanderDefeated` | 敵指揮官（`commanderActor`）の撃破 | 即座に勝利確定＋敵軍統率崩壊（残党全霧散） |
| `SourceOrPurification` | 発生源破壊または浄化完了のいずれか（共通設定の既定値） | 先に達成した方で勝利確定＋敵軍統率崩壊 |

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
- 共通の試作モデルの推奨規模は味方最大 **16 体**、敵最大 **32 体**。[暁鐘の南門](#暁鐘遠征の南門)は通常の召喚予算を引き継ぎ、加護Lv.5で工兵だけなら40体を指揮できる。

## コンポーネント構成とデータフロー

| コンポーネント | 層 | 責務 |
|---|---|---|
| [`TotalWarPurificationLogic`](../../Assets/MyAsset/Core/World/Challenge/TotalWarPurificationModel.cs) | `Game.Core` | 4 フェーズ進行、浄化妨害一時停止、4 種の勝利条件判定、統率崩壊トリガ |
| [`TotalWarStageBlueprint`](../../Assets/MyAsset/Core/World/Challenge/TotalWarPurificationModel.cs) | `Game.Core` | プロトタイプステージの構造要件検証 |
| [`TotalWarBalanceEvaluator`](../../Assets/MyAsset/Core/World/Challenge/TotalWarPurificationModel.cs) | `Game.Core` | 3 条件テストの決定論的バランス評価 |
| [`TotalWarPurificationEncounter3D`](../../Assets/MyAsset/Runtime/World/TotalWarPurificationEncounter3D.cs) | `Game.Runtime` | `EncounterSession3D` 派生。3D 目標監視・浄化圏判定・勝利時の残党即時霧散・再挑戦時の配置復元 |
| [`EncounterCombat3D`](../../Assets/MyAsset/Runtime/AI/EncounterCombat3D.cs) | `Game.Runtime` | `RoutEnemiesOfFaction`（敵陣営の命令解除と残党の霧散）と `HasLiveFactionWithin`（陣内の所属判定） |

## ゲームバランス「3 条件テスト」と検証

以下は共通モデルの設計仮説。暁鐘遠征の勝率や必須入力を示す実測値ではない。封印戦では、指揮を省く速攻も、守備隊を置いてからの突破も許す。

| 条件 | 期待結果 | 確認内容 |
|---|---|---|
| 号令なし（`ActionOnly`） | **敗北** | 複数狭路を守りきれず戦線が崩壊し、部隊指揮が必須であることを確認 |
| アクションなし（`OrdersOnly`） | **敗北** | 圧力フェーズの敵精鋭を止められず崩壊し、騎士アクションが必須であることを確認 |
| 両方使用（`Combined`） | **勝利** | 戦線を維持しつつ目標を達成し、統率崩壊により残党掃討時間 `0 秒` で決着することを確認 |

- EditMode テスト: [`TotalWarPurificationModelTests.cs`](../../Assets/Tests/EditMode/TotalWarPurificationModelTests.cs)
- PlayMode テスト: [`TotalWarPurificationEncounter3DPlayTests.cs`](../../Assets/Tests/PlayMode/TotalWarPurificationEncounter3DPlayTests.cs)
- 関連仕様: [召喚 7 ロール体系](SummonSystem.md)・[3D の戦闘・個体 AI・指揮のデータフロー](AIDataFlow3D.md)・[GDD](../game-design.md)
